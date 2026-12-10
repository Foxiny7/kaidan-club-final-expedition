using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna.Multiplayer
{
    public sealed partial class NetworkHider : NetworkBehaviour
    {
        private readonly NetworkVariable<int> container = new(-1, NetworkVariableReadPermission.Owner);
        private readonly NetworkVariable<double> readyAt = new(0, NetworkVariableReadPermission.Owner);
        // How long the last wait was, for the bar under her room line (NetworkHider.Views.cs).
        private readonly NetworkVariable<float> readyLength = new(1f, NetworkVariableReadPermission.Owner);
        private LocalSession session;
        private Transform view, body;
        private GhostSight sight;
        private int hovered = -1;
        private float yaw, pitch;
        private string feedback = "";   // a GameText key ("" = nothing to say)
        internal int Current => container.Value;

        public override void OnNetworkSpawn()
        {
            useGUILayout = false;   // her HUD places everything itself: no layout pass each frame (2026-12-05)
            InitializeRejoin();   // NetworkHider.Rejoin.cs
            session = FindFirstObjectByType<LocalSession>();
            view = transform.Find("HiderView");
            body = transform.Find("Body");
            if (IsServer)
            {
                // A random room upstairs (the user, 2026-11-26; HiderStarts). The development switches below still win.
                int start = session.HiderStart();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-hakoHiderSmoke") >= 0)
                    start = System.Array.FindIndex(session.Containers, c => c.transform.parent.name == "Genkan_GetaBako_01");
                if (LocalSession.Argument("-hakoAimRoom") != "" && LocalSession.Argument("-hakoVisionShot") != "")
                    start = System.Array.FindIndex(session.Containers, c => c.transform.parent.name == "Engawa_Tsuzura_01");
                string routeFrom = LocalSession.Argument("-hakoRouteFrom");
                if (routeFrom.Length > 0 && LocalSession.Argument("-hakoVisionShot") != "")
                {
                    string to = LocalSession.Argument("-hakoAimRoom") + "_";
                    start = System.Array.FindIndex(session.Containers, c => c.transform.parent.name.StartsWith(routeFrom + "_") &&
                        System.Array.Exists(session.Containers, t => t.transform.parent.name.StartsWith(to) &&
                            session.Routes.CanTransfer(System.Array.IndexOf(session.Containers, c), System.Array.IndexOf(session.Containers, t))));
                }
                string captureBox = LocalSession.Argument("-hakoVisionBox");
                if (captureBox.Length > 0 && (LocalSession.Argument("-hakoVisionShot") != "" || LocalSession.Argument("-hakoHiderShot") != ""))
                {
                    int box = System.Array.FindIndex(session.Containers, c => c.transform.parent.name == captureBox);
                    if (box >= 0) start = box;
                }
#endif
                while (!session.Rules.CanHideIn(start)) start = (start + 1) % session.Containers.Length;
                container.Value = start;
                session.Rules.PlaceHakoOnna(RulesId, Current);
            }
            if (!IsOwner) return;
            if (!IsServer) RequestSafeRpc();
            container.OnValueChanged += MoveView;
            MoveView(-1, Current);
            if (Application.isBatchMode) return;
            view.gameObject.SetActive(true);
            view.gameObject.AddComponent<HouseAmbience>().Begin(session.Foley);
            view.gameObject.AddComponent<FieldOfViewSetting>();
            body.gameObject.SetActive(true);
            sight = new GhostSight(view.GetComponent<Camera>(), body, session);
            // Ikuko's player never sees the keys' star glint (user 2026-12-01).
            HakoOnna.Art.KeyGlint.ShownToLocalPlayer = false;
            MoveView(-1, Current);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void MoveView(int previous, int next)
        {
            if (next < 0) return;
            var marker = session.Containers[next].transform.parent.Find("InteractPoint");
            var bounds = session.Containers[next].GetComponentInChildren<Collider>().bounds;
            ResetViews(next);
            hovered = -1;
            body.position = bounds.center;
            var size = new Vector3(session.Config.PlayerRadius * 2, session.Config.PlayerHeight, session.Config.PlayerRadius * 2);
            float fit = .85f * Mathf.Min(bounds.size.x / size.x, bounds.size.y / size.y, bounds.size.z / size.z, 1f);
            body.localScale = new Vector3(size.x, size.y / 2, size.z) * fit;
            yaw = marker.eulerAngles.y;
            pitch = 0;
            float head = body.localScale.y;
            float clearance = Mathf.Min(.06f, (bounds.extents.y - head) * .5f);
            // Show the torso below eye level; the cylinder's flat head would cover the lower view.
            var torso = body.localScale;
            torso.y *= .55f;
            body.localScale = torso;
            body.position -= Vector3.up * (head - torso.y);
            view.SetPositionAndRotation(bounds.center + Vector3.up * (head + clearance),
                Quaternion.Euler(pitch, yaw, 0));
            sight?.Show(next);
            feedback = "";
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestSafeRpc() => SyncSafeRpc(session.Safe.Open, session.Safe.KeyTaken, session.Safe.LockUntil);

        [Rpc(SendTo.Owner)]
        private void SyncSafeRpc(bool open, bool taken, double until) => session.Safe.Apply(open, taken, until);

        internal void Transfer(int destination) => TransferRpc(destination);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void TransferRpc(int destination)
        {
            session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            if (!session.Routes.CanTransfer(Current, destination) || !session.Rules.TryTransfer(RulesId, destination))
            {
                DeniedRpc();
                return;
            }
            var origin = session.Containers[destination].transform.position;
            byte kind = (byte)session.Routes.TransferKind(Current, destination);
            container.Value = destination;
            // As long as the rules now make it (2026-12-05: 25 s down to 12 as the padlocks are opened).
            readyLength.Value = (float)session.Rules.TransferCooldown;
            readyAt.Value = NetworkManager.ServerTime.Time + readyLength.Value;
            // Every explorer's pawn, also one whose connection is lost (the dead who watch it still hear).
            foreach (var explorer in NetworkPlayer.All.ToArray())
                if (explorer && explorer.IsSpawned) explorer.HearRoll(origin);
            OwnRollRpc(kind);
        }

        [Rpc(SendTo.Owner)]
        private void OwnRollRpc(byte kind) => PlayCue(kind switch { 0 => "Self_Room", 1 => "Self_Next", 2 => "Self_Stairs", _ => "Self_Yard" });

        [Rpc(SendTo.Owner)]
        private void DeniedRpc() { feedback = "hider.denied"; PlayCue("Denied"); }

        public override void OnNetworkDespawn()
        {
            if (mapCamera) { session.Map.Show(false); Destroy(mapCamera.gameObject); }
            HideExplorers(false);
            if (sight != null) HakoOnna.Art.KeyGlint.ShownToLocalPlayer = true;
            sight?.Dispose();
            sight = null;
            container.OnValueChanged -= MoveView;
            if (!IsOwner) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
