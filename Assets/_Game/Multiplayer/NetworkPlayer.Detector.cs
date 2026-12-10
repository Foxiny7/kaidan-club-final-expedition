using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The metal detector on the pawn's side (rework 7.6; the user, 2026-12-04: “金属探测仪 改成最近的钥匙 同样加入电量系统
    // 可以更换电池 按F开关”). The rules are MatchRules.Detector.cs.
    //   - In hand, switched on and charged, it marks the key nearest to its holder through the walls: a box key, a
    //     room key or a garden key (LocalSession.NearestKey; the user, 2026-12-06: “现在也能探测房间钥匙和户外钥匙”).
    //     Only the holder sees the mark: a marker plate like the guide marks' (NetworkPlayer.Marks.cs) with the key's
    //     own bag picture and the metres (DrawDetectedPlate; the user, 2026-12-06: “文字形式，改成图案形式”).
    //   - F switches it while it is the thing in hand: then F is the detector's and the flashlight keeps the state it
    //     had 【建议】. The switch is the flashlight's click, heard by everyone near.
    //   - Its charge runs down only while it is on, shows on its place in the bag (NetworkPlayer.ItemWaits.cs) and is
    //     filled with R held, like the flashlight's (Use.Battery, NetworkPlayer.Items.cs).
    //   - It starts switched off 【建议】, and another place of the bag selected (or the detector gone from the bag)
    //     switches it off 【建议】: it never drains unseen. At a container, where the right hand is empty for a moment
    //     (NetworkPlayer.Hands.cs), it stays switched as it was and only stops marking.
    public sealed partial class NetworkPlayer
    {
        // For the owner only. Bits 0–6: the detector's charge in percent; bit 7: it is switched on.
        private readonly NetworkVariable<byte> detectorState = new(100, NetworkVariableReadPermission.Owner);

        private int DetectorPercent => detectorState.Value & 127;
        private bool DetectorIsOn => (detectorState.Value & 128) != 0;

        // Server: the detector is the thing in the right hand just now.
        private bool DetectorInHand => explorer != null && HeldNow == ItemKind.MetalDetector && !HandsAtBox;

        // Server, ToggleLampRpc: F was pressed. True: the detector is in hand, so the press was its switch's.
        private bool SwitchDetector()
        {
            var rules = session.Rules;
            if (rules == null || explorer == null || explorer.Role != Role.Explorer || !DetectorInHand) return false;
            // Busy with it (its battery is out), seized, or on the way out: the press is still the detector's, and lost.
            if (serverUse != Use.None || HeldByHer || leaving || session.MatchOver) return true;
            if (!rules.SwitchDetector(PlayerId, out _)) return true;
            // The switch clicks for everyone near, also on a flat battery (NetworkPlayer.ItemSounds.cs).
            ItemSoundRpc(ItemCue.LampClick);
            SyncDetector(rules);
            return true;
        }

        // Server, TickItems, every fixed update: on, it runs its battery down; put away, it is off.
        private void TickDetector(MatchRules rules, bool alive)
        {
            if (!alive || HeldNow != ItemKind.MetalDetector) rules.StopDetector(PlayerId);
            else rules.BurnDetector(PlayerId, Time.fixedDeltaTime);
        }

        // Server, TickItems: the key to mark for this explorer (a ground item's network id; 0: none).
        private ulong DetectedKey(MatchRules rules, bool alive) =>
            alive && DetectorInHand && rules.DetectorOn(PlayerId)
                ? session.NearestKey(transform.position + Vector3.up * (CurrentEyeHeight * .5f)) : 0;

        // Server, SyncItemState.
        private void SyncDetector(MatchRules rules)
        {
            int packed = Mathf.Clamp(Mathf.CeilToInt((float)rules.DetectorCharge(PlayerId) * 100f), 0, 100) |
                (rules.DetectorOn(PlayerId) ? 128 : 0);
            if (detectorState.Value != packed) detectorState.Value = (byte)packed;
        }

        private float detectShown;
        private int detectMetres = -1;
        private string detectWords;

        // Owner, DrawMarks (with the guide marks, so that the plates keep off each other): the key it marks, through
        // the walls. It fades in, and out once the key is gone or the detector stops marking; as the guide marks do,
        // it fades when the key is within arm's reach and looked at.
        private void DrawDetectedPlate(Rect room, int kept)
        {
            Transform key = null;
            if (detected.Value != 0 && NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(detected.Value, out var found) && found)
                key = found.transform;
            var eye = playerCamera.transform;
            var at = key ? key.position + Vector3.up * .05f : Vector3.zero;
            bool atHand = key && (at - eye.position).magnitude <= config.SearchReach + .8f &&
                Vector3.Angle(eye.forward, at - eye.position) <= config.markFadeCone;
            detectShown = Mathf.MoveTowards(detectShown, key && !atHand ? 1f : 0f, Time.unscaledDeltaTime * MarkFadeRate);
            if (!key || detectShown <= .004f) return;
            int whole = Mathf.RoundToInt(Vector3.Distance(eye.position, at));
            if (detectWords == null || whole != detectMetres)
            {
                detectMetres = whole;
                detectWords = GameText.Get("map.metres", whole);
            }
            var kind = key.TryGetComponent<GroundItem>(out var item) ? item.Kind.Value : ItemKind.BoxKey;
            DrawMarkPlate(at, whole, detectWords, HudSkin.Icon(kind), false, detectShown, room, kept);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // ItemShots: what kind of key the detector marks now. False: none.
        internal bool TestDetectedKind(out ItemKind kind)
        {
            kind = ItemKind.BoxKey;
            if (detected.Value == 0 || !NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(detected.Value, out var key) ||
                !key || !key.TryGetComponent<GroundItem>(out var item)) return false;
            kind = item.Kind.Value;
            return true;
        }
#endif

        // Owner, DrawItemStatus: what the detector in hand is doing.
        private string DetectorLine() =>
            GameText.Get(DetectorPercent <= 0 ? "hud.detectorFlat" : !DetectorIsOn ? "hud.detectorOff" :
                detected.Value != 0 ? "hud.detectorOn" : "hud.detectorNone");
    }
}
