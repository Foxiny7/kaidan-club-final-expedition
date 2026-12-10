using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna.Multiplayer
{
    // The diaries and the remains route (rework 第 3 节第 4 条, 2.2), on the pawn's side. The rules are in
    // MatchRules.Routes.cs, what the house shows in LocalSession.Remains.cs.
    //   R with a diary in hand: read it. A diary names one digit that is not in the safe's code and is used up; the
    //     digit goes on the whole team's notes.
    //   E at the well: fit a part carried (pulley, rope, bucket), one a press; with all three on, hold E for the
    //     salvage (Hold.Salvage, like a lock: letting go costs nothing and starts over). No clue is needed (2026-12-05).
    //   E at the woodshed: an armful of firewood, two a match for the whole team (2026-12-05). E at the incinerator:
    //     put in what it takes next.
    // The well, the shed and the incinerator have no colliders of their own to aim at, so aiming is standing close and
    // looking at them.
    public sealed partial class NetworkPlayer
    {
        private const float AimCone = 32f;
        // Rework 2.2: the salvage is held this long. A constant for now; it belongs in GameConfig with the hunt's numbers.
        private const float SalvageHold = 10f;

        private bool aimedWell, aimedShed, aimedFire;

        private bool AimsNear(Vector3 point, float radius, Vector3 direction)
        {
            if (!float.IsFinite(direction.sqrMagnitude) || Mathf.Abs(direction.sqrMagnitude - 1) > .01f) return false;
            var eye = AimEye;
            var to = point - eye;
            var flat = new Vector3(to.x, 0f, to.z);
            return flat.magnitude <= config.SearchReach + radius && Vector3.Angle(direction, to) <= AimCone;
        }

        private bool AimsAtWell(Vector3 direction) => session.Well && AimsNear(session.WellPoint, .9f, direction);
        private bool AimsAtShed(Vector3 direction) => session.HasShed && AimsNear(session.ShedPoint, .9f, direction);
        private bool AimsAtFire(Vector3 direction) => session.Incinerator && AimsNear(session.FirePoint, .5f, direction);

        // Owner, from UpdateSearchInput once the other aims are known. True: E was spent here.
        private void AimRemains(bool free, Vector3 direction)
        {
            bool explorerNow = explorer == null || explorer.Role == Role.Explorer;
            aimedWell = free && explorerNow && AimsAtWell(direction);
            aimedFire = free && explorerNow && !aimedWell && AimsAtFire(direction);
            aimedShed = free && explorerNow && !aimedWell && !aimedFire && AimsAtShed(direction);
        }

        private ItemKind? CarriedPart()
        {
            var well = session.Well;
            if (!well.IsInstalled(HakoOnna.Art.WellPart.Pulley) && Carried(ItemKind.Pulley) > 0) return ItemKind.Pulley;
            if (!well.IsInstalled(HakoOnna.Art.WellPart.Rope) && Carried(ItemKind.Rope) > 0) return ItemKind.Rope;
            if (!well.IsInstalled(HakoOnna.Art.WellPart.Bucket) && Carried(ItemKind.Bucket) > 0) return ItemKind.Bucket;
            return null;
        }

        private bool UseRemains(Keyboard keyboard, Vector3 direction)
        {
            if (keyboard.rKey.wasPressedThisFrame && requested < 0 &&
                Readable(HeldKind))
            {
                ReadRpc();
                return true;
            }
            if (!keyboard.eKey.wasPressedThisFrame) return false;
            if (aimedWell)
            {
                if (CarriedPart().HasValue) InstallPartRpc(direction);
                else if (session.Well.AllInstalled && !session.RemainsRaised)
                    TryLock(Hold.Salvage, 0, direction);
                return true;
            }
            if (aimedFire)
            {
                FeedFireRpc(direction);
                return true;
            }
            if (aimedShed)
            {
                TakeWoodRpc(direction);
                return true;
            }
            return false;
        }

        private static bool Readable(int kind) =>
            kind == (int)ItemKind.Diary || kind == (int)ItemKind.CalendarPage;

        private int HeldKind => selected.Value >= 0 && selected.Value < slots.Count ? slots[selected.Value] : -1;

        private bool RouteActor => explorer.Role == Role.Explorer && searching < 0 && serverHold == Hold.None && !leaving && !session.MatchOver;

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void ReadRpc()
        {
            if (!RouteActor) return;
            var held = selected.Value >= 0 && selected.Value < explorer.Capacity ? explorer.Inventory[selected.Value] : null;
            if (held == ItemKind.Diary)
            {
                int digit = session.Rules.ReadDiary(PlayerId);
                if (digit < 0) return;
                PlayHands(HandsAct.Raise);   // held up and read (NetworkPlayer.Hands.cs); sent before the bag, so it is still in hand
                SyncBag();
                session.Tell(LocalSession.HouseEvent.DigitRuledOut, digit);
                OpenEscapeRoute();
            }
            else if (held == ItemKind.CalendarPage)
            {
                int place = session.Rules.ReadCalendarPage(PlayerId);
                if (place <= 0) return;
                PlayHands(HandsAct.Raise);
                SyncBag();
                session.Tell(LocalSession.HouseEvent.LargestPlaceKnown, place);
                OpenEscapeRoute();
            }
        }

        // What a diary or the calendar page told is shown in the escape route's card (NetworkPlayer.TaskPanel.cs), so
        // reading one opens that route too, as coming up to the safe does (2026-12-03, 【建议】: the user's rule was the
        // safe alone; without this the digits would have nowhere to show until then).
        private void OpenEscapeRoute()
        {
            if (!session.RouteOpen(Ending.Escape)) session.Tell(LocalSession.HouseEvent.RouteOpened, (int)Ending.Escape);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void InstallPartRpc(Vector3 direction)
        {
            if (!RouteActor || !AimsAtWell(direction)) return;
            var part = session.Rules.InstallWellPart(PlayerId);
            if (!part.HasValue) return;
            SyncBag();
            session.Tell(LocalSession.HouseEvent.WellPartFitted, (int)part.Value);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void TakeWoodRpc(Vector3 direction)
        {
            if (!RouteActor || !AimsAtShed(direction)) return;
            int slot = session.Rules.TakeFirewood(PlayerId, selected.Value);
            if (slot < 0) return;
            SyncBag();
            session.Tell(LocalSession.HouseEvent.WoodTaken, session.Rules.FirewoodTaken);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void FeedFireRpc(Vector3 direction)
        {
            if (!RouteActor || !AimsAtFire(direction)) return;
            session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (!session.Rules.FeedFire(PlayerId)) return;
            SyncBag();
            session.Tell(LocalSession.HouseEvent.FireFed, (int)session.Rules.Fire);
        }

        // Server, BeginHoldRpc: how long the salvage is held (0: it cannot start).
        private float SalvageSeconds(Vector3 direction) =>
            AimsAtWell(direction) && session.Rules.CanSalvage(PlayerId) ? SalvageHold : 0f;

        // Server, TickHold: the salvage runs while the explorer stays at the well; at the end the remains go on their
        // back. Letting go or walking off (EndServerHold) costs nothing.
        private void TickSalvage(double now)
        {
            var flat = session.WellPoint - transform.position;
            flat.y = 0f;
            if (flat.magnitude > config.SearchReach + 1.4f || !session.Rules.CanSalvage(PlayerId))
            {
                EndServerHold(true);
                return;
            }
            if (now < serverHoldEnds) return;
            int slot = session.Rules.Salvage(PlayerId, selected.Value);
            if (slot >= 0)
            {
                SyncBag();
                session.Tell(LocalSession.HouseEvent.RemainsRaised);
            }
            EndServerHold(true);
        }

        // Server, FixedUpdate: the fire has burned its time out: the living win.
        private void TickFire()
        {
            if (session.Rules.Fire != FireStage.Burning || session.MatchOver) return;
            session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (session.Rules.BurnedOut && session.Rules.DeclareWin(Ending.Burn)) session.CheckEnding();
        }

        // The prompt under the crosshair. False: nothing of the route is aimed at.
        private bool DrawRemainsPrompt()
        {
            if (hold == Hold.Salvage)
            {
                float progress = holdSeconds > 0 ? Mathf.Clamp01((float)(NetworkManager.ServerTime.Time - holdStart) / holdSeconds) : 0f;
                session.ShowSalvage(progress);
                HudSkin.Prompt(GameText.Get("hud.salvaging", Mathf.RoundToInt(progress * 100)), progress);
                return true;
            }
            if (aimedWell)
            {
                var part = CarriedPart();
                if (part.HasValue) HudSkin.Prompt(GameText.Get("hud.fitPart", UiText.Item(part.Value)));
                else if (session.RemainsRaised) HudSkin.Prompt(GameText.Get("hud.wellEmpty"));
                else if (!session.Well.AllInstalled) HudSkin.Prompt(GameText.Get("hud.wellNeedsParts"));
                else HudSkin.Prompt(GameText.Get(CanCarry(ItemKind.Remains) ? "hud.salvage" : "hud.inventoryFull"));
                return true;
            }
            if (aimedFire)
            {
                var stage = session.FireStage;
                if (stage == FireStage.Burning) HudSkin.Prompt(GameText.Get("hud.fireBurning"));
                else
                {
                    var need = stage == FireStage.Empty ? ItemKind.Remains : stage == FireStage.Remains ? ItemKind.Firewood :
                        stage == FireStage.Wood ? ItemKind.Gasoline : ItemKind.Matches;
                    HudSkin.Prompt(GameText.Get(Carried(need) > 0 ? "hud.firePut" : "hud.fireNeeds", UiText.Item(need)));
                }
                return true;
            }
            if (aimedShed)
            {
                HudSkin.Prompt(GameText.Get(Carried(ItemKind.Firewood) > 0 ? "hud.woodCarried" :
                    session.WoodshedEmpty ? "hud.woodGone" :
                    CanCarry(ItemKind.Firewood) ? "hud.takeWood" : "hud.inventoryFull"));
                return true;
            }
            return false;
        }

        private static void Corner(Rect rect, string words)
        {
            HudSkin.Bar(rect, HudSkin.Faded(HudSkin.Ink, .55f));
            HudSkin.Text(new Rect(rect.x + HudSkin.Px(10), rect.y, rect.width - HudSkin.Px(10), rect.height), words, 20f, HudSkin.Paper, TextAnchor.MiddleLeft);
        }

        // The well clue's mark over the well is gone with the clue (2026-12-05). (The hint for a diary in hand is one of
        // the things' own lines, NetworkPlayer.ItemHelp.cs.) What the diaries told sits in the escape route's card
        // (NetworkPlayer.TaskPanel.cs, EscapeIntel).
        private void DrawRouteNotes()
        {
            sideRow = 0;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // RemainsShots: the server calls a player's keys would make, without the keys.
        internal Vector3 TestEye => transform.position + Vector3.up * CurrentEyeHeight;
        internal bool TestHas(ItemKind kind) => explorer.Has(kind);

        // Puts a thing in the bag and in hand.
        internal bool TestGive(ItemKind kind)
        {
            int slot = explorer.Receive(kind, selected.Value);
            if (slot == -1) return false;
            if (slot >= 0) SyncGroundSlot(slot);
            else SyncBag();
            return true;
        }

        internal void TestRead() => ReadRpc();

        // 0: E at the well with a part carried; 1: E at the woodshed; 2: E at the incinerator.
        internal void TestUse(int what, Vector3 direction)
        {
            if (what == 0) InstallPartRpc(direction);
            else if (what == 1) TakeWoodRpc(direction);
            else FeedFireRpc(direction);
        }

        // E held on the rigged well, as BeginHoldRpc starts it (the owner's side of the hold needs the key down).
        internal bool TestSalvage(Vector3 direction)
        {
            float seconds = RouteActor ? SalvageSeconds(direction) : 0f;
            if (seconds <= 0) return false;
            serverHold = Hold.Salvage;
            serverHoldId = 0;
            serverHoldEnds = NetworkManager.ServerTime.Time + seconds;
            return true;
        }
#endif
    }
}
