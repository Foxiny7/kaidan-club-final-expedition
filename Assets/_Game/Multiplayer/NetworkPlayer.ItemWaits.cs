using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // What the bag along the bottom shows on top of the things themselves (the user, 2026-12-03): the flashlight's
    // charge, and a thing that cannot be used yet darkened the way a skill bar shows a skill's wait, with the seconds
    // left. Picture only; the rules decide (MatchRules.Items.cs).
    //   The waits: the dip needle, the blood mirror, her photo frame and the kokkuri sheet each wait after a use, and
    //     the wait goes with the thing whoever carries it (the server sends the owner when each is usable again); a
    //     blade or the shotgun can strike again only after the weapon's pace (the owner times it from the swing, every
    //     weapon carried waits, as the rules have it); the shotgun waits for its reload to finish.
    //   The charge: the flashlight's, the walkie-talkie's and the metal detector's (2026-12-04), which stay with
    //     the explorer (rework 7.9; MatchRules.Radio.cs, MatchRules.Detector.cs).
    //   How many lie in a place (keys, batteries, and whatever else MatchRules.Stacks lets pile up) is written after
    //     the thing's name by DrawHotbar; nothing here depends on the kind or on how many places the bag has.
    public sealed partial class NetworkPlayer
    {
        // Server-written, owner-read: when the dip needle, the blood mirror, the photo frame and the kokkuri sheet are
        // usable again, in server time (0: now). Rounded to a quarter second, so it changes only on a use.
        private readonly NetworkVariable<Vector4> intelReady = new(Vector4.zero, NetworkVariableReadPermission.Owner);

        // Owner: the last swing's pace, by the local clock.
        private float swingFrom, swingSpan;

        private static readonly ItemKind[] IntelKinds = { ItemKind.DipNeedle, ItemKind.BloodMirror, ItemKind.PhotoFrame, ItemKind.Kokkuri };

        // Server, SyncItemState.
        private void SyncItemWaits(MatchRules rules)
        {
            var ready = Vector4.zero;
            double now = NetworkManager.ServerTime.Time;
            for (int i = 0; i < IntelKinds.Length; i++)
            {
                double left = rules.UseLeft(IntelKinds[i]);
                if (left > 0) ready[i] = (float)(System.Math.Ceiling((now + left) * 4) / 4);
            }
            if (intelReady.Value != ready) intelReady.Value = ready;
        }

        // Owner, SwungRpc: the pace the rules hold every weapon to after this swing or shot.
        private void NoteSwing(bool gun)
        {
            swingFrom = Time.time;
            swingSpan = gun ? config.shotSeconds : HeldKind == (int)ItemKind.Kama ? config.kamaSeconds :
                HeldKind == (int)ItemKind.Bokken ? config.bokkenSeconds : config.nataSeconds;
        }

        private float IntelCooldown(ItemKind kind) =>
            kind == ItemKind.DipNeedle ? config.dipNeedleCooldown : kind == ItemKind.BloodMirror ? config.bloodMirrorCooldown :
            kind == ItemKind.PhotoFrame ? config.photoFrameCooldown : kind == ItemKind.Kokkuri ? config.kokkuriCooldown : 0f;

        // Owner: how long before this thing can be used again, and of how long a wait. False: it can be used now.
        private bool WaitOf(ItemKind kind, out float left, out float span)
        {
            left = span = 0f;
            int intel = System.Array.IndexOf(IntelKinds, kind);
            if (intel >= 0)
            {
                float ready = intelReady.Value[intel];
                span = IntelCooldown(kind);
                left = ready > 0f ? Mathf.Min(span, ready - (float)NetworkManager.ServerTime.Time) : 0f;
            }
            else if (kind == ItemKind.Shotgun && use == Use.Reload && useSeconds > 0f)
            {
                span = useSeconds;
                left = useSeconds - (float)(NetworkManager.ServerTime.Time - useStart);
            }
            else if (kind == ItemKind.Shotgun || MatchRules.IsMelee(kind))
            {
                span = swingSpan;
                left = swingSpan - (Time.time - swingFrom);
            }
            return left > 0f && span > 0f;
        }

        // Owner: 0–1 left in this thing, or -1 for a thing without a charge.
        private float ChargeOf(ItemKind kind) =>
            kind == ItemKind.Flashlight ? ChargePercent / 100f : kind == ItemKind.Radio ? RadioPercent / 100f :
            kind == ItemKind.MetalDetector ? DetectorPercent / 100f : -1f;

        // DrawHotbar, on each place that holds something.
        private void DrawSlotState(Rect slot, ItemKind kind, bool inHand, float rest)
        {
            float charge = ChargeOf(kind);
            if (charge >= 0f)
                HudSkin.Charge(slot, charge, charge < config.flashlightLowCharge, inHand ? 1f : Mathf.Max(.75f, rest));
            if (WaitOf(kind, out float left, out float span))
                HudSkin.Sweep(slot, left / span, left, span >= 3f);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // HandsShots / ItemShots: what the bag would show on this thing's place.
        internal bool TestWaitOf(ItemKind kind, out float left, out float span) => WaitOf(kind, out left, out span);
        internal float TestChargeOf(ItemKind kind) => ChargeOf(kind);
#endif
    }
}
