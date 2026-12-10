using System.Collections.Generic;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna.Multiplayer
{
    public sealed partial class NetworkPlayer
    {
        private readonly NetworkVariable<int> openBox = new(-1);
        // What the open container holds, for the one searching it only: place by place, a byte each, kind + 1
        // (0 = nothing there). V1.4 3.5: up to three things, each in a place of its own.
        private readonly NetworkVariable<int> boxItems = new(0, NetworkVariableReadPermission.Owner);
        private static int ItemAt(int packed, int place) => ((packed >> (8 * place)) & 0xff) - 1;
        private int BoxItemAt(int place) => ItemAt(boxItems.Value, place);
        private readonly NetworkVariable<int> heldItem = new(-1, NetworkVariableReadPermission.Owner);
        private LocalSession session;
        private MatchRules.Player explorer;
        private int searching = -1;
        private Transform standPoint;
        private bool approaching;
        private float approachDeadline;
        private int requested = -1;
        private int aimed = -1;
        private int aimedDoor = -1;
        private GroundItem aimedGround;
        private double serverStart;
        private float duration;
        private string feedback = "";   // a GameText key ("" = nothing to say)
        private bool Observing => requested >= 0 && openBox.Value == requested;
        // The player's number in the match (NetworkPlayer.Rejoin.cs): the rules know this explorer by it.
        private int PlayerId => checked((int)MatchId);

        private void InitializeSearch()
        {
            session = FindFirstObjectByType<LocalSession>();
            ResetMapRecord();
            if (IsServer)
            {
                explorer = session.Rules.AddExplorer(PlayerId);
                explorer.Stats = ExplorerStats.ForSeat(session.CharacterFor(MatchId));
                session.Enrol(MatchId, session.CharacterFor(MatchId));
                SyncBag();
            }
            openBox.OnValueChanged += ShowOpenBox;
            if (openBox.Value >= 0 && !IsCorpse(openBox.Value))
                session.Containers[openBox.Value].SetOpenImmediate(true);
        }

        private void ShowOpenBox(int previous, int next)
        {
            // The yamabushi (NetworkPlayer.Corpse.cs) has nothing to open and no place on the map.
            if (previous >= 0 && !IsCorpse(previous))
                session.Containers[previous].IsOpen = false;
            if (next >= 0 && !IsCorpse(next))
                session.Containers[next].IsOpen = true;
            if (IsOwner && next >= 0 && next == requested)
            {
                Cursor.lockState = CursorLockMode.Confined;
                Cursor.visible = true;
            }
            if (IsOwner && previous >= 0 && requested == previous && next < 0)
                LeaveInspection();
            if (next >= 0 && !IsCorpse(next)) RecordOpenedOnMap(next);   // explorer map colours (NetworkPlayer.Map.cs)
        }

        private int LookTarget(Vector3 direction)
            => LookTarget(direction, out _);

        private int LookTarget(Vector3 direction, out int door)
            => LookTarget(direction, out door, out _);

        // Near enough the aim will do for an item on the ground (the user, 2026-12-05: “所有地面的物品包括钥匙的拾取判定范围
        // 增大 指针在物品附近就可以”): the line of sight passes within GroundAimSlack of its middle, it is within reach and
        // nothing solid stands between the eye and it (GroundNearAim). Only when nothing else is aimed at
        // (UpdateSearchInput); the server allows GroundAimLate more for the aim having moved on the way. 【建议】
        private const float GroundAimSlack = .35f, GroundAimLate = .15f;

        // The item on the ground nearest the line of sight, within GroundAimSlack of it (null: none).
        private GroundItem GroundNearAim(Ray ray)
        {
            GroundItem best = null;
            float bestOff = GroundAimSlack;
            foreach (var item in GroundItem.All)
            {
                if (!item || !item.IsSpawned) continue;
                float off = GroundAimOffset(ray, item, GroundAimSlack);
                if (off >= bestOff) continue;
                best = item;
                bestOff = off;
            }
            return best;
        }

        // How far the line of sight passes from the item's middle; infinity when that is `slack` or more, or the item is
        // behind, out of reach or out of view.
        private float GroundAimOffset(Ray ray, GroundItem item, float slack)
        {
            var to = item.Middle - ray.origin;
            float along = Vector3.Dot(to, ray.direction), distance = to.magnitude;
            if (along <= 0f || distance > config.SearchReach + slack || distance < .01f) return float.PositiveInfinity;
            float off = (to - ray.direction * along).magnitude;
            if (off >= slack) return float.PositiveInfinity;
            // In plain view: nothing solid before its middle (it lies on a floor or a table: a little short of it counts).
            if (SightRay(ray.origin, to / distance, out var wall, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                wall.distance < distance - .12f)
                return float.PositiveInfinity;
            return off;
        }

        // Server, TakeGroundRpc: may this player take this item, aimed at as they say?
        private bool AimsAtGround(Vector3 direction, ulong id, out GroundItem ground)
        {
            LookTarget(direction, out _, out ground);
            if (ground && ground.IsSpawned && ground.NetworkObjectId == id) return true;
            ground = NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(id, out var spawned) &&
                     spawned.TryGetComponent<GroundItem>(out var wanted) ? wanted : null;
            return ground && GroundAimOffset(new Ray(AimEye, direction), ground, GroundAimSlack + GroundAimLate) < float.PositiveInfinity;
        }

        private int LookTarget(Vector3 direction, out int door, out GroundItem ground)
        {
            var eye = AimEye;   // the owner's camera on its own screen (NetworkPlayer.Predict.cs)
            var ray = new Ray(eye, direction);
            SightRay(ray.origin, ray.direction, out var hit, config.SearchReach,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            ground = null;
            if (Physics.Raycast(ray, out var itemHit, hit.collider ? hit.distance : config.SearchReach,
                Physics.IgnoreRaycastLayer, QueryTriggerInteraction.Collide) &&
                itemHit.collider.TryGetComponent(out ground))
                hit = itemHit;
            door = FindDoorAtFrame(session.Doors, ray, config.SearchReach, hit);
            if (door >= 0) ground = null;
            if (door >= 0 || !hit.collider) return -1;
            var visual = hit.collider.GetComponentInParent<HakoOnna.Art.ContainerVisual>();
            return visual ? System.Array.IndexOf(session.Containers, visual) : -1;
        }

        private void UpdateSearchInput(Keyboard keyboard, bool playing)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (smokeHoldingSearch && requested >= 0) return;
#endif
            var focused = keyboard != null && (playing || (Application.isFocused && Observing));
            if (focused)
                ReadEquipmentKeys(keyboard);
            var direction = Quaternion.Euler(pitch, yaw, 0) * Vector3.forward;
            aimedDoor = -1;
            aimedGround = null;
            aimed = focused && requested < 0 ? LookTarget(direction, out aimedDoor, out aimedGround) : -1;
            aimedSafe = focused && requested < 0 && !aimedGround && aimedDoor < 0 && aimed < 0 && AimsAtSafe(direction);
            aimedGate = focused && requested < 0 && !aimedGround && aimedDoor < 0 && aimed < 0 && !aimedSafe && AimsAtGate(direction);
            AimRemains(focused && requested < 0 && !aimedGround && aimedDoor < 0 && aimed < 0 && !aimedSafe && !aimedGate, direction);
            AimCorpse(focused && requested < 0 && !aimedGround && aimedDoor < 0 && aimed < 0 && !aimedSafe && !aimedGate,
                direction);   // the yamabushi (NetworkPlayer.Corpse.cs)
            // Nothing else in the aim: an item on the ground near it (GroundNearAim).
            if (focused && requested < 0 && !aimedGround && aimedDoor < 0 && aimed < 0 && !aimedSafe && !aimedGate && !aimedWell &&
                !aimedFire && !aimedShed && !aimedCorpse && !readingCorpse)
                aimedGround = GroundNearAim(new Ray(AimEye, direction));
            // A lock is being worked (NetworkPlayer.Locks.cs): nothing else until E comes up.
            UpdateHold(keyboard, focused);
            if (hold != Hold.None) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (focused && requested < 0) ReadDevKeys(keyboard);
#endif
            // The things in hand (NetworkPlayer.Items.cs): the left button uses, R reloads, E lights an oil lamp.
            if (UseItems(keyboard, focused && requested < 0, direction)) return;
            // The diaries and the remains route (NetworkPlayer.Remains.cs): R reads, E at the well, shed or incinerator.
            if (focused && requested < 0 && UseRemains(keyboard, direction)) return;
            if (aimedSafe && keyboard.eKey.wasPressedThisFrame)
            {
                if (session.Safe.Open) TakeKeyRpc(direction);
                else if (session.Safe.LockUntil <= NetworkManager.ServerTime.Time) OpenSafe();
                return;
            }
            if (aimedGate && keyboard.eKey.wasPressedThisFrame)
            {
                if (!session.Gate.Unlocked) TryLock(Hold.Gate, 0, direction);
                return;
            }
            if (requested >= 0)
            {
                // Open, E takes the thing pointed at (the user, 2026-12-03: not F, which is the flashlight), and an
                // empty one is closed with E; Esc or the word under it close it any time.
                if (!focused || keyboard.escapeKey.wasPressedThisFrame || (!Observing && !keyboard.eKey.isPressed) ||
                    (Observing && boxItems.Value == 0 && keyboard.eKey.wasPressedThisFrame))
                {
                    CloseInspection();
                }
                else if (Observing && keyboard.eKey.wasPressedThisFrame)
                    ExchangeRpc(requested, true, PointedPlace());
                else if (Observing && keyboard.gKey.wasPressedThisFrame)
                    ExchangeRpc(requested, false, -1);
            }
            else if (aimedGround && keyboard.eKey.wasPressedThisFrame)
                TakeGroundRpc(aimedGround.NetworkObjectId, direction);
            else if (focused && keyboard.gKey.wasPressedThisFrame)
                DropGroundRpc();
            else if (aimedDoor >= 0 && keyboard.eKey.wasPressedThisFrame)
            {
                // Locked, with its key in the bag: hold E to unlock. Otherwise the door opens, closes or rattles.
                if (session.Doors[aimedDoor].Locked && session.DoorKey(aimedDoor) is ItemKind key && Carried(key) > 0)
                    TryLock(Hold.Door, aimedDoor, direction);
                else UseDoorRpc(aimedDoor, direction);
            }
            // A padlocked container: hold E to unlock with a box key, or the lock only rattles.
            else if (aimed >= 0 && keyboard.eKey.wasPressedThisFrame && session.Containers[aimed].IsLocked)
                TryLock(Hold.Box, aimed, direction);
            // Hold E to search. There is one kind of search: the deep one on R is gone (user 2026-12-01).
            else if (aimed >= 0 && keyboard.eKey.wasPressedThisFrame)
            {
                requested = aimed;
                PrepareInspection(session.Containers[requested].transform);
                feedback = "";
                BeginSearchRpc(requested, direction);
            }
            // E on the yamabushi throws what lies on him onto the floor (NetworkPlayer.Corpse.cs).
            else if (aimedCorpse && keyboard.eKey.wasPressedThisFrame)
                SpillCorpseRpc(direction);
        }

        private void CloseInspection()
        {
            LeaveInspection();
            EndSearchRpc();
        }

        private void LeaveInspection()
        {
            requested = -1;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            smokeHoldingSearch = false;
#endif
            duration = 0;
            feedback = "";
            Cursor.lockState = Application.isFocused ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !Application.isFocused;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void BeginSearchRpc(int id, Vector3 direction)
        {
            session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (id < 0 || direction.sqrMagnitude < 0.99f || direction.sqrMagnitude > 1.01f || session.MatchOver ||
                serverHold != Hold.None || !AimsAtSearched(id, direction) || !SetCrouch(false) || !session.Rules.ReserveSearch(PlayerId, id))
            {
                SearchReplyRpc(id, 0, 0);
                return;
            }
            searching = id;
            standPoint = SearchStand(id);
            approaching = true;
            approachDeadline = Time.unscaledTime + 4;
        }

        [Rpc(SendTo.Owner)]
        private void SearchReplyRpc(int id, double start, float seconds)
        {
            if (requested != id)
                return;
            duration = seconds;
            serverStart = start;
            if (seconds == 0)
            {
                LeaveInspection();
                feedback = "hud.unavailable";
            }
        }

        private void TickSearch()
        {
            if (searching < 0)
                return;
            // Taken at this container by a rules update made elsewhere (MatchRules.TakeExplorer).
            if (explorer.Role == Role.Spectator)
            {
                if (IsCorpse(searching)) EndServerSearch();   // she is never in the yamabushi: taken some other way
                else ShowOccupiedOpening();
                return;
            }
            // Her container came open on them and their key is awaited (NetworkPlayer.OpenRescue.cs): nothing else.
            if (serverCaught && TickOpenRescue()) return;
            if (approaching)
            {
                var offset = standPoint.position - transform.position;
                var heightError = Mathf.Abs(offset.y);
                offset.y = 0;
                if (Time.unscaledTime > approachDeadline)
                {
                    SearchReplyRpc(searching, 0, 0);
                    EndServerSearch();
                    return;
                }
                if (offset.magnitude > .035f || heightError > .22f)
                {
                    // From the side, clear the front corner before moving laterally.
                    var front = standPoint.forward;
                    var depth = Vector3.Dot(offset, front);
                    var step = depth > .05f ? front * depth : offset;
                    controller.Move(Vector3.ClampMagnitude(step, config.WalkSpeed * Time.fixedDeltaTime));
                    return;
                }
                approaching = false;
                session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
                session.Rules.StartSearchClock(PlayerId, searching);
                workBox.Value = searching;   // others see them work at it (NetworkPlayer.Explorer.cs)
                SearchReplyRpc(searching, NetworkManager.ServerTime.Time,
                    (float)session.Rules.SearchSecondsOf(PlayerId));
            }
            // The collider stays in place while the visual opens.
            var collider = SearchCollider(searching);
            var eye = transform.position + Vector3.up * config.EyeHeight;
            var toBox = collider.ClosestPoint(eye) - eye;
            if (toBox.magnitude > config.SearchReach || (toBox.sqrMagnitude > 0.0001f &&
                !AimsAtSearched(searching, toBox.normalized)))
            {
                SearchReplyRpc(searching, 0, 0);
                EndServerSearch();
                return;
            }
            session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (explorer.Role == Role.Spectator)
            {
                if (IsCorpse(searching)) EndServerSearch();
                else ShowOccupiedOpening();
                return;
            }
            // The search has just ended on her and they carry what gives them a key to press: not taken yet, and the
            // container is not theirs to look into (the user, 2026-12-04).
            if (TickOpenRescue()) return;
            if (openBox.Value < 0 && session.Rules.SearchProgress(searching) >= 1)
            {
                openBox.Value = searching;
                session.Hear(transform.position, session.Rules.Hunt.ContainerEnergy + session.Rules.Hunt.SearchEnergy, this);
                UpdateItems();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void ExchangeRpc(int id, bool take, int place)
        {
            if (id < 0 || id != searching || openBox.Value != id) return;
            if (session.Rules.ExchangeWithContainer(PlayerId, id, selected.Value, take, place) < 0) return;
            // The house plan is the whole team's the moment one of them takes it (rework 7.10).
            if (session.Rules.TeamHasMap && !session.TeamHasMap) session.Tell(LocalSession.HouseEvent.MapFound);
            SyncBag();
            UpdateItems();
        }

        // Server: she takes this explorer at the container they opened on her. The rules have taken them already
        // (MatchRules.TakeExplorer): at once, or after the key they had to press was wrong or late (the user,
        // 2026-12-04; NetworkPlayer.OpenRescue.cs). From here on it is certain that she has them.
        private void ShowOccupiedOpening()
        {
            int id = searching;
            EndServerSearch();
            EndServerHold(true);
            SyncBag();
            heldItem.Value = -1;
            lampOn.Value = false;
            // Their own screen, hers if she is in it, every explorer within 12 m and the dead who watch one of those
            // (GrabWatchers), and whoever saw the container come open while the key was awaited.
            var watchers = GrabWatchers(id);
            foreach (ulong shown in TakePeekers())
                if (!watchers.Contains(shown)) watchers.Add(shown);
            foreach (ulong client in watchers) GrabRpc(id, RpcTarget.Single(client, RpcTargetUse.Temp));
            // Every other screen, however far: both shown through the walls and the caught one named (the user,
            // 2026-12-04; HuntView.Caught.cs). It goes where the grab's presentation starts.
            if (session.Hunt) session.Hunt.ToldOpened(MatchId, id);
            RemoveWhenTaken();
        }

        // Every watching screen: she has this explorer, and the 2.4 s of the grab begin here (OccupiedOpening.Play).
        // Never sent for a grab that the key prevented: the wait before it is FoundHerRpc, its happy end SlamRpc.
        [Rpc(SendTo.SpecifiedInParams)]
        private void GrabRpc(int id, RpcParams recipients = default)
        {
            if (IsOwner)
            {
                taken = true;
                if (Mapping) ShowExplorerMap(false);
                if (requested == id) LeaveInspection();
            }
            session.StartCoroutine(session.PlayOccupied(id, this));
        }

        private void UpdateItems()
        {
            int packed = 0;
            var items = session.Rules.ContainerItems(searching);
            for (int place = 0; place < items.Count && place < 3; place++)
                if (items[place].HasValue) packed |= ((int)items[place].Value + 1) << (8 * place);
            boxItems.Value = packed;
            heldItem.Value = slots[selected.Value];
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void EndSearchRpc() => EndServerSearch();

        private void EndServerSearch()
        {
            if (searching < 0)
                return;
            // She has them at her opened container and their key is awaited: there is no letting go, whoever asks
            // (NetworkPlayer.OpenRescue.cs). The rules refuse it too (MatchRules.EndSearch).
            if (session.Rules.OpenGrabPending(PlayerId))
                return;
            session.Rules.EndSearch(PlayerId, searching);
            if (openBox.Value >= 0) session.Hear(transform.position, session.Rules.Hunt.ContainerEnergy, this);
            searching = -1;
            approaching = false;
            openBox.Value = -1;
            boxItems.Value = 0;
            workBox.Value = -1;
        }

        private void ReleaseSearch()
        {
            openBox.OnValueChanged -= ShowOpenBox;
            if (session && openBox.Value >= 0)
                ShowOpenBox(openBox.Value, -1);
            if (IsServer && session)
            {
                session.Rules.RemoveExplorer(PlayerId);
                // Taken, out of the gate, or the connection gone: the match may be over (LocalSession.Ending.cs).
                if (!NetworkManager.ShutdownInProgress) session.CheckEnding();
            }
            ClearBoxModels();
        }

        // ---- Owner: the things in the open container (V1.4 3.5) ----

        private readonly List<GameObject> boxModels = new List<GameObject>();
        private int shownBox = -1, shownBoxItems;

        private void ClearBoxModels()
        {
            foreach (var model in boxModels)
                if (model) Destroy(model);
            boxModels.Clear();
            shownBox = -1;
            shownBoxItems = 0;
        }

        // LateUpdate. Only the one who opened the container knows what is in it, so only their screen shows it: each
        // thing's own model on its place, laid out by the match's seed and the things' sizes (the art's
        // ShuffleItemSlots), so the same container looks the same every time it is opened in one match. Taking a
        // thing leaves the others where they are; one put back is fitted in beside them (FitItemSlot).
        private void UpdateBoxModels()
        {
            int box = Observing ? requested : -1, items = box >= 0 ? boxItems.Value : 0;
            if (box == shownBox && items == shownBoxItems) return;
            bool sameBox = box >= 0 && box == shownBox;
            int before = shownBoxItems;
            ClearBoxModels();
            shownBox = box;
            shownBoxItems = items;
            if (box < 0 || items == 0) return;
            // The yamabushi's three places are fixed on him (NetworkPlayer.Corpse.cs): nothing to shuffle or fit.
            var visual = IsCorpse(box) ? null : session.Containers[box];
            var sizes = new Vector2[MatchRules.ContainerCapacity];
            int putBack = -1;
            for (int place = 0; place < sizes.Length; place++)
            {
                int kind = ItemAt(items, place);
                sizes[place] = kind < 0 ? Vector2.zero : LocalSession.ItemFootprint((ItemKind)kind);
                if (sameBox && kind >= 0 && ItemAt(before, place) < 0) putBack = place;
            }
            if (visual && putBack >= 0) visual.FitItemSlot(putBack, sizes);
            else if (visual && !sameBox) visual.ShuffleItemSlots(session.LootSeed + box * 7919, sizes);
            var places = SearchPlaces(box);
            for (int place = 0; place < sizes.Length && place < places.Length; place++)
            {
                int kind = ItemAt(items, place);
                var prefab = kind < 0 || !places[place] ? null : LocalSession.ItemModel((ItemKind)kind);
                if (!prefab) continue;
                var model = Instantiate(prefab, places[place].position, places[place].rotation);
                model.name = "BoxItem_" + (ItemKind)kind;
                model.transform.SetParent(places[place], true);
                boxModels.Add(model);
            }
        }

        // Where a thing in the open container is on screen (GUI coordinates); false when it is behind the camera.
        private bool BoxItemPoint(int place, out Vector2 point)
        {
            var places = SearchPlaces(requested);
            var anchor = place < places.Length && places[place] ? places[place] : itemAnchor;
            point = default;
            if (!anchor) return false;
            var screen = playerCamera.WorldToScreenPoint(anchor.position + Vector3.up * .05f);
            point = new Vector2(screen.x, Screen.height - screen.y);
            return screen.z > 0;
        }

        // E takes the thing the mouse points at: the nearest one within 80 px (V1.4 3.5); -1 = the first there is.
        private int PointedPlace()
        {
            if (!Observing || Mouse.current == null) return -1;
            var pointer = Mouse.current.position.ReadValue();
            pointer.y = Screen.height - pointer.y;
            int nearest = -1;
            float best = HudSkin.Px(80);
            for (int place = 0; place < MatchRules.ContainerCapacity; place++)
            {
                if (BoxItemAt(place) < 0 || !BoxItemPoint(place, out var point)) continue;
                float distance = Vector2.Distance(point, pointer);
                if (distance >= best) continue;
                best = distance;
                nearest = place;
            }
            return nearest;
        }

        // Would the bag take this? An empty place, a pile of the same key, or a thing that needs no place.
        private bool CanCarry(ItemKind kind)
        {
            if (kind == ItemKind.Bag || kind == ItemKind.Map) return true;
            if (MatchRules.Stacks(kind) && Carried(kind) > 0) return true;
            foreach (int item in slots)
                if (item < 0) return true;
            return false;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private bool smokeHoldingSearch;

        internal void CheckContainerExchange(HakoOnna.Art.ContainerVisual visual, int id, ref int step, ref bool exchanged)
        {
            if (step == 0)
            {
                var eye = transform.position + Vector3.up * config.EyeHeight;
                var direction = (visual.GetComponentInChildren<Collider>().bounds.center - eye).normalized;
                if (LookTarget(direction) != id) return;
                if (session.TestBox == id)
                {
                    requested = id;
                    smokeHoldingSearch = true;
                    PrepareInspection(visual.transform);
                }
                BeginSearchRpc(id, direction);
                step++;
            }
            else if (step == 1 && openBox.Value == id)
            {
                ExchangeRpc(id, false, -1);
                step++;
            }
            else if (step == 2 && BoxItemAt(0) == (int)ItemKind.Flashlight && heldItem.Value < 0)
            {
                SelectSlotRpc(MatchRules.InventorySize - 1, false);
                ExchangeRpc(id, true, -1);
                step++;
            }
            else if (step == 3 && selected.Value == MatchRules.InventorySize - 1 && boxItems.Value == 0 && heldItem.Value == (int)ItemKind.Flashlight)
            {
                ToggleLampRpc();
                step++;
            }
            else if (step == 4 && beam.isActiveAndEnabled)
            {
                SelectSlotRpc(1, true);
                step++;
            }
            else if (step == 5 && selected.Value == 0 && !lampOn.Value && !beam.isActiveAndEnabled)
            {
                exchanged = true;
                EndSearchRpc();
                step++;
            }
        }
#endif

        private void OnGUI()
        {
            // Under the pause menu (GameMenu) the HUD goes: drawn with OnGUI it would land on top of the menu.
            if (!IsSpawned || !IsOwner || Application.isBatchMode || GameMenu.Open || session.MatchOver)
                return;
            UiText.Begin();
            if (safePanel) DrawSafe();
            else if (Mapping) DrawExplorerMap();
            else DrawPlayerHud();
            if (IsBlackedOut)
            {
                GUI.depth = -1000;
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
        }

        private float staminaShown;

        private void DrawPlayerHud()
        {
            DrawWounds();   // NetworkPlayer.Health.cs
            DrawHotbar();
            DrawStamina();
            DrawHealth();
            DrawMinimap();   // NetworkPlayer.Minimap.cs
            DrawTeammates();   // NetworkPlayer.Teammates.cs
            if (Observing)
            {
                // A name over each thing, a little above it so the thing itself shows; a click on the name takes it.
                for (int place = 0; place < MatchRules.ContainerCapacity; place++)
                {
                    int kind = BoxItemAt(place);
                    if (kind < 0 || !BoxItemPoint(place, out var point)) continue;
                    var item = UiText.Item((ItemKind)kind);
                    float width = HudSkin.Size(item, 22f).x + HudSkin.Px(48), height = HudSkin.Px(42);
                    if (HudSkin.Tag(new Rect(Mathf.Clamp(point.x - width / 2, 0, Screen.width - width),
                        Mathf.Clamp(point.y - height - HudSkin.Px(26), 0, Screen.height - HudSkin.Px(260)), width, height), item))
                        ExchangeRpc(requested, true, place);
                }
                float top = Screen.height - HudSkin.Px(214);
                HudSkin.Note(top, GameText.Get(boxItems.Value == 0 ? "hud.emptyContainer" : "hud.takeOrClick"));
                if (HudSkin.Word(new Rect(Screen.width / 2f - HudSkin.Px(110), top + HudSkin.Px(54), HudSkin.Px(220), HudSkin.Px(40)),
                    GameText.Get("hud.close"), 20f))
                    CloseInspection();
                return;
            }
            if (DrawOpenRescue()) return;   // her container came open on them: only the key (NetworkPlayer.OpenRescue.cs)
            HudSkin.Aim(aimedSafe || aimedGate || aimedWell || aimedFire || aimedShed || aimedGround || aimedDoor >= 0 || aimed >= 0 || aimedCorpse);
            DrawRouteNotes();
            if (DrawItemHud()) return;
            if (DrawLockPrompt()) return;
            if (aimedSafe)
            {
                DrawSafePrompt();
                return;
            }
            if (aimedGround && requested < 0)
            {
                bool full = !CanCarry(aimedGround.Kind.Value);
                HudSkin.Prompt(full ? GameText.Get("hud.inventoryFull") : GameText.Get("hud.take", UiText.Item(aimedGround.Kind.Value)));
                return;
            }
            if (aimedDoor >= 0 && requested < 0)
            {
                var door = session.Doors[aimedDoor];
                HudSkin.Prompt(GameText.Get(door.Locked ? "hud.tryDoor" : door.IsOpen ? "hud.closeDoor" : "hud.openDoor"));
                return;
            }
            if (requested < 0 && DrawCorpsePrompt()) return;   // the yamabushi (NetworkPlayer.Corpse.cs)
            if (aimed < 0 && requested < 0)
                return;
            string prompt = GameText.Get("hud.searchHint");
            float progress = -1f;
            if (requested >= 0 && duration == 0) prompt = GameText.Get("hud.moving");
            if (feedback.Length > 0)
                prompt = GameText.Get(feedback);
            else if (requested >= 0 && duration > 0)
            {
                progress = Mathf.Clamp01((float)(NetworkManager.ServerTime.Time - serverStart) / duration);
                prompt = GameText.Get("hud.searching", Mathf.RoundToInt(progress * 100));
            }
            HudSkin.Prompt(prompt, progress);
        }

        // A thin line at the bottom left, there only while running has used some up; red, with the word, when spent.
        private void DrawStamina()
        {
            bool spent = exhausted.Value;
            if (Event.current.type == EventType.Repaint)
                staminaShown = Mathf.MoveTowards(staminaShown, spent || stamina.Value < .995f ? 1f : 0f, Time.unscaledDeltaTime * 2f);
            if (staminaShown <= 0f) return;
            float left = HudSkin.Px(56), top = Screen.height - HudSkin.Px(58), width = HudSkin.Px(190);
            var colour = HudSkin.Faded(spent ? HudSkin.Red : HudSkin.Paper, staminaShown);
            HudSkin.Bar(new Rect(left, top, width, HudSkin.Px(3)), HudSkin.Faded(Color.black, .55f * staminaShown));
            HudSkin.Bar(new Rect(left, top, width * Mathf.Clamp01(stamina.Value), HudSkin.Px(3)), colour);
            HudSkin.Text(new Rect(left, top - HudSkin.Px(34), width, HudSkin.Px(30)),
                GameText.Get(spent ? "hud.exhausted" : "hud.stamina"), 17f,
                HudSkin.Faded(colour, spent ? 1f : .6f), TextAnchor.MiddleLeft);
        }
    }
}
