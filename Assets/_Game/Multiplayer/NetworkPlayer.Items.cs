using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna.Multiplayer
{
    // What the things in the bag do, on the pawn's side (rework 2.1, 2.6, section 3, 7.6–7.15). The rules are
    // MatchRules.Items.cs; what the house shows is LocalSession.Items.cs.
    //   Left button with a thing in hand: a talisman is stuck on a container (held) or on her (a press, close to her);
    //     the tonic is drunk (held); a trap is set (held); a blade swings, the shotgun fires; the dip needle, the blood
    //     mirror, her photo frame and the kokkuri sheet are used; the camera takes a picture.
    //   R: the flashlight, the walkie-talkie or the metal detector gets a battery, the camera a roll of film (all
    //     held); the shotgun is reloaded (one press: the reload runs to the end of the hands' animation, and only then
    //     does the gun fire).
    //   E at an oil lamp, with matches in the bag: the lamp is lit.
    //   Held by her with a charm or a talisman in the bag: the keys shown, in order, in time (self-rescue). The one
    //     key at the container she hides in is the same row (NetworkPlayer.OpenRescue.cs).
    // Also here: the flashlight's charge, the thermometer, the five personal routes (7.14), and the task list at the
    // left edge (7.11). The bag's charge gauges and waits: NetworkPlayer.ItemWaits.cs. The metal detector:
    // NetworkPlayer.Detector.cs. What each thing in hand is for and its keys, on the right: NetworkPlayer.ItemHelp.cs.
    // What the hands do with all this is NetworkPlayer.Hands.cs (the art's ExplorerHands); the calls into it are marked
    // "hands". Not here yet: the sounds of all this, and Miho's picture of a teammate being dragged into a container.
    public sealed partial class NetworkPlayer
    {
        internal enum Use : byte { None, Ofuda, Tonic, Reload, Battery, Trap, Film, Heal, HealMate }
        private enum Said : byte { GunEmpty, NoFilm, PhotoCaught, PhotoNothing, PersonalDone, Snared, Freed, NoShells, FilmLeft, PhotoEnded }

        private const float NoteSeconds = 6f;
        private const int Miho = 1, Kenta = 2, Yuka = 3, Naoki = 4;
        private static readonly string[] UseKeys =
            { "", "hud.sticking", "hud.drinking", "hud.reloading", "hud.swapping", "hud.settingTrap", "hud.loadingFilm", "hud.healing", "hud.healingMate" };
        private static readonly string[] SaidKeys =
        {
            "hud.gunEmpty", "hud.noFilm", "hud.photoCaught", "hud.photoNothing", "hud.personalDone", "hud.snared",
            "hud.freed", "hud.noShells", "hud.filmLeft", "hud.photoEnded",
        };
        private static readonly string[] ThermoKeys = { "hud.thermoLow", "hud.thermoMid", "hud.thermoHigh" };
        private static readonly string[] NeedleKeys = { "hud.needleDown", "hud.needleLevel", "hud.needleUp" };
        private static readonly string[] MirrorKeys = { "hud.mirrorFar", "hud.mirrorMid", "hud.mirrorNear" };
        // In the order of HakoOnnaGhost.Kinds.
        private static readonly string[] KindKeys =
        {
            "hud.kindOshiire", "hud.kindYofukuTansu", "hud.kindChaTansu", "hud.kindGetaBako", "hud.kindTansu",
            "hud.kindNagamochi", "hud.kindTsuzura", "hud.kindKomebitsu",
        };
        // In the order of ExplorerVisual.Names.
        private static readonly string[] PersonalKeys =
            { "hud.personalDaisuke", "hud.personalMiho", "hud.personalKenta", "hud.personalYuka", "hud.personalNaoki" };
        private static readonly string[] RescueLetters = { "Q", "E", "R", "F" };
        private static readonly RaycastHit[] lampHits = new RaycastHit[8];

        // For the owner only: what the rules know about the things carried. Bits 0–1: the thermometer's step + 1
        // (0 without one); 2–8: the flashlight's charge in percent; 9–10: shells in the barrels; 11–16: loose shells;
        // 17–19: pictures on the roll; 20: the tonic works; 21: caught in a trap; 22–28: the walkie-talkie's charge in
        // percent (rework 7.4, 7.9).
        private readonly NetworkVariable<int> itemState = new(100 << 2 | 100 << 22, NetworkVariableReadPermission.Owner);
        // The box key the metal detector marks: the nearest one (a ground item's network id; 0: none).
        private readonly NetworkVariable<ulong> detected = new(0, NetworkVariableReadPermission.Owner);
        // For everyone: 255 while the flashlight has charge to spare, less as it runs low (the beam dims).
        private readonly NetworkVariable<byte> lampLevel = new(255);

        // Owner.
        private Use use;
        private int useId = -1, useKind = -1;
        private bool useOnKey;
        private double useStart;
        private float useSeconds;
        private OilLampVisual aimedLamp;
        private string itemNote = "";
        private float itemNoteUntil, kick;
        private int[] rescueRow;
        private int rescueNext;
        private float rescueUntil, rescueSpan;
        private bool personalDone, rescueHeld;

        // Server.
        private Use serverUse;
        private int serverUseId = -1, itemTicks;
        private ItemKind serverUseKind;
        private double serverUseEnds;
        private bool wasHeldByHer, seenInHunt;
        // Traps catch only her since 2026-12-05, so an explorer is never snared; the field and its bit stay for a
        // possible return (nothing sets them).
        private float snaredUntil;
        private readonly HashSet<int> roomsSeen = new HashSet<int>();

        private int ThermoStep => (itemState.Value & 3) - 1;
        private int ChargePercent => (itemState.Value >> 2) & 127;
        private int LoadedShells => (itemState.Value >> 9) & 3;
        private int SpareShells => (itemState.Value >> 11) & 63;
        private int ShotsLeft => (itemState.Value >> 17) & 7;
        private bool TonicWorks => (itemState.Value & (1 << 20)) != 0;
        private bool Caught => (itemState.Value & (1 << 21)) != 0;
        private int RadioPercent => (itemState.Value >> 22) & 127;

        private int Seat => session.CharacterFor(MatchId);
        private ItemKind? HeldNow => selected.Value >= 0 && selected.Value < explorer.Capacity ? explorer.Inventory[selected.Value] : null;
        private static bool Unit(Vector3 direction) => float.IsFinite(direction.sqrMagnitude) && Mathf.Abs(direction.sqrMagnitude - 1) < .01f;
        private bool ItemActor => explorer != null && RouteActor && serverUse == Use.None && !HeldByHer;
        // Server, FixedUpdate: a trap's hold on the legs.
        private float ItemSpeed => Time.fixedTime < snaredUntil ? config.trapSpeed : 1f;
        // Server: the tonic is at work, running costs nothing.
        private bool Tireless => session.Rules != null && session.Rules.Tireless(PlayerId);
        // Server, ToggleLampRpc: a flat flashlight does not switch on.
        private bool LampHasCharge => session.Rules == null || session.Rules.LampCharge(PlayerId) > 0;

        // OnNetworkSpawn, after the bag exists. Rework 7.13: Miho starts with her camera, Naoki with his car key.
        // Not in the quick test launches, which place nothing in the house.
        private void InitializeItems()
        {
            if (!IsServer || session.LootSeed == 0) return;
            int seat = Seat;
            var start = seat == Miho ? ItemKind.Camera : seat == Naoki ? ItemKind.CarKey : (ItemKind?)null;
            if (start.HasValue && explorer.Receive(start.Value, 1) >= 0) SyncBag();
            // Rework 7.4: two explorers drawn at the start each have a walkie-talkie (LocalSession.Voice.cs).
            if (session.StartsWithRadio(seat) && explorer.Receive(ItemKind.Radio, 1) >= 0) SyncBag();
        }

        // ---------------------------------------------------------------- owner: the keys

        // Owner, from UpdateSearchInput once the aims are known. `free`: the keys are the pawn's and no container is
        // open. True: the press was spent here, or something is being done that nothing else may interrupt.
        private bool UseItems(Keyboard keyboard, bool free, Vector3 direction)
        {
            // A teammate in her hands in front of a talisman: E is that and nothing else (NetworkPlayer.Rescue.cs).
            if (MateRescueKey(keyboard, free, direction)) return true;
            var mouse = Mouse.current;
            bool nothingAimed = aimed < 0 && aimedDoor < 0 && !aimedGround && !aimedSafe && !aimedGate && !aimedWell && !aimedFire && !aimedShed &&
                !aimedCorpse;
            aimedLamp = free && nothingAimed ? LampAt(direction) : null;
            if (use != Use.None)
            {
                // The shotgun's reload runs to its end once begun: one press of R, and the gun fires again only once the
                // hands have put in every shell they show and shut it (the user, 2026-12-03: firing in the middle of the
                // reload looked wrong; letting go of R used to stop it with nothing loaded while the hands went on).
                // Putting the gun away, a search or her hands still end it on the server (TickUse).
                // Healing a teammate: the right button, and they stay close (NetworkPlayer.Health.cs).
                bool on = use == Use.Reload ? HeldKind == useKind :
                    free && (useOnKey ? keyboard.rKey.isPressed :
                        mouse != null && (use == Use.HealMate ? mouse.rightButton.isPressed : mouse.leftButton.isPressed)) &&
                    HeldKind == useKind && (use != Use.Ofuda || aimed == useId) &&
                    (use != Use.HealMate || MateStillNear(session.PawnOf(useId), .75f));
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (testPressed && (use == Use.Heal || use == Use.HealMate)) on = HeldKind == useKind;   // HealthShots
#endif
                if (!on)
                {
                    use = Use.None;
                    EndUseRpc();
                }
                return on;
            }
            if (!free) return false;
            if (aimedLamp && keyboard.eKey.wasPressedThisFrame)
            {
                if (!aimedLamp.IsLit && Carried(ItemKind.Matches) > 0) LightLampRpc(aimedLamp.Id, direction);
                return true;
            }
            if (HeldKind < 0) return false;
            var kind = (ItemKind)HeldKind;
            if (keyboard.rKey.wasPressedThisFrame)
            {
                if (kind == ItemKind.Shotgun) return BeginUse(Use.Reload, true, direction);
                if (kind == ItemKind.Flashlight && Carried(ItemKind.Batteries) > 0 && ChargePercent < 100) return BeginUse(Use.Battery, true, direction);
                if (kind == ItemKind.Radio && Carried(ItemKind.Batteries) > 0 && RadioPercent < 100) return BeginUse(Use.Battery, true, direction);
                if (kind == ItemKind.MetalDetector && Carried(ItemKind.Batteries) > 0 && DetectorPercent < 100) return BeginUse(Use.Battery, true, direction);
                if (kind == ItemKind.Camera) return BeginUse(Use.Film, true, direction);
            }
            // A bandage or the kit on a teammate: the right button (the user, 2026-12-09: “手持道具鼠标右键就可以对队友使用”).
            if (mouse != null && mouse.rightButton.wasPressedThisFrame && !Mapping && MatchRules.Heals(kind))
                return BeginHealMate(direction) || true;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return false;
            switch (kind)
            {
                case ItemKind.Bandage:
                case ItemKind.FirstAidKit:
                    if (health.Value >= MatchRules.MaxHealth) Note(GameText.Get("hud.healthFull"));
                    else BeginUse(Use.Heal, false, direction);
                    return true;
                case ItemKind.Ofuda:
                    // Close to her while she is out, it goes on her; otherwise on the container looked at.
                    if (session.Hunt && session.Hunt.Out &&
                        Vector3.Distance(transform.position, session.Hunt.Position) <= config.ofudaReach + 1f) OfudaOnHerRpc(direction);
                    else if (aimed >= 0) return BeginUse(Use.Ofuda, false, direction, aimed);
                    return true;
                case ItemKind.Tonic: return BeginUse(Use.Tonic, false, direction);
                case ItemKind.Trap: return BeginUse(Use.Trap, false, direction);
                case ItemKind.Nata:
                case ItemKind.Kama:
                case ItemKind.Bokken:
                case ItemKind.Shotgun:
                    SwingRpc(direction);
                    return true;
                case ItemKind.DipNeedle:
                case ItemKind.BloodMirror:
                case ItemKind.PhotoFrame:
                case ItemKind.Kokkuri:
                    // Still waiting: nothing is said, the countdown on its place in the bag is enough (the user, 2026-12-03).
                    if (!WaitOf(kind, out _, out _)) IntelRpc(kind);
                    return true;
                case ItemKind.Camera:
                    ShutterRpc(direction);
                    return true;
            }
            return false;
        }

        private bool BeginUse(Use what, bool onKey, Vector3 direction, int id = -1)
        {
            use = what;
            useId = id;
            useKind = HeldKind;
            useOnKey = onKey;
            useSeconds = 0;
            BeginUseRpc(what, id, direction);
            return true;
        }

        // The oil lamp looked at: its trigger is on the Ignore Raycast layer, like the things on the ground.
        private OilLampVisual LampAt(Vector3 direction)
        {
            if (OilLampVisual.All.Count == 0) return null;
            var eye = AimEye;
            float reach = config.SearchReach;
            if (SightRay(eye, direction, out var wall, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                reach = wall.distance + .3f;
            int count = Physics.RaycastNonAlloc(new Ray(eye, direction), lampHits, reach, Physics.IgnoreRaycastLayer, QueryTriggerInteraction.Collide);
            OilLampVisual nearest = null;
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var lamp = lampHits[i].collider.GetComponentInParent<OilLampVisual>();
                if (!lamp || lampHits[i].distance >= best) continue;
                best = lampHits[i].distance;
                nearest = lamp;
            }
            return nearest;
        }

        // ---------------------------------------------------------------- server: where she is

        private Vector3 HerFeet => IsServer ? session.Hunt.ServerPosition : session.Hunt.Position;

        // A clear line from this explorer's eyes to a point; the other explorers do not block it.
        private bool ClearTo(Vector3 point)
        {
            var eye = AimEye;
            var to = point - eye;
            float far = to.magnitude;
            return far < .05f || !SightRay(eye, to / far, out var hit, far, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                hit.collider.GetComponentInParent<NetworkPlayer>();
        }

        // She is out of her container, within `reach` of the eyes and `degrees` of where they look, nothing between.
        private bool AimsAtHer(Vector3 direction, float reach, float degrees)
        {
            var rules = session.Rules;
            if (!session.Hunt || rules.Phase == HuntPhase.Hidden || rules.Phase == HuntPhase.Dead) return false;
            return HerWithin(direction, reach, degrees);
        }

        // The same measure without the rules, which only the server has: an explorer's own screen uses it to offer
        // the talisman for a held teammate (NetworkPlayer.Rescue.cs) just where the server will take it.
        private bool HerWithin(Vector3 direction, float reach, float degrees)
        {
            var eye = AimEye;
            var feet = HerFeet;
            for (int i = 0; i < 3; i++)
            {
                var point = feet + Vector3.up * (config.huntHeight * (.2f + .3f * i));
                var to = point - eye;
                float far = to.magnitude;
                if (far > reach + .3f) continue;
                float body = Mathf.Atan2(.3f, Mathf.Max(.3f, far)) * Mathf.Rad2Deg;
                if (Vector3.Angle(direction, to) <= degrees + body && ClearTo(point)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- server: what is held down

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void BeginUseRpc(Use what, int id, Vector3 direction)
        {
            double now = NetworkManager.ServerTime.Time;
            float seconds = 0;
            var held = explorer != null ? HeldNow : null;
            if (ItemActor && Unit(direction) && held.HasValue)
            {
                var rules = session.Rules;
                rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
                switch (what)
                {
                    case Use.Ofuda:
                        if (held == ItemKind.Ofuda && id >= 0 && id < session.Containers.Length && !rules.SealVoid &&
                            !session.Containers[id].IsOpen && LookTarget(direction) == id) seconds = config.ofudaStickSeconds;
                        break;
                    case Use.Tonic:
                        if (held == ItemKind.Tonic) seconds = config.tonicHoldSeconds;
                        break;
                    case Use.Reload:
                        // As long as the hands take to put the shells in (ExplorerHands.ReloadSeconds).
                        if (held == ItemKind.Shotgun && rules.CanReload(PlayerId)) seconds = ExplorerHands.ReloadSeconds(ReloadShells());
                        else if (held == ItemKind.Shotgun && rules.Loaded < rules.Items.Chambers) SayRpc(Said.NoShells);
                        break;
                    case Use.Battery:
                        if (held == ItemKind.Flashlight && explorer.Has(ItemKind.Batteries) && rules.LampCharge(PlayerId) < 1)
                        {
                            seconds = config.batterySwapSeconds;
                            // The flashlight is off while its battery is out (rework 7.9).
                            lampOn.Value = false;
                        }
                        else if (held == ItemKind.Radio && explorer.Has(ItemKind.Batteries) && rules.RadioCharge(PlayerId) < 1)
                            seconds = config.batterySwapSeconds;
                        else if (held == ItemKind.MetalDetector && explorer.Has(ItemKind.Batteries) && rules.DetectorCharge(PlayerId) < 1)
                        {
                            seconds = config.batterySwapSeconds;
                            // Like the flashlight, the detector is off while its battery is out (2026-12-04).
                            rules.StopDetector(PlayerId);
                        }
                        break;
                    case Use.Trap:
                        if (held == ItemKind.Trap && controller.isGrounded) seconds = config.trapSetSeconds;
                        break;
                    case Use.Film:
                        if (held == ItemKind.Camera && explorer.Has(ItemKind.Film) && rules.Shots == 0) seconds = config.filmLoadSeconds;
                        else if (held == ItemKind.Camera) SayRpc(rules.Shots > 0 ? Said.FilmLeft : Said.NoFilm);
                        break;
                    case Use.Heal:
                    case Use.HealMate:
                        seconds = HealHold(what, id, held.Value, direction);   // NetworkPlayer.Health.cs
                        break;
                }
            }
            if (seconds > 0)
            {
                serverUse = what;
                serverUseId = id;
                serverUseKind = held.Value;
                serverUseEnds = now + seconds;
                PlayHandsFor(what);   // hands
                // The battery and the film have no hand action, only their sound (NetworkPlayer.ItemSounds.cs).
                if (what == Use.Battery || what == Use.Film) ItemSoundRpc(what == Use.Battery ? ItemCue.Battery : ItemCue.Film);
            }
            UseReplyRpc(what, now, seconds);
        }

        // seconds 0: refused, let go of, or done.
        [Rpc(SendTo.Owner)]
        private void UseReplyRpc(Use what, double start, float seconds)
        {
            if (use != what) return;
            if (seconds <= 0)
            {
                use = Use.None;
                return;
            }
            useStart = start;
            useSeconds = seconds;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void EndUseRpc() => EndServerUse(false);

        private void EndServerUse(bool tell)
        {
            if (serverUse == Use.None) return;
            var what = serverUse;
            serverUse = Use.None;
            if (tell) UseReplyRpc(what, 0, 0);
            // Let go of: the rest of the battery's or the film's sound is not heard.
            if (what == Use.Battery || what == Use.Film) ItemSoundRpc(ItemCue.Stop);
        }

        // Server, FixedUpdate: the held thing takes its time; switching to something else, walking off or being
        // seized ends it, and nothing is spent.
        private void TickUse(bool alive)
        {
            var rules = session.Rules;
            bool keep = alive && !rules.IsHeld(PlayerId) && searching < 0 && HeldNow == serverUseKind;
            if (keep && (serverUse == Use.Heal || serverUse == Use.HealMate)) keep = KeepHealing();   // NetworkPlayer.Health.cs
            if (keep && serverUse == Use.Ofuda)
            {
                var eye = AimEye;
                var box = session.Containers[serverUseId].GetComponentInChildren<Collider>();
                keep = box && (box.ClosestPoint(eye) - eye).magnitude <= config.SearchReach + .4f && !session.Containers[serverUseId].IsOpen;
            }
            if (!keep)
            {
                EndServerUse(true);
                return;
            }
            if (NetworkManager.ServerTime.Time < serverUseEnds) return;
            var what = serverUse;
            int id = serverUseId;
            serverUse = Use.None;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            switch (what)
            {
                case Use.Ofuda:
                    StickOfuda(id);
                    break;
                case Use.Tonic:
                    if (rules.DrinkTonic(PlayerId))
                    {
                        stamina.Value = 1f;
                        exhausted.Value = false;
                    }
                    break;
                case Use.Reload:
                    rules.Reload(PlayerId);
                    break;
                case Use.Battery:
                    if (serverUseKind == ItemKind.Radio) rules.SwapRadioBattery(PlayerId);
                    else if (serverUseKind == ItemKind.MetalDetector) rules.SwapDetectorBattery(PlayerId);
                    else rules.SwapBattery(PlayerId);
                    break;
                case Use.Trap:
                    var ahead = transform.position + transform.forward * .7f + Vector3.up * .5f;
                    if (Physics.Raycast(ahead, Vector3.down, out var floor, 1.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                        floor.normal.y > .7f && !floor.collider.GetComponentInParent<NetworkPlayer>() && rules.SetTrap(PlayerId))
                        session.SetTrap(floor.point, transform.eulerAngles.y);
                    break;
                case Use.Film:
                    rules.LoadFilm(PlayerId);
                    break;
                case Use.Heal:
                case Use.HealMate:
                    FinishHeal(what, id);   // NetworkPlayer.Health.cs
                    break;
            }
            SyncBag();
            SyncItemState();
            UseReplyRpc(what, 0, 0);
        }

        // The talisman on a container, unopened (rework 2.1).
        private void StickOfuda(int id)
        {
            var rules = session.Rules;
            switch (rules.StickOfuda(PlayerId, id))
            {
                case OfudaResult.Wasted:
                    session.Tell(LocalSession.HouseEvent.OfudaWasted, id);
                    break;
                case OfudaResult.Sealed:
                    session.PushOff(id);
                    session.Tell(LocalSession.HouseEvent.OfudaSealed, id);
                    break;
                case OfudaResult.Banished:
                    session.Tell(LocalSession.HouseEvent.OfudaBanished, id);
                    session.CheckEnding(PlayerId);
                    break;
            }
        }

        // Server: the container this explorer was working at has been sealed.
        internal void PushedOff(int box)
        {
            if (searching != box) return;
            SearchReplyRpc(searching, 0, 0);
            EndServerSearch();
        }

        // ---------------------------------------------------------------- server: a press

        // A talisman stuck on her while she is out (rework section 3): she is thrown back and whoever she holds is free.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void OfudaOnHerRpc(Vector3 direction)
        {
            if (!ItemActor || !Unit(direction) || HeldNow != ItemKind.Ofuda) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (!AimsAtHer(direction, config.ofudaReach, 50f)) return;
            int freed = rules.Held;
            if (!rules.SpendOfudaOnHer(PlayerId)) return;
            PlayHands(HandsAct.Use, 1);   // hands: the push, before the bag loses it (1: onto her, no paper on wood)
            SyncBag();
            // A talisman stuck on her ends her hunt, whether or not she held anyone (the user, 2026-12-10; before,
            // only one that freed someone, 2026-12-04; MatchRules.Repel).
            session.Hunt.Repel(true);
            // Rework 7.14, Daisuke: a teammate saved with a talisman inside the six seconds.
            if (freed >= 0 && freed != PlayerId && Seat == 0) CompletePersonal();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PressRescueRpc(int key)
        {
            if (explorer == null || session.MatchOver) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (rules.PressSelfRescue(PlayerId, key) != 1) return;
            SyncBag();
            // Freed with a talisman, the hunt is over too (the user, 2026-12-10); with the charm it goes on.
            session.Hunt.Repel(rules.SelfRescueSpentOfuda);
            SayRpc(Said.Freed);
        }

        // A blade or the wooden sword swings, the shotgun fires (rework 2.6). It only ever hurts her, and only while
        // she is out; it gives her no energy.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SwingRpc(Vector3 direction)
        {
            if (!ItemActor || !Unit(direction)) return;
            var held = HeldNow;
            if (!held.HasValue) return;
            var kind = held.Value;
            bool gun = kind == ItemKind.Shotgun;
            if (!gun && !MatchRules.IsMelee(kind)) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (!rules.Swing(PlayerId, kind))
            {
                if (gun && rules.Loaded <= 0)
                {
                    SayRpc(Said.GunEmpty);
                    PlayHands(HandsAct.Empty);   // hands: the dry click, heard by everyone near
                }
                return;
            }
            float reach = gun ? config.shotgunRange : kind == ItemKind.Kama ? config.kamaReach :
                kind == ItemKind.Bokken ? config.bokkenReach : config.nataReach;
            // Rework 2.6: with every other route void this one is void too, and she can no longer be hurt.
            bool hers = !session.RouteIsVoid(Ending.Kill) && AimsAtHer(direction, reach, gun ? config.shotgunSpread : config.meleeArc);
            if (hers) session.Hunt.Strike(PlayerId, rules.DamageOf(kind));
            // A blade that meets a wall, a post or the furniture instead is heard biting into it (sound only).
            var eye = AimEye;
            bool struck = !gun && !hers && SightSphere(eye, .06f, direction, out var wall, reach, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore) && !wall.collider.GetComponentInParent<NetworkPlayer>();
            SyncItemState();
            SwungRpc(gun, struck);
        }

        [Rpc(SendTo.Everyone)]
        private void SwungRpc(bool gun, bool struck)
        {
            HandsUse();   // hands
            if (struck) WeaponStruck(handsKind);   // NetworkPlayer.WeaponSounds.cs
            if (gun) Flash(new Color(1f, .78f, .45f), 5f, 9f);
            if (!IsOwner) return;
            kick = gun ? 1f : .45f;
            NoteSwing(gun);   // the bag shows the weapon's pace (NetworkPlayer.ItemWaits.cs)
        }

        // Miho's camera (rework 7.14): one picture off the roll; the flash and the shutter are an action's sound.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void ShutterRpc(Vector3 direction)
        {
            if (!ItemActor || !Unit(direction) || HeldNow != ItemKind.Camera) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (!rules.TakePicture(PlayerId))
            {
                SayRpc(Said.NoFilm);
                return;
            }
            session.Hear(transform.position, rules.Hunt.ContainerEnergy);
            bool caught = AimsAtHer(direction, config.photoRange, config.photoAngle);
            SyncItemState();
            FlashRpc();
            // A picture with her in it ends her hunt (the user, 2026-12-06; MatchRules.EndHuntByPhoto).
            bool ended = caught && session.Hunt.EndByPhoto();
            // Only her own picture counts for her route.
            if (caught && Seat == Miho && !rules.PersonalRouteDone(PlayerId)) CompletePersonal();
            else SayRpc(ended ? Said.PhotoEnded : caught ? Said.PhotoCaught : Said.PhotoNothing);
        }

        [Rpc(SendTo.Everyone)]
        private void FlashRpc()
        {
            Flash(new Color(.92f, .96f, 1f), 9f, 14f);
            QueueItem(ItemCue.Shutter);   // NetworkPlayer.ItemSounds.cs
        }

        // A moment's light at the eyes, on every screen.
        private void Flash(Color colour, float intensity, float range)
        {
            if (Application.isBatchMode) return;
            var made = new GameObject("Flash");
            made.transform.position = transform.position + Vector3.up * CurrentEyeHeight + transform.forward * .35f;
            var light = made.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = colour;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
            Destroy(made, .09f);
        }

        // The dip needle, the blood mirror, her photo frame, the kokkuri sheet (rework 7.6, 7.8, 7.15). Only the one
        // who used it is told what it shows.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void IntelRpc(ItemKind kind)
        {
            if (!ItemActor || HeldNow != kind) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            double wait = rules.UseLeft(kind);
            if (!rules.UseIntel(PlayerId, kind))
            {
                if (wait > 0) IntelReplyRpc(kind, 0, (float)wait);
                return;
            }
            PlayHands(HandsAct.Raise);   // hands: held up to the eyes
            SyncItemWaits(rules);        // the bag shows the wait at once (NetworkPlayer.ItemWaits.cs)
            bool hidden = rules.Phase == HuntPhase.Hidden;
            int box = rules.HakoOnnaContainer ?? -1;
            bool there = hidden ? box >= 0 && box < session.Containers.Length : rules.Phase != HuntPhase.Dead && session.Hunt;
            if (!there)
            {
                IntelReplyRpc(kind, -1, 0);
                return;
            }
            var hers = hidden ? session.Containers[box].transform.position : session.Hunt.ServerPosition;
            float far = Vector3.Distance(transform.position, hers);
            int value = 0;
            switch (kind)
            {
                case ItemKind.DipNeedle:
                    // 0 below, 1 on this floor, 2 above. The storehouse counts as the ground floor.
                    int theirs = hidden ? session.FloorOfBox(box) : session.FloorAt(hers);
                    value = System.Math.Sign(theirs - session.FloorAt(transform.position)) + 1;
                    session.Hear(transform.position, rules.Hunt.ContainerEnergy);
                    break;
                case ItemKind.BloodMirror:
                    value = far <= config.mirrorNearRange ? 2 : far <= config.mirrorMidRange ? 1 : 0;
                    break;
                case ItemKind.PhotoFrame:
                    // The kind of container in the picture; 8: the corner is empty, she is out.
                    value = hidden ? HakoOnnaGhost.KindIndex(session.Containers[box].transform) : KindKeys.Length;
                    if (value < 0) value = KindKeys.Length;
                    if (hidden && far <= rules.Hunt.HearingRange) rules.GainEnergy(config.intelEnergy);
                    break;
                case ItemKind.Kokkuri:
                    value = session.NearestSeat(hers);
                    if (hidden && far <= rules.Hunt.HearingRange) rules.GainEnergy(config.intelEnergy);
                    break;
            }
            IntelReplyRpc(kind, value, 0);
        }

        [Rpc(SendTo.Owner)]
        private void IntelReplyRpc(ItemKind kind, int value, float wait)
        {
            if (!IsOwner) return;   // a pawn the server keeps for a lost connection (NetworkPlayer.Rejoin.cs)
            ShowIntel(kind, value, wait);   // hands
            if (wait > 0) return;           // no words while it waits: the bag counts the seconds down (the user, 2026-12-03)
            string words;
            if (value < 0) words = GameText.Get("hud.intelNothing");
            else if (kind == ItemKind.DipNeedle) words = GameText.Get(NeedleKeys[Mathf.Clamp(value, 0, 2)]);
            else if (kind == ItemKind.BloodMirror) words = GameText.Get(MirrorKeys[Mathf.Clamp(value, 0, 2)]);
            else if (kind == ItemKind.PhotoFrame)
                words = value >= KindKeys.Length ? GameText.Get("hud.photoEmpty") : GameText.Get("hud.photoShows", GameText.Get(KindKeys[value]));
            else words = GameText.Get("hud.kokkuriPoints", UiText.Explorer(value));
            Note(words);
        }

        // E at an oil lamp (rework 7.7): one box of matches from the bag, and it burns until the match ends or she
        // comes out in its room. It gives her no energy.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void LightLampRpc(int id, Vector3 direction)
        {
            if (!ItemActor || !Unit(direction)) return;
            var lamp = OilLampVisual.ById(id);
            if (!lamp || lamp.IsLit) return;
            var eye = AimEye;
            var wick = lamp.Wick ? lamp.Wick.position : lamp.transform.position;
            if (Vector3.Distance(eye, wick) > config.SearchReach + .8f || !explorer.TryConsume(ItemKind.Matches)) return;
            SyncBag();
            session.Tell(LocalSession.HouseEvent.LampLit, id);
        }

        [Rpc(SendTo.Owner)]
        private void SayRpc(Said what)
        {
            if (!IsOwner) return;   // a pawn the server keeps for a lost connection (NetworkPlayer.Rejoin.cs)
            if (what == Said.PersonalDone) personalDone = true;
            Note(GameText.Get(SaidKeys[(int)what]));
        }

        private void Note(string words)
        {
            itemNote = words;
            itemNoteUntil = Time.unscaledTime + NoteSeconds;
        }

        // ---------------------------------------------------------------- server: every fixed update

        private void TickItems()
        {
            var rules = session.Rules;
            if (rules == null || explorer == null) return;
            session.TickItems();
            if (session.MatchOver) return;
            bool alive = explorer.Role == Role.Explorer && !leaving;
            ShowHands(alive);   // hands
            // She has just taken hold of this explorer: with a charm or a talisman in the bag, one try at the keys.
            bool heldNow = alive && rules.IsHeld(PlayerId);
            if (heldNow && !wasHeldByHer)
            {
                var keys = rules.OfferSelfRescue(session.ItemRandom);
                if (keys != null)
                {
                    int row = 0;
                    for (int i = 0; i < keys.Length && i < 8; i++) row |= (keys[i] & 3) << (2 * i);
                    OfferRescueRpc(row, Mathf.Min(keys.Length, 8), (float)rules.Items.SelfRescueSeconds);
                }
            }
            // She let go and they live (a charm, a teammate's talisman, she was beaten down): the flashlight comes back
            // on if it was on at the grab (the user, 2026-12-05: in the dark they did not know where to run).
            if (!heldNow && wasHeldByHer && alive && lampBeforeGrab && !lampOn.Value && explorer.Has(ItemKind.Flashlight) &&
                rules.LampCharge(PlayerId) > 0)
                lampOn.Value = true;
            if (!heldNow) lampBeforeGrab = false;
            wasHeldByHer = heldNow;
            if (serverUse != Use.None) TickUse(alive);
            // The flashlight burns its battery only while it is on (rework 7.9), so not while a reload has it dark
            // (NetworkPlayer.Inspection.cs, LampShines).
            if (alive && lampOn.Value && !Reloading && !rules.BurnLamp(PlayerId, Time.fixedDeltaTime)) lampOn.Value = false;
            TickDetector(rules, alive);   // NetworkPlayer.Detector.cs
            if (alive) TickPersonal(rules);
            if (++itemTicks % 10 != 0) return;
            ulong key = DetectedKey(rules, alive);
            if (detected.Value != key) detected.Value = key;
            SyncItemState();
        }

        private void SyncItemState()
        {
            var rules = session.Rules;
            double charge = rules.LampCharge(PlayerId);
            bool gun = explorer.Has(ItemKind.Shotgun);
            int packed = (explorer.Has(ItemKind.Thermometer) ? rules.EnergyStep + 1 : 0) |
                (Mathf.Clamp(Mathf.CeilToInt((float)charge * 100f), 0, 100) << 2) |
                ((gun ? Mathf.Clamp(rules.Loaded, 0, 3) : 0) << 9) |
                ((gun ? Mathf.Clamp(rules.LooseShells, 0, 63) : 0) << 11) |
                ((explorer.Has(ItemKind.Camera) ? Mathf.Clamp(rules.Shots, 0, 7) : 0) << 17) |
                (rules.Tireless(PlayerId) ? 1 << 20 : 0) | (Time.fixedTime < snaredUntil ? 1 << 21 : 0) |
                (Mathf.Clamp(Mathf.CeilToInt((float)rules.RadioCharge(PlayerId) * 100f), 0, 100) << 22);
            if (itemState.Value != packed) itemState.Value = packed;
            SyncDetector(rules);   // NetworkPlayer.Detector.cs
            SyncItemWaits(rules);
            float low = config.flashlightLowCharge;
            byte level = low <= 0f || charge >= low ? (byte)255 : (byte)Mathf.Clamp(Mathf.RoundToInt((float)(charge / low) * 254f), 0, 254);
            if (lampLevel.Value != level) lampLevel.Value = level;
        }

        // ---------------------------------------------------------------- the personal routes (rework 7.14)

        private void CompletePersonal()
        {
            if (session.Rules.PersonalRouteDone(PlayerId)) return;
            session.Rules.CompletePersonalRoute(PlayerId);
            SayRpc(Said.PersonalDone);
        }

        private void TickPersonal(MatchRules rules)
        {
            if (rules.PersonalRouteDone(PlayerId)) return;
            int seat = Seat;
            if (seat == Kenta)
            {
                // A hunt in which she had him in sight within six metres, and he is alive when it ends.
                // Her way back at the end (Returning, 2026-12-04) is still the hunt: it ends when she is in a container.
                bool hunting = rules.Phase == HuntPhase.Emerging || rules.Phase == HuntPhase.Hunting || rules.Phase == HuntPhase.Holding ||
                    rules.Phase == HuntPhase.Returning;
                if (hunting)
                {
                    if (!seenInHunt && session.Hunt)
                    {
                        var hers = session.Hunt.ServerPosition;
                        seenInHunt = Vector3.Distance(transform.position, hers) <= config.narrowEscapeRange &&
                            ClearTo(hers + Vector3.up * (config.huntHeight * .6f));
                    }
                }
                else
                {
                    if (seenInHunt && rules.Phase == HuntPhase.Hidden) CompletePersonal();
                    seenInHunt = false;
                }
            }
            else if (seat == Yuka && itemTicks % 10 == 0 && session.Routes)
            {
                // Every room of the house walked into by herself, and no door a key opens still locked (anyone's key).
                int room = session.Routes.RoomAt(transform.position);
                if (room >= 0) roomsSeen.Add(room);
                if (roomsSeen.Count >= session.Routes.rooms.Length && session.AllDoorsUnlocked()) CompletePersonal();
            }
        }

        // Server, TickGate, once the rules have let this explorer out. Naoki: out of the gate with his own car key.
        private void NoteEscape()
        {
            if (Seat == Naoki && explorer.Has(ItemKind.CarKey)) session.Rules.CompletePersonalRoute(PlayerId);
        }

        // ---------------------------------------------------------------- every screen, LateUpdate

        // After the flashlight is placed: a low battery dims the beam and makes it flicker; a shot kicks the view.
        private void UpdateItemVisuals()
        {
            if (beam && beam.enabled)
            {
                float level = lampLevel.Value >= 255 ? 1f : lampLevel.Value / 254f;
                float flicker = level < 1f && Mathf.PerlinNoise(Time.time * 11f, OwnerClientId * 7.3f) < .22f ? .25f : 1f;
                beam.intensity = 60f * Mathf.Lerp(.3f, 1f, level) * flicker;
            }
            if (IsOwner && kick > 0f && !grabFace)
            {
                float step = Mathf.Min(kick, Time.deltaTime * 6f);
                kick -= step;
                pitch = Mathf.Clamp(pitch - step * 5f, -85f, 85f);
            }
        }

        // ---------------------------------------------------------------- owner: the HUD

        [Rpc(SendTo.Owner)]
        private void OfferRescueRpc(int row, int count, float seconds)
        {
            if (!IsOwner) return;   // a pawn the server keeps for a lost connection: no keys are offered to nobody
            rescueRow = new int[Mathf.Clamp(count, 1, 8)];
            for (int i = 0; i < rescueRow.Length; i++) rescueRow[i] = (row >> (2 * i)) & 3;
            rescueNext = 0;
            rescueHeld = false;
            rescueOpen = false;
            rescueSpan = Mathf.Max(.1f, seconds);
            rescueUntil = Time.unscaledTime + rescueSpan;
        }

        // The keys to press while she holds this explorer: three in order in a hunt, one at her opened container
        // (rescueOpen; the user, 2026-12-04; NetworkPlayer.OpenRescue.cs). They are read here, once a frame: the pawn's
        // own keys are not read while she has the view.
        private void DrawRescue()
        {
            if (rescueRow == null) return;
            float left = rescueUntil - Time.unscaledTime;
            // The row may arrive a moment before this screen hears that she has them: it ends once she lets go.
            rescueHeld |= heldInHunt;
            if (left <= 0f || (rescueOpen ? !CaughtAtBox : rescueHeld && !heldInHunt))
            {
                rescueRow = null;
                return;
            }
            var keyboard = Keyboard.current;
            if (Event.current.type == EventType.Repaint)
            {
                int pressed = keyboard == null ? -1 : keyboard.qKey.wasPressedThisFrame ? 0 : keyboard.eKey.wasPressedThisFrame ? 1 :
                    keyboard.rKey.wasPressedThisFrame ? 2 : keyboard.fKey.wasPressedThisFrame ? 3 : -1;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                // The shot tool's press (TestPressRescue).
                if (testRescuePress >= 0) pressed = testRescuePress;
                testRescuePress = -1;
#endif
                if (pressed >= 0)
                {
                    if (rescueOpen) PressOpenRescueRpc(pressed);
                    else PressRescueRpc(pressed);
                    // A wrong key ends the try; the last right one too (the server frees them).
                    if (pressed != rescueRow[rescueNext] || ++rescueNext >= rescueRow.Length)
                    {
                        rescueRow = null;
                        return;
                    }
                }
            }
            float cell = HudSkin.Px(72), gap = HudSkin.Px(14), wide = rescueRow.Length * cell + (rescueRow.Length - 1) * gap;
            float x = (Screen.width - wide) / 2f, y = Screen.height * .62f;
            HudSkin.Text(new Rect(0, y - HudSkin.Px(54), Screen.width, HudSkin.Px(40)), GameText.Get(rescueOpen ? "hud.rescueKey" : "hud.rescueKeys"), 24f, HudSkin.Paper, TextAnchor.MiddleCenter);
            for (int i = 0; i < rescueRow.Length; i++)
            {
                // Keycaps (HudSkin.Key, 2026-12-05): the next one red, the ones pressed already pushed down and faded.
                bool pressed = i < rescueNext;
                var rect = new Rect(x + i * (cell + gap), y + (pressed ? HudSkin.Px(5) : 0f), cell, cell - (pressed ? HudSkin.Px(5) : 0f));
                HudSkin.Key(rect, RescueLetters[rescueRow[i]], pressed ? .32f : 1f, i == rescueNext);
            }
            HudSkin.Bar(new Rect(x, y + cell + HudSkin.Px(10), wide, HudSkin.Px(4)), HudSkin.Faded(Color.black, .55f));
            HudSkin.Bar(new Rect(x, y + cell + HudSkin.Px(10), wide * Mathf.Clamp01(left / rescueSpan), HudSkin.Px(4)), HudSkin.Red);
        }

        private string RouteStep(Ending route)
        {
            switch (route)
            {
                case Ending.Escape:
                    return GameText.Get(session.Gate && session.Gate.Unlocked ? "hud.taskGateLeave" :
                        session.Safe && session.Safe.KeyTaken ? "hud.taskGateUnlock" :
                        session.Safe && session.Safe.Open ? "hud.taskGateKey" : "hud.taskGateSafe");
                case Ending.Seal:
                    return session.SealedBox >= 0 ? GameText.Get("hud.taskSealSecond", Mathf.CeilToInt(session.SealLeft)) : GameText.Get("hud.taskSealFirst");
                case Ending.Burn:
                    if (session.FireStage == FireStage.Burning) return GameText.Get("hud.taskBurnWait");
                    if (session.RemainsRaised)
                        return GameText.Get(session.FireStage == FireStage.Empty ? "hud.taskBurnRemains" :
                            session.FireStage == FireStage.Remains ? "hud.taskBurnWood" :
                            session.FireStage == FireStage.Wood ? "hud.taskBurnGasoline" : "hud.taskBurnLight");
                    return GameText.Get(session.Well && !session.Well.AllInstalled ? "hud.taskBurnParts" : "hud.taskBurnSalvage");
                default:
                    return GameText.Get("hud.taskKill");
            }
        }

        // The left side of the screen (the user, 2026-12-03): the top left corner is kept for the minimap (rework 7.10,
        // drawn by the map once there is one); the task list sits at the left edge in the middle of the height. What the
        // diaries have told goes into the escape route's card (NetworkPlayer.TaskPanel.cs).
        internal static Rect MinimapSpace => new Rect(HudSkin.Px(28), HudSkin.Px(22), HudSkin.Px(MapSettings.Size), HudSkin.Px(MapSettings.Size));   // its size: the map settings
        private const float TaskLine = 25f;
        // The Side lines, for a screen 1080 high: a line of words, the dark strip's own edge above and below them, the
        // gap between two strips, the widest a strip gets, the size of the words.
        private const float SideLine = 26f, SideEdge = 4f, SideGap = 4f, SideWide = 560f, SideSize = 20f;
        private int sideRow;      // DrawRouteNotes sets it to 0 each time the HUD is drawn
        private float sideUsed;   // pixels the strips drawn so far take, upwards from just above the bag's row

        // The right side (the user, 2026-12-03: “每次手持物品时把物品的使用方法写在屏幕右边而不是任务栏下面”): how to use the
        // thing in hand and what the things carried say, a dark strip each, set against the right edge and stacked
        // upwards from just above the bag's row. DrawRouteNotes starts it each time the HUD is drawn.
        // Since 2026-12-04 every thing in hand explains itself here (NetworkPlayer.ItemHelp.cs), in whole sentences:
        // words wider than the strip go on as many lines as they need (SideLines), which at 1280×720 is most of them,
        // and a strip that would cross the teammates' pictures at the right edge sits to their left instead.
        private void Side(string words, float alpha = 1f)
        {
            if (sideRow++ == 0) sideUsed = 0f;
            float pad = HudSkin.Px(12), line = HudSkin.Px(SideLine), edge = HudSkin.Px(SideEdge);
            var lines = SideLines(words, SideSize, HudSkin.Px(SideWide) - pad * 2f);
            float width = 0f;
            foreach (string part in lines) width = Mathf.Max(width, HudSkin.Size(part, SideSize).x);
            width = Mathf.Min(HudSkin.Px(SideWide), width + pad * 2f + HudSkin.Px(6));
            float height = lines.Length * line + edge * 2f;
            var rect = new Rect(Screen.width - HudSkin.Px(28) - width, Screen.height - HudSkin.Px(136) - sideUsed - height, width, height);
            sideUsed += height + HudSkin.Px(SideGap);
            // The teammates' pictures and the names under them (NetworkPlayer.Teammates.cs) keep the right edge.
            float names = HudSkin.Px(CardLabel);
            foreach (var card in cardsDrawn)
                if (card.y < rect.yMax && card.yMax + names > rect.y) rect.x = Mathf.Min(rect.x, card.x - HudSkin.Px(14) - width);
            HudSkin.Bar(rect, HudSkin.Faded(HudSkin.Ink, .55f));
            for (int i = 0; i < lines.Length; i++)
                HudSkin.Text(new Rect(rect.x + pad, rect.y + edge + i * line, rect.width - pad * 2f, line), lines[i], SideSize,
                    HudSkin.Faded(HudSkin.Paper, alpha), TextAnchor.MiddleRight);
        }

        // Rework 7.11 / 7.14: the open routes with the step each is at, then this explorer's own route.
        private void DrawTasks()
        {
            if (session.TestBox >= 0) return;
            int lines = 1;
            for (var route = Ending.Escape; route <= Ending.Kill; route++)
                if (session.RouteOpen(route)) lines++;
            lines = Mathf.Max(2, lines);
            float left = HudSkin.Px(28), line = HudSkin.Px(TaskLine), wide = HudSkin.Px(640);
            // Centred on the middle of the height, never into the minimap's corner.
            float top = Mathf.Max(MinimapSpace.yMax + HudSkin.Px(16), Screen.height / 2f - lines * line / 2f);
            int shown = 0;
            for (var route = Ending.Escape; route <= Ending.Kill; route++)
            {
                if (!session.RouteOpen(route)) continue;
                string title = GameText.Get(route == Ending.Escape ? "hud.routeEscape" : route == Ending.Seal ? "hud.routeSeal" :
                    route == Ending.Burn ? "hud.routeBurn" : "hud.routeKill");
                bool gone = session.RouteIsVoid(route) || (route == Ending.Seal && session.FireStage == FireStage.Burning);
                HudSkin.Text(new Rect(left, top + shown * line, wide, line), title + "    " + (gone ? GameText.Get("hud.taskVoid") : RouteStep(route)), 16f,
                    HudSkin.Faded(HudSkin.Paper, gone ? .45f : 1f), TextAnchor.MiddleLeft);
                shown++;
            }
            if (shown == 0)
            {
                HudSkin.Text(new Rect(left, top, wide, line), GameText.Get("hud.taskSearch"), 16f, HudSkin.Paper, TextAnchor.MiddleLeft);
                shown = 1;
            }
            int seat = Mathf.Clamp(character.Value, 0, PersonalKeys.Length - 1);
            string own = GameText.Get(PersonalKeys[seat]);
            HudSkin.Text(new Rect(left, top + shown * line, wide, line), personalDone ? GameText.Get("hud.personalFinished", own) : own, 16f,
                HudSkin.Faded(personalDone ? HudSkin.Pale : HudSkin.Paper, .75f), TextAnchor.MiddleLeft);
        }

        // Right (Side), from the bag's row upwards: the keys of the thing in hand, what it is for (the user,
        // 2026-12-04: “每个道具都会在屏幕右侧显示该道具的用处和使用方法”; the lines are NetworkPlayer.ItemHelp.cs), what
        // it says about itself just now, and above those what the things carried say.
        // At a container the right hand is empty (NetworkPlayer.Hands.cs), so nothing in hand is explained there.
        private void DrawItemStatus()
        {
            int inHand = InHandKind;
            // One card for the thing in hand (NetworkPlayer.HeldPanel.cs, 2026-12-05), its keys on keycaps.
            // The charge of the flashlight, the walkie-talkie and the detector is the battery and percentage on the
            // thing's place in the bag (HudSkin.Charge; the user, 2026-12-03: “用图标+文字表示 不要单独一个文字表示放左边”);
            // the card's state line is only what has no place there.
            if (inHand >= 0 && ItemHelp((ItemKind)inHand, out string about, out string keys))
                DrawHeldPanel((ItemKind)inHand, about, keys, ItemStateLine((ItemKind)inHand));
            if (ThermoStep >= 0) Side(GameText.Get(ThermoKeys[Mathf.Clamp(ThermoStep, 0, 2)]));
            if (session.SealedBox >= 0) Side(GameText.Get("hud.sealHolds", Mathf.CeilToInt(session.SealLeft)));
            if (TonicWorks) Side(GameText.Get("hud.tonicWorks"));
            if (Caught) Side(GameText.Get("hud.snared"));
        }

        // From DrawPlayerHud. True: the line under the crosshair is taken.
        private bool DrawItemHud()
        {
            if (explorer != null && explorer.Role != Role.Explorer) return false;
            DrawRescue();
            if (heldInHunt) return true;
            DrawTaskPanel();   // the task panel (NetworkPlayer.TaskPanel.cs, 2026-12-03) in place of DrawTasks
            DrawItemStatus();
            DrawMarks();   // NetworkPlayer.Marks.cs: the nearest lamp to light, padlock or locked door (the user, 2026-12-04)
            if (itemNote.Length > 0 && Time.unscaledTime < itemNoteUntil)
                HudSkin.Note(Screen.height - HudSkin.Px(300), itemNote);
            if (DrawMateRescue()) return true;   // E saves the teammate she holds (NetworkPlayer.Rescue.cs)
            if (use != Use.None)
            {
                float progress = useSeconds > 0 ? Mathf.Clamp01((float)(NetworkManager.ServerTime.Time - useStart) / useSeconds) : 0f;
                HudSkin.Prompt(GameText.Get(UseKeys[(int)use], Mathf.RoundToInt(progress * 100)), progress);
                return true;
            }
            if (aimedLamp && hold == Hold.None && !aimedLamp.IsLit)
            {
                HudSkin.Prompt(GameText.Get(Carried(ItemKind.Matches) > 0 ? "hud.lightLamp" : "hud.lampNeedsMatches"));
                return true;
            }
            return false;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // The staged checks: what the keys would send, without the keys.
        internal void TestSwing(Vector3 direction) => SwingRpc(direction);
        internal void TestOfudaOnHer(Vector3 direction) => OfudaOnHerRpc(direction);
        internal void TestIntel(ItemKind kind) => IntelRpc(kind);
        internal void TestLightLamp(int id, Vector3 direction) => LightLampRpc(id, direction);
        internal bool TestHold(Use what, int id, Vector3 direction)
        {
            BeginUseRpc(what, id, direction);
            if (serverUse != what) return false;
            serverUseEnds = NetworkManager.ServerTime.Time;
            return true;
        }
        // A use left to run its whole time (TestHold ends it at once). The reload begun as R begins it, which the bag's
        // wait follows and letting go does not end; the rest straight on the server, as if their key stayed down.
        internal bool TestBeginUse(Use what, Vector3 direction)
        {
            if (what == Use.Reload) BeginUse(what, true, direction);
            else BeginUseRpc(what, -1, direction);
            return serverUse == what;
        }
        internal bool TestUsing => serverUse != Use.None;
        internal string TestItemNote => itemNote;
        internal bool TestPersonalDone => session.Rules.PersonalRouteDone(PlayerId);
#endif
    }
}
