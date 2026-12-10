using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Moving on one's own screen at once (the user, 2026-12-05: “延迟很低，游戏内却会卡，移动感觉非常拖沓，所有输入都感觉
    // 有延迟”). The server still moves every explorer and has the last word; before this the owner's camera rode the
    // position the server sent back, so every key showed only after a round trip, a network tick and the smoothing
    // (about ping + 120–200 ms).
    //
    // Now an owner on a client (not the host, who is the server) walks a stand-in of its own: a CharacterController of
    // the same size, moved by the same step the server takes (Step below) with the same input, at the same fixed rate.
    // The camera stands on it. Each step is remembered under the input's number. The server answers every other fresh
    // input with where that input left the pawn (AckMoveRpc); the difference to what the stand-in made of the same
    // input is added to the stand-in and to the steps after it, and eased out of the picture over a few frames.
    // A difference over SnapDistance (a grab, the gate, a rejoin, anything the server moved them by) puts the
    // stand-in straight there. Whatever stops the owner (a search, her grab, the end) puts the stand-in where the
    // server has the pawn and forgets the steps.
    //
    // On the server every input is walked exactly once, in order: each fixed step takes all that came since the last
    // (up to MaxStepsPerTick), and none when none came. Pacing them one a step (the first build) let the network's
    // jitter decide how many steps the server took: an empty queue walked the last input again, a full one threw
    // inputs away, and each time the owner's screen was pulled back (0.1.0-261205.0828 felt more stuttery than
    // before, the user, 2026-12-05). Each packet also carries the input before it, so one lost on the way (about
    // one in 25 between the US and Hong Kong) is still walked.
    //
    // The owner aims from its own camera (AimEye), and tells the server where that was with each input: the server
    // checks aim from there when it is near enough to where it has the pawn. Aiming from the server's position
    // missed the key under the crosshair whenever the two differed (moving, crouching).
    public sealed partial class NetworkPlayer
    {
        private const int PredictSteps = 128;
        private const float SnapDistance = 1.5f;
        private const float CorrectionEase = 12f;   // per second: the picture takes a correction in about a quarter second
        private const int MaxStepsPerTick = 5;      // a burst after a stall is walked over a few fixed steps
        private const int MaxQueuedInputs = 25;     // half a second; older ones go (a long stall: the owner is put right)
        private const float EyeSlack = 1.5f;        // how far the owner's camera may be from the server's pawn to aim from it

        private struct Remembered
        {
            public ushort Count;
            public Vector3 Position;
        }

        private readonly Remembered[] remembered = new Remembered[PredictSteps];
        private int rememberedCount, rememberedNext;
        private GameObject standIn;
        private CharacterController standInController;
        private float standInVertical, standInEye = -1f;
        // Where the stand-in was before its last step: the camera goes between the two by the frame's time, so it
        // moves smoothly at any frame rate though the stand-in moves only at the fixed steps.
        private Vector3 standInPrevious;
        private Vector3 correction;
        private bool standInFrozen = true;
        // Owner: what its own stand-in did last frame, for its own shadow and the hands' bob (OwnMotion).
        private Vector3 ownFeet, ownVelocity;
        private bool ownFeetSet;
        // Server: the eyes the owner last said it aimed from (SubmitInputRpc), and when.
        private Vector3 claimedEye;
        private float claimedEyeAt = -1f;

        // Server: inputs as they came, one taken each fixed step.
        private struct QueuedInput
        {
            public ushort Count;
            public Vector2 Move;
            public float Yaw;
            public Gait Gait;
            public bool Jump;
        }

        private readonly Queue<QueuedInput> inputQueue = new Queue<QueuedInput>();
        private ushort appliedCount;
        private int ackTicks;

        // Owner on a client, with its stand-in.
        internal bool Predicting => IsSpawned && IsOwner && !IsServer && standInController;

        // Where the owner's camera stands: on the stand-in while predicting, otherwise where the server has the pawn.
        private Vector3 ViewFeet => Predicting && !standInFrozen
            ? Vector3.Lerp(standInPrevious, standIn.transform.position, Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime)) + correction
            : transform.position;

        private float ViewEyeHeight => Predicting && !standInFrozen && standInEye >= 0f ? standInEye : CurrentEyeHeight;

        // Where this explorer aims from. The owner on a client: its camera, on the stand-in. The server: the eyes the
        // owner said it aimed from with its last input, when that is recent and near the pawn; otherwise (the host,
        // a pawn kept for a lost connection, the others' screens) where the pawn is.
        private Vector3 AimEye
        {
            get
            {
                if (Predicting && !standInFrozen) return ViewFeet + Vector3.up * ViewEyeHeight;
                var own = transform.position + Vector3.up * CurrentEyeHeight;
                if (IsServer && !IsOwner && claimedEyeAt >= 0f && Time.unscaledTime - claimedEyeAt <= .5f &&
                    (claimedEye - own).sqrMagnitude <= EyeSlack * EyeSlack)
                    return claimedEye;
                return own;
            }
        }

        // One fixed step of an explorer's walk, the same on the server and on the owner's stand-in. `vertical`: the
        // fall's speed, carried from step to step. `jump`: already allowed by the caller (grounded is checked here).
        private static CollisionFlags Step(CharacterController body, GameConfig config, Vector3 direction, float speed,
            ref float vertical, bool jump, float dt)
        {
            // Falling (also off a step) pulls harder than rising (GameConfig.fallGravityScale); the jump keeps its height.
            vertical = body.isGrounded ? -2f : vertical + Physics.gravity.y * dt * (vertical > 0f ? 1f : config.FallGravityScale);
            if (jump && body.isGrounded) vertical = Mathf.Sqrt(-2 * Physics.gravity.y * config.JumpHeight);
            var flags = body.Move((direction * speed + Vector3.up * vertical) * dt);
            if ((flags & CollisionFlags.Above) != 0 && vertical > 0) vertical = 0;
            return flags;
        }

        // Running is each explorer's own (ExplorerStats.Run, 2026-12-09); `character` is everyone's to read, so the
        // owner's stand-in runs as fast as the server's pawn.
        private float GaitSpeed(bool crouched, bool running) =>
            (crouched ? config.crouchSpeed : running ? config.RunSpeed * (float)Stats.Run : config.WalkSpeed) * ItemSpeed * SpurSpeed;

        // Just hit by her claw: every gait a half faster for a second (the user, 2026-12-10). Server: from the hit
        // (Wound); the owner on a client: from the news of it (WoundedRpc), so its stand-in runs as the pawn does.
        private float spurredUntil = -10f;
        private float SpurSpeed => Time.fixedTime < spurredUntil ? config.clawSpurFactor : 1f;

        // ---------------------------------------------------------------- the owner

        // OnNetworkSpawn: the owner on a client makes its stand-in where the pawn is.
        private void BeginPredicting()
        {
            if (!IsOwner || IsServer || standIn) return;
            standIn = new GameObject("Explorer stand-in (own screen)");
            // Not hit by the game's own rays (aim, sight): it is only for walking into walls.
            standIn.layer = 2;   // Ignore Raycast
            standInController = standIn.AddComponent<CharacterController>();
            standInController.height = config.PlayerHeight;
            standInController.radius = config.PlayerRadius;
            standInController.center = Vector3.up * (config.PlayerHeight * .5f);
            standInController.stepOffset = .15f;
            standInController.skinWidth = .03f;
            standInController.minMoveDistance = 0;
            FreezeStandIn();
        }

        private void EndPredicting()
        {
            if (standIn) Destroy(standIn);
            standIn = null;
            standInController = null;
            rememberedCount = 0;
        }

        // The stand-in goes where the server has the pawn, and the remembered steps are forgotten.
        private void FreezeStandIn()
        {
            if (!standInController) return;
            PlaceStandIn(transform.position);
            var scale = standIn.transform.localScale;
            scale.y = transform.localScale.y;
            standIn.transform.localScale = scale;
            standInVertical = 0f;
            correction = Vector3.zero;
            rememberedCount = 0;
            standInFrozen = true;
            standInEye = -1f;
            ownFeetSet = false;
        }

        private void PlaceStandIn(Vector3 at)
        {
            standInController.enabled = false;
            standIn.transform.position = at;
            standInController.enabled = true;
            standInPrevious = at;
        }

        // Owner, FixedUpdate, right after this step's input went to the server under `count`.
        private void PredictStep(ushort count, bool jump)
        {
            if (!Predicting) return;
            bool stopped = !session || session.MatchOver || grabFace || heldInHunt || IsBlackedOut || requested >= 0 ||
                safePanel || taken || escaped || leaving;
            if (stopped)
            {
                FreezeStandIn();
                return;
            }
            if (standInFrozen)
            {
                // Starting again: from where the server has the pawn now.
                PlaceStandIn(transform.position);
                standInFrozen = false;
            }
            float dt = Time.fixedDeltaTime;
            standInPrevious = standIn.transform.position;
            // The rules' explorer is the server's alone: on a client a crouch is the key's (the server checks the role).
            bool crouch = gait == Gait.Crouch && (explorer == null || explorer.Role == HakoOnna.Rules.Role.Explorer);
            bool crouched = CrouchStandIn(crouch);
            var input = Vector2.ClampMagnitude(move, 1);
            var direction = Quaternion.Euler(0, yaw, 0) * new Vector3(input.x, 0, input.y);
            bool running = !crouched && gait == Gait.Run && input.sqrMagnitude > .01f && !exhausted.Value;
            Step(standInController, config, direction, GaitSpeed(crouched, running), ref standInVertical, jump && !crouched, dt);
            remembered[rememberedNext] = new Remembered { Count = count, Position = standIn.transform.position };
            rememberedNext = (rememberedNext + 1) % PredictSteps;
            rememberedCount = Mathf.Min(rememberedCount + 1, PredictSteps);
        }

        // As the server's SetCrouch does, on the stand-in: down at once, up only with room over the head.
        private bool CrouchStandIn(bool crouch)
        {
            var scale = standIn.transform.localScale;
            bool crouched = scale.y < .999f;
            if (crouch == crouched) return crouched;
            if (!crouch)
            {
                float radius = standInController.radius - standInController.skinWidth;
                var feet = standIn.transform.position;
                var bottom = feet + Vector3.up * (config.PlayerHeight * CrouchScale - standInController.radius);
                var top = feet + Vector3.up * (config.PlayerHeight - standInController.radius);
                int hits = gameObject.scene.GetPhysicsScene().OverlapCapsule(bottom, top, radius, headroomHits,
                    Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < hits; i++)
                    if (headroomHits[i] != standInController) return true;
            }
            scale.y = crouch ? CrouchScale : 1;
            standIn.transform.localScale = scale;
            return crouch;
        }

        // Owner, every frame (Update): the correction eases out of the picture, the eyes go up or down with the crouch.
        private void EasePrediction()
        {
            if (!Predicting) return;
            correction = Vector3.Lerp(correction, Vector3.zero, 1f - Mathf.Exp(-CorrectionEase * Time.deltaTime));
            float target = Mathf.Lerp(config.EyeHeight, config.crouchEyeHeight,
                Mathf.InverseLerp(1, CrouchScale, standIn.transform.localScale.y));
            standInEye = standInEye < 0f ? target : Mathf.MoveTowards(standInEye, target, Time.deltaTime * 4f);
        }

        // Owner on a client, Update: how its own stand-in moves (its own shadow and the hands' bob follow the screen,
        // not the server's position coming back). False when not predicting.
        private bool OwnMotion(float dt, out Vector3 velocity, out bool crouched, out bool grounded)
        {
            velocity = Vector3.zero;
            crouched = false;
            grounded = true;
            if (!Predicting || standInFrozen || dt <= 0f) return false;
            var feet = ViewFeet;
            if (!ownFeetSet)
            {
                ownFeet = feet;
                ownVelocity = Vector3.zero;
                ownFeetSet = true;
            }
            ownVelocity = Vector3.Lerp(ownVelocity, (feet - ownFeet) / dt, 1f - Mathf.Exp(-12f * dt));
            ownFeet = feet;
            velocity = ownVelocity;
            crouched = standIn.transform.localScale.y < .999f;
            grounded = standInController.isGrounded;
            return true;
        }

        // From the server: input `count` left the pawn at `position`, falling at `vertical`.
        [Rpc(SendTo.Owner, Delivery = RpcDelivery.Unreliable)]
        private void AckMoveRpc(ushort count, Vector3 position, float vertical)
        {
            if (!Predicting || standInFrozen || rememberedCount == 0) return;
            // Find what the stand-in made of the same input.
            int found = -1;
            for (int back = 1; back <= rememberedCount; back++)
            {
                int i = (rememberedNext - back + PredictSteps) % PredictSteps;
                if (remembered[i].Count == count)
                {
                    found = i;
                    break;
                }
                // Older than everything remembered (the counts wrap round): nothing to compare.
                if ((short)(remembered[i].Count - count) < 0) break;
            }
            if (found < 0) return;
            var error = position - remembered[found].Position;
            if (error.sqrMagnitude < 1e-6f) return;
            if (error.sqrMagnitude > SnapDistance * SnapDistance)
            {
                // The server put them somewhere else: there at once.
                PlaceStandIn(standIn.transform.position + error);
                standInVertical = vertical;
                correction = Vector3.zero;
                rememberedCount = 0;
                return;
            }
            // The stand-in and every step after this one move by the difference; the picture does not jump.
            var before = standInPrevious;
            PlaceStandIn(standIn.transform.position + error);
            standInPrevious = before + error;
            correction -= error;
            for (int i = found; i != rememberedNext; i = (i + 1) % PredictSteps)
                remembered[i].Position += error;
        }

        // ---------------------------------------------------------------- the server

        // SubmitInputRpc: an input in its turn.
        private void QueueInput(ushort count, Vector2 direction, float facingYaw, Gait movement, bool jump)
        {
            inputQueue.Enqueue(new QueuedInput { Count = count, Move = direction, Yaw = facingYaw, Gait = movement, Jump = jump });
            // Too many waiting (a long stall): the oldest go, a jump in them is kept.
            while (inputQueue.Count > MaxQueuedInputs)
            {
                var dropped = inputQueue.Dequeue();
                if (dropped.Jump && inputQueue.Count > 0)
                {
                    var next = inputQueue.Dequeue();
                    next.Jump = true;
                    var rest = inputQueue.ToArray();
                    inputQueue.Clear();
                    inputQueue.Enqueue(next);
                    foreach (var item in rest) inputQueue.Enqueue(item);
                }
            }
        }

        // FixedUpdate: the next input waiting, for one step of the walk. False: none is waiting.
        private bool TakeInput()
        {
            if (inputQueue.Count == 0) return false;
            var input = inputQueue.Dequeue();
            serverMove = input.Move;
            serverYaw = input.Yaw;
            serverGait = input.Gait;
            serverJump |= input.Jump && searching < 0;
            appliedCount = input.Count;
            return true;
        }

        // Server: the owner's eyes as it said with its input (AimEye).
        private void ClaimEye(Vector3 eye)
        {
            if (!float.IsFinite(eye.x) || !float.IsFinite(eye.y) || !float.IsFinite(eye.z)) return;
            claimedEye = eye;
            claimedEyeAt = Time.unscaledTime;
        }

        // FixedUpdate, after the walk: tell a remote owner where its last input left the pawn (every other step).
        private void AckMove(bool fresh)
        {
            if (!fresh || IsOwner || ++ackTicks % 2 != 0) return;
            AckMoveRpc(appliedCount, transform.position, verticalSpeed);
        }
    }
}
