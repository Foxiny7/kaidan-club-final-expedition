using System;
using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Her hunts in the house (rules: MatchRules.Hunt.cs; rework 7.17). One of these sits on the session object.
    //
    // On the server it is her body while she is out: a character controller moved by her player's input, the grab,
    // the way back into a container, and the talisman and weapon entries the items call (Repel, Strike). Whatever it
    // does goes to every screen as one small snapshot (phase, where she is, whom she holds, counters for the things
    // that happen once).
    //
    // On every screen it shows that snapshot: she bursts out of the container she was in, runs upright or on all
    // fours (one of the two, picked per hunt), forces the explorer she caught to their knees and breaks their neck
    // six seconds later, leaving the body where it fell (the art side poses both: HakoOnnaHunter, ExplorerExecution).
    // The explorer she holds sees her mouth come down; her own player keeps an ordinary first-person view.
    //
    // Since 2026-12-04 (the user, after the first playtest): the end of a hunt is seen too. Out of energy, freed from
    // by a teammate's talisman or by her own choice, she runs back and climbs into a container (HuntView.Return.cs);
    // and while she has someone every other screen is told and shown both through the walls (HuntView.Caught.cs).
    [DefaultExecutionOrder(200)]
    internal sealed partial class HuntView : MonoBehaviour
    {
        internal const string Message = "Hako/Hunt";
        private const float LungeSeconds = .6f, AppearAt = .45f, AppearSeconds = .45f, ShutAt = 1.15f, VanishSeconds = .35f;
        private const float SettleSeconds = .35f, KnockSeconds = .35f, KneelDistance = .55f * HakoOnnaHunter.Stature, BodyRadius = .26f;
        private const float CryNear = 3f, CryFar = 35f;   // 【占位】 how far her cries carry in the final hunt
        // Her screams at whoever she sees in a hunt (the user, 2026-12-05: “猎杀形态的郁子视野里有人会一直大叫 …
        // 更恐怖一些”). Server: a living explorer within SeeRange, inside SeeHalfAngle of where she faces, and a ray from
        // her eyes reaches them; looked for every SeeEvery. Every screen: one cry after another while it lasts, a
        // breath of SeenGapMin–SeenGapMax between, and the first sight of someone sets her off at once. 【建议】 numbers.
        private const float SeeRange = 15f, SeeHalfAngle = 60f, SeeEvery = .2f, SeenGapMin = .4f, SeenGapMax = 1.2f;
        private static readonly float[] SeeHeights = { 1.2f, .5f };
        // 【占位】 The hunt's own sounds (Foley/Hunt_*, Tools~/sfx_hunt.py): how far each carries, and her strides.
        private const float FoleyNear = 1.5f, FoleyFar = 14f, YelpNear = 2f, YelpFar = 24f;
        private const float RunStride = .95f * HakoOnnaHunter.Stature, CrawlStride = .6f * HakoOnnaHunter.Stature, StepFar = 16f;

        private struct Snapshot
        {
            public HuntPhase Phase;
            public HuntGait Gait;
            public Vector3 Position, Velocity;
            public float Yaw;
            public long Held;            // the client she holds (-1: nobody)
            public double GrabbedAt;     // server time of the grab
            public double Since;         // server time she began to come out
            public int Box;              // the container she came out of (-1 while she hides: nobody is told where)
            public byte Whiffs, Repels, Executions, Hits;
            public bool Final;           // the final hunt (rework 2.2): the fire is lit and she is out until the end
            public double EnterAt;       // on her way back: server time she began to climb into Box (0: still running)
            public float Health;         // what the weapons have left her (the kill route's card shows it, 2026-12-04)
            // Since 2026-12-05 (HuntView.Predict.cs): her player's last input this step took, how fast she was falling,
            // what her speed is multiplied by (the final hunt, a trap), how many pounces so far, and the snapshot's
            // number (the ones sent every other step go unreliably and may come late: an older one is dropped).
            public ushort Ack;
            public float Vertical, SpeedFactor;
            public byte Pounces;
            public uint Seq;
            // A living explorer is in front of her and in sight (LookForExplorers): she screams (Scream).
            public bool Seeing;
            // Her claw (HuntView.Claw.cs, 2026-12-09): swings and hits so far.
            public byte Claws, ClawHits;
        }

        private LocalSession session;
        private NetworkManager manager;
        private HuntSettings settings = new HuntSettings();
        private Snapshot state = new Snapshot { Held = -1, Box = -1 };
        private bool hasState;
        private float stateAt;

        internal HuntSettings Settings => settings;
        internal HuntPhase Phase => hasState ? state.Phase : HuntPhase.Hidden;
        // She is out of her container (on this screen's latest news).
        internal bool Out => Phase != HuntPhase.Hidden;
        internal Vector3 Position => shownPosition;
        // Server: where her body really is. Position is what this screen shows, which a server without a screen
        // never moves (the items' reach and the traps go by this one).
        internal Vector3 ServerPosition => body ? body.transform.position : lastPosition;
        internal HuntGait Gait => state.Gait;
        // The final hunt has begun (MatchRules.FinalHunt.cs): no way back for her, and she screams.
        internal bool Final => hasState && state.Final;
        // 0–1 through the six seconds she holds someone.
        internal float HoldProgress => Phase == HuntPhase.Holding
            ? Mathf.Clamp01((float)((session.ServerNow - state.GrabbedAt) / settings.ExecuteSeconds)) : 0f;
        // The client she holds on this screen's latest news (-1: nobody).
        internal long Held => Phase == HuntPhase.Holding ? state.Held : -1;
        // Her health as this screen last heard it, and what she starts a match with (the user, 2026-12-04:
        // “在讨伐路线增加郁子的当前血量”). Every screen may know it: it goes out with the hunt's snapshot.
        internal float Health => hasState ? state.Health : (float)settings.Health;
        internal float HealthMax => (float)settings.Health;

        internal void Begin(LocalSession owner, NetworkManager network)
        {
            useGUILayout = false;   // HuntView.Caught.cs draws without layout
            session = owner;
            manager = network;
            settings = owner.Config.ToHuntSettings();
            Clear();
        }

        private void Clear()
        {
            RemoveBody();
            DropOwnArms();
            EndReturn();
            DropHold(false);
            EndEmerge();
            EndClimb();
            ClearCaught();
            if (her) Destroy(her.gameObject);
            her = null;
            state = new Snapshot { Held = -1, Box = -1 };
            hasState = false;
            hider = null;
            ghostId = int.MinValue;
            move = Vector2.zero;
            box = hiddenBox = -1;
            raged = sawShown = seeing = false;
            nextCryAt = cryEndsAt = seeCheckAt = 0f;
            lastCry = -1;
            whiffs = repels = executions = hits = pounces = claws = clawHits = 0;
            seenExecutions = 0;
            pounceLeft = 0f;
            ForgetHerInput();
            FreezeHer();
            if (herStandIn) Destroy(herStandIn.gameObject);
            herStandIn = null;
            knockLeft = 0f;
            velocity = Vector3.zero;
            Fell = null;
            pendingWhiff = pendingRepel = pendingExecution = pendingPounce = pendingClaw = pendingClawHit = false;
            SetAtmosphere(false);
        }

        private bool Server => manager && manager.IsListening && manager.IsServer && session && session.Rules != null;

        // ------------------------------------------------------------------ server

        private NetworkHider hider;            // her player's pawn (none in the staged tests)
        private int ghostId = int.MinValue;    // her id in the rules, known once she first comes out
        private CharacterController body;
        private Vector2 move;
        private float yaw, vertical, lastInputAt, knockLeft, lookForHiderAt;
        private Vector3 knock, velocity, lastPosition;
        private int ticks, seenExecutions, box = -1, hiddenBox = -1;
        private double grabbedAt, since;
        private HuntGait gait;
        private byte whiffs, repels, executions, hits, pounces;
        private uint sent;
        // The pounce under way (seconds left of it, and straight where).
        private float pounceLeft;
        private Vector3 pounceDirection;

        // Where she fell, for the kill ending's picture (LocalSession.Ending.cs).
        internal Vector3? Fell { get; private set; }
        internal float FellYaw { get; private set; }

        private void FixedUpdate()
        {
            if (!Server) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (!hider && Time.unscaledTime >= lookForHiderAt)
            {
                lookForHiderAt = Time.unscaledTime + 1f;
                hider = FindFirstObjectByType<NetworkHider>();
            }
            if (hider) hider.SyncHunt((float)rules.Energy, rules.CooldownLeft);
            if (rules.Executions != seenExecutions)
            {
                seenExecutions = rules.Executions;
                var victim = session.PawnOf(rules.LastExecuted);
                if (victim) victim.ExecutedByHer();
                executions++;
                Send();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (TestKeepMatch) return;
#endif
                session.CheckEnding();
            }
            WarmUpNav();
            if (rules.Phase == HuntPhase.Hidden)
            {
                hiddenBox = rules.HakoOnnaContainer ?? hiddenBox;
                // Her health is told once at the start of a match too (a new match: full again).
                if (body || state.Phase != HuntPhase.Hidden || !hasState || Mathf.Abs(state.Health - (float)rules.GhostHealth) > .01f)
                {
                    RemoveBody();
                    EndReturn();
                    Send();
                }
                return;
            }
            if (!body)
            {
                // Out without having asked: the fire was lit and the final hunt sent her (MatchRules.FinalHunt.cs).
                if (rules.Phase == HuntPhase.Dead || hiddenBox < 0) return;
                if (hider) ghostId = hider.RulesId;
                ComeOut(hiddenBox);
            }
            // The hunt is over (MatchRules.Hunt.cs, Returning): she is walked back, no longer her player's to steer.
            if (rules.Phase == HuntPhase.Returning && !session.MatchOver)
            {
                if (!StepReturn(rules)) return;   // in a container: the body is gone and every screen was told
            }
            else
            {
                // The fire was lit on her way back and she hunts on, or she was beaten down on it.
                if (returning) EndReturn();
                Step(rules);
            }
            LookForExplorers(rules);
            if (++ticks % 2 == 0) Send(false);
        }

        private bool seeing;
        private float seeCheckAt;

        // Server: does she see a living explorer now (SeeRange, SeeHalfAngle)? Every screen is told when it changes.
        private void LookForExplorers(MatchRules rules)
        {
            if (Time.unscaledTime < seeCheckAt) return;
            seeCheckAt = Time.unscaledTime + SeeEvery;
            bool now = body && rules.Phase == HuntPhase.Hunting && !session.MatchOver && SeesExplorer();
            if (now == seeing) return;
            seeing = now;
            Send();
        }

        private bool SeesExplorer()
        {
            var at = body.transform.position;
            var eye = at + Vector3.up * (gait == HuntGait.AllFours ? .55f : 1.2f);
            var forward = body.transform.forward;
            foreach (var pawn in NetworkPlayer.All)
            {
                if (!pawn || !pawn.CanBeGrabbed) continue;
                var to = pawn.transform.position - at;
                var flat = Vector3.ProjectOnPlane(to, Vector3.up);
                if (to.sqrMagnitude > SeeRange * SeeRange || (flat.sqrMagnitude > .09f && Vector3.Angle(forward, flat) > SeeHalfAngle)) continue;
                foreach (float height in SeeHeights)
                {
                    var point = pawn.transform.position + Vector3.up * height;
                    if (!Physics.Linecast(eye, point, out var hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                        hit.collider.transform.IsChildOf(pawn.transform))
                        return true;
                }
            }
            return false;
        }

        // One fixed step of her hunt. Her own screen takes the same step with the same input (HuntView.Predict.cs,
        // PredictHer): keep the two in step.
        private void Step(MatchRules rules)
        {
            float dt = Time.fixedDeltaTime;
            TakeHerInput();
            bool free = rules.Phase == HuntPhase.Hunting && !rules.Staggered && !session.MatchOver;
            // A pounce ends at a hold, a talisman or the end of the match. None in a swing of her claw, its recovery
            // included (MatchRules.ClawRecovering; she still moves at full speed).
            if (rules.Phase != HuntPhase.Hunting || rules.Staggered || session.MatchOver) pounceLeft = 0f;
            if (free && pounceLeft <= 0f && pounceAsked && !rules.ClawRecovering) Pounce(yaw);
            pounceAsked = false;
            bool jump = false;
            Vector3 wish;
            if (pounceLeft > 0f) wish = pounceDirection * PounceSpeed;
            else
            {
                if (free) body.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                bool fresh = Time.unscaledTime - lastInputAt <= .25f;
                wish = free && fresh
                    ? body.transform.rotation * new Vector3(move.x, 0f, move.y) * (session.Config.huntSpeed * (float)rules.HuntSpeedFactor)
                    : Vector3.zero;
                jump = free && jumpAsked;
            }
            jumpAsked = false;
            StepClaw(rules, free, dt);   // HuntView.Claw.cs
            Drive(wish, dt, jump);
            if (pounceLeft <= 0f) return;
            pounceLeft -= dt;
            if (Catch()) pounceLeft = 0f;
            else if (pounceLeft <= 0f)
            {
                // Nobody: she stands a moment (MatchRules.Whiff, GameConfig.whiffSeconds).
                rules.Whiff();
                whiffs++;
                Send();
            }
        }

        private float PounceSpeed => session.Config.pounceDistance / Mathf.Max(.05f, session.Config.pounceSeconds);

        // One fixed step of her body: where she means to go, a talisman's throw on top of it, gravity and a jump.
        private void Drive(Vector3 wish, float dt, bool jump = false)
        {
            if (knockLeft > 0f)
            {
                knockLeft -= dt;
                wish += knock;
            }
            var before = body.transform.position;
            MoveBody(body, wish, ref vertical, jump, dt, session.Config);
            velocity = Vector3.ProjectOnPlane(body.transform.position - before, Vector3.up) / dt;
            lastPosition = body.transform.position;
        }

        // Her body's own part of a step, the same on the server and on her own screen: gravity (falling pulls harder
        // than rising, as for the explorers, GameConfig.fallGravityScale), a jump as high as theirs (the user,
        // 2026-12-05: “郁子可以跳”), and the move.
        private static void MoveBody(CharacterController body, Vector3 wish, ref float vertical, bool jump, float dt, GameConfig config)
        {
            vertical = body.isGrounded ? -2f : vertical + Physics.gravity.y * dt * (vertical > 0f ? 1f : config.FallGravityScale);
            if (jump && body.isGrounded) vertical = Mathf.Sqrt(-2f * Physics.gravity.y * config.JumpHeight);
            var flags = body.Move((wish + Vector3.up * vertical) * dt);
            if ((flags & CollisionFlags.Above) != 0 && vertical > 0f) vertical = 0f;
        }

        private void Steer(Vector2 direction, float facing)
        {
            if (!float.IsFinite(direction.x) || !float.IsFinite(direction.y) || !float.IsFinite(facing)) return;
            move = Vector2.ClampMagnitude(direction, 1f);
            yaw = Mathf.Repeat(facing, 360f);
            lastInputAt = Time.unscaledTime;
        }

        // She comes out of the container she hides in. `id`: her id in the rules.
        internal bool StartHunt(int id)
        {
            if (!Server || session.MatchOver) return false;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            int from = rules.HakoOnnaContainer ?? -1;
            if (from < 0 || !rules.StartHunt(id)) return false;
            ghostId = id;
            ComeOut(from);
            return true;
        }

        // Her body, on the floor in front of the container she was in.
        private void ComeOut(int from)
        {
            box = from;
            var marker = session.Containers[from].transform.parent.Find("InteractPoint");
            var spot = marker ? marker.position : session.Containers[from].transform.position;
            var outward = marker ? Vector3.ProjectOnPlane(marker.forward, Vector3.up).normalized : Vector3.forward;
            // Not on top of whoever stands at the container.
            foreach (var pawn in NetworkPlayer.All)
                if (pawn && pawn.IsSpawned &&
                    Vector3.ProjectOnPlane(pawn.transform.position - spot, Vector3.up).sqrMagnitude < .55f * .55f)
                {
                    spot += outward * .7f;
                    break;
                }
            if (Physics.Raycast(spot + Vector3.up * .6f, Vector3.down, out var floor, 2.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                spot = floor.point;
            RemoveBody();
            var made = new GameObject("Ikuko (hunt)") { layer = 2 };   // Ignore Raycast: the explorers' aim goes through her
            made.transform.SetPositionAndRotation(spot + Vector3.up * .05f, Quaternion.LookRotation(outward));
            body = made.AddComponent<CharacterController>();
            body.height = session.Config.huntHeight;
            body.radius = BodyRadius;
            body.center = Vector3.up * (session.Config.huntHeight * .5f);
            body.stepOffset = .15f;
            body.skinWidth = .03f;
            body.minMoveDistance = 0f;
            yaw = made.transform.eulerAngles.y;
            move = Vector2.zero;
            vertical = 0f;
            knockLeft = 0f;
            pounceLeft = 0f;
            ForgetHerInput();
            velocity = Vector3.zero;
            lastPosition = made.transform.position;
            gait = UnityEngine.Random.value < .5f ? HuntGait.Upright : HuntGait.AllFours;
            since = session.ServerNow;
            Send();
        }

        // The shot tool's pounce (her player's comes with the input, TakeHerInput): at once, the way she faces.
        internal void Grab()
        {
            if (!Server || !body || session.MatchOver) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (rules.Phase != HuntPhase.Hunting || rules.Staggered || rules.ClawRecovering || pounceLeft > 0f) return;
            Pounce(yaw);
        }

        // Her pounce (the user, 2026-12-05: “重做郁子的抓人，太难抓了”): straight ahead, the way she faces as she
        // springs, GameConfig.pounceDistance over pounceSeconds; whoever is already within reach is caught at once.
        // Every screen sees it start (Pounces); a pounce that caught nobody is a whiff at its end (Step).
        private void Pounce(float facing)
        {
            yaw = Mathf.Repeat(facing, 360f);
            body.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            pounceDirection = body.transform.forward;
            pounceLeft = session.Config.pounceSeconds;
            pounces++;
            if (Catch()) pounceLeft = 0f;
        }

        // The nearest explorer within reach of her (GameConfig.grabRange), not behind her and not behind a wall.
        // True: caught, and she holds them now.
        private bool Catch()
        {
            var rules = session.Rules;
            if (rules.Phase != HuntPhase.Hunting) return false;
            Vector3 at = body.transform.position, forward = body.transform.forward;
            NetworkPlayer caught = null;
            float nearest = session.Config.grabRange;
            // Every explorer's pawn: one whose connection is lost stands there and is caught like anyone
            // (the user, 2026-12-04: “掉线中途重连加入”; otherwise pulling the plug would be the way out of a hunt).
            foreach (var pawn in NetworkPlayer.All)
            {
                if (!pawn || !pawn.CanBeGrabbed) continue;
                var to = pawn.transform.position - at;
                float rise = Mathf.Abs(to.y);
                to.y = 0f;
                float distance = to.magnitude;
                if (distance > nearest || rise > 1f || (distance > .3f && Vector3.Angle(forward, to) > 90f)) continue;
                if (Physics.Linecast(at + Vector3.up * .8f, pawn.transform.position + Vector3.up * .8f, out var hit,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && !hit.collider.transform.IsChildOf(pawn.transform)) continue;
                caught = pawn;
                nearest = distance;
            }
            if (!caught || !rules.Grab(ghostId, checked((int)caught.MatchId))) return false;
            var toward = Vector3.ProjectOnPlane(caught.transform.position - at, Vector3.up);
            if (toward.sqrMagnitude > 1e-4f)
            {
                yaw = Quaternion.LookRotation(toward).eulerAngles.y;
                body.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
            grabbedAt = session.ServerNow;
            caught.SeizedByHer(at + body.transform.forward * KneelDistance);
            Send();
            return true;
        }

        // By her own choice: into the nearest free container within reach. False: none there. She no longer vanishes
        // where she stands: she runs the last steps to it and climbs in like at the end of any hunt (HuntView.Return.cs;
        // 【建议】, the user's rule of 2026-12-04 was for the hunt that runs out of energy).
        internal bool Return()
        {
            if (!Server || !body || session.MatchOver) return false;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            int target = NearestBox(false);
            if (target < 0 || !rules.BeginReturn(ghostId)) return false;
            BeginReturn(target);
            Send();
            return true;
        }

        // E on a door she looks at (the user, 2026-12-03: "加上开关门"): it opens or shuts as it does for an explorer
        // (NetworkPlayer.UseDoorRpc), and never shuts on somebody standing in it. A locked one only rattles: she has
        // no keys. A door she moves is not a noise she feeds on (no LocalSession.Hear). False: nothing happened.
        internal bool UseDoor(int id)
        {
            if (!Server || !body || session.MatchOver || id < 0 || id >= session.Doors.Length) return false;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (rules.Phase != HuntPhase.Hunting || rules.Staggered) return false;
            var door = session.Doors[id];
            float reach = session.Config.SearchReach + DoorSlack;
            var eye = body.transform.position + Vector3.up * session.Config.huntEyeHeight;
            if (door.IsMoving || door.WorldOpening.SqrDistance(eye) > reach * reach) return false;
            if (door.Locked) door.Rattle();
            else
            {
                if (door.IsOpen)
                {
                    if (door.WorldClosedVolume.Intersects(body.bounds)) return false;
                    foreach (var pawn in NetworkPlayer.All)
                        if (pawn && pawn.IsSpawned && pawn.TryGetComponent<CharacterController>(out var character) &&
                            door.WorldClosedVolume.Intersects(character.bounds)) return false;
                }
                door.IsOpen = !door.IsOpen;
            }
            if (hider) hider.DoorChanged(id, door.IsOpen);
            return true;
        }

        // Her player aims from where its own screen shows her, a little behind or ahead of the server's body.
        private const float DoorSlack = .5f;

        // The nearest container nobody is at; `anywhere`: however far, and if every one is being handled, the nearest
        // of them all (whoever is at it is pushed off, MatchRules.ReturnTo).
        private int NearestBox(bool anywhere)
        {
            var from = body.transform.position + Vector3.up * .5f;
            int best = -1, fallback = -1;
            float nearest = float.PositiveInfinity, nearestOfAll = float.PositiveInfinity;
            float reach = session.Config.returnRange;
            for (int i = 0; i < session.Containers.Length; i++)
            {
                var hull = session.Containers[i].GetComponentInChildren<Collider>();
                if (!hull) continue;
                float distance = Mathf.Sqrt(hull.bounds.SqrDistance(from));
                if (distance < nearestOfAll) { nearestOfAll = distance; fallback = i; }
                if ((!anywhere && distance > reach) || !session.Rules.CanHideIn(i) || distance >= nearest) continue;
                nearest = distance;
                best = i;
            }
            return best >= 0 || !anywhere ? best : fallback;
        }

        // `force`: whoever is handling the container is pushed off it (their pawn is told, LocalSession.PushOff).
        private bool PutBack(int target, bool force)
        {
            if (target < 0 || target >= session.Containers.Length || MatchRules.IsCorpse(target)) return false;
            if (force && !session.Rules.CanHideIn(target)) session.PushOff(target);
            if (!session.Rules.ReturnTo(ghostId, target, force)) return false;
            box = target;
            RemoveBody();
            EndReturn();
            if (hider) hider.PutIn(target);
            Send();
            return true;
        }

        // A talisman stuck on her, or the held one's charm (rework section 3): whoever she holds is free, she is thrown
        // back and dazed. `talisman`: a talisman did it, by hand or by the held one's row of keys, which ends the hunt
        // (the user, 2026-12-10; the rule is MatchRules.Repel): she is then walked back (Returning) once the daze is over.
        // False: she is not out.
        internal bool Repel(bool talisman = false)
        {
            if (!Server || !body) return false;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (rules.Phase != HuntPhase.Hunting && rules.Phase != HuntPhase.Holding && rules.Phase != HuntPhase.Returning) return false;
            rules.Repel(talisman);
            repels++;
            knock = -body.transform.forward * (session.Config.knockbackDistance / KnockSeconds);
            knockLeft = KnockSeconds;
            Send();
            return true;
        }

        // Miho's camera caught her (the user, 2026-12-06): the hunt is over, whoever she holds is free, and she is
        // walked back like after any hunt (MatchRules.EndHuntByPhoto). False: there was no hunt to end.
        internal bool EndByPhoto()
        {
            if (!Server || !body) return false;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (rules.EndHuntByPhoto() < -1) return false;
            Send();
            return true;
        }

        // A weapon hit her (rework 2.6). False: out of reach (she hides) or already down. The last of her health ends
        // the match where she stands.
        internal bool Strike(int byExplorer, double amount)
        {
            if (!Server) return false;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (!rules.Damage(byExplorer, amount)) return false;
            hits++;
            if (rules.Phase == HuntPhase.Dead && body)
            {
                Fell = body.transform.position;
                FellYaw = body.transform.eulerAngles.y;
            }
            Send();
            if (rules.Phase == HuntPhase.Dead) session.CheckEnding(byExplorer);
            return true;
        }

        private void RemoveBody()
        {
            if (body) Destroy(body.gameObject);
            body = null;
            velocity = Vector3.zero;
        }

        // `reliable`: false only for the snapshot of every other step (FixedUpdate): one lost is soon followed by the
        // next. Everything that happens once goes reliably.
        private void Send(bool reliable = true)
        {
            if (!Server) return;
            var rules = session.Rules;
            var next = new Snapshot
            {
                Ack = herAck, Vertical = vertical, SpeedFactor = (float)rules.HuntSpeedFactor, Pounces = pounces, Seq = ++sent,
                Phase = rules.Phase, Gait = gait, Position = body ? body.transform.position : lastPosition, Velocity = velocity,
                Yaw = body ? body.transform.eulerAngles.y : yaw, Held = rules.Held, GrabbedAt = grabbedAt, Since = since,
                Box = rules.Phase == HuntPhase.Hidden ? -1 : box, Whiffs = whiffs, Repels = repels, Executions = executions, Hits = hits,
                Final = rules.FinalHunt, EnterAt = rules.Phase == HuntPhase.Returning ? enterAt : 0, Health = (float)rules.GhostHealth,
                Seeing = seeing && body && rules.Phase == HuntPhase.Hunting,
                Claws = claws, ClawHits = clawHits,
            };
            Apply(next);
            using (var writer = new FastBufferWriter(128, Allocator.Temp))
            {
                writer.WriteValueSafe((byte)next.Phase);
                writer.WriteValueSafe((byte)next.Gait);
                writer.WriteValueSafe(next.Position);
                writer.WriteValueSafe(next.Velocity);
                writer.WriteValueSafe(next.Yaw);
                writer.WriteValueSafe(next.Held);
                writer.WriteValueSafe(next.GrabbedAt);
                writer.WriteValueSafe(next.Since);
                writer.WriteValueSafe(next.Box);
                writer.WriteValueSafe(next.Whiffs);
                writer.WriteValueSafe(next.Repels);
                writer.WriteValueSafe(next.Executions);
                writer.WriteValueSafe(next.Hits);
                writer.WriteValueSafe(next.Final);
                writer.WriteValueSafe(next.EnterAt);
                writer.WriteValueSafe(next.Health);
                writer.WriteValueSafe(next.Ack);
                writer.WriteValueSafe(next.Vertical);
                writer.WriteValueSafe(next.SpeedFactor);
                writer.WriteValueSafe(next.Pounces);
                writer.WriteValueSafe(next.Seq);
                writer.WriteValueSafe(next.Seeing);
                writer.WriteValueSafe(next.Claws);
                writer.WriteValueSafe(next.ClawHits);
                var delivery = reliable ? NetworkDelivery.ReliableSequenced : NetworkDelivery.UnreliableSequenced;
                foreach (ulong client in manager.ConnectedClientsIds)
                    if (client != manager.LocalClientId)
                        manager.CustomMessagingManager.SendNamedMessage(Message, client, writer, delivery);
            }
        }

        internal void Receive(ulong sender, FastBufferReader reader)
        {
            if (!manager || manager.IsServer) return;
            try
            {
                var next = new Snapshot();
                reader.ReadValueSafe(out byte phase);
                reader.ReadValueSafe(out byte walk);
                reader.ReadValueSafe(out next.Position);
                reader.ReadValueSafe(out next.Velocity);
                reader.ReadValueSafe(out next.Yaw);
                reader.ReadValueSafe(out next.Held);
                reader.ReadValueSafe(out next.GrabbedAt);
                reader.ReadValueSafe(out next.Since);
                reader.ReadValueSafe(out next.Box);
                reader.ReadValueSafe(out next.Whiffs);
                reader.ReadValueSafe(out next.Repels);
                reader.ReadValueSafe(out next.Executions);
                reader.ReadValueSafe(out next.Hits);
                reader.ReadValueSafe(out next.Final);
                reader.ReadValueSafe(out next.EnterAt);
                reader.ReadValueSafe(out next.Health);
                reader.ReadValueSafe(out next.Ack);
                reader.ReadValueSafe(out next.Vertical);
                reader.ReadValueSafe(out next.SpeedFactor);
                reader.ReadValueSafe(out next.Pounces);
                reader.ReadValueSafe(out next.Seq);
                reader.ReadValueSafe(out next.Seeing);
                reader.ReadValueSafe(out next.Claws);
                reader.ReadValueSafe(out next.ClawHits);
                next.Phase = (HuntPhase)phase;
                next.Gait = (HuntGait)walk;
                Apply(next);
            }
            catch (OverflowException) { }
        }

        // ------------------------------------------------------------------ every screen

        private HakoOnnaHunter her;
        private HakoOnnaGhost bursting;
        private HuntAtmosphere atmosphere;
        private ExplorerExecution execution;
        private NetworkPlayer heldPawn;
        private Vector3 shownPosition;
        private float shownYaw, vanish, fallFor;
        private bool pendingWhiff, pendingRepel, pendingExecution, pendingHit, pendingPounce, pendingClaw, pendingClawHit, executing, blacked, emerging, openedBox, mine;
        private AudioSource feet, strain;
        private float strideLeft;
        private bool leftFoot;
        private int emergeBox = -1, lastCry = -1;
        // Seconds into her climb back in (-1: not climbing), for her own camera (NetworkHider.ClimbCamera).
        private float climbShown = -1f;
        private bool raged, sawShown;
        private float nextCryAt, cryEndsAt;

        private void Apply(Snapshot next)
        {
            // An unreliable one overtaken by a newer one (a match started over counts from 0 again: far older is new).
            if (hasState && (int)(next.Seq - state.Seq) < 0 && (int)(state.Seq - next.Seq) < 100000) return;
            if (hasState)
            {
                pendingPounce |= next.Pounces != state.Pounces;
                if (next.Repels != state.Repels) HerThrownBack();
                pendingWhiff |= next.Whiffs != state.Whiffs;
                pendingRepel |= next.Repels != state.Repels;
                pendingExecution |= next.Executions != state.Executions;
                pendingHit |= next.Hits != state.Hits;
                pendingClaw |= next.Claws != state.Claws;
                pendingClawHit |= next.ClawHits != state.ClawHits;
            }
            // A new hunt starts where she comes out, not where the last one ended.
            if (next.Phase != HuntPhase.Hidden && (!hasState || state.Phase == HuntPhase.Hidden))
            {
                shownPosition = next.Position;
                shownYaw = next.Yaw;
            }
            state = next;
            hasState = true;
            stateAt = Time.unscaledTime;
            ReconcileHer(next.Ack, next.Position, next.Vertical);
        }

        private NetworkHider MyHider()
        {
            var pawn = manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            return pawn && pawn.TryGetComponent<NetworkHider>(out var mineHider) ? mineHider : null;
        }

        private void Update()
        {
            if (!session || !manager) return;
            if (!manager.IsListening)
            {
                if (hasState || her) Clear();
                return;
            }
            if (Application.isBatchMode) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            DevKeys();
#endif
            var own = MyHider();
            mine = own;
            if (pendingHit)
            {
                pendingHit = false;
                Sound("Hunt_Hit", null, shownPosition + Vector3.up * .8f, YelpNear, YelpFar);
            }
            if (own) own.ShowHunt(hasState && state.Phase != HuntPhase.Hidden);
            bool live = hasState && state.Phase != HuntPhase.Hidden && !session.MatchOver;
            SetAtmosphere(live && state.Phase != HuntPhase.Dead);
            if (!live)
            {
                // Beaten down as the match ends: she goes on falling until the ending's picture has gone to black.
                if (her && session.MatchOver && hasState && state.Phase == HuntPhase.Dead && (fallFor += Time.unscaledDeltaTime) < .6f)
                {
                    if (her.Action != HuntClip.Death)
                    {
                        DropHold(false);
                        her.Die();
                    }
                    return;
                }
                Withdraw();
                return;
            }
            fallFor = 0f;
            vanish = 0f;
            Scream();
            float emerged = (float)(session.ServerNow - state.Since);
            if (state.Phase == HuntPhase.Emerging) Emerge(emerged);
            else EndEmerge();
            // The end of her way back: she climbs into the container (HuntView.Return.cs).
            bool climbs = state.Phase == HuntPhase.Returning && state.EnterAt > 0;
            float climbed = climbs ? (float)(session.ServerNow - state.EnterAt) : 0f;
            if (climbs) ClimbIn(climbed);
            else EndClimb();
            climbShown = climbs ? climbed : -1f;
            if (!her)
            {
                if (state.Phase == HuntPhase.Emerging && emerged < AppearAt) return;
                her = HakoOnnaHunter.Spawn();
                her.Gait = HuntGait.AllFours;
                her.Pose(HuntClip.Crouch, 0f);
                if (mine) her.SetShadowOnly(true);
                shownPosition = state.Position;
                shownYaw = state.Yaw;
                if (state.Phase == HuntPhase.Emerging) Sound("Hunt_Emerge", null, shownPosition + Vector3.up * .3f, YelpNear, FoleyFar + 4f);
            }
            float dt = Time.deltaTime;
            EaseHer();
            if (PredictingHer)
            {
                // Her own screen: where her own steps have taken her (HuntView.Predict.cs).
                shownPosition = PredictedFeet;
                shownYaw = PredictedYaw;
            }
            else
            {
                var target = state.Position + state.Velocity * Mathf.Min(Time.unscaledTime - stateAt, .12f);
                shownPosition = (target - shownPosition).sqrMagnitude > 9f ? target : Vector3.Lerp(shownPosition, target, 1f - Mathf.Exp(-16f * dt));
                shownYaw = Mathf.LerpAngle(shownYaw, state.Yaw, 1f - Mathf.Exp(-14f * dt));
            }
            her.transform.SetPositionAndRotation(shownPosition, Quaternion.Euler(0f, shownYaw, 0f));
            her.Alpha = state.Phase == HuntPhase.Emerging ? Mathf.Clamp01((emerged - AppearAt) / AppearSeconds) :
                climbs ? 1f - Mathf.Clamp01(climbed / ClimbFadeSeconds) : 1f;
            // She comes out crouching, then takes this hunt's gait; she goes back in crouching.
            her.Gait = state.Phase == HuntPhase.Emerging || climbs ? HuntGait.AllFours : state.Gait;
            // On her way back she runs as in the hunt (the same gait, the same strides).
            her.Speed = state.Phase == HuntPhase.Hunting || (state.Phase == HuntPhase.Returning && !climbs) ? state.Velocity.magnitude : 0f;
            Steps(dt);
            if (pendingPounce)
            {
                // She springs: the reach and its rush of air.
                pendingPounce = false;
                her.Grab();
                Sound("Hunt_Whiff", her.transform, Vector3.up * .8f, FoleyNear, FoleyFar);
            }
            // Her claw (HuntView.Claw.cs): 【占位】 sounds until its own; no animation yet.
            if (pendingClaw)
            {
                pendingClaw = false;
                Sound("Hunt_Whiff", her.transform, Vector3.up * 1.1f, FoleyNear, FoleyFar, .55f);
            }
            if (pendingClawHit)
            {
                pendingClawHit = false;
                Sound("Weapon_HitBlade", her.transform, Vector3.up * 1.1f + Vector3.forward * .8f, FoleyNear, FoleyFar);
            }
            if (pendingWhiff)
            {
                // The pounce caught nobody: she lands on empty air.
                pendingWhiff = false;
                Sound("Hunt_Miss", her.transform, Vector3.up * .3f, FoleyNear, FoleyFar);
            }
            if (pendingRepel)
            {
                pendingRepel = false;
                DropHold(false);
                her.Knockback();
                Sound("Hunt_Knockback", her.transform, Vector3.up * .8f, YelpNear, YelpFar);
            }
            if (state.Phase == HuntPhase.Dead && her.Action != HuntClip.Death)
            {
                DropHold(false);
                her.Die();
            }
        }

        // The final hunt (rework 2.2): one scream of rage the moment the fire is lit, as loud everywhere in the house
        // but from where she is, then a cry from her every four to seven seconds, never the same one twice running.
        // In any hunt, while she sees a living explorer (Seeing): the same cries one after another, a breath between,
        // the first at once (SeeRange above).
        private void Scream()
        {
            if (state.Phase == HuntPhase.Dead) return;
            if (state.Final && !raged)
            {
                raged = true;
                var rage = Resources.Load<AudioClip>("Foley/FinalHunt_Rage");
                Voice(rage, null, shownPosition + Vector3.up, 500f, 600f);
                cryEndsAt = Time.time + (rage ? rage.length : 4.8f);
                nextCryAt = cryEndsAt + UnityEngine.Random.Range(1f, 3f);
                return;
            }
            bool sees = state.Seeing && state.Phase == HuntPhase.Hunting;
            if (sees && !sawShown) nextCryAt = Mathf.Min(nextCryAt, Mathf.Max(Time.time, cryEndsAt));
            sawShown = sees;
            if (!her || (!state.Final && !sees) || Time.time < nextCryAt) return;
            int cry = UnityEngine.Random.Range(0, 3);
            if (cry == lastCry) cry = (cry + 1) % 3;
            lastCry = cry;
            var clip = Resources.Load<AudioClip>("Foley/FinalHunt_Cry_" + "ABC"[cry]);
            Voice(clip, her.transform, Vector3.up * .9f, CryNear, CryFar);
            cryEndsAt = Time.time + (clip ? clip.length : 2f);
            nextCryAt = sees ? cryEndsAt + UnityEngine.Random.Range(SeenGapMin, SeenGapMax) : Time.time + UnityEngine.Random.Range(4f, 7f);
        }

        // One of the hunt's own sounds (Foley/<name>), on `on` at `at` or, without it, at the point `at`.
        private static AudioSource Sound(string name, Transform on, Vector3 at, float near, float far, float volume = 1f) =>
            Voice(Resources.Load<AudioClip>("Foley/" + name), on, at, near, far, volume);

        // Her feet: the house's own footsteps for the floor she is on, bare and a little lighter than a grown-up in
        // shoes (she is their height now, HakoOnnaHunter.Stature), more of them on all fours.
        private void Steps(float dt)
        {
            if ((state.Phase != HuntPhase.Hunting && state.Phase != HuntPhase.Returning) || her.Speed < 1f || session.Foley == null)
            {
                strideLeft = 0f;
                return;
            }
            strideLeft -= her.Speed * dt;
            if (strideLeft > 0f) return;
            bool crawling = state.Gait == HuntGait.AllFours;
            strideLeft += crawling ? CrawlStride : RunStride;
            leftFoot = !leftFoot;
            var clip = session.Foley.Step(session.Foley.SurfaceAt(shownPosition), leftFoot);
            if (!clip) return;
            if (!feet)
            {
                feet = HouseFoley.Source(her.gameObject, 1f);
                feet.maxDistance = StepFar;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (TestLogSounds && leftFoot) Debug.Log("[Hunt sound] step " + clip.name + (crawling ? " (all fours)" : " (upright)"));
#endif
            feet.pitch = (crawling ? 1.05f : 1.15f) + UnityEngine.Random.Range(-.06f, .06f);
            feet.PlayOneShot(clip, crawling ? .55f : .75f);
        }

        private static AudioSource Voice(AudioClip clip, Transform on, Vector3 at, float near, float far, float volume = 1f)
        {
            if (!clip) return null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (TestLogSounds) Debug.Log("[Hunt sound] " + clip.name);
#endif
            var made = new GameObject("Ikuko's voice");
            if (on)
            {
                made.transform.SetParent(on, false);
                made.transform.localPosition = at;
            }
            else made.transform.position = at;
            var source = made.AddComponent<AudioSource>();
            source.clip = clip;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = near;
            source.maxDistance = far;
            source.volume = volume;
            source.Play();
            Destroy(made, clip.length + .2f);
            return source;
        }

        // She is back in a container (or the match is over): she fades where she stood.
        private void Withdraw()
        {
            EndEmerge();
            EndClimb();
            DropHold(false);
            pendingWhiff = pendingRepel = pendingExecution = pendingPounce = pendingClaw = pendingClawHit = false;
            sawShown = false;   // her next hunt's first sight of someone sets her off again (Scream)
            if (!her) return;
            vanish += Time.deltaTime;
            her.Speed = 0f;
            // From what she shows of herself now: after the climb into a container she is gone already.
            her.Alpha = Mathf.Min(her.Alpha, 1f - vanish / VanishSeconds);
            if (vanish < VanishSeconds && !session.MatchOver) return;
            Destroy(her.gameObject);
            her = null;
        }

        // The first moment: the container flies open and she bursts out of it (the approved lunge of the opening
        // kill), then she is on the floor in front of it. Not on her own screen (its view is inside the container),
        // not from a padlocked container and not from the drawers of a chest: there she only appears in front.
        private void Emerge(float t)
        {
            if (!emerging)
            {
                emerging = true;
                emergeBox = state.Box;
                openedBox = false;
                if (!mine && emergeBox >= 0 && emergeBox < session.Containers.Length && t < LungeSeconds)
                {
                    var visual = session.Containers[emergeBox];
                    if (!visual.IsLocked && HakoOnnaGhost.KindIndex(visual.transform) >= 0 &&
                        HakoOnnaGhost.Kinds[HakoOnnaGhost.KindIndex(visual.transform)] != "Tansu")
                    {
                        openedBox = !visual.IsOpen;
                        visual.IsOpen = true;
                        bursting = HakoOnnaGhost.Spawn(visual);
                    }
                }
            }
            if (bursting)
            {
                bursting.Lunge = Mathf.Clamp01(t / LungeSeconds);
                if (t >= LungeSeconds)
                {
                    Destroy(bursting.gameObject);
                    bursting = null;
                }
            }
            if (openedBox && t >= ShutAt) ShutEmergeBox();
        }

        private void EndEmerge()
        {
            if (bursting) Destroy(bursting.gameObject);
            bursting = null;
            if (openedBox) ShutEmergeBox();
            emerging = false;
        }

        // Shut again, unless someone is searching it and has it open.
        private void ShutEmergeBox()
        {
            openedBox = false;
            if (!session || emergeBox < 0 || emergeBox >= session.Containers.Length) return;
            foreach (var spawned in manager.SpawnManager.SpawnedObjectsList)
                if (spawned.TryGetComponent<NetworkPlayer>(out var pawn) && pawn.OpenBox == emergeBox) return;
            session.Containers[emergeBox].IsOpen = false;
        }

        private void LateUpdate()
        {
            if (!session || !manager || !manager.IsListening)
            {
                DropHold(false);
                DropOwnArms();
                return;
            }
            if (her) PoseHold();
            else DropHold(false);
            ShowCaught();   // the others' screens: both through the walls, and the notice (HuntView.Caught.cs)
            if (!mine || !hasState || state.Phase == HuntPhase.Hidden || session.MatchOver)
            {
                DropOwnArms();
                return;
            }
            var own = MyHider();
            if (own) own.HuntCamera(shownPosition, shownYaw, heldPawn && her ? her.transform.TransformPoint(HakoOnnaHunter.VictimEyes) : (Vector3?)null,
                climbShown >= 0f ? state.Box : -1, climbShown);
            PoseOwnArms(own, climbShown >= 0f);   // her arms on her own screen (HuntView.FirstPerson.cs)
        }

        // Whoever she holds, on their knees in front of her, and the view of the one it is happening to.
        private void PoseHold()
        {
            // The neck broke on the server: the body stays where it was killed.
            if (pendingExecution)
            {
                pendingExecution = false;
                DropHold(true);
            }
            long held = state.Phase == HuntPhase.Holding ? state.Held : -1;
            if (heldPawn && (held < 0 || heldPawn.MatchId != (ulong)held || !heldPawn.IsSpawned)) DropHold(false);
            if (held >= 0 && !heldPawn)
            {
                heldPawn = session.PawnOf(held);
                if (heldPawn)
                {
                    // The owner's first-person model is only arms: the whole body there is the one that casts the shadow.
                    var model = heldPawn.IsOwner && heldPawn.BodyShadow ? heldPawn.BodyShadow : heldPawn.Visual;
                    execution = model ? new ExplorerExecution(model, her) : null;
                    executing = blacked = false;
                    heldPawn.BeginHeld(her.Face);
                    // Her hands on their head, their knees on the floor, and the strain of it until the neck goes.
                    var between = Vector3.forward * .3f + Vector3.up * .8f;
                    Sound("Hunt_Grab", her.transform, between, FoleyNear, FoleyFar);
                    strain = Sound("Hunt_Hold", her.transform, between, FoleyNear, FoleyFar, .8f);
                    if (strain) strain.time = Mathf.Clamp((float)(session.ServerNow - state.GrabbedAt), 0f, strain.clip.length - .05f);
                }
            }
            if (heldPawn)
            {
                // The last of the six seconds is the execution itself: the neck is wrung just as the rules take them.
                float h = (float)(session.ServerNow - state.GrabbedAt);
                float executeAt = (float)settings.ExecuteSeconds - HakoOnnaHunter.WringEnd;
                if (h < executeAt && !executing) her.Hold(h / executeAt);
                else if (!executing)
                {
                    executing = true;
                    her.Execute();
                    // Her mouth comes down on them: the scream of the opening kill, in their face.
                    Sound("HiderShriek", her.transform, Vector3.up * .95f + Vector3.forward * .1f, YelpNear, YelpFar);
                }
                float wring = executing ? Mathf.InverseLerp(HakoOnnaHunter.WringStart, HakoOnnaHunter.WringEnd, h - executeAt) : 0f;
                execution?.Apply(h / SettleSeconds, wring, Time.time);
                if (heldPawn.IsOwner)
                {
                    var eye = her.transform.TransformPoint(HakoOnnaHunter.VictimEyes);
                    var at = her.Mouth ? her.Mouth.position : her.Face.position;
                    heldPawn.HeldCamera(eye, Quaternion.LookRotation(at - eye, Vector3.up), h / SettleSeconds);
                    if (wring >= 1f && !blacked)
                    {
                        blacked = true;
                        heldPawn.BlackOut(3f);
                    }
                }
            }
        }

        // `killed`: the execution ran its course and the body is left lying; otherwise the explorer is free again
        // (a talisman, she was beaten down, they left the match).
        private void DropHold(bool killed)
        {
            if (execution != null)
            {
                if (killed) execution.Leave();
                else execution.End();
            }
            if (killed && her)
            {
                var neck = her.transform.TransformPoint(HakoOnnaHunter.VictimHead);
                Sound("Hunt_NeckSnap", null, neck, FoleyNear, FoleyFar);
                Sound("Hunt_BodyFall", null, neck - Vector3.up * .5f, FoleyNear, FoleyFar);
            }
            if (strain) Destroy(strain.gameObject);
            strain = null;
            execution = null;
            if (heldPawn)
            {
                if (killed) heldPawn.DieHeld();
                else heldPawn.EndHeld();
            }
            heldPawn = null;
            if (!killed && her && (her.Action == HuntClip.Hold || her.Action == HuntClip.Execute)) her.Release();
            executing = blacked = false;
        }

        private void SetAtmosphere(bool on)
        {
            if (!atmosphere)
            {
                if (!on) return;
                atmosphere = FindFirstObjectByType<HuntAtmosphere>();
                if (!atmosphere) return;
            }
            if (atmosphere.IsHunting != on) atmosphere.SetHunt(on);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Until the talismans and the weapons are in: on the host, F9 is a talisman stuck on her, F10 a blow of 100 from
        // the host's own explorer, F11 fills her energy.
        // The shot tool (HuntShots): it steers her instead of her player's keys, picks the gait, sets her down
        // somewhere, and may keep the match from ending on an execution.
        internal bool TestDriven, TestKeepMatch;
        internal static bool TestLogSounds;
        internal void TestSteer(Vector2 direction, float facing) => Steer(direction, facing);
        internal void TestGait(HuntGait chosen)
        {
            gait = chosen;
            Send();
        }
        internal void TestPlace(Vector3 at, float facing)
        {
            if (!body) return;
            body.enabled = false;
            body.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, facing, 0f));
            body.enabled = true;
            yaw = facing;
            Send();
        }

        private void DevKeys()
        {
            if (!Server) return;
            var keys = UnityEngine.InputSystem.Keyboard.current;
            if (keys == null) return;
            if (keys.f9Key.wasPressedThisFrame) Repel(true);
            if (keys.f10Key.wasPressedThisFrame) Strike(checked((int)manager.LocalClientId), 100);
            if (keys.f11Key.wasPressedThisFrame) session.Rules.GainEnergy(100);
        }
#endif
    }
}
