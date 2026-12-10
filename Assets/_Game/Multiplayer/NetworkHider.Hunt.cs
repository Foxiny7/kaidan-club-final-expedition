using System.Collections.Generic;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace HakoOnna.Multiplayer
{
    // Her player's side of a hunt (rework 7.17; the hunt itself: HuntView, the rules: MatchRules.Hunt.cs).
    // Hidden: the energy bar, and a held key that sends her out once she has enough. Out: an ordinary first-person
    // view at her eye height, the mouse turns her, WASD moves her, the left button pounces (since 2026-12-05; a grab
    // where she stood before), Space jumps, E takes her back into a container within reach. The server moves her
    // (HuntView); this sends the keys, one input per fixed step, and her own screen takes the same steps at once
    // (HuntView.Predict.cs).
    // In the final hunt (rework 2.2) there is no way back, no energy, and every explorer shows through the walls.
    // Since 2026-12-04 (the user, after the first playtest) the way back is walked: out of energy, after a
    // teammate's talisman freed the one she held, or on her own E at a container, the server runs her to a container
    // and she climbs in (HuntPhase.Returning, HuntView.Return.cs). Her player then only looks about: no steering, no
    // grab, no E, and a line on screen says what is happening.
    public sealed partial class NetworkHider
    {
        private const float DeadSink = 1.4f, DeadEye = .45f;

        // Only her own screen is ever told these (MatchRules.Energy).
        private readonly NetworkVariable<float> energy = new(0f, NetworkVariableReadPermission.Owner);
        private readonly NetworkVariable<double> huntReadyAt = new(0, NetworkVariableReadPermission.Owner);

        private bool hunting, placed;
        private float huntHeldFor, huntAskedAt = -10f, deadFor, cameFor;
        // Her keys as Update last read them, for the next fixed step (FixedUpdate); the running counts of jumps and
        // pounces go with every input, so one lost on the way is still seen in the next (HuntView.TakeHerInput).
        private Vector2 huntMove;
        private ushort huntCount;
        private byte huntJumps, huntPounces, huntClaws;
        private bool huntJumpQueued, huntPounceQueued, huntClawQueued;
        private Vector3 cameFrom;
        private Quaternion cameFromRotation;

        // ------------------------------------------------------------------ server

        // Every fixed update while a match runs (HuntView). Sent on when it has moved enough to show.
        internal void SyncHunt(float energyNow, double cooldownLeft)
        {
            float threshold = (float)session.Rules.Hunt.HuntThreshold;
            if (Mathf.Abs(energyNow - energy.Value) >= .5f || (energyNow >= threshold) != (energy.Value >= threshold) ||
                (energyNow <= 0f) != (energy.Value <= 0f))
                energy.Value = energyNow;
            double ready = cooldownLeft > 0 ? NetworkManager.ServerTime.Time + cooldownLeft : 0;
            if ((ready > 0) != (huntReadyAt.Value > 0) || System.Math.Abs(ready - huntReadyAt.Value) > .25)
                huntReadyAt.Value = ready;
        }

        // She is back in a container (HuntView.PutBack).
        internal void PutIn(int box) => container.Value = box;

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void StartHuntRpc() => session.Hunt.StartHunt(RulesId);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner, Delivery = RpcDelivery.Unreliable)]
        private void HuntInputRpc(ushort count, Vector2 direction, float facing, byte jumps, byte pounces, byte claws) =>
            session.Hunt.Input(count, direction, facing, jumps, pounces, claws);

        // One input per fixed step, the pace the server moves her at, and the same step on her own screen.
        private void FixedUpdate()
        {
            if (!IsSpawned || !IsOwner || !hunting || !session || !session.Hunt) return;
            bool jump = huntJumpQueued, pounce = huntPounceQueued, claw = huntClawQueued;
            huntJumpQueued = huntPounceQueued = false;
            if (jump) huntJumps++;
            if (pounce) huntPounces++;
            if (claw) huntClaws++;
            huntClawQueued = false;
            HuntInputRpc(++huntCount, huntMove, yaw, huntJumps, huntPounces, huntClaws);
            session.Hunt.PredictHer(huntCount, huntMove, yaw, jump, pounce, claw);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void HuntReturnRpc() => session.Hunt.Return();

        // The door she looks at (the user, 2026-12-03: "加上开关门"); the server judges it (HuntView.UseDoor).
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void HuntDoorRpc(int id) => session.Hunt.UseDoor(id);

        // HuntView.UseDoor: the other screens are told, as for an explorer's door (NetworkPlayer.DoorChangedRpc).
        internal void DoorChanged(int id, bool open) => HuntDoorChangedRpc(id, open);

        [Rpc(SendTo.NotServer)]
        private void HuntDoorChangedRpc(int id, bool open)
        {
            if (!session || id < 0 || id >= session.Doors.Length) return;
            var door = session.Doors[id];
            if (door.Locked) door.Rattle();
            else door.IsOpen = open;
        }

        // Her own screen: the door at the middle of her view, within an explorer's reach (-1: none).
        private int huntDoor = -1;

        private int AimedHuntDoor()
        {
            var ray = new Ray(view.position, view.forward);
            float reach = session.Config.SearchReach;
            Physics.Raycast(ray, out var hit, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            return NetworkPlayer.FindDoorAtFrame(session.Doors, ray, reach, hit);
        }

        // ------------------------------------------------------------------ her own screen

        // HuntView.FirstPerson.cs: her camera in the hunt, where her first-person arms are placed.
        internal Transform HuntLens => hunting ? view : null;

        // From HuntView, every frame: is she out of her container on this screen's latest news?
        internal void ShowHunt(bool isOut)
        {
            if (!IsOwner || sight == null || isOut == hunting) return;
            if (isOut) BeginHuntView();
            else
            {
                EndHuntView();
                if (Current >= 0) MoveView(Current, Current);
            }
        }

        private void BeginHuntView()
        {
            hunting = true;
            placed = false;
            if (blend != null) { StopCoroutine(blend); blend = null; }
            if (Mapping) ShowMap(false);
            HideExplorers(false);
            room = held = hovered = -1;
            // No container outlines and her own container drawn again: she is standing in the room.
            sight.Show(Current, -1, int.MaxValue);
            body.gameObject.SetActive(false);
            cameFrom = view.position;
            cameFromRotation = view.rotation;
            cameFor = deadFor = huntHeldFor = 0f;
            huntMove = Vector2.zero;
            huntJumpQueued = huntPounceQueued = huntClawQueued = false;
            feedback = "";
            SetCursor();
        }

        private void EndHuntView()
        {
            hunting = false;
            climbFrom = null;
            climbDark = 0f;
            ShowExplorers(false);
            if (body) body.gameObject.SetActive(true);
        }

        // Update, after the pause menu's checks. True: she is out and the keys were hers as a hunter.
        private bool UpdateHunt(Keyboard kb, Mouse mouse)
        {
            var hunt = session.Hunt;
            if (!hunt) return false;
            if (!hunting)
            {
                bool may = energy.Value >= hunt.Settings.HuntThreshold && huntReadyAt.Value <= NetworkManager.ServerTime.Time &&
                    Time.unscaledTime - huntAskedAt > 1f && !session.MatchOver;
                if (may && kb[session.Config.huntKey].isPressed)
                {
                    huntHeldFor += Time.unscaledDeltaTime;
                    if (huntHeldFor >= session.Config.huntHoldSeconds)
                    {
                        huntHeldFor = 0f;
                        huntAskedAt = Time.unscaledTime;
                        StartHuntRpc();
                    }
                }
                else huntHeldFor = 0f;
                return false;
            }
            var phase = hunt.Phase;
            bool free = phase == HuntPhase.Hunting && !session.MatchOver;
            // On her way back the mouse still looks about; the body is the server's (HuntView.Return.cs).
            if (free || phase == HuntPhase.Emerging || phase == HuntPhase.Returning)
            {
                var delta = GameSettings.Look(mouse.delta.ReadValue(), session.Config);
                yaw = Mathf.Repeat(yaw + delta.x, 360f);
                pitch = Mathf.Clamp(pitch - delta.y, -85f, 85f);
            }
            huntMove = free
                ? new Vector2((kb.dKey.isPressed ? 1 : 0) - (kb.aKey.isPressed ? 1 : 0), (kb.wKey.isPressed ? 1 : 0) - (kb.sKey.isPressed ? 1 : 0))
                : Vector2.zero;
            huntDoor = free ? AimedHuntDoor() : -1;
            if (!free) return true;
            // Taken at the next fixed step (FixedUpdate); the server judges whether she may.
            if (mouse.leftButton.wasPressedThisFrame) huntPounceQueued = true;
            // The right button: her claw (HuntView.Claw.cs, 2026-12-09).
            if (mouse.rightButton.wasPressedThisFrame) huntClawQueued = true;
            if (kb.spaceKey.wasPressedThisFrame) huntJumpQueued = true;
            // E: the door she looks at, else back into a container.
            if (kb.eKey.wasPressedThisFrame)
            {
                if (huntDoor >= 0) HuntDoorRpc(huntDoor);
                else if (!hunt.Final) HuntReturnRpc();
            }
            return true;
        }

        // From HuntView's LateUpdate while she is out: her eyes over where the server has her. `victimEyes`: the eyes
        // of the explorer she holds; the view only turns to them, it never leaves her eye height. `climbBox`, `climbed`:
        // she is climbing back into that container, this many seconds in (ClimbCamera).
        internal void HuntCamera(Vector3 feet, float bodyYaw, Vector3? victimEyes, int climbBox = -1, float climbed = 0f)
        {
            if (!IsOwner || sight == null) return;
            if (!hunting) BeginHuntView();
            if (climbBox >= 0 && climbBox < session.Containers.Length)
            {
                ClimbCamera(climbBox, climbed);
                return;
            }
            climbFrom = null;
            if (!placed)
            {
                // She comes out facing the room.
                placed = true;
                yaw = bodyYaw;
                pitch = 0f;
            }
            var hunt = session.Hunt;
            float height = session.Config.huntEyeHeight;
            if (hunt.Phase == HuntPhase.Dead)
            {
                deadFor += Time.deltaTime;
                height = Mathf.Lerp(height, DeadEye, Mathf.SmoothStep(0f, 1f, deadFor / DeadSink));
            }
            var eye = feet + Vector3.up * height;
            var facing = Quaternion.Euler(pitch, yaw, 0f);
            if (victimEyes.HasValue && (victimEyes.Value - eye).sqrMagnitude > 1e-4f)
            {
                facing = Quaternion.Slerp(view.rotation, Quaternion.LookRotation(victimEyes.Value - eye, Vector3.up), 1f - Mathf.Exp(-8f * Time.deltaTime));
                yaw = facing.eulerAngles.y;
                pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, facing.eulerAngles.x), -85f, 85f);
            }
            // Out of the container's view (or a room's) into her own eyes, over the time she takes to climb out.
            cameFor += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, cameFor / Mathf.Max(.1f, (float)hunt.Settings.EmergeSeconds * .6f));
            view.SetPositionAndRotation(Vector3.Lerp(cameFrom, eye, t), Quaternion.Slerp(cameFromRotation, facing, t));
            ShowExplorers(hunt.Final && hunt.Phase != HuntPhase.Dead && !session.MatchOver);
        }

        // The climb back in on her own screen (the user, 2026-12-05: “返回容器要有第一人称的动画”): from where her eyes
        // were, over the container's front edge looking down into it (by ClimbLean), then down into it as the dark
        // closes (ClimbDarkFrom to ClimbDarkTo of GameConfig.returnClimbSeconds' 1.2 s); the container's own view comes
        // back when the server has put her in (ShowHunt).
        private const float ClimbLean = .45f, ClimbDarkFrom = .55f, ClimbDarkTo = 1.05f;
        private Vector3? climbFrom;
        private Quaternion climbFromRotation;
        private float climbDark;

        private void ClimbCamera(int box, float t)
        {
            if (!climbFrom.HasValue)
            {
                climbFrom = view.position;
                climbFromRotation = view.rotation;
            }
            var visual = session.Containers[box];
            var hull = visual.GetComponentInChildren<Collider>();
            var inside = hull ? hull.bounds.center : visual.transform.position;
            float top = hull ? hull.bounds.max.y : inside.y + .4f;
            var marker = visual.transform.parent ? visual.transform.parent.Find("InteractPoint") : null;
            var front = marker ? marker.position : climbFrom.Value;
            // Over the front edge, a little above the top, looking down into it.
            var lean = Vector3.Lerp(front, inside, .55f);
            lean.y = Mathf.Max(top + .22f, inside.y + .35f);
            var down = inside - lean;
            var into = down.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(down, Vector3.up) : climbFromRotation;
            float a = Mathf.SmoothStep(0f, 1f, t / ClimbLean), b = Mathf.SmoothStep(0f, 1f, (t - ClimbLean) / (ClimbDarkTo - ClimbLean));
            var at = Vector3.Lerp(Vector3.Lerp(climbFrom.Value, lean, a), inside, b * .8f);
            view.SetPositionAndRotation(at, Quaternion.Slerp(climbFromRotation, into, a));
            yaw = view.eulerAngles.y;
            pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, view.eulerAngles.x), -85f, 85f);
            climbDark = Mathf.SmoothStep(0f, 1f, (t - ClimbDarkFrom) / (ClimbDarkTo - ClimbDarkFrom));
            ShowExplorers(false);
        }

        // ------------------------------------------------------------------ the final hunt: everyone through the walls

        private readonly List<(NetworkPlayer pawn, SkinnedMeshRenderer source, SkinnedMeshRenderer copy)> seen = new();
        private readonly HashSet<NetworkPlayer> seenPawns = new();
        private Material seenTint;
        private float seenCheckedAt;

        // A second skin on each explorer's bones, drawn through everything in one colour (the shader of her other
        // outlines, GhostSight). It hangs under her own pawn, not under the explorer: a copy made of the explorer (the
        // body an execution leaves) does not take it along.
        private void ShowExplorers(bool on)
        {
            if (!on)
            {
                foreach (var entry in seen) if (entry.copy) Destroy(entry.copy.gameObject);
                seen.Clear();
                seenPawns.Clear();
                if (seenTint) Destroy(seenTint);
                seenTint = null;
                seenCheckedAt = 0f;
                return;
            }
            if (!seenTint)
            {
                seenTint = new Material(Resources.Load<Shader>("GhostSilhouette")) { renderQueue = 3100 };
                seenTint.SetColor("_Tint", new Color(1f, .2f, .14f, .85f));
                seenTint.SetFloat("_DepthTest", (float)CompareFunction.Always);
                seenTint.SetFloat("_Solid", .5f);
            }
            if (Time.unscaledTime >= seenCheckedAt)
            {
                seenCheckedAt = Time.unscaledTime + .5f;
                foreach (var spawned in NetworkManager.SpawnManager.SpawnedObjectsList)
                {
                    if (!spawned.TryGetComponent<NetworkPlayer>(out var pawn) || !pawn.Visual || !seenPawns.Add(pawn)) continue;
                    foreach (var source in pawn.Visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (!source.sharedMesh) continue;
                        var made = new GameObject("Seen explorer");
                        made.transform.SetParent(transform, false);
                        var copy = made.AddComponent<SkinnedMeshRenderer>();
                        copy.sharedMesh = source.sharedMesh;
                        copy.bones = source.bones;
                        copy.rootBone = source.rootBone;
                        copy.localBounds = source.localBounds;
                        var tints = new Material[source.sharedMesh.subMeshCount];
                        System.Array.Fill(tints, seenTint);
                        copy.sharedMaterials = tints;
                        copy.shadowCastingMode = ShadowCastingMode.Off;
                        copy.receiveShadows = false;
                        copy.allowOcclusionWhenDynamic = false;
                        seen.Add((pawn, source, copy));
                    }
                }
            }
            for (int i = seen.Count - 1; i >= 0; i--)
            {
                var entry = seen[i];
                if (!entry.pawn || !entry.source)
                {
                    // Gone, or the model was rebuilt: look for it again.
                    if (entry.copy) Destroy(entry.copy.gameObject);
                    if (entry.pawn) seenPawns.Remove(entry.pawn);
                    seen.RemoveAt(i);
                    continue;
                }
                // Not the taken, not those out of the gate (their pawns are gone).
                entry.copy.enabled = entry.source.enabled && entry.source.gameObject.activeInHierarchy && !entry.pawn.Taken;
            }
        }

        // ------------------------------------------------------------------ what she reads on screen

        // OnGUI, first. True: she is out and this was the whole of her screen.
        private bool DrawHunt()
        {
            var hunt = session.Hunt;
            if (!hunt) return false;
            float left = HudSkin.Px(56), wide = HudSkin.Px(260), high = HudSkin.Px(6);
            if (!hunting)
            {
                // Above the room's line: the energy, with a tick where a hunt becomes possible.
                float top = Screen.height - HudSkin.Px(BarTop + 46);
                float after = DrawEnergy(left, top, wide, high, hunt.Settings);
                double wait = huntReadyAt.Value - NetworkManager.ServerTime.Time;
                var words = new Rect(after, top - HudSkin.Px(12), Screen.width - after - left, HudSkin.Px(30));
                if (wait > 0)
                    HudSkin.Text(words, GameText.Get("hider.huntCooling", wait), 18f, HudSkin.Faded(HudSkin.Paper, .7f), TextAnchor.MiddleLeft);
                else if (energy.Value >= hunt.Settings.HuntThreshold)
                {
                    HudSkin.Keys(words, GameText.Get("hider.huntReady", session.Config.huntKey), 18f, HudSkin.Pale, TextAnchor.MiddleLeft);
                    // The hold to hunt: the ring round the aim, like every held key (the user, 2026-12-03: "都改成圆环").
                    if (huntHeldFor > 0f)
                        HudSkin.Hold(huntHeldFor / Mathf.Max(.01f, session.Config.huntHoldSeconds));
                }
                return false;
            }
            // Climbing back in: the inside of the container closes over the picture (ClimbCamera).
            if (climbFrom.HasValue && climbDark > 0f) HudSkin.Bar(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, climbDark));
            HudSkin.Fall(new Rect(0, Screen.height - HudSkin.Px(170), Screen.width, HudSkin.Px(170)), .8f);
            float row = Screen.height - HudSkin.Px(92);
            if (hunt.Final)
                HudSkin.Text(new Rect(left, row - HudSkin.Px(14), Screen.width - left * 2, HudSkin.Px(34)), GameText.Get("hider.finalHunt"), 24f,
                    HudSkin.Red, TextAnchor.MiddleLeft);
            else DrawEnergy(left, row, wide, high, hunt.Settings);
            // On her way back none of the keys are hers: no list of them, and the line says why.
            bool back = hunt.Phase == HuntPhase.Returning;
            if (!back)
                HudSkin.Keys(new Rect(left, Screen.height - HudSkin.Px(46), Screen.width - left * 2, HudSkin.Px(30)),
                    GameText.Get(hunt.Final ? "hider.finalHelp" : "hider.huntHelp"), 16f, HudSkin.Faded(HudSkin.Paper, .62f),
                    TextAnchor.MiddleLeft, HudSkin.Face.Sans);
            if (back) HudSkin.Prompt(GameText.Get(energy.Value <= 0f ? "hider.huntSpent" : "hider.huntReturning"));
            else if (hunt.Phase == HuntPhase.Holding) HudSkin.Prompt(GameText.Get("hider.huntHolding"), hunt.HoldProgress);
            else if (hunt.Phase == HuntPhase.Hunting)
            {
                HudSkin.Aim(false);
                if (huntDoor >= 0 && huntDoor < session.Doors.Length)
                {
                    var door = session.Doors[huntDoor];
                    HudSkin.Prompt(GameText.Get(door.Locked ? "hud.tryDoor" : door.IsOpen ? "hud.closeDoor" : "hud.openDoor"));
                }
                else if (!hunt.Final && BoxInReach(hunt.Position)) HudSkin.Prompt(GameText.Get("hider.huntReturn"));
            }
            return true;
        }

        // The label, the bar and the number; returns where the next thing on the line may start.
        private float DrawEnergy(float left, float top, float wide, float high, HuntSettings settings)
        {
            string label = GameText.Get("hider.energy");
            float named = HudSkin.Size(label, 18f).x + HudSkin.Px(14);
            HudSkin.Text(new Rect(left, top - HudSkin.Px(12), named, HudSkin.Px(30)), label, 18f, HudSkin.Faded(HudSkin.Paper, .8f), TextAnchor.MiddleLeft);
            float at = left + named, cap = Mathf.Max(1f, (float)settings.EnergyCap);
            float full = Mathf.Clamp01(energy.Value / cap), mark = Mathf.Clamp01((float)settings.HuntThreshold / cap);
            HudSkin.Bar(new Rect(at, top, wide, high), HudSkin.Faded(HudSkin.Ink, .7f));
            HudSkin.Bar(new Rect(at, top, wide * full, high), energy.Value >= settings.HuntThreshold || hunting ? HudSkin.Red : HudSkin.Faded(HudSkin.Pale, .8f));
            HudSkin.Bar(new Rect(at + wide * mark, top - HudSkin.Px(3), HudSkin.Px(2), high + HudSkin.Px(6)), HudSkin.Faded(HudSkin.Paper, .7f));
            string number = Mathf.FloorToInt(energy.Value).ToString();
            HudSkin.Text(new Rect(at + wide + HudSkin.Px(12), top - HudSkin.Px(12), HudSkin.Px(48), HudSkin.Px(30)), number, 18f,
                HudSkin.Faded(HudSkin.Paper, .8f), TextAnchor.MiddleLeft, HudSkin.Face.Mono);
            return at + wide + HudSkin.Px(72);
        }

        // As the server will judge it (HuntView.NearestBox): a container nobody is at, within reach of where she stands.
        private bool BoxInReach(Vector3 feet)
        {
            hulls ??= System.Array.ConvertAll(session.Containers, box => box.GetComponentInChildren<Collider>().bounds);
            var from = feet + Vector3.up * .5f;
            float reach = session.Config.returnRange;
            for (int i = 0; i < hulls.Length; i++)
                if (!busy.Contains(i) && hulls[i].SqrDistance(from) <= reach * reach) return true;
            return false;
        }

        private Bounds[] hulls;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // The shot tool (HuntShots): where she looks while she is out.
        internal void TestHuntLook(float lookPitch, float lookYaw)
        {
            pitch = Mathf.Clamp(lookPitch, -85f, 85f);
            yaw = Mathf.Repeat(lookYaw, 360f);
        }
#endif
    }
}
