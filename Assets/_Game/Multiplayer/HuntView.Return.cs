using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Her way back into a container at the end of a hunt (the user, 2026-12-04: “处决时能量耗尽完成处决再回最近的容器，
    // 自动跑到步行距离最近的目标容器然后才缩到箱子里，玩家可以看到”). The rules say when (MatchRules.Hunt.cs,
    // HuntPhase.Returning: her energy ran out, a talisman ended the hunt (since 2026-12-10 any talisman, also one the
    // held spent to break free), or she chose to go).
    //
    // Server: from then on the body is the server's, not her player's. It runs at hunt speed along the house's walking
    // routes (HouseNav, the explorers' maps use the same mesh) to the free container that is nearest on foot, opens
    // the shut doors on the way as it comes to them (a locked one is never on the way), stands at the container and
    // climbs in; only then is she hidden again (MatchRules.ReturnTo, the usual cooldown). Weapons, traps and talismans
    // still reach her; a talisman stops her for its daze and she goes on.
    // The match must never hang on this: with no route at all, no progress for returnStallSeconds, or the whole thing
    // taking longer than returnMaxSeconds, she is put straight into the nearest container as she used to be.
    //
    // Every screen: she is the same body as in the hunt, so her run and her strides are the hunt's. The climb in is the
    // coming out played backwards with what the art already has: she crouches and fades at the container while it opens,
    // the model that hides in it draws back in from its lunge, and the container shuts on her (its own two sounds).
    internal sealed partial class HuntView
    {
        // On the way: a corner counts as passed and the container as reached this close; a shut door is opened from
        // this far ahead; the route is looked for again this often (she may have been thrown off it).
        private const float CornerRange = .3f, ArriveRange = .4f, DoorAhead = 2f, ReplanSeconds = 1f, StallStep = .35f, TurnRate = 720f;
        // The climb in, on every screen: she fades over this long, the hiding model shows from ClimbDrawAt and draws
        // back over LungeSeconds, the container shuts at ClimbShutAt (GameConfig.returnClimbSeconds ends it: 1.2 s).
        private const float ClimbFadeSeconds = .45f, ClimbDrawAt = .3f, ClimbShutAt = 1f;

        // ------------------------------------------------------------------ server

        private readonly List<Vector3> way = new List<Vector3>(), tryWay = new List<Vector3>();
        private readonly List<(float far, int box)> nearBoxes = new List<(float, int)>();
        private bool returning, returnChosen;
        private int returnBox = -1, wayAt;
        private float returnFor, stalledFor, replanIn, navAskedAt;
        private Vector3 stallFrom;
        private double enterAt;

        // The walking mesh is built in the background the first time someone asks for it. The explorers' maps do on
        // their screens; a dedicated server has no screen, so the hunt asks here, long before the first hunt can end.
        private void WarmUpNav()
        {
            if (Time.unscaledTime < navAskedAt) return;
            navAskedAt = Time.unscaledTime + 2f;
            _ = session.Nav;
        }

        // Where an explorer stands to open the container: on the floor in front of it.
        private Vector3 StandAt(int id)
        {
            var visual = session.Containers[id];
            var marker = visual.transform.parent ? visual.transform.parent.Find("InteractPoint") : null;
            return marker ? marker.position : visual.transform.position;
        }

        // `chosen`: the container she picked herself (E within reach); -1: the nearest on foot.
        private void BeginReturn(int chosen)
        {
            returning = true;
            returnChosen = chosen >= 0;
            enterAt = 0;
            returnFor = stalledFor = 0f;
            replanIn = ReplanSeconds;
            stallFrom = body.transform.position;
            move = Vector2.zero;
            way.Clear();
            wayAt = 0;
            returnBox = -1;
            if (chosen < 0) PickBox();
            else
            {
                returnBox = chosen;
                // No walking route to it (the mesh is not built yet): the few steps straight to it.
                if (!RouteTo(chosen, way))
                {
                    way.Clear();
                    way.Add(body.transform.position);
                    way.Add(StandAt(chosen));
                }
            }
        }

        private void EndReturn()
        {
            returning = false;
            returnBox = -1;
            enterAt = 0;
            way.Clear();
        }

        // The way on foot from where she is to the place in front of a container. False: none (through a locked door
        // only, the mesh not built, the container not on it).
        private bool RouteTo(int id, List<Vector3> corners)
        {
            var nav = session.Nav;
            var stand = StandAt(id);
            if (nav == null || !nav.Ready || !nav.Route(body.transform.position, stand, corners, out bool blocked) || blocked ||
                corners.Count == 0) return false;
            // The mesh's nearest point to a place off it may lie beyond a wall: that is no way to this container.
            var end = corners[corners.Count - 1] - stand;
            return Mathf.Abs(end.y) < 1f && new Vector2(end.x, end.z).sqrMagnitude < 1f;
        }

        // The free container nearest on foot, and the way to it (returnBox -1: none can be walked to).
        private void PickBox()
        {
            returnBox = -1;
            way.Clear();
            wayAt = 0;
            var from = body.transform.position;
            nearBoxes.Clear();
            for (int i = 0; i < session.Containers.Length; i++)
                if (session.Rules.CanHideIn(i)) nearBoxes.Add((Vector3.Distance(from, StandAt(i)), i));
            nearBoxes.Sort((a, b) => a.far.CompareTo(b.far));
            float best = float.PositiveInfinity;
            foreach (var (far, id) in nearBoxes)
            {
                // No walk is shorter than the straight line (a metre's slack for where the route ends).
                if (far - 1f >= best) break;
                if (!RouteTo(id, tryWay)) continue;
                float length = HouseNav.Length(tryWay);
                if (length >= best) continue;
                best = length;
                returnBox = id;
                way.Clear();
                way.AddRange(tryWay);
            }
        }

        // One fixed step of the way back. False: she is in a container (or could not be put in one at all).
        private bool StepReturn(MatchRules rules)
        {
            if (!returning) BeginReturn(-1);
            float dt = Time.fixedDeltaTime;
            returnFor += dt;
            var config = session.Config;
            // Thrown back by a talisman: she stands dazed, then finds her way again from where she landed (to the
            // container that is nearest from there, unless she chose one herself). Thrown off a container she was
            // climbing into, the climb is off: she walks to one again and climbs in from the start.
            if (rules.Staggered)
            {
                if (enterAt > 0)
                {
                    enterAt = 0;
                    Send();
                }
                Drive(Vector3.zero, dt);
                stallFrom = body.transform.position;
                stalledFor = 0f;
                replanIn = 0f;
                if (!returnChosen) returnBox = -1;
                return true;
            }
            if (enterAt > 0)
            {
                // Climbing in. Whoever began on this container meanwhile is pushed off it (PutBack).
                Drive(Vector3.zero, dt);
                if (session.ServerNow - enterAt < config.returnClimbSeconds) return true;
                return !(PutBack(returnBox, true) || StraightIn());
            }
            if (returnFor > config.returnMaxSeconds || stalledFor > config.returnStallSeconds) return !StraightIn();
            // Someone has begun on the container she was making for: another one.
            if (returnBox < 0 || !rules.CanHideIn(returnBox)) PickBox();
            else if ((replanIn -= dt) <= 0f)
            {
                replanIn = ReplanSeconds;
                if (RouteTo(returnBox, tryWay))
                {
                    way.Clear();
                    way.AddRange(tryWay);
                    wayAt = 0;
                }
            }
            if (returnBox < 0 || way.Count == 0) return !StraightIn();

            var at = body.transform.position;
            while (wayAt < way.Count - 1 && Within(way[wayAt] - at, CornerRange)) wayAt++;
            var to = way[wayAt] - at;
            if (wayAt == way.Count - 1 && Within(to, ArriveRange))
            {
                BeginClimb();
                return true;
            }
            to.y = 0f;
            float left = to.magnitude;
            var along = left > 1e-3f ? to / left : body.transform.forward;
            float facing = Quaternion.LookRotation(along).eulerAngles.y;
            body.transform.rotation = Quaternion.Euler(0f, Mathf.MoveTowardsAngle(body.transform.eulerAngles.y, facing, TurnRate * dt), 0f);
            OpenDoors(at, along, left);
            // At hunt speed; a trap she stepped in still slows her (HuntSpeedFactor).
            float speed = config.huntSpeed * (float)rules.HuntSpeedFactor;
            Drive(along * Mathf.Min(speed, left / dt), dt);
            if (Vector3.ProjectOnPlane(body.transform.position - stallFrom, Vector3.up).sqrMagnitude > StallStep * StallStep)
            {
                stallFrom = body.transform.position;
                stalledFor = 0f;
            }
            else stalledFor += dt;
            return true;
        }

        private static bool Within(Vector3 offset, float range) =>
            Mathf.Abs(offset.y) < .8f && new Vector2(offset.x, offset.z).sqrMagnitude < range * range;

        // The shut doors just ahead of her open as she comes to them, as if she had pulled them (UseDoor). A locked
        // one is not on her way: the route goes round it or there is none.
        private void OpenDoors(Vector3 at, Vector3 along, float left)
        {
            var chest = at + Vector3.up * .9f;
            var ahead = new Ray(chest, along);
            // Only on this stretch of the way: a door beyond the corner she turns at is not hers to open.
            float reach = Mathf.Min(DoorAhead, left + .3f);
            for (int i = 0; i < session.Doors.Length; i++)
            {
                var door = session.Doors[i];
                if (!door || door.IsOpen || door.Locked || door.IsMoving) continue;
                var opening = door.WorldOpening;
                opening.Expand(.3f);
                if (!opening.Contains(chest) && !(opening.IntersectRay(ahead, out float far) && far <= reach)) continue;
                door.IsOpen = true;
                if (hider) hider.DoorChanged(i, true);
            }
        }

        // She stands at the container and turns to it: every screen shows her climb in from now (Snapshot.EnterAt).
        private void BeginClimb()
        {
            enterAt = session.ServerNow;
            box = returnBox;
            var hull = session.Containers[returnBox].GetComponentInChildren<Collider>();
            var toward = Vector3.ProjectOnPlane((hull ? hull.bounds.center : session.Containers[returnBox].transform.position) - body.transform.position, Vector3.up);
            if (toward.sqrMagnitude > 1e-4f) body.transform.rotation = Quaternion.LookRotation(toward);
            velocity = Vector3.zero;
            Send();
        }

        // The old way (until 2026-12-04 the only one), for when the walk fails: straight into the nearest container
        // nobody is at; with every one being handled, into the nearest of them all, whoever is at it pushed off.
        // False only where no container takes her at all.
        private bool StraightIn()
        {
            if (PutBack(NearestBox(true), true)) return true;
            var from = body.transform.position;
            nearBoxes.Clear();
            for (int i = 0; i < session.Containers.Length; i++) nearBoxes.Add((Vector3.Distance(from, session.Containers[i].transform.position), i));
            nearBoxes.Sort((a, b) => a.far.CompareTo(b.far));
            foreach (var (_, id) in nearBoxes)
                if (PutBack(id, true)) return true;
            return false;
        }

        // ------------------------------------------------------------------ every screen

        private HakoOnnaGhost drawingIn;
        private bool climbing, climbOpened, climbShut;
        private int climbBox = -1;

        // The climb in, `t` seconds after she began: the coming out (Emerge) backwards. A padlocked container or a chest
        // of drawers does not open for it: there she only fades in front of it and it is heard shutting. On her own
        // screen (since 2026-12-05, the user: “返回容器要有第一人称的动画”) the lid opens and shuts as for everyone,
        // and her eyes lean over it and go down into it (NetworkHider.ClimbCamera); the hiding model is not drawn.
        private void ClimbIn(float t)
        {
            if (!climbing)
            {
                climbing = true;
                climbBox = state.Box;
                climbOpened = climbShut = false;
                if (climbBox >= 0 && climbBox < session.Containers.Length)
                {
                    var visual = session.Containers[climbBox];
                    int kind = HakoOnnaGhost.KindIndex(visual.transform);
                    if (!visual.IsLocked && kind >= 0 && HakoOnnaGhost.Kinds[kind] != "Tansu")
                    {
                        climbOpened = !visual.IsOpen;
                        visual.IsOpen = true;   // heard opening (ContainerFoley)
                    }
                }
            }
            if (climbBox < 0 || climbBox >= session.Containers.Length) return;
            if (!mine && climbOpened && !drawingIn && t >= ClimbDrawAt && t < ClimbDrawAt + LungeSeconds)
                drawingIn = HakoOnnaGhost.Spawn(session.Containers[climbBox]);
            if (drawingIn)
            {
                drawingIn.Lunge = 1f - Mathf.Clamp01((t - ClimbDrawAt) / LungeSeconds);
                if (t >= ClimbDrawAt + LungeSeconds)
                {
                    Destroy(drawingIn.gameObject);
                    drawingIn = null;
                }
            }
            if (!climbShut && t >= ClimbShutAt) ShutClimbBox();
        }

        private void EndClimb()
        {
            if (drawingIn) Destroy(drawingIn.gameObject);
            drawingIn = null;
            if (climbing && !climbShut) ShutClimbBox();
            climbing = false;
        }

        // Shut on her (its own sound), unless someone is searching it and has it open. One that never opened for her
        // is only heard.
        private void ShutClimbBox()
        {
            climbShut = true;
            if (!session || !manager || !manager.IsListening || climbBox < 0 || climbBox >= session.Containers.Length) return;
            var visual = session.Containers[climbBox];
            if (!visual) return;
            if (!climbOpened)
            {
                if (!visual.IsOpen && visual.TryGetComponent<ContainerFoley>(out var foley)) foley.Close();
                return;
            }
            climbOpened = false;
            foreach (var spawned in manager.SpawnManager.SpawnedObjectsList)
                if (spawned.TryGetComponent<NetworkPlayer>(out var pawn) && pawn.OpenBox == climbBox) return;
            visual.IsOpen = false;
        }
    }
}
