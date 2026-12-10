#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Development builds: health, her claw and healing (2026-12-09) with two explorers and a staged Ikuko.
    //   HakoOnna.exe -hakoMode host   -hakoHealthShot <folder>\host   -hakoHealth host
    //   HakoOnna.exe -hakoMode client -hakoHealthShot <folder>\client -hakoHealth client
    // The host waits for the client's pawn, then: her claw on the host down to 20 (the red edges), on the client
    // down to 60 (the line under the client's portrait); a bandage and the kit on the host; a bandage on the client
    // with the right button; a heal broken off by a wound; the client clawed to death (the body, the portrait); the
    // host held half the six seconds and freed (2026-12-10: the hold takes health, the freed keep the rest), then
    // clawed to death (the black, then watching). Also 2026-12-10: no pounce in a swing's recovery, and whoever the
    // claw hits runs faster for a second, on the server and on the clawed client's own screen. Every check is logged "[HealthShots] OK|FAILED …"; the
    // client saves its own screen whenever its health changes and as it dies, and quits when the host is gone.
    internal sealed class HealthShots : MonoBehaviour
    {
        private LocalSession session;
        private string folder;
        private int failures;
        private Camera beside;

        internal static void TryBegin(LocalSession session)
        {
            string folder = LocalSession.Argument("-hakoHealthShot");
            if (folder.Length == 0 || Application.isBatchMode) return;
            var shots = new GameObject("HealthShots").AddComponent<HealthShots>();
            DontDestroyOnLoad(shots.gameObject);
            shots.session = session;
            shots.folder = folder;
            Directory.CreateDirectory(folder);
            shots.StartCoroutine(LocalSession.Argument("-hakoHealth") == "client" ? shots.Client() : shots.Host());
        }

        private static IEnumerator Wait(float seconds)
        {
            var until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        private static IEnumerator Until(Func<bool> done, float most)
        {
            var until = Time.realtimeSinceStartup + most;
            while (!done() && Time.realtimeSinceStartup < until) yield return null;
        }

        private IEnumerator Capture(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
        }

        // From a free camera for two frames (the body on the floor).
        private IEnumerator CaptureFrom(string name, Vector3 eye, Vector3 at)
        {
            if (!beside)
            {
                beside = new GameObject("HealthShots camera", typeof(Camera)).GetComponent<Camera>();
                DontDestroyOnLoad(beside.gameObject);
                if (Camera.main) beside.CopyFrom(Camera.main);
                beside.depth = 70;
                beside.fieldOfView = 55f;
                beside.nearClipPlane = .05f;
                beside.rect = new Rect(0, 0, 1, 1);
                beside.targetTexture = null;
                var lamp = new GameObject("HealthShots light").AddComponent<Light>();
                lamp.transform.SetParent(beside.transform, false);
                lamp.type = LightType.Point;
                lamp.range = 8f;
                lamp.intensity = 2f;
                lamp.shadows = LightShadows.None;
            }
            beside.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, Vector3.up));
            beside.gameObject.SetActive(true);
            yield return null;
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
            beside.gameObject.SetActive(false);
        }

        private void Check(bool ok, string what)
        {
            if (ok) Debug.Log("[HealthShots] OK " + what);
            else
            {
                failures++;
                Debug.LogError("[HealthShots] FAILED " + what);
            }
        }

        private static NetworkPlayer Own()
        {
            var manager = NetworkManager.Singleton;
            var pawn = manager && manager.IsListening && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            return pawn ? pawn.GetComponent<NetworkPlayer>() : null;
        }

        private static float Yaw(Vector3 from, Vector3 to) => Quaternion.LookRotation(Vector3.ProjectOnPlane(to - from, Vector3.up)).eulerAngles.y;

        // ---------------------------------------------------------------- the host

        private IEnumerator Host()
        {
            while (!session.Ready) yield return null;
            yield return Until(() => Own() && NetworkPlayer.All.Count(p => p && p.IsSpawned) >= 2, 60f);
            var me = Own();
            var mate = NetworkPlayer.All.FirstOrDefault(p => p && p.IsSpawned && p != me);
            if (!me || !mate)
            {
                Quit("FAILED: the client's explorer never came.");
                yield break;
            }
            yield return Wait(3f);
            var rules = session.Rules;
            var hunt = session.Hunt;
            int mine = checked((int)me.MatchId), theirs = checked((int)mate.MatchId);
            Check(rules.Health(mine) == 100 && rules.Health(theirs) == 100 && me.TestHealth == 100, "both start at 100");
            if (!me.TestLampOn) me.TestToggleLamp();

            // The two stand a little apart in the open, facing each other (the host moves the client's pawn: the server's).
            var home = me.transform.position;
            float face = me.transform.eulerAngles.y;
            var ahead = Quaternion.Euler(0f, face, 0f) * Vector3.forward;
            mate.TestStandAt(home + ahead * 1.4f, face + 180f);
            me.TestStandAt(home, face);
            me.TestLook(8f, face);
            yield return Wait(1f);
            yield return Capture("000_start");

            // Her: in the nearest container she may hide in, out at once, held by this script.
            int box = -1;
            float nearest = float.MaxValue;
            for (int i = 0; i < session.Containers.Length; i++)
            {
                if (!rules.CanHideIn(i)) continue;
                float far = (session.Containers[i].transform.position - home).sqrMagnitude;
                if (far >= nearest) continue;
                nearest = far;
                box = i;
            }
            rules.PlaceHakoOnna(-1, box);
            hunt.TestDriven = true;
            hunt.TestKeepMatch = true;
            rules.Hunt.CooldownSeconds = 0;
            rules.GainEnergy(1000);
            Check(hunt.StartHunt(-1), "she comes out (container " + box + ")");
            yield return Until(() => rules.Phase == HuntPhase.Hunting, 5f);
            Check(rules.Phase == HuntPhase.Hunting, "she is out on the hunt");
            rules.FillEnergy();

            // Her claw on the host: in front of them, a metre off, facing them.
            var side = Quaternion.Euler(0f, face + 90f, 0f) * Vector3.forward;
            IEnumerator Claw(NetworkPlayer target, string shot)
            {
                // Beside the target on the side away from the other explorer, so the cone reaches only the target.
                var spot = target.transform.position + side * 1.0f;
                hunt.TestPlace(spot, Yaw(spot, target.transform.position));
                // Her energy runs down while she hunts (4 a second from 100; GainEnergy works only while she hides):
                // kept full so the hunt lasts the whole check.
                rules.FillEnergy();
                yield return Until(() => rules.CanClaw, 2f);
                if (!rules.CanClaw) Debug.LogWarning("[HealthShots] she cannot claw: phase " + rules.Phase);
                int before = rules.Health(checked((int)target.MatchId));
                hunt.TestClaw();
                yield return Until(() => rules.Health(checked((int)target.MatchId)) != before || rules.FateOf(checked((int)target.MatchId)) != Fate.Alive, 1.5f);
                if (shot != null)
                {
                    yield return Wait(.12f);
                    yield return Capture(shot);
                }
            }

            yield return Claw(me, "010_host_clawed_80");
            Check(rules.Health(mine) == 80, "one claw: 80 (" + rules.Health(mine) + ")");
            yield return Until(() => me.TestHealth == 80, 1f);
            Check(me.TestHealth == 80, "the owner's number follows (" + me.TestHealth + ")");
            // A swing has its recovery (2026-12-10): a pounce right after the hit does nothing.
            yield return Claw(me, null);
            Check(rules.ClawRecovering, "in the recovery after the swing");
            hunt.Grab();
            yield return Wait(.1f);
            Check(rules.Held < 0 && rules.Phase == HuntPhase.Hunting, "no pounce in the recovery (held " + rules.Held + ", " + rules.Phase + ")");
            if (rules.Held >= 0) hunt.Repel();
            for (int i = 0; i < 2; i++) yield return Claw(me, null);
            Check(rules.Health(mine) == 20, "four claws: 20 (" + rules.Health(mine) + ")");
            Check(rules.Phase == HuntPhase.Hunting, "no slowing, no stagger: she is still free on the hunt");
            yield return Wait(.9f);
            yield return Capture("020_host_low_20");

            yield return Claw(mate, null);
            Check(mate.TestSpurred, "the clawed teammate runs faster for a moment");
            yield return Claw(mate, null);
            Check(rules.Health(theirs) == 60, "two claws on the client: 60 (" + rules.Health(theirs) + ")");
            yield return Wait(1.2f);
            Check(!mate.TestSpurred, "and only for a second");
            yield return Until(() => session.Mates.Any(m => m.Client == mate.MatchId && m.Health == 60), 2f);
            Check(session.Mates.Any(m => m.Client == mate.MatchId && m.Health == 60), "the teammate column knows 60");
            yield return Wait(.5f);
            yield return Capture("030_mate_60_column");

            // A miss: nobody in front of her.
            hunt.TestPlace(home - ahead * 3f + side * 3f, face);
            yield return Until(() => rules.CanClaw, 2f);
            int hitsBefore = hunt.TestClawHits;
            hunt.TestClaw();
            yield return Wait(.6f);
            Check(hunt.TestClawHits == hitsBefore && rules.Health(mine) == 20 && rules.Health(theirs) == 60, "a swing at nobody hurts nobody");

            // Her out of the way while they heal.
            var aside = home - ahead * 6f;
            hunt.TestPlace(aside, face);

            // The host: a bandage on themself.
            Check(me.TestGive(ItemKind.Bandage), "a bandage in the bag");
            Check(me.TestTakeInHand(ItemKind.Bandage), "the bandage in hand");
            yield return Wait(.3f);
            yield return Capture("035_bandage_in_hand");
            Check(me.TestBeginHeal(null), "bandaging oneself begins");
            yield return Wait(1.5f);
            Check(me.TestHealing, "the ring shows on the owner's screen");
            yield return Capture("040_bandaging_self");
            yield return Until(() => !me.TestServerHealing, 3f);
            me.TestLetGo();
            Check(rules.Health(mine) == 60, "a bandage: 20 → 60 (" + rules.Health(mine) + ")");
            Check(!me.TestHas(ItemKind.Bandage), "the bandage is spent");
            yield return Wait(.5f);
            yield return Capture("041_bandaged_60");

            // The kit: to full.
            Check(me.TestTakeInHand(ItemKind.FirstAidKit), "the kit in hand");
            Check(me.TestBeginHeal(null), "the kit begins");
            yield return Wait(3f);
            yield return Capture("050_kit_self");
            yield return Until(() => !me.TestServerHealing, 5f);
            me.TestLetGo();
            Check(rules.Health(mine) == 100, "the kit: full (" + rules.Health(mine) + ")");
            Check(!me.TestHas(ItemKind.FirstAidKit), "the kit is spent");

            // At full, nothing to do: the bandage stays.
            Check(me.TestTakeInHand(ItemKind.Bandage), "another bandage in hand");
            Check(!me.TestBeginHeal(null), "at full health it does not begin");
            me.TestLetGo();
            Check(me.TestHas(ItemKind.Bandage), "and is not spent");

            // On the teammate with the right button: face them, the aim on their chest.
            float toMate = Yaw(me.transform.position, mate.transform.position);
            me.TestStandAt(home, toMate);
            var eye = me.Head;
            var chest = mate.transform.position + Vector3.up * 1.1f;
            float down = -Mathf.Asin((chest - eye).normalized.y) * Mathf.Rad2Deg;
            me.TestLook(down, toMate);
            yield return Wait(.4f);
            Check(me.TestMateAt() == mate, "the aim finds the teammate");
            Check(me.TestBeginHeal(mate), "bandaging the teammate begins");
            yield return Wait(1.5f);
            yield return Capture("060_bandaging_mate");
            yield return Until(() => !me.TestServerHealing, 3f);
            me.TestLetGo();
            Check(rules.Health(theirs) == 100, "the teammate: 60 → 100 (" + rules.Health(theirs) + ")");
            yield return Until(() => session.Mates.Any(m => m.Client == mate.MatchId && m.Health == 100), 2f);
            yield return Capture("061_mate_healed_column");

            // A wound breaks it off: the teammate clawed while being bandaged.
            yield return Claw(mate, null);
            Check(rules.Health(theirs) == 80, "the teammate clawed again: 80");
            hunt.TestPlace(aside, face);
            me.TestStandAt(home, toMate);
            me.TestLook(down, toMate);
            Check(me.TestGive(ItemKind.Bandage) && me.TestTakeInHand(ItemKind.Bandage), "a bandage in hand");
            Check(me.TestBeginHeal(mate), "bandaging begins again");
            yield return Wait(.8f);
            yield return Claw(mate, null);
            yield return Wait(.2f);
            Check(!me.TestServerHealing, "the wound broke it off");
            me.TestLetGo();
            Check(rules.Health(theirs) == 60 && me.TestHas(ItemKind.Bandage), "nothing given, nothing spent (" + rules.Health(theirs) + ")");

            // The teammate clawed to death: the body where they stood, their things on the floor, the portrait turns.
            var theirFeet = mate.transform.position;
            int groundBefore = GroundItem.All.Count(g => g);
            for (int i = 0; i < 4 && rules.FateOf(theirs) == Fate.Alive; i++) yield return Claw(mate, null);
            Check(rules.FateOf(theirs) == Fate.Taken && rules.DiedOfWounds(theirs), "the teammate died of their wounds");
            Check(rules.Executions == 0, "not counted as an execution");
            hunt.TestPlace(aside, face);
            yield return Wait(.3f);
            yield return CaptureFrom("070_mate_falls", theirFeet + side * -2.2f + Vector3.up * 1.6f, theirFeet + Vector3.up * .4f);
            yield return Wait(2.5f);
            Check(GroundItem.All.Count(g => g) > groundBefore, "their things lie on the floor (" + (GroundItem.All.Count(g => g) - groundBefore) + ")");
            yield return CaptureFrom("071_mate_body", theirFeet + side * -2.2f + Vector3.up * 1.6f, theirFeet + Vector3.up * .2f);
            me.TestLook(30f, toMate);
            yield return Wait(.4f);
            yield return Capture("072_host_sees_body_column");

            // The hold takes the health the host had, evenly over the six seconds (2026-12-10); freed half way by the
            // charm, the host keeps the rest.
            var holdSpot = me.transform.position + side * 1.0f;
            hunt.TestPlace(holdSpot, Yaw(holdSpot, me.transform.position));
            yield return Until(() => rules.Phase == HuntPhase.Hunting && !rules.Staggered && !rules.ClawRecovering, 3f);
            rules.FillEnergy();
            Check(rules.Health(mine) == 100, "the host at full before the hold (" + rules.Health(mine) + ")");
            hunt.Grab();
            yield return Until(() => rules.Held == mine, 1.5f);
            Check(rules.Held == mine, "she holds the host");
            float heldAt = Time.realtimeSinceStartup;
            yield return Wait(1.5f);
            int quarter = rules.Health(mine);
            Check(quarter >= 68 && quarter <= 82, "a quarter of the hold: about 75 (" + quarter + ")");
            yield return Until(() => Time.realtimeSinceStartup - heldAt >= 3f, 2f);
            int half = rules.Health(mine);
            Check(half >= 43 && half <= 57, "half the hold: about 50 (" + half + ")");
            yield return Until(() => Mathf.Abs(me.TestHealth - rules.Health(mine)) <= 3, 1f);
            Check(Mathf.Abs(me.TestHealth - rules.Health(mine)) <= 3, "the owner's number follows the hold (" + me.TestHealth + ")");
            yield return Capture("075_host_held_half");
            Check(hunt.Repel(), "the charm frees the host");
            yield return Wait(.2f);
            int kept = rules.Health(mine);
            Check(rules.Held < 0 && rules.FateOf(mine) == Fate.Alive && kept >= 40 && kept <= 57, "freed half way: alive with the rest (" + kept + ")");
            Check(rules.Executions == 0, "no execution");
            yield return Wait(2f);
            Check(rules.Health(mine) == kept, "nothing more once free (" + rules.Health(mine) + ")");

            // The host clawed to death, finishing what the hold left: the black, then watching.
            var myFeet = me.transform.position;
            for (int i = 0; i < 6 && rules.FateOf(mine) == Fate.Alive; i++)
                yield return Claw(me, rules.Health(mine) <= rules.ClawDamage ? "080_host_last_claw" : null);
            Check(rules.FateOf(mine) == Fate.Taken && rules.DiedOfWounds(mine), "the host died of their wounds");
            hunt.TestPlace(aside, face);
            yield return Wait(.5f);
            yield return Capture("081_host_black");
            yield return CaptureFrom("082_host_body", myFeet + side * 2.2f + Vector3.up * 1.6f, myFeet + Vector3.up * .3f);
            yield return Wait(3.5f);
            yield return Capture("083_host_watching");
            Quit(failures == 0 ? "all OK, saved in " + folder : failures + " FAILED, saved in " + folder);
        }

        // ---------------------------------------------------------------- the client

        private IEnumerator Client()
        {
            while (!session.Ready) yield return null;
            yield return Until(() => Own(), 60f);
            var me = Own();
            if (!me)
            {
                Quit("FAILED: no pawn of my own.");
                yield break;
            }
            int last = me.TestHealth, shot = 0;
            float started = Time.realtimeSinceStartup;
            yield return Wait(2f);
            yield return Capture("c00_start");
            while (Time.realtimeSinceStartup - started < 240f)
            {
                var manager = NetworkManager.Singleton;
                if (!manager || !manager.IsListening || !manager.IsConnectedClient) break;
                if (!me || !me.IsSpawned || me.Taken)
                {
                    // Dead: the black, then watching.
                    yield return Wait(.3f);
                    yield return Capture("c90_black");
                    yield return Wait(3.5f);
                    yield return Capture("c91_watching");
                    yield return Wait(8f);
                    yield return Capture("c92_watching");
                    break;
                }
                int now = me.TestHealth;
                if (now != last)
                {
                    Debug.Log("[HealthShots] client health " + last + " → " + now);
                    // A claw that left them alive: their own screen runs faster too (WoundedRpc, 2026-12-10).
                    if (now < last && now > 0)
                    {
                        yield return Until(() => me.TestSpurred, .5f);
                        Debug.Log("[HealthShots] " + (me.TestSpurred ? "OK" : "FAILED") + " client: clawed to " + now + ", runs faster on its own screen");
                    }
                    last = now;
                    yield return Wait(.12f);
                    yield return Capture("c" + (++shot).ToString("00", CultureInfo.InvariantCulture) + "_hp" + now.ToString("000", CultureInfo.InvariantCulture));
                }
                yield return null;
            }
            Quit("client done, saved in " + folder);
        }

        private void Quit(string why)
        {
            Debug.Log("[HealthShots] " + why);
            Application.Quit();
        }
    }
}
#endif
