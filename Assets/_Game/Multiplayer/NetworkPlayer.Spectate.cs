using System.Collections;
using HakoOnna.Art;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // After the grab (Docs/HakoOnna_Spectator_Design.md). The server removes the taken explorer's pawn once the lid has
    // shut, so the living find only that "this person is gone" (V1.3 5.3: no "X died" message). Their client keeps
    // the camera and watches the living from then on (SpectatorView). In the rules they are a spectator already
    // (MatchRules.TakeExplorer), and nobody stays behind in the container.
    public sealed partial class NetworkPlayer
    {
        // She has this explorer and the pawn goes soon. The owner sets it as she grabs (GrabRpc): no crouching, no map,
        // and the camera watches the living once the pawn is gone. Onlookers' copies set it as she pulls the explorer
        // in (HideTaken), so the dead stop counting them among the living (SpectatorView).
        private bool taken;
        internal bool Taken => taken;
        // Index into ExplorerVisual.Names; the five looks are public.
        internal byte Character => character.Value;
        // The eye as every client knows it: from the replicated position and crouch height.
        internal Vector3 Head => transform.position + Vector3.up * CurrentEyeHeight;

        // Server, right after the grab RPCs went out. The solo grab test keeps its pawn: it replays the opening on it.
        private void RemoveWhenTaken()
        {
            if (session.TestBox >= 0) return;
            session.StartCoroutine(RemoveAfterGrab());
        }

        private IEnumerator RemoveAfterGrab()
        {
            yield return new WaitForSecondsRealtime(OccupiedOpening.HandOverSeconds);
            if (!this || !IsSpawned) yield break;
            session.AddSpectator(MatchId);
            NetworkObject.Despawn();
        }

        // Onlookers' copies: the taken explorer leaves the view once she has pulled them into the container (DragIn), or,
        // where nobody drags them in (the hider inside, a copy without a model), as she pulls back. The owner is in the
        // blackout by then.
        internal void HideTaken()
        {
            if (IsOwner || taken) return;
            taken = true;
            if (visual)
                foreach (var part in visual.GetComponentsInChildren<Renderer>(true)) part.enabled = false;
        }

        // Onlookers' copies, and the dead watching nearby: she pulls the taken explorer in by the head (the user,
        // 2026-11-30). Presentation only: the art side poses the model (ExplorerDragIn) from the pose it had when she
        // grabbed, and OccupiedOpening drives it on the grab's clock. False where there is no model to drag.
        private ExplorerDragIn dragIn;
        private float dragPull, dragSwallow, dragClock;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private int dragFrames;
        internal int TestDragFrames => dragFrames;
#endif

        // opening: the outward normal of the opening the body goes in through head first (lids, the bottom drawer), zero
        // for doors; standUp: she yanks a kneeling explorer to their feet first (lidded chests). See ExplorerDragIn.
        internal bool BeginDragIn(HakoOnnaGhost ghost, Vector3 lungeEyes, Vector3 opening, bool standUp)
        {
            if (IsOwner || taken || !visual || view || !ghost) return false;
            dragIn = new ExplorerDragIn(visual, ghost, lungeEyes, opening, standUp);
            dragPull = dragSwallow = dragClock = 0f;
            return true;
        }

        // pull: 0–1 as her lunge reaches the head; swallow: 0–1 as she takes the body in. Gone at 1.
        internal void DragIn(float pull, float swallow)
        {
            if (dragIn == null) return;
            dragPull = pull;
            dragSwallow = swallow;
            if (swallow >= 1f) EndDragIn();
        }

        // Also where the drag was cut short (the model rebuilt, the opening stopped): the explorer is gone either way.
        internal void EndDragIn()
        {
            if (dragIn != null) dragIn.End();
            dragIn = null;
            HideTaken();
        }

        // LateUpdate, after the lamp and the hands: the drag overrides the whole pose.
        private void PoseDragIn()
        {
            if (dragIn == null || taken) return;
            dragClock += Time.deltaTime;
            dragIn.Apply(dragPull, dragSwallow, dragClock);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            dragFrames++;
#endif
        }

        // A dead explorer's client says whom it is watching. Anyone may call it; the server only accepts it from
        // clients it has made spectators (LocalSession.Watch).
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        internal void WatchRpc(RpcParams rpcParams = default) => session.Watch(rpcParams.Receive.SenderClientId, this);

        // To the spectators watching this explorer: the roll this explorer just heard (NetworkPlayer.HearRoll).
        [Rpc(SendTo.SpecifiedInParams)]
        private void WatchedRollRpc(byte sector, byte level, RpcParams rpcParams = default)
        {
            var spectator = SpectatorView.Current;
            if (spectator && spectator.Target == this) spectator.HearRoll(sector, level);
        }
    }
}
