using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // What everyone sees in an explorer's hands and on their back (art: ExplorerHands and ExplorerCarry,
    // Assets/_Art/README_美术接入说明.md "物品拿在手上：拿法和手的动作" and the worn bags and remains bundle).
    // Presentation only: every client poses its own copies from what the server shows here. Rules never read it.
    //   The thing in hand: the server copies the selected place into handsShown (NetworkPlayer.Items.cs, TickItems);
    //     everyone holds it on their copy. The flashlight stays the lamp model it always was (Inspection.cs).
    //   At a container the right hand is empty (the user, 2026-12-04: “开箱时右手保持空手”): while its explorer works a
    //     container's padlock, searches it or has it open, the thing is put away on every screen and comes back when
    //     they are done. The place selected in the bag does not change, and the flashlight in the left hand stays.
    //   Using it: one event to everyone (HandsActRpc), or SwungRpc for a blade and the shotgun, which already goes to all.
    //   The weapons' sounds ride on the same events (NetworkPlayer.WeaponSounds.cs).
    //   The owner has two copies: the first-person arms (ExplorerHands.View = the camera's node) and the upright body
    //   that only casts the shadow; the bags and the remains bundle go on that one.
    public sealed partial class NetworkPlayer
    {
        // Empty: the shotgun's trigger on empty barrels (a sound only).
        internal enum HandsAct : byte { Use, Reload, Raise, Empty }

        // Server-written, read by everyone. Bits 0–7: the kind in hand + 1 (0: nothing, the flashlight, or put away);
        // 8–9: bags worn; 10: the remains bundle on the back; 11: put away (she holds them, or they are gone);
        // 12: both hands are on the shotgun's reload, so the flashlight is dark (Inspection.cs, LampShines).
        private readonly NetworkVariable<ushort> handsShown = new();
        private const int HandsBothBusy = 1 << 12;

        // The dip needle, the blood mirror and her photo frame are held up this long after a use (rework 7.6, 7.8:
        // 3 seconds is a placeholder).
        private const float IntelRaiseSeconds = 3f;
        // A diary, the calendar page or the well's letter is held up and read this long after R (then it is gone).
        private const float ReadRaiseSeconds = 2.2f;
        // The shotgun comes up to the shoulder for a shot and stays there this long after it.
        private const float GunUpSeconds = 1.2f;
        // A talisman or the tonic spent: kept in the hand this long, so the push or the drink can still be seen when
        // the bag's change arrives before the event.
        private const float SpentLinger = .35f;

        // Every client: the copies the hands below belong to (rebuilt with the model, ExplorerVisual).
        private ExplorerVisual handsFor;
        private ExplorerHands hands, shadowHands;
        private ExplorerCarry carry;
        private int handsKind = -1, carryBags = -1;
        private bool carryRemains, handsAway;
        private float raisedUntil, keepUntil;
        // Owner: the things in the two copies' hands the last time the reflection took its list of parts.
        private Transform mirrorItem, mirrorShadowItem;
        // Owner: what the last intel use showed, put on the first-person copy once it is in the hand.
        private ItemKind intelKind;
        private int intelValue;
        private bool intelPending, intelShown;
        private Transform intelItem;
        private DipNeedleVisual intelNeedle;
        private BloodMirrorVisual intelMirror;
        private PhotoFrameVisual intelPhoto;

        // The shotgun in hand: the server takes the view's angles for everyone (SubmitInputRpc), and the others' copies
        // aim with them (AnimateVisual).
        private bool HoldsShotgun => heldItem.Value == (int)ItemKind.Shotgun;
        private bool AimShown => (handsShown.Value & 255) - 1 == (int)ItemKind.Shotgun;

        private static string HandsId(int kind) => kind < 0 ? null : GroundItem.Model((ItemKind)kind);

        // Server: this explorer is at a container (its padlock, the search, or it stands open): the right hand is empty.
        private bool HandsAtBox => searching >= 0 || serverHold == Hold.Box;
        // Owner: the same as this screen knows it, a moment before the server says so. A lock only counts once the
        // server has taken the hold (a lock without its key only rattles).
        private bool OwnHandsAtBox => requested >= 0 || (hold == Hold.Box && holdSeconds > 0f);
        // Owner: the kind in the right hand (-1: nothing, also at a container).
        private int InHandKind => OwnHandsAtBox ? -1 : HeldKind;

        // ---------------------------------------------------------------- server

        // TickItems, every fixed update.
        private void ShowHands(bool alive)
        {
            bool away = !alive || HeldByHer;
            int kind = heldItem.Value;
            int shown = away || HandsAtBox || kind < 0 || kind == (int)ItemKind.Flashlight ? 0 : Mathf.Clamp(kind + 1, 0, 255);
            int value = shown | Mathf.Clamp(explorer.Bags, 0, 3) << 8 | (explorer.Has(ItemKind.Remains) ? 1 << 10 : 0) |
                (away ? 1 << 11 : 0) | (!away && Reloading ? HandsBothBusy : 0);
            if (handsShown.Value != value) handsShown.Value = (ushort)value;
        }

        // Server: a use has begun that everyone should see.
        private void PlayHands(HandsAct act, int arg = 0) => HandsActRpc(act, (byte)Mathf.Clamp(arg, 0, 255));

        // BeginUseRpc, when the server takes the hold: the talisman is pushed onto the container, the tonic drunk,
        // the shotgun reloaded. The battery and the film have no hand action (the art's 5.2).
        private void PlayHandsFor(Use what)
        {
            if (what == Use.Ofuda || what == Use.Tonic || what == Use.Heal || what == Use.HealMate) PlayHands(HandsAct.Use);   // healing: 【占位】 until its own
            else if (what == Use.Reload) PlayHands(HandsAct.Reload, ReloadShells());
        }

        // How many shells a reload puts in: the empty barrels, as far as the loose shells and a box carried go
        // (MatchRules.Reload opens a box when the loose ones run short).
        private int ReloadShells()
        {
            var rules = session.Rules;
            int need = rules.Items.Chambers - rules.Loaded;
            int have = rules.LooseShells + (explorer.Has(ItemKind.ShellBox) ? Mathf.Max(1, rules.Items.ShellsPerBox) : 0);
            return Mathf.Clamp(Mathf.Min(need, have), 1, 2);
        }

        // ---------------------------------------------------------------- every client

        [Rpc(SendTo.Everyone)]
        private void HandsActRpc(HandsAct act, byte arg)
        {
            if (!hands) return;
            switch (act)
            {
                case HandsAct.Use:
                    HandsUse();
                    // The tonic drunk, a talisman pressed onto a container (arg 1: onto her, whose own cry is heard).
                    if (arg == 0) ItemUsed(handsKind);   // NetworkPlayer.ItemSounds.cs
                    break;
                case HandsAct.Reload:
                    hands.Reload(arg);
                    if (shadowHands) shadowHands.Reload(arg);
                    if (watchHands) watchHands.Reload(arg);   // seen through these eyes (NetworkPlayer.WatchHands.cs)
                    WeaponReloaded(arg);
                    break;
                case HandsAct.Raise:
                    raisedUntil = Time.time + (Readable(handsKind) ? ReadRaiseSeconds : IntelRaiseSeconds);
                    // A diary, the calendar page, the well's letter: read, it leaves the bag at once; it stays up in the
                    // hand while it is read (the user, 2026-12-03: “日记的话，也要做一个手持视角”).
                    if (Readable(handsKind)) keepUntil = raisedUntil;
                    ItemUsed(handsKind);   // NetworkPlayer.ItemSounds.cs
                    break;
                case HandsAct.Empty:
                    WeaponEmpty();
                    break;
            }
        }

        // SwungRpc (a blade, the shotgun) and HandsActRpc (the talisman, the tonic).
        private void HandsUse()
        {
            if (!hands) return;
            if (handsKind == (int)ItemKind.Shotgun) SetHandsRaised(true, GunUpSeconds);
            hands.Use();
            if (shadowHands) shadowHands.Use();
            if (watchHands) watchHands.Use();
            keepUntil = Time.time + SpentLinger;
            WeaponUsed(handsKind);
        }

        private void SetHandsRaised(bool on, float seconds)
        {
            raisedUntil = on ? Mathf.Max(raisedUntil, Time.time + seconds) : 0f;
            hands.SetRaised(on);
            if (shadowHands) shadowHands.SetRaised(on);
        }

        // Update, after AnimateVisual: what this copy holds and wears.
        private void UpdateHands()
        {
            if (!visual)
            {
                handsFor = null;
                hands = shadowHands = null;
                carry = null;
                CancelWeaponSounds();
                return;
            }
            if (handsFor != visual) BuildHands();
            int state = handsShown.Value;
            bool away = (state & 1 << 11) != 0 || taken || dragIn != null || grabFace;
            int kind = away || (IsOwner && OwnHandsAtBox) ? -1 : (state & 255) - 1;
            if (away)
            {
                // Her grab and the drag-in take the whole skeleton: nothing in the hands, at once.
                if (!handsAway)
                {
                    hands.Clear();
                    if (shadowHands) shadowHands.Clear();
                    handsKind = -1;
                    raisedUntil = 0f;
                    handsAway = true;
                    CancelWeaponSounds();
                }
            }
            else
            {
                handsAway = false;
                // Spent from the bag while it is being used: the push or the drink plays out first.
                bool spent = kind < 0 && handsKind >= 0 && (hands.Busy || Time.time < keepUntil);
                if (kind != handsKind && !spent)
                {
                    hands.Hold(HandsId(kind));
                    if (shadowHands) shadowHands.Hold(HandsId(kind));
                    handsKind = kind;
                    raisedUntil = 0f;
                    intelShown = false;
                    CancelWeaponSounds();
                }
            }
            PlayWeaponSounds();
            PlayItemSounds();
            bool raised = Time.time < raisedUntil;
            if (hands.Raised != raised) SetHandsRaised(raised, 0f);
            // The right hand on a door handle or a container (PlaceVisualHands, last frame's reach): the thing goes with it.
            hands.Reaching = reachWeight > 0f;
            if (shadowHands) shadowHands.Reaching = hands.Reaching;
            ShowIntelOnItem(raised);
            bool worn = UpdateCarry(state);
            // One's own reflection swaps the first-person arms for the upright copy (NetworkPlayer.Mirror.cs), from a
            // list of their parts taken when the model was built: what came into the hands or onto the back since goes
            // on it, or the reflection shows the thing in hand floating and the bags missing.
            var shadowItem = shadowHands ? shadowHands.Item : null;
            if (IsOwner && (worn || hands.Item != mirrorItem || shadowItem != mirrorShadowItem))
            {
                mirrorItem = hands.Item;
                mirrorShadowItem = shadowItem;
                HookMirror();
            }
        }

        private void BuildHands()
        {
            handsFor = visual;
            hands = ExplorerHands.For(visual);
            hands.View = view;
            shadowHands = bodyShadow ? ExplorerHands.For(bodyShadow) : null;
            // The left hand back on the flashlight after the right hand's thing is placed (NetworkPlayer.Explorer.cs).
            var model = visual;
            hands.AfterPlace = () => HoldLamp(model);
            if (shadowHands)
            {
                var shadow = bodyShadow;
                shadowHands.AfterPlace = () => HoldLamp(shadow);
            }
            // The worn things: on the whole person others see, or on the owner's shadow body (the first-person copy
            // shows only the arms).
            carry = ExplorerCarry.For(bodyShadow ? bodyShadow : visual);
            handsKind = -1;
            handsAway = false;
            carryBags = -1;
            carryRemains = false;
            raisedUntil = 0f;
            intelShown = false;
            mirrorItem = mirrorShadowItem = null;
        }

        // True when something was put on or taken off.
        private bool UpdateCarry(int state)
        {
            int bags = (state >> 8) & 3;
            bool remains = (state & 1 << 10) != 0;
            bool changed = false;
            if (bags != carryBags)
            {
                carry.SetBags(bags);
                carryBags = bags;
                changed = true;
            }
            if (remains != carryRemains)
            {
                carry.SetRemains(remains);
                carryRemains = remains;
                changed = true;
            }
            return changed;
        }

        // ---------------------------------------------------------------- owner: what the intel things show

        // IntelReplyRpc: only the one who used it sees the needle, the blood or the picture, on their own copy.
        private void ShowIntel(ItemKind kind, int value, float wait)
        {
            if (wait > 0f) return;
            intelKind = kind;
            intelValue = value;
            intelPending = true;
            intelShown = false;
        }

        private void ShowIntelOnItem(bool raised)
        {
            var item = hands ? hands.Item : null;
            if (item != intelItem)
            {
                intelItem = item;
                intelNeedle = item ? item.GetComponentInChildren<DipNeedleVisual>(true) : null;
                intelMirror = item ? item.GetComponentInChildren<BloodMirrorVisual>(true) : null;
                intelPhoto = item ? item.GetComponentInChildren<PhotoFrameVisual>(true) : null;
                // In the hand the needle trembles a little.
                if (intelNeedle) intelNeedle.Held = true;
                intelShown = false;
            }
            if (!item) return;
            if (intelPending && !intelShown && raised && (int)intelKind == handsKind)
            {
                intelPending = false;
                intelShown = true;
                switch (intelKind)
                {
                    case ItemKind.DipNeedle:
                        // 0 below, 1 on this floor, 2 above (IntelRpc).
                        if (intelNeedle && intelValue >= 0) intelNeedle.SetReading(intelValue - 1);
                        break;
                    case ItemKind.BloodMirror:
                        // 0 far, 1 middle, 2 near (IntelRpc).
                        if (intelMirror) intelMirror.Show(intelValue < 0 ? BloodMirrorVisual.Range.None : (BloodMirrorVisual.Range)(Mathf.Clamp(intelValue, 0, 2) + 1));
                        break;
                    case ItemKind.PhotoFrame:
                        // The index into HakoOnnaGhost.Kinds; past the end: the empty corner, she is out.
                        if (!intelPhoto) break;
                        if (intelValue < 0) intelPhoto.Clear();
                        else if (intelValue >= HakoOnnaGhost.Kinds.Length) intelPhoto.ShowHunt();
                        else intelPhoto.Show(HakoOnnaGhost.Kinds[intelValue]);
                        break;
                }
            }
            else if (intelShown && !raised)
            {
                // Lowered: the blood seeps back, the picture blurs again, the needle comes level.
                intelShown = false;
                if (intelNeedle) intelNeedle.SetReading(0);
                if (intelMirror) intelMirror.Clear();
                if (intelPhoto) intelPhoto.Clear();
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // HandsShots (the host's own pawn).
        internal ExplorerHands TestHands => hands;
        internal Transform TestView => view;
        internal ExplorerHands TestShadowHands => shadowHands;
        internal ExplorerCarry TestCarry => carry;
        internal int TestHandsShown => handsShown.Value;
        private ItemKind? testInHand;

        // Server: this thing in the bag and in the hand, as the number keys select it. The last one put in this way
        // is taken out again first, so the six places never fill up.
        internal bool TestTakeInHand(ItemKind kind)
        {
            if (testInHand.HasValue && testInHand != kind) explorer.TryConsume(testInHand.Value);
            testInHand = kind;
            if (!explorer.Has(kind) && explorer.Receive(kind, selected.Value) == -1) return false;
            for (int i = 0; i < explorer.Capacity; i++)
            {
                if (explorer.Inventory[i] != kind) continue;
                selected.Value = i;
                SyncBag();
                return true;
            }
            return false;
        }

        // Server: an intel use as everyone sees it, with the reading the owner would be sent.
        internal void TestShowIntel(ItemKind kind, int value)
        {
            PlayHands(HandsAct.Raise);
            ShowIntel(kind, value, 0f);
        }

        internal void TestPlayHands(HandsAct act, int arg = 0) => PlayHands(act, arg);

        // Every part under this is on the reflection's list: the upright copy's (drawn in the mirror) or the arms'
        // (left out of it), NetworkPlayer.Mirror.cs.
        internal bool TestMirrorHolds(Transform thing, bool body)
        {
            if (!thing) return false;
            foreach (var part in thing.GetComponentsInChildren<Renderer>(true))
            {
                bool found = !body && mirrorArms.Contains(part);
                for (int i = 0; body && !found && i < mirrorBody.Count; i++) found = mirrorBody[i].part == part;
                if (!found) return false;
            }
            return true;
        }
#endif
    }
}
