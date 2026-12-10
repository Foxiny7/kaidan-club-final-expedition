using System.Collections.Generic;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Freeing oneself at the container she hides in (the user, 2026-12-04: “开箱开到郁子有QTE 改成1.5秒内的 按一个按键”).
    // The rules are MatchRules.OpenRescue.cs: a search that ends on her container takes an explorer without a charm
    // or a talisman at once, as before (ShowOccupiedOpening); one who carries either has a key to press first.
    //   Server: TickSearch asks TickOpenRescue. As the wait begins the key is drawn and sent to the explorer alone
    //     (OfferOpenRescueRpc), and every watching screen is told that the container came open on her (FoundHerRpc).
    //     The explorer stays at the container: the pawn does not move, and nothing else is theirs to do, as during
    //     the search. The press comes back in PressOpenRescueRpc.
    //   The right key in time: SlamRpc, the container slams shut on every screen that saw it open, and the explorer
    //     goes on. Wrong, or too late: ShowOccupiedOpening and GrabRpc, as without the wait; only then is it certain
    //     that she has them.
    //   Every watching screen: OccupiedOpening.Wait holds the container open with her in it until one of the two.
    //   Owner: the key and its bar are the hunt's row with one key (DrawRescue, NetworkPlayer.Items.cs).
    public sealed partial class NetworkPlayer
    {
        // Server: the key is awaited, and the screens that were shown her in the opened container.
        private bool serverCaught;
        private readonly List<ulong> peekers = new List<ulong>();
        // Owner: the container she has this explorer at (-1: none), and when this screen stops waiting for word of it.
        private int caughtBox = -1;
        private float caughtUntil;
        // Owner: the key row is the one key at her opened container, not the hunt's three (DrawRescue).
        private bool rescueOpen;
        // Every watching screen: what holds the container open meanwhile.
        private OccupiedOpening.Stage peek;

        // Owner: she has this explorer at her opened container and the key is all that is theirs to do.
        private bool CaughtAtBox => caughtBox >= 0 && Time.unscaledTime < caughtUntil;

        // Server: the screens that see what happens at the container this explorer opened on her: their own, hers if
        // she is in it, every explorer within 12 m, and the dead who watch one of those (they see it the way the
        // explorer they follow does, SpectatorView).
        private List<ulong> GrabWatchers(int id)
        {
            var watchers = new List<ulong>();
            var at = session.Containers[id].transform.position;
            foreach (var peer in NetworkManager.ConnectedClientsList)
            {
                if (!peer.PlayerObject) continue;
                bool watches = peer.ClientId == OwnerClientId ||
                    (peer.PlayerObject.TryGetComponent<NetworkHider>(out var hider) ? hider.Current == id :
                    Vector3.Distance(peer.PlayerObject.transform.position, at) < 12);
                if (watches) watchers.Add(peer.ClientId);
            }
            foreach (ulong spectator in session.SpectatorsNear(at, 12))
                if (!watchers.Contains(spectator)) watchers.Add(spectator);
            return watchers;
        }

        // Server, ShowOccupiedOpening and the press: the screens that were shown her in the opened container and are
        // still there. They see the end of it wherever their explorer has walked to since.
        private List<ulong> TakePeekers()
        {
            var shown = peekers.Where(client => NetworkManager.ConnectedClients.ContainsKey(client)).ToList();
            peekers.Clear();
            serverCaught = false;
            return shown;
        }

        // Server, from TickSearch. True: this explorer's search has ended on her container and their key is awaited;
        // nothing else happens at the container until that is settled.
        private bool TickOpenRescue()
        {
            var rules = session.Rules;
            if (serverCaught)
            {
                // TickSearch has not moved the clock yet when it asks for a wait already begun.
                rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
                if (explorer.Role == Role.Spectator)
                {
                    ShowOccupiedOpening();
                    return true;
                }
            }
            if (!rules.OpenGrabPending(PlayerId))
            {
                if (!serverCaught) return false;
                // Over without a press and without her taking them. She left the container (the final hunt): it
                // opens like any other, below in TickSearch. Otherwise the rules ended the search themselves (the
                // match was won): the explorer is simply no longer at it.
                TakePeekers();
                if (rules.SearchProgress(searching) >= 1) return false;
                SearchReplyRpc(searching, 0, 0);
                EndServerSearch();
                return true;
            }
            if (serverCaught) return true;
            serverCaught = true;
            int id = searching;
            int key = rules.OfferOpenRescue(PlayerId, session.ItemRandom);
            float seconds = (float)rules.Items.OpenRescueSeconds;
            // The screens stop waiting by themselves a little after the server would have settled it.
            float most = seconds + (float)rules.Items.OpenRescueGrace + 2f;
            peekers.Clear();
            peekers.AddRange(GrabWatchers(id));
            foreach (ulong client in peekers) FoundHerRpc(id, most, RpcTarget.Single(client, RpcTargetUse.Temp));
            OfferOpenRescueRpc(id, key, seconds, most);
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PressOpenRescueRpc(int key)
        {
            if (explorer == null || session.MatchOver || searching < 0) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            // Too late, and taken by the clock just now: TickSearch shows it.
            if (!serverCaught || !rules.OpenGrabPending(PlayerId)) return;
            int id = searching;
            if (!rules.PressOpenRescue(PlayerId, key))
            {
                if (explorer.Role == Role.Spectator) ShowOccupiedOpening();
                return;
            }
            // Free. The charm is spent, the search is over and she is still in there. No energy for her from the
            // slam: she gains none from a search that ends on her either.
            var shown = TakePeekers();
            SyncBag();
            EndServerSearch();
            foreach (ulong client in shown) SlamRpc(id, RpcTarget.Single(client, RpcTargetUse.Temp));
            SayRpc(Said.Freed);
        }

        // Owner: the key to press (0–3: Q, E, R, F) and the seconds for it. The row is DrawRescue's.
        [Rpc(SendTo.Owner)]
        private void OfferOpenRescueRpc(int id, int key, float seconds, float most)
        {
            if (!IsOwner) return;   // a pawn the server keeps for a lost connection (NetworkPlayer.Rejoin.cs)
            caughtBox = id;
            caughtUntil = Time.unscaledTime + most;
            if (key < 0) return;
            rescueRow = new[] { key & 3 };
            rescueNext = 0;
            rescueHeld = false;
            rescueOpen = true;
            rescueSpan = Mathf.Max(.1f, seconds);
            rescueUntil = Time.unscaledTime + rescueSpan;
        }

        // Every watching screen: this explorer's search ended on her and they have a key to press. The container
        // comes open and she is in the dark of it, not lunging yet (OccupiedOpening.Wait). It is not certain yet that
        // she has them: GrabRpc says so, SlamRpc says she does not.
        [Rpc(SendTo.SpecifiedInParams)]
        private void FoundHerRpc(int id, float most, RpcParams recipients = default)
        {
            if (id < 0 || id >= session.Containers.Length || (peek != null && !peek.Ended)) return;
            var box = session.Containers[id];
            bool hiderInside = FindObjectsByType<NetworkHider>(FindObjectsSortMode.None).Any(h => h.IsOwner && h.Current == id);
            // The start of the grab's presentation, with the container's own opening sound (ContainerFoley).
            box.PlayGrab();
            peek = new OccupiedOpening.Stage(box, hiderInside);
            session.StartCoroutine(OccupiedOpening.Wait(peek, this, most));
        }

        // Every screen that saw her in the opened container: the explorer broke free. The container slams shut (the
        // end of OccupiedOpening.Wait), and then their view is their own again (EndPeek).
        [Rpc(SendTo.SpecifiedInParams)]
        private void SlamRpc(int id, RpcParams recipients = default)
        {
            if (peek != null) peek.Slammed = true;
            if (!IsOwner) return;
            caughtBox = -1;
            if (requested == id) LeaveInspection();
        }

        // Every watching screen, as the grab begins (LocalSession.PlayOccupied): the stage the wait held open, for the
        // grab to go on with. Null: there was no wait, or this screen did not see it.
        internal OccupiedOpening.Stage TakePeek(ContainerVisual box)
        {
            var held = peek;
            peek = null;
            if (IsOwner) caughtBox = -1;
            return held != null && !held.Ended && held.Box == box ? held : null;
        }

        // The wait is over on this screen and the grab did not take it: the owner's view is their own again.
        internal void EndPeek(OccupiedOpening.Stage stage)
        {
            if (peek == stage) peek = null;
            ReleaseGrabFace(stage.Face);
            if (IsOwner) caughtBox = -1;
        }

        // Owner, from DrawPlayerHud. True: she has them at her opened container; only the key row is drawn.
        private bool DrawOpenRescue()
        {
            if (!CaughtAtBox) return false;
            DrawRescue();
            return true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // The shot tool (HuntShots, -hakoHunt qte): the key row on this screen, and a press as the keyboard would make
        // it (the next key of the row, or a wrong one).
        private int testRescuePress = -1;
        internal bool TestRescueShown => rescueRow != null;
        internal bool TestCaughtAtBox => CaughtAtBox;
        internal void TestPressRescue(bool right = true)
        {
            if (rescueRow != null) testRescuePress = right ? rescueRow[rescueNext] : (rescueRow[rescueNext] + 1) & 3;
        }
#endif
    }
}
