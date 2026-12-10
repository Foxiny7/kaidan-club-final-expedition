using System.Collections.Generic;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Localization;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna.Multiplayer
{
    // What a taken explorer sees from then on (Docs/HakoOnna_Spectator_Design.md). Like Lethal Company and R.E.P.O.:
    // the camera that was theirs follows a living teammate from behind and above their head, turned with the mouse;
    // ← → or the mouse buttons change teammate. The ears sit on the watched teammate's head, so the dead hear what that
    // teammate hears, from where they stand.
    // Since 2026-12-04 (the user: “死后可选第一人称或第三人称视角”) a key (GameConfig.spectatorViewKey) changes to
    // the watched teammate's own eyes and back: the camera at their eyes, turned and tilted as they look (the pitch
    // every client has, NetworkPlayer.Peeked.cs), their own body out of the picture, exactly as her peek shows it
    // (NetworkHider.Peek.cs). The picture and their hands, nothing else: no bag, no tasks, no minimap of theirs.
    // The hands since 2026-12-05 (point 16 of the second playtest): their first-person arms with the flashlight and the
    // thing in hand, made on this screen from what every client has (NetworkPlayer.WatchHands.cs).
    // The choice stays from teammate to teammate until the match ends.
    // The same day (“另外死亡之后死者可以交流”): the taken talk to each other (VoiceChat); who of them is talking is
    // marked at the left with the lobby's microphone. Those who walked out of the gate watch in silence as before.
    // Nothing secret reaches this client: the teammates' pawns are on every client already, and the server forwards
    // only what the watched teammate gets (her rolls, a grab within 12 m of them). Her container is never sent.
    internal sealed class SpectatorView : MonoBehaviour
    {
        internal static SpectatorView Current { get; private set; }

        // Presentation numbers, not rules. The orbit: how far behind the head, how high above the eyes it turns,
        // the pitch range (positive looks down), and the ball that keeps it out of walls, ceilings, closed doors and
        // furniture. The pitch stops at 40° so that it stays under the ceilings it is pushed against.
        internal const float Distance = 1.9f, HeadClearance = .12f, Radius = .2f;
        internal const float MinPitch = -25f, MaxPitch = 40f, StartPitch = 15f;
        // Black for the death card after the grab's own blackout, then the fade into the first teammate; a short
        // fade on every later change of teammate.
        private const float CardSeconds = 1.4f, FadeSeconds = .8f, SwitchFadeSeconds = .35f;

        // The five looks in ExplorerVisual.Names order, by their given names (art bible 6.1) in the current language:
        // explorer.<Name> in the zh / en table.
        internal static string[] DisplayNames => ExplorerVisual.Names.Select((_, i) => UiText.Explorer(i)).ToArray();

        private LocalSession session;
        private string cardKey = "spectator.taken";
        private GameConfig config;
        private Camera view;
        private Transform ears;
        private NetworkPlayer target;
        private Vector3 pivot;
        private float yaw, pitch = StartPitch, distance = Distance;
        private float cardUntil, fadeStart, fadeSeconds;
        // Through the watched teammate's eyes; their body's renderers switched off for it (as the peek does).
        private bool firstPerson, escaped;
        private float eyePitch;
        // The teammate whose first-person arms this screen shows (NetworkPlayer.WatchHands.cs), or null.
        private NetworkPlayer armsOn;
        private readonly List<Renderer> hidden = new List<Renderer>(), scanned = new List<Renderer>();
        private readonly RaycastHit[] hits = new RaycastHit[16];

        internal NetworkPlayer Target => target;
        internal bool FirstPerson => firstPerson;
        // Taken by her (not out of the gate): one of the dead, who talk to each other (VoiceChat).
        internal bool Dead => !escaped;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal int HeardRolls { get; private set; }
        internal bool Carded => Time.unscaledTime >= cardUntil;
#endif

        // The owner's pawn is being removed after the grab: keep its camera (with its post-processing and the house
        // ambience on it), drop everything else that hung from it, and start watching the teammate nearest to where
        // they were taken.
        // `card`: the line on the black card (a table key): taken by her, out of the gate, or on a watch seat.
        // `silent`: out of the voice, as those out of the gate are (a watcher, LocalSession.Again.cs).
        internal static SpectatorView Begin(LocalSession session, Camera camera, Vector3 takenAt, string card = "spectator.taken",
            bool silent = false)
        {
            var root = new GameObject("Spectator");
            var spectator = root.AddComponent<SpectatorView>();
            spectator.session = session;
            spectator.cardKey = card;
            spectator.escaped = silent || card == "spectator.escaped";
            spectator.config = session.Config;
            spectator.view = camera;
            camera.transform.SetParent(root.transform, true);
            for (int i = camera.transform.childCount - 1; i >= 0; i--)
                Destroy(camera.transform.GetChild(i).gameObject);
            if (camera.TryGetComponent<AudioListener>(out var own)) own.enabled = false;
            spectator.ears = new GameObject("Ears", typeof(AudioListener)).transform;
            spectator.ears.SetParent(root.transform, false);
            spectator.ears.position = camera.transform.position;
            spectator.cardUntil = Time.unscaledTime + CardSeconds;
            spectator.fadeStart = spectator.cardUntil;
            spectator.fadeSeconds = FadeSeconds;
            spectator.pivot = takenAt;
            spectator.SetTarget(Nearest(Living(), takenAt));
            Current = spectator;
            if (!Application.isBatchMode)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            return spectator;
        }

        // Every explorer still in the house, in a fixed order: by look, which every client knows.
        internal static List<NetworkPlayer> Living() =>
            FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None)
                .Where(p => p && p.IsSpawned && !p.IsOwner && !p.Taken)
                .OrderBy(p => p.Character).ThenBy(p => p.MatchId).ToList();

        private static NetworkPlayer Nearest(List<NetworkPlayer> living, Vector3 point) =>
            living.OrderBy(p => (p.transform.position - point).sqrMagnitude).FirstOrDefault();

        // The next one along the list, wrapping round; from no one, the first (forward) or the last (back).
        internal static int Next(int index, int count, int direction)
        {
            if (count <= 0) return -1;
            if (index < 0 || index >= count) return direction >= 0 ? 0 : count - 1;
            return ((index + (direction >= 0 ? 1 : -1)) % count + count) % count;
        }

        private void Step(int direction)
        {
            var living = Living();
            int next = Next(living.IndexOf(target), living.Count, direction);
            SetTarget(next >= 0 ? living[next] : null);
        }

        private void SetTarget(NetworkPlayer next)
        {
            if (next == target && next) return;
            ShowBody();   // the one watched until now is drawn again
            ShowArms(null);
            target = next;
            if (!target) return;
            eyePitch = target.SharedPitch;
            pivot = target.Head + Vector3.up * HeadClearance;
            yaw = target.transform.eulerAngles.y;
            pitch = StartPitch;
            distance = Distance;
            if (Time.unscaledTime >= cardUntil)
            {
                fadeStart = Time.unscaledTime;
                fadeSeconds = SwitchFadeSeconds;
            }
            // The server sends this client what the watched teammate hears and sees nearby (LocalSession.Watch).
            target.WatchRpc();
        }

        private void Update()
        {
            var manager = NetworkManager.Singleton;
            if (!manager || !manager.IsListening || !session)
            {
                Destroy(gameObject);
                return;
            }
            // Gone (taken pawns go once the lid has shut, so the grab is seen to the end): on to whoever is nearest
            // to where they were.
            if (!target || !target.IsSpawned) SetTarget(Nearest(Living(), pivot));
            if (Time.unscaledTime < cardUntil || Application.isBatchMode) return;

            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            // Esc opens the pause menu (GameMenu), which takes the mouse back when it closes.
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && !GameMenu.TakesEscape && !LastWordsBox.Typing)
                GameMenu.Pause();
            if (GameMenu.Open || LastWordsBox.Typing) return;   // the last words' box has the keys (LastWords.cs)
            // Enter: one of the dead writes last words to the one they watch (LocalSession.LastWords.cs). Before the mouse
            // is asked for: the keys come only to the window in front, and a mouse let go (after the menu) must not keep
            // the box shut.
            if (Dead && Application.isFocused && keyboard != null &&
                (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame) && session.MayWriteLastWords)
            {
                LastWordsBox.Open(session);
                return;
            }
            bool locked = Cursor.lockState == CursorLockMode.Locked && Application.isFocused;
            if (!locked)
            {
                // The first click back in the window only takes the mouse again (the session menu has a button too).
                if (mouse != null && mouse.leftButton.wasPressedThisFrame && Application.isFocused &&
                    GUIUtility.hotControl == 0)
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }
                return;
            }
            if ((keyboard != null && keyboard.rightArrowKey.wasPressedThisFrame) ||
                (mouse != null && mouse.leftButton.wasPressedThisFrame))
                Step(1);
            else if ((keyboard != null && keyboard.leftArrowKey.wasPressedThisFrame) ||
                (mouse != null && mouse.rightButton.wasPressedThisFrame))
                Step(-1);
            // From behind them, or through their eyes: kept from teammate to teammate (the user, 2026-12-04).
            if (keyboard != null && keyboard[config.spectatorViewKey].wasPressedThisFrame) SetFirstPerson(!firstPerson);
            // Through their eyes the view is theirs to turn, not the mouse's.
            if (mouse != null && !firstPerson)
            {
                var delta = GameSettings.Look(mouse.delta.ReadValue(), config);
                yaw = Mathf.Repeat(yaw + delta.x, 360f);
                pitch = Mathf.Clamp(pitch - delta.y, MinPitch, MaxPitch);
            }
        }

        private void SetFirstPerson(bool on)
        {
            if (firstPerson == on) return;
            firstPerson = on;
            if (!on)
            {
                ShowBody();
                ShowArms(null);
            }
            if (target) eyePitch = target.SharedPitch;
            // The same short fade as a change of teammate 【建议】.
            if (Time.unscaledTime >= cardUntil)
            {
                fadeStart = Time.unscaledTime;
                fadeSeconds = SwitchFadeSeconds;
            }
        }

        // The watched teammate's own body, off for this screen (it would fill the lens from inside the head). Every
        // frame, not once: what they take into the hands while watched is made then (NetworkHider.HidePeeked). Their
        // flashlight's beam is a light, not a renderer: it stays.
        private void HideBody()
        {
            target.GetComponentsInChildren(true, scanned);
            foreach (var part in scanned)
                if (!part.forceRenderingOff) { part.forceRenderingOff = true; hidden.Add(part); }
        }

        private void ShowBody()
        {
            foreach (var part in hidden) if (part) part.forceRenderingOff = false;
            hidden.Clear();
        }

        // Their first-person arms on this screen, or none (null).
        private void ShowArms(NetworkPlayer on)
        {
            if (armsOn && armsOn != on) armsOn.DropWatchArms();
            armsOn = on;
        }

        // At the teammate's eyes as every client knows them (eye height, crouch included), turned as the pawn is turned.
        // The pitch arrives in whole degrees and is eased (as in NetworkHider.PlacePeek).
        internal static Quaternion EyeLook(float pitch, float yaw) => Quaternion.Euler(Mathf.Clamp(pitch, -90f, 90f), yaw, 0f);

        // After the pawns have moved (NetworkTransform) and posed.
        private void LateUpdate()
        {
            // The ending has its own camera (EndingCinematic): the teammate's body back for it, the arms gone.
            if (session && session.MatchOver)
            {
                ShowArms(null);
                if (hidden.Count > 0) ShowBody();
                return;
            }
            if (!target)
            {
                ShowArms(null);
                if (ears && view) ears.SetPositionAndRotation(view.transform.position, view.transform.rotation);
                return;
            }
            var head = target.Head;
            float dt = Time.unscaledDeltaTime;
            pivot = Vector3.Lerp(pivot, head + Vector3.up * HeadClearance, 1f - Mathf.Exp(-14f * dt));
            // Through their eyes. Not while she drags them in (their copy is marked taken then and its body is hidden
            // and posed by the grab): that is seen from behind, to its end.
            if (firstPerson && !target.Taken)
            {
                HideBody();
                eyePitch = Mathf.Lerp(eyePitch, target.SharedPitch, 1f - Mathf.Exp(-config.peekPitchRate * dt));
                var eyes = EyeLook(eyePitch, target.transform.eulerAngles.y);
                if (view) view.transform.SetPositionAndRotation(head, eyes);
                ears.SetPositionAndRotation(head, eyes);
                // Their hands, in front of this lens (NetworkPlayer.WatchHands.cs).
                ShowArms(view ? target : null);
                if (view) target.PoseWatchArms(view.transform);
                return;
            }
            ShowArms(null);
            if (hidden.Count > 0) ShowBody();
            var look = Quaternion.Euler(pitch, yaw, 0f);
            var back = look * Vector3.back;
            float clear = Clearance(target.gameObject.scene.GetPhysicsScene(), pivot, back, Distance, Radius, hits);
            // In at once when something comes between, back out gently when it has gone.
            distance = clear < distance ? clear : Mathf.MoveTowards(distance, clear, 2.5f * dt);
            if (view) view.transform.SetPositionAndRotation(pivot + back * distance, look);
            ears.SetPositionAndRotation(head, look);
        }

        // How far the camera can go from the pivot along `back` (up to `distance`) with a ball of `radius` round it,
        // never passing through a collider. Explorer capsules (live on the host) and triggers (ground items) don't
        // count. A ball that starts against something is checked by a ray, so a thin wall right behind the head still
        // stops it.
        internal static float Clearance(PhysicsScene physics, Vector3 pivot, Vector3 back, float distance, float radius,
            RaycastHit[] buffer)
        {
            float clear = distance;
            int count = physics.SphereCast(pivot, radius, back, buffer, distance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            bool started = false;
            for (int i = 0; i < count; i++)
            {
                if (IsExplorer(buffer[i].collider)) continue;
                if (buffer[i].distance <= 0f) started = true;
                else clear = Mathf.Min(clear, buffer[i].distance);
            }
            if (started)
            {
                count = physics.Raycast(pivot, back, buffer, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                    if (!IsExplorer(buffer[i].collider))
                        clear = Mathf.Min(clear, Mathf.Max(0f, buffer[i].distance - radius));
            }
            return clear;
        }

        private static bool IsExplorer(Collider collider) => collider.GetComponentInParent<NetworkPlayer>();

        // Her roll, as the watched teammate heard it (NetworkPlayer.HearRoll): same side, same loudness.
        internal void HearRoll(byte sector, byte level)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            HeardRolls++;
#endif
            if (!Application.isBatchMode) NetworkPlayer.PlayRollCue(config, ears.position, sector, level);
        }

        private void OnGUI()
        {
            // Under the pause menu (GameMenu) the card and the names go: drawn with OnGUI they would land on top of it.
            if (Application.isBatchMode || GameMenu.Open || (session && session.MatchOver)) return;
            UiText.Begin();
            GUI.depth = -1000;
            float now = Time.unscaledTime;
            float black = now < cardUntil ? 1f : 1f - Mathf.Clamp01((now - fadeStart) / fadeSeconds);
            if (black > 0f)
            {
                GUI.color = new Color(0f, 0f, 0f, black);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
            float centre = Screen.width / 2f;
            if (now < cardUntil)
            {
                // 【建议】 the line; the settlement page uses 被带走 too (UI proposal 5.4).
                var card = new Rect(0, Screen.height * .44f, Screen.width, HudSkin.Px(84));
                HudSkin.Text(card, GameText.Get(cardKey), 40f, HudSkin.Paper);
                HudSkin.Line(centre - HudSkin.Px(240), card.yMax, HudSkin.Px(480), HudSkin.Faded(HudSkin.Red, .9f));
                return;
            }
            HudSkin.Fall(new Rect(0, Screen.height - HudSkin.Px(230), Screen.width, HudSkin.Px(230)), .6f);
            var line = new Rect(0, Screen.height - HudSkin.Px(150), Screen.width, HudSkin.Px(54));
            if (target)
            {
                // The character and the player (the user, 2026-12-04: “游戏内带上游戏ID”).
                HudSkin.Text(line, GameText.Get("spectator.watching", session.ExplorerName(target.MatchId, target.Character)), 34f,
                    HudSkin.Paper);
                HudSkin.Line(centre - HudSkin.Px(200), line.yMax + HudSkin.Px(2), HudSkin.Px(400), HudSkin.Faded(HudSkin.Paper, .4f));
                // The keys: change teammate, change view (named for the view it goes to), and, for the dead who talk
                // with a key, the talk key 【建议】 (with an open microphone there is no key to name).
                string keys = GameText.Get("spectator.switch") + "    " + GameText.Get(firstPerson ? "spectator.viewThird" : "spectator.viewFirst",
                    VoiceChat.KeyName(config.spectatorViewKey));
                if (Dead && !VoiceSettings.OpenMic) keys += "    " + GameText.Get("spectator.talk", VoiceChat.KeyName(config.voiceKey));
                if (Dead) keys += "    " + GameText.Get("spectator.lastWords", VoiceChat.KeyName(Key.Enter));
                HudSkin.Keys(new Rect(HudSkin.Px(40), line.yMax + HudSkin.Px(12), Screen.width - HudSkin.Px(80), HudSkin.Px(32)), keys, 19f,
                    HudSkin.Faded(HudSkin.Paper, .72f), TextAnchor.MiddleCenter);
            }
            else HudSkin.Text(line, GameText.Get("spectator.nobody"), 34f, HudSkin.Paper);
            if (Dead) DrawTalkers();
        }

        // Which of the other dead is talking right now: the lobby's microphone mark (GameMenu.Lobby.cs) and their name,
        // at the left above the place of this screen's own “talking” line 【建议】 (the dead have no teammate column).
        private void DrawTalkers()
        {
            if (Event.current.type != EventType.Repaint || !session.Voice) return;
            float size = HudSkin.Px(22), row = HudSkin.Px(30), left = HudSkin.Px(36), y = Screen.height - HudSkin.Px(190);
            foreach (var mate in session.Mates)
            {
                if (mate.State != LocalSession.MateState.Dead || session.Voice.Hearing(mate.Client, out _) <= 0f) continue;
                var before = GUI.color;
                GUI.color = new Color(1f, .84f, .59f, .95f);   // the lobby mark's tint (HakoMenu.uss, .hako-seat-mic)
                GUI.DrawTexture(new Rect(left, y + (row - size) / 2f, size, size), GameMenu.MicTexture(), ScaleMode.ScaleToFit);
                GUI.color = before;
                HudSkin.Text(new Rect(left + size + HudSkin.Px(8), y, HudSkin.Px(420), row), UiText.Explorer(Mathf.Max(0, mate.Seat), mate.Name), 18f,
                    HudSkin.Faded(HudSkin.Paper, .85f), TextAnchor.MiddleLeft);
                y -= row;
            }
        }

        internal static string DisplayName(int character) => UiText.Explorer(character);

        private void OnDestroy()
        {
            ShowBody();
            ShowArms(null);
            if (Current == this) Current = null;
        }
    }
}
