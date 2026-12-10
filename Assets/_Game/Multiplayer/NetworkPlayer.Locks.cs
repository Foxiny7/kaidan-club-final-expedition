using System.Collections;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna.Multiplayer
{
    // Locks and the way out (V1.4 3.1–3.4, the safe route). A padlocked container, a locked room door, a garden glass
    // door and the front gate all work alike: E without the right key only rattles it; with the key in the bag (not in
    // hand, V1.4 3.2) holding E works the lock, and when the time is up one key is spent and the lock is off for good.
    // Letting go, looking away or walking off before that costs nothing. Unlocking is not searching: nothing opens and
    // she takes nobody. The unlocked gate swings open, and whoever walks out through it has left the house: they
    // watch the others from then on, like the taken, and the match ends when nobody is left inside.
    public sealed partial class NetworkPlayer
    {
        // Room doors and the gate open as fast as this explorer's hands allow (ExplorerStats.Unlock, 2026-12-09).
        private float DoorUnlockSeconds => config.doorUnlockSeconds / (float)Stats.Unlock;

        internal enum Hold : byte { None, Box, Door, Gate, Salvage }

        // How far past the gate's line (m, toward the road) counts as out.
        private const float EscapeLine = .5f;

        // Owner: the lock being worked, and the server's clock for it (0 seconds: not confirmed yet).
        private Hold hold;
        private int holdId = -1;
        private double holdStart;
        private float holdSeconds;
        private bool aimedGate;
        // Owner: out of the gate, the pawn goes in a moment and the camera watches the others (SpectatorView).
        private bool escaped;

        // Server.
        private Hold serverHold;
        private int serverHoldId = -1;
        private double serverHoldEnds;
        private bool leaving;

        // Owner: how many of a kind the bag holds (the bag is the owner's to read).
        private int Carried(ItemKind kind)
        {
            for (int i = 0; i < slots.Count; i++)
                if (slots[i] == (int)kind) return i < counts.Count ? Mathf.Max(1, counts[i]) : 1;
            return 0;
        }

        private bool AimsAtGate(Vector3 direction) =>
            session.Gate && float.IsFinite(direction.sqrMagnitude) && Mathf.Abs(direction.sqrMagnitude - 1) < .01f &&
            SightRay(AimEye, direction, out var hit, config.SearchReach,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && session.Gate.Holds(hit.transform);

        // Owner: E on something locked.
        private void TryLock(Hold kind, int id, Vector3 direction)
        {
            hold = kind;
            holdId = id;
            holdSeconds = 0;
            BeginHoldRpc(kind, id, direction);
        }

        // Owner, every frame after the aim is known: the lock is worked only while E stays down on it.
        private void UpdateHold(Keyboard keyboard, bool focused)
        {
            if (hold == Hold.None) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // TestUnlockBox: E stays down until the server answers.
            if (smokeHoldingLock) return;
#endif
            bool on = focused && keyboard.eKey.isPressed &&
                (hold == Hold.Box ? aimed == holdId : hold == Hold.Door ? aimedDoor == holdId : hold == Hold.Salvage ? aimedWell : aimedGate);
            if (on) return;
            hold = Hold.None;
            EndHoldRpc();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void BeginHoldRpc(Hold kind, int id, Vector3 direction)
        {
            double now = NetworkManager.ServerTime.Time;
            float seconds = 0;
            bool valid = serverHold == Hold.None && searching < 0 && !leaving && !session.MatchOver &&
                explorer.Role == Role.Explorer && float.IsFinite(direction.sqrMagnitude) &&
                Mathf.Abs(direction.sqrMagnitude - 1) < .01f;
            if (valid && kind == Hold.Box && id >= 0 && id < session.Containers.Length && LookTarget(direction) == id)
            {
                session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
                if (session.Rules.BeginUnlock(PlayerId, id)) seconds = (float)session.Rules.UnlockSecondsOf(PlayerId);
                else if (session.Rules.IsLocked(id) && !explorer.Has(ItemKind.BoxKey)) session.Tell(LocalSession.HouseEvent.BoxRattled, id);
            }
            else if (valid && kind == Hold.Door && id >= 0 && id < session.Doors.Length)
            {
                LookTarget(direction, out int door);
                if (door == id && session.Doors[id].Locked)
                {
                    var key = session.DoorKey(id);
                    if (key.HasValue && explorer.Has(key.Value)) seconds = DoorUnlockSeconds;
                    else
                    {
                        session.Doors[id].Rattle();
                        DoorChangedRpc(id, false);
                    }
                }
            }
            else if (valid && kind == Hold.Gate && AimsAtGate(direction) && !session.Gate.Unlocked)
            {
                if (explorer.Has(ItemKind.GateKey)) seconds = DoorUnlockSeconds;
                else session.Tell(LocalSession.HouseEvent.GateRattled);
            }
            else if (valid && kind == Hold.Salvage) seconds = SalvageSeconds(direction);
            if (seconds > 0)
            {
                serverHold = kind;
                serverHoldId = id;
                serverHoldEnds = now + seconds;
                SetCrouch(false);
            }
            HoldReplyRpc(kind, id, now, seconds);
        }

        // seconds 0: refused, let go of, or done.
        [Rpc(SendTo.Owner)]
        private void HoldReplyRpc(Hold kind, int id, double start, float seconds)
        {
            if (hold != kind || holdId != id) return;
            if (seconds <= 0)
            {
                hold = Hold.None;
                return;
            }
            holdStart = start;
            holdSeconds = seconds;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void EndHoldRpc() => EndServerHold(false);

        private void EndServerHold(bool tell)
        {
            if (serverHold == Hold.None) return;
            var kind = serverHold;
            int id = serverHoldId;
            if (kind == Hold.Box) session.Rules.EndSearch(PlayerId, id);
            serverHold = Hold.None;
            if (tell) HoldReplyRpc(kind, id, 0, 0);
        }

        // Server, FixedUpdate.
        private void TickHold()
        {
            if (serverHold == Hold.None) return;
            double now = NetworkManager.ServerTime.Time;
            var eye = AimEye;
            float reach = config.SearchReach + .4f;
            if (explorer.Role != Role.Explorer || now > serverHoldEnds + 1)
            {
                EndServerHold(true);
                return;
            }
            if (serverHold == Hold.Salvage)
            {
                TickSalvage(now);
                return;
            }
            int id = serverHoldId;
            if (serverHold == Hold.Box)
            {
                var box = session.Containers[id].GetComponentInChildren<Collider>();
                if ((box.ClosestPoint(eye) - eye).magnitude > reach)
                {
                    EndServerHold(true);
                    return;
                }
                session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
                if (session.Rules.IsLocked(id)) return;
                serverHold = Hold.None;
                SyncBag();
                session.Tell(LocalSession.HouseEvent.BoxUnlocked, id);
                HoldReplyRpc(Hold.Box, id, 0, 0);
                return;
            }
            if (serverHold == Hold.Door)
            {
                var door = session.Doors[id];
                if (!door.Locked || door.WorldOpening.SqrDistance(eye) > reach * reach)
                {
                    EndServerHold(true);
                    return;
                }
                if (now < serverHoldEnds) return;
                var key = session.DoorKey(id);
                if (key.HasValue && explorer.TryConsume(key.Value))
                {
                    SyncBag();
                    session.Tell(LocalSession.HouseEvent.DoorUnlocked, id);
                }
                EndServerHold(true);
                return;
            }
            var gate = session.Gate;
            if (!gate || gate.Unlocked || Vector3.Distance(gate.Threshold + Vector3.up * CurrentEyeHeight, eye) > reach + gate.HalfWidth)
            {
                EndServerHold(true);
                return;
            }
            if (now < serverHoldEnds) return;
            if (explorer.TryConsume(ItemKind.GateKey))
            {
                SyncBag();
                session.Tell(LocalSession.HouseEvent.GateUnlocked);
            }
            EndServerHold(true);
        }

        // Server, FixedUpdate: through the open gate and past its line, the explorer is out of the house.
        private void TickGate()
        {
            var gate = session.Gate;
            if (leaving || !gate || !gate.Passable || session.MatchOver || session.TestBox >= 0 || explorer.Role != Role.Explorer) return;
            var from = transform.position - gate.Threshold;
            if (Vector3.Dot(from, gate.Outward) < EscapeLine ||
                Mathf.Abs(Vector3.Dot(from, gate.transform.right)) > gate.HalfWidth + .4f) return;
            EndServerSearch();
            EndServerHold(false);
            if (!session.Rules.Escape(PlayerId)) return;
            NoteEscape();
            leaving = true;
            lampOn.Value = false;
            EscapedRpc();
            session.StartCoroutine(RemoveAfterEscape());
        }

        // A moment later, so that the owner hears of it before the pawn goes.
        private IEnumerator RemoveAfterEscape()
        {
            yield return new WaitForSecondsRealtime(.5f);
            if (!this || !IsSpawned) yield break;
            session.AddSpectator(MatchId);
            NetworkObject.Despawn();
        }

        [Rpc(SendTo.Owner)]
        private void EscapedRpc()
        {
            escaped = true;
            hold = Hold.None;
            if (Mapping) ShowExplorerMap(false);
            if (requested >= 0) LeaveInspection();
        }

        // The prompt under the crosshair for something locked. False: nothing to say about locks here.
        private bool DrawLockPrompt()
        {
            if (DrawRemainsPrompt()) return true;
            if (hold != Hold.None)
            {
                float progress = holdSeconds > 0 ? Mathf.Clamp01((float)(NetworkManager.ServerTime.Time - holdStart) / holdSeconds) : 0f;
                HudSkin.Prompt(GameText.Get("hud.unlocking", Mathf.RoundToInt(progress * 100)), progress);
                return true;
            }
            if (aimedGate)
            {
                if (session.Gate.Unlocked) return false;
                HudSkin.Prompt(Carried(ItemKind.GateKey) > 0
                    ? GameText.Get("hud.unlockWith", UiText.Item(ItemKind.GateKey)) : GameText.Get("hud.tryDoor"));
                return true;
            }
            if (aimedDoor >= 0 && requested < 0 && session.Doors[aimedDoor].Locked)
            {
                var key = session.DoorKey(aimedDoor);
                HudSkin.Prompt(key.HasValue && Carried(key.Value) > 0
                    ? GameText.Get("hud.unlockWith", UiText.Item(key.Value)) : GameText.Get("hud.tryDoor"));
                return true;
            }
            if (aimed >= 0 && requested < 0 && session.Containers[aimed].IsLocked)
            {
                int keys = Carried(ItemKind.BoxKey);
                HudSkin.Prompt(keys > 0 ? GameText.Get("hud.unlockBox", keys) : GameText.Get("hud.lockedBox"));
                return true;
            }
            return false;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Development: F5 puts the gate key in the bag (the safe's code has no clues in the house yet); F6 / F7 / F8
        // end the match as the talisman, remains and kill routes would, to look at their endings.
        private void ReadDevKeys(Keyboard keyboard)
        {
            if (keyboard.f5Key.wasPressedThisFrame) DevRpc(0);
            if (keyboard.f6Key.wasPressedThisFrame) DevRpc(1);
            if (keyboard.f7Key.wasPressedThisFrame) DevRpc(2);
            if (keyboard.f8Key.wasPressedThisFrame) DevRpc(3);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void DevRpc(byte what)
        {
            if (explorer.Role != Role.Explorer || session.MatchOver) return;
            if (what == 0)
            {
                if (explorer.Receive(ItemKind.GateKey, selected.Value) >= 0) SyncBag();
                return;
            }
            if (what == 4)
            {
                // The shots: the gate key spent on the gate, as after a held E.
                if (!session.Gate || session.Gate.Unlocked) return;
                explorer.Receive(ItemKind.GateKey, selected.Value);
                if (explorer.TryConsume(ItemKind.GateKey)) session.Tell(LocalSession.HouseEvent.GateUnlocked);
                SyncBag();
                return;
            }
            if (what == 5)
            {
                // The shots: gone without getting out, which leaves nobody.
                NetworkObject.Despawn();
                return;
            }
            var route = what == 1 ? Ending.Seal : what == 2 ? Ending.Burn : Ending.Kill;
            if (session.Rules.DeclareWin(route, PlayerId)) session.CheckEnding(PlayerId);
        }

        internal bool TestEscaped => escaped;

        // RunLocalNetwork.ps1 -Dead: E held on a locked container (a box key in the bag) until it is open or refused.
        private bool smokeHoldingLock;
        internal void TestUnlockBox(int id, Vector3 direction)
        {
            smokeHoldingLock = true;
            TryLock(Hold.Box, id, direction);
        }
        internal bool TestHolding => hold != Hold.None;

        // The ending shots (EndingShots): set the pawn down somewhere, and end the match one way or another.
        internal void TestStandAt(Vector3 position, float facing)
        {
            if (!IsServer) return;
            bool on = controller.enabled;
            controller.enabled = false;
            transform.SetPositionAndRotation(position + Vector3.up * .05f, Quaternion.Euler(0f, facing, 0f));
            controller.enabled = on;
            yaw = serverYaw = facing;
            pitch = 0f;
        }

        internal void TestEnd(string ending)
        {
            switch (ending)
            {
                case "Seal": DevRpc(1); break;
                case "Burn": DevRpc(2); break;
                case "Kill": DevRpc(3); break;
                case "Escape": DevRpc(4); break;
                default: DevRpc(5); break;
            }
        }
        internal int TestCarried(ItemKind kind) => Carried(kind);
#endif
    }
}
