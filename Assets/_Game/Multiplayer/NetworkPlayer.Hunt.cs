using System.Collections;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // An explorer's side of her hunts (rework 7.17; the hunt itself: HuntView, the rules: MatchRules.Hunt.cs).
    // Server: what this explorer does that she hears, being seized, and leaving the match when the execution is done.
    // Owner: the view while she holds them (her mouth comes down on the camera) and the black after it.
    // The others' copies: the body is posed by HuntView (ExplorerExecution) and hidden once a corpse lies in its place.
    public sealed partial class NetworkPlayer
    {
        // The dead stay this long after the neck broke: the others' screens need the pawn to leave the body by.
        private const float ExecutedHandOver = 1.2f;

        // Owner: she holds this explorer in the open (BeginHeld); killed there (DieHeld).
        private bool heldInHunt, executed;
        // Server: the flashlight was on when she took hold.
        private bool lampBeforeGrab;
        // Owner: with the flashlight out of their hands, just enough light to see the face that comes down on them.
        private Light heldLight;

        // Server.
        internal bool HeldByHer => session.Rules != null && session.Rules.IsHeld(PlayerId);
        internal bool CanBeGrabbed => IsSpawned && explorer != null && explorer.Role == Role.Explorer && !leaving && !escaped;
        // The container this explorer has open (-1: none), as every screen knows it.
        internal int OpenBox => openBox.Value;
        // Owner, as the pawn goes: the line the dead read over the view of the living.
        private string TakenLine => executed ? "spectator.killed" : "spectator.taken";

        // Server, FixedUpdate: what she gains from this explorer while she hides (MatchRules.Hunt.cs, HuntSettings).
        // `runningSteps`: the running steps walked this fixed step (none, one, or a few after a stall, NetworkPlayer.cs).
        private void TickHunt(int runningSteps)
        {
            var rules = session.Rules;
            if (rules == null || rules.Phase != HuntPhase.Hidden || explorer == null || explorer.Role != Role.Explorer || session.MatchOver) return;
            float dt = Time.fixedDeltaTime;
            if (runningSteps > 0) session.Hear(transform.position, rules.Hunt.RunPerSecond * dt * runningSteps * Stats.Steps, this);
            session.HearNear(transform.position, dt, IsCrouched);
            if (serverHold == Hold.Salvage) session.HearSalvage(dt, SalvageHold);
        }

        // Server: she has this explorer (HuntView.Grab). Whatever they were doing stops, and they are put where she
        // forces them to their knees.
        internal void SeizedByHer(Vector3 spot)
        {
            EndServerSearch();
            EndServerHold(true);
            // Both hands go to her wrists: the flashlight is out, and back on if they live (TickItems, 2026-12-05).
            lampBeforeGrab = lampOn.Value;
            lampOn.Value = false;
            serverMove = Vector2.zero;
            inputQueue.Clear();
            spot.y = transform.position.y;
            controller.enabled = false;
            transform.position = spot;
            controller.enabled = true;
        }

        // Server: the rules have just taken this explorer (MatchRules.Hunt.cs, Execute). The pawn stays a moment
        // longer so that every screen can leave the body where it fell, then it goes as after any grab.
        internal void ExecutedByHer()
        {
            EndServerSearch();
            EndServerHold(true);
            SyncBag();
            heldItem.Value = -1;
            lampOn.Value = false;
            if (session.TestBox >= 0) return;
            session.StartCoroutine(RemoveAfterExecution());
        }

        private IEnumerator RemoveAfterExecution()
        {
            yield return new WaitForSecondsRealtime(ExecutedHandOver);
            if (!this || !IsSpawned) yield break;
            session.AddSpectator(MatchId);
            NetworkObject.Despawn();
        }

        // Every screen, as she takes hold (HuntView). Only the owner's does anything: the view is hers to place now.
        internal void BeginHeld(Transform herFace)
        {
            if (!IsOwner || !herFace) return;
            if (Mapping) ShowExplorerMap(false);
            if (requested >= 0) LeaveInspection();
            if (safePanel) CloseSafe();
            heldInHunt = true;
            grabFace = herFace;
            lookBeforeGrab = new Vector2(pitch, yaw);
            grabStart = grabReveal = grabEnd = playerCamera.transform.position;
            grabStartRotation = grabRevealRotation = grabEndRotation = playerCamera.transform.rotation;
            grabRevealWeight = grabPull = 0f;
            arms.SetActive(false);
            if (visual) visual.SetArmsHidden(true);
            move = Vector2.zero;
            gait = Gait.Walk;
            jumpQueued = false;
            if (!heldLight)
            {
                var glow = new GameObject("Held vision");
                glow.transform.SetParent(playerCamera.transform, false);
                // Behind the lens and along it: whatever they can see of her is lit, and evenly.
                glow.transform.localPosition = new Vector3(0f, .05f, -.5f);
                heldLight = glow.AddComponent<Light>();
                heldLight.type = LightType.Point;
                heldLight.color = new Color(.72f, .8f, 1f);
                heldLight.range = 3f;
                heldLight.intensity = .45f;
                heldLight.shadows = LightShadows.None;
            }
            heldLight.enabled = true;
        }

        // Owner, every LateUpdate of the hold (after this pawn's own): from where the camera was at the grab to the
        // kneeling eyes, looking up into her face. `settle`: 0–1 as they are forced down.
        internal void HeldCamera(Vector3 eye, Quaternion facing, float settle)
        {
            if (!IsOwner || !heldInHunt || !grabFace) return;
            grabEnd = eye;
            grabEndRotation = facing;
            grabPull = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(settle));
            var at = Vector3.Lerp(grabStart, grabEnd, grabPull);
            var turned = Quaternion.Slerp(grabStartRotation, grabEndRotation, grabPull);
            playerCamera.transform.SetPositionAndRotation(at, turned);
            pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, turned.eulerAngles.x), -85f, 85f);
            yaw = turned.eulerAngles.y;
            // Nothing in their hands while she has them.
            if (lampModel) lampModel.gameObject.SetActive(false);
            if (beam) beam.enabled = false;
        }

        // She let go and the explorer lives (a talisman, she was beaten down): the view is theirs again, still
        // looking the way it was turned.
        internal void EndHeld()
        {
            if (!IsOwner || !heldInHunt || taken) return;
            heldInHunt = false;
            if (heldLight) heldLight.enabled = false;
            grabFace = null;
            arms.SetActive(true);
            if (visual) visual.SetArmsHidden(false);
        }

        // The neck is broken. The owner goes black and watches the living once the pawn is gone; on the others'
        // screens the model is hidden, the corpse HuntView left lies in its place.
        internal void DieHeld()
        {
            if (IsOwner)
            {
                executed = taken = true;
                if (heldLight) heldLight.enabled = false;
                if (Mapping) ShowExplorerMap(false);
                BlackOut(3f);
                return;
            }
            HideTaken();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // The shot tool (HuntShots): the flashlight starts on after the gate intro and off in a quick launch.
        internal bool TestLampOn => lampOn.Value;
#endif
    }
}
