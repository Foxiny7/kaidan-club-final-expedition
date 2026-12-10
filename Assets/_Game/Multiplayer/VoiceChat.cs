using System;
using System.Collections.Generic;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna.Multiplayer
{
    // The game's own voice (V1.3 phase 10, rework 7.4; the user, 2026-12-03: built on the game's connection, not Vivox,
    // so players need nothing online). The living explorers talk in the house; she listens to them. The dead listen
    // to the house through the teammate they watch and, since 2026-12-04, talk among themselves and, since
    // 2026-12-05, with her (below).
    //
    //   microphone → 16 kHz → 40 ms frames → IMA ADPCM (VoiceCodec) → the server
    //   the server: only from a living explorer; energy for her as for any sound (Hear); sent on to every client whose
    //     ears are within voiceRange of the mouth (LocalSession.VoiceEar). With the radio key held and a charged radio
    //     carried, also to the ears near every other charged radio, as if it came out of that radio (MatchRules.Radio).
    //   the clients: each voice plays from its mouth or its radio in 3D (VoiceStream), muffled through walls and floors
    //     by the same factors as her hearing (V1.3 7.3).
    //
    // The dead (the user, 2026-12-04: “另外死亡之后死者可以交流”): an explorer she has taken, once their pawn is gone
    // and they watch, talks to the other dead with the same key or open microphone. The server sends those frames only
    // to the other dead and to her (MatchRules.VoiceReaches): never to the living, never to those out of the gate,
    // and it is no sound in the house (no energy for her). Flat like the lobby's voices, at the voice volume.
    // She talks with the dead (the user, 2026-12-05: “现在死者能和郁子对话”): her microphone, with the same key or
    // open microphone, goes to the dead only, flat as theirs; the living never hear her, and it feeds nothing.
    //
    // In a room's lobby, before the match, everyone in the room talks to everyone, her seat too, at full volume and
    // without a place (the user, 2026-12-04: "在游戏房间大厅就可以开麦说话"); the lobby marks who talks
    // (GameMenu.Lobby.cs). From the match start the rules above hold.
    //
    // Push-to-talk on voiceKey (V) or an open microphone (VoiceSettings). Development builds: -hakoVoiceTone talks a
    // steady tone instead of the microphone, and -hakoVoiceRadio holds the radio key, for the two-process check.
    internal sealed class VoiceChat : MonoBehaviour
    {
        internal const string UpMessage = "Hako/VoiceUp", DownMessage = "Hako/Voice";
        private const byte RadioFlag = 1;
        // How many frames a talker may be ahead of real time before the server drops them.
        private const float BurstFrames = 4f;

        internal enum Source : byte { Mouth, Radio, Lobby, Dead }

        private LocalSession session;
        private NetworkManager manager;
        private GameConfig config;

        // The microphone.
        private AudioClip mic;
        private string micDevice;
        private int micRate, micRead;
        private float[] micChunk = new float[2048];
        private double resamplePhase = -1;
        private float resamplePrevious;
        private readonly float[] frame = new float[VoiceCodec.FrameSamples];
        private int frameFill;
        private bool tone, toneRadio;
        private double toneAt, toneDue;
        private ushort sequence;
        private float gateUntil, talkingUntil, radioUntil;
        private float muteOverride = -1f;
        // The radio is switched on and off with T (the user, 2026-12-05: “对讲机的T改成开关”). While on, what the voice
        // setting sends (open mic or the talk key) also goes out over the radio.
        private bool radioOn;
        internal bool RadioSwitchedOn => radioOn;

        // The server.
        private sealed class Talker { public float Tokens = BurstFrames, At; }
        private readonly Dictionary<ulong, Talker> talkers = new Dictionary<ulong, Talker>();

        // Playback.
        private readonly Dictionary<(ulong, Source), VoiceStream> streams = new Dictionary<(ulong, Source), VoiceStream>();
        private readonly List<(ulong, Source)> gone = new List<(ulong, Source)>();
        private readonly float[] decoded = new float[VoiceCodec.FrameSamples];
        private readonly List<NetworkPlayer> pawns = new List<NetworkPlayer>();
        private AudioListener listener;
        private float listenerLookedAt = -10f;
        private AudioSource local;
        private static AudioClip click, squelch;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal int FramesSent { get; private set; }
        internal int FramesHeard { get; private set; }
        internal int RadioFramesHeard { get; private set; }
        // RunLocalNetwork.ps1 -Dead: every frame that reached this screen, and those on the dead's channel, counted as
        // they arrive (before batch mode's own playback leaves them out); and the tone switched on by the check.
        internal int FramesIn { get; private set; }
        internal int DeadFramesIn { get; private set; }
        internal void TestTone(bool on) => tone = on;
        private float logEvery, loggedAt;

        // -hakoVoiceLog: what went out and came in, every few seconds.
        private void LogCounts()
        {
            if (logEvery <= 0f || Time.unscaledTime - loggedAt < logEvery) return;
            loggedAt = Time.unscaledTime;
            var pawn = LocalPawn();
            Debug.Log($"Voice: sent {FramesSent}, heard {FramesHeard}, radio heard {RadioFramesHeard}, " +
                      $"carries radio {(pawn && pawn.CarriesRadio)}, radio charge {(pawn ? pawn.RadioLeft : -1f):0.00}, " +
                      $"on radio {OnRadio}, streams {streams.Count}, microphone {(mic ? micDevice ?? "default" : "none")}");
        }
#endif

        internal bool Talking => Time.unscaledTime < talkingUntil;
        internal bool OnRadio => Time.unscaledTime < radioUntil;

        internal static string KeyName(Key key)
        {
            var keyboard = Keyboard.current;
            string shown = keyboard != null && key != Key.None ? keyboard[key].displayName : null;
            return string.IsNullOrEmpty(shown) ? key.ToString() : shown;
        }

        internal void Begin(LocalSession owner, NetworkManager network)
        {
            useGUILayout = false;   // the talk line draws without layout
            session = owner;
            manager = network;
            config = owner.Config;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var args = Environment.GetCommandLineArgs();
            tone = Array.IndexOf(args, "-hakoVoiceTone") >= 0;
            toneRadio = Array.IndexOf(args, "-hakoVoiceRadio") >= 0;
            logEvery = Array.IndexOf(args, "-hakoVoiceLog") >= 0 ? 3f : 0f;
            // -hakoRadioMute <metres>: the mute range for this run (the two copies start side by side).
            if (float.TryParse(LocalSession.Argument("-hakoRadioMute"), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float mute)) muteOverride = mute;
#endif
            talkers.Clear();
            VoiceSettings.Changed -= StopMicrophone;
            VoiceSettings.Changed += StopMicrophone;
            if (!click) MakeSounds();
            if (!local)
            {
                local = gameObject.AddComponent<AudioSource>();
                local.playOnAwake = false;
                local.spatialBlend = 0f;
            }
        }

        private void OnDestroy()
        {
            VoiceSettings.Changed -= StopMicrophone;
            StopMicrophone();
        }

        private void Update()
        {
            if (!manager || !manager.IsListening || session == null)
            {
                StopMicrophone();
                ClearStreams();
                return;
            }
            FindPawns();
            if (manager.IsServer)
                foreach (var pawn in pawns) pawn.TickRadioServer();
            foreach (var pawn in pawns) pawn.ShowRadio();
            Capture();
            UpdateStreams();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            LogCounts();
#endif
        }

        // The pawns' own list (NetworkPlayer.All), not a look through everything spawned every frame (2026-12-05).
        private void FindPawns()
        {
            pawns.Clear();
            foreach (var pawn in NetworkPlayer.All)
                if (pawn && pawn.IsSpawned) pawns.Add(pawn);
        }

        private NetworkPlayer LocalPawn()
        {
            var mine = manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            return mine && mine.TryGetComponent<NetworkPlayer>(out var pawn) ? pawn : null;
        }

        // ---------------------------------------------------------------- the microphone

        private void Capture()
        {
            var pawn = LocalPawn();
            // The room's lobby: no pawn yet, everyone may talk.
            bool lobby = !pawn && session.LobbyVoice;
            // Taken by her and watching: to the other dead and her (the server sends it to nobody else).
            bool dead = !pawn && !lobby && DeadHere;
            // Her, in the match: to the dead only.
            bool her = !pawn && !lobby && !dead && HerHere;
            bool may = (pawn && pawn.VoiceMayTalk || lobby || dead || her) && (tone || !Application.isBatchMode);
            if (!may)
            {
                radioOn = false;
                StopMicrophone();
                return;
            }
            var keyboard = Keyboard.current;
            // The lobby is a menu page: the talk key works there, but not over the settings or a notice.
            bool keys = keyboard != null && (!GameMenu.Open || lobby && GameMenu.LobbyOnTop) && Application.isFocused &&
                        !LastWordsBox.Typing;   // the letters typed into the last words are not the talk key (LastWords.cs)
            bool push = tone || keys && keyboard[config.voiceKey].isPressed;
            bool charged = pawn && pawn.CarriesRadio && pawn.RadioLeft > 0f;
            if (pawn && keys && keyboard[config.radioKey].wasPressedThisFrame && pawn.CarriesRadio)
            {
                // A flat radio: the key clicks and it stays off (rework 7.9).
                radioOn = charged && !radioOn;
                if (click) local.PlayOneShot(click, .5f);
            }
            // No radio in the bag, or its charge gone: it is off.
            if (!charged) radioOn = false;
            bool radio = charged && (toneRadio || radioOn);

            if (tone)
            {
                // A steady 440 Hz at a third of full scale, as much as real time asks for.
                toneDue += Time.unscaledDeltaTime * VoiceCodec.SampleRate;
                int due = Mathf.Min((int)toneDue, VoiceCodec.SampleRate / 4);
                toneDue -= (int)toneDue;
                for (int i = 0; i < due; i++)
                {
                    toneAt += 440.0 / VoiceCodec.SampleRate;
                    Take((float)(Math.Sin(toneAt * Math.PI * 2) * .33), push, radio);
                }
                return;
            }
            if (!mic && !StartMicrophone()) return;
            int position = Microphone.GetPosition(micDevice);
            int length = mic.samples;
            int fresh = (position - micRead + length) % length;
            while (fresh > 0)
            {
                int take = Mathf.Min(fresh, micChunk.Length, length - micRead);
                var chunk = take == micChunk.Length ? micChunk : new float[take];
                mic.GetData(chunk, micRead);
                Resample(chunk, take, push, radio);
                micRead = (micRead + take) % length;
                fresh -= take;
            }
        }

        private bool StartMicrophone()
        {
            string[] devices;
            try { devices = Microphone.devices; }
            catch (Exception) { return false; }
            if (devices.Length == 0) return false;
            string wanted = VoiceSettings.Microphone;
            micDevice = string.IsNullOrEmpty(wanted) || Array.IndexOf(devices, wanted) < 0 ? null : wanted;
            Microphone.GetDeviceCaps(micDevice, out int min, out int max);
            micRate = min == 0 && max == 0 ? VoiceCodec.SampleRate : Mathf.Clamp(VoiceCodec.SampleRate, min, max);
            mic = Microphone.Start(micDevice, true, 1, micRate);
            if (!mic) return false;
            micRate = mic.frequency;
            micRead = 0;
            resamplePhase = -1;
            resamplePrevious = 0f;
            frameFill = 0;
            return true;
        }

        private void StopMicrophone()
        {
            if (mic)
            {
                Microphone.End(micDevice);
                Destroy(mic);
            }
            mic = null;
            frameFill = 0;
        }

        // The microphone's rate to 16 kHz, a straight line between neighbouring samples.
        private void Resample(float[] input, int count, bool push, bool radio)
        {
            if (micRate == VoiceCodec.SampleRate)
            {
                for (int i = 0; i < count; i++) Take(input[i], push, radio);
                return;
            }
            double stride = micRate / (double)VoiceCodec.SampleRate;
            while (resamplePhase < count - 1)
            {
                int at = (int)Math.Floor(resamplePhase);
                float a = at < 0 ? resamplePrevious : input[at], b = input[at + 1];
                Take(a + (b - a) * (float)(resamplePhase - at), push, radio);
                resamplePhase += stride;
            }
            resamplePhase -= count;
            resamplePrevious = input[count - 1];
        }

        private void Take(float sample, bool push, bool radio)
        {
            frame[frameFill++] = sample;
            if (frameFill < frame.Length) return;
            frameFill = 0;
            float now = Time.unscaledTime;
            if (VoiceCodec.Level(frame, 0, frame.Length) >= config.openMicLevel) gateUntil = now + config.openMicHoldSeconds;
            // The radio switched on carries what the voice setting sends; it does not open the microphone by itself
            // (the test tone's radio does, -hakoVoiceRadio).
            bool send = tone || (VoiceSettings.OpenMic ? now < gateUntil : push);
            if (!send) return;
            talkingUntil = now + .25f;
            if (radio) radioUntil = now + .25f;
            var bytes = VoiceCodec.Encode(frame);
            byte flags = radio ? RadioFlag : (byte)0;
            sequence++;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            FramesSent++;
#endif
            if (manager.IsServer)
            {
                Relay(manager.LocalClientId, flags, sequence, bytes);
                return;
            }
            using (var writer = new FastBufferWriter(bytes.Length + 32, Allocator.Temp))
            {
                writer.WriteValueSafe(flags);
                writer.WriteValueSafe(sequence);
                writer.WriteValueSafe(bytes);
                manager.CustomMessagingManager.SendNamedMessage(UpMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.Unreliable);
            }
        }

        // ---------------------------------------------------------------- the server

        internal void ReceiveUp(ulong sender, FastBufferReader reader)
        {
            if (!manager || !manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out byte flags);
                reader.ReadValueSafe(out ushort number);
                reader.ReadValueSafe(out byte[] bytes);
                Relay(session.MatchOf(sender), flags, number, bytes);   // by the player's number in the match
            }
            catch (OverflowException) { }
        }

        private void Relay(ulong sender, byte flags, ushort number, byte[] bytes)
        {
            if (bytes == null || bytes.Length != VoiceCodec.FrameBytes) return;
            // The room's lobby: to everyone else in it, from nowhere in particular.
            if (session.LobbyMember(sender))
            {
                if (Allow(sender)) SendLobby(sender, number, bytes);
                return;
            }
            var rules = session.Rules;
            // The dead, once they watch, and her: to the other dead and her and nobody else, from nowhere; she gets
            // no energy from it and nothing is heard in the house (the user, 2026-12-04 and 2026-12-05;
            // MatchRules.Voice.cs).
            if (rules != null && rules.VoiceOf(checked((int)sender)) == VoiceChannel.Dead)
            {
                if (session.WithTheDead(sender) && Allow(sender)) SendDead(sender, number, bytes);
                return;
            }
            var pawn = session.PawnOf((long)sender);
            if (!pawn || !pawn.VoiceAliveOnServer || !Allow(sender)) return;
            double energy = rules != null ? rules.VoiceEnergy(pawn.VoicePlayerId, VoiceCodec.FrameSeconds) : 0;
            var mouth = pawn.Mouth;
            // A frame of speech is counted once, where it reaches her loudest: at the mouth or at one of the radios it
            // comes out of (2026-12-05; before, every radio added its own share on top of the mouth's).
            double loudest = session.HeardAt(mouth, energy);
            Send(Source.Mouth, sender, sender, number, bytes, mouth);
            if ((flags & RadioFlag) == 0 || rules == null)
            {
                Heard(pawn, loudest);
                return;
            }
            // Those within radioMuteRange are left out (the user, 2026-12-03): they hear the talker anyway.
            var talker = pawn.transform.position;
            float mute = muteOverride >= 0f ? muteOverride : config.radioMuteRange;
            var listeners = rules.TalkOnRadio(pawn.VoicePlayerId, VoiceCodec.FrameSeconds, id =>
            {
                var other = session.PawnOf(id);
                return other && (other.transform.position - talker).sqrMagnitude <= mute * mute;
            });
            if (listeners.Count == 0)
            {
                Heard(pawn, loudest);
                return;
            }
            pawn.HeardOnRadio();
            foreach (int id in listeners)
            {
                var other = session.PawnOf(id);
                if (!other || !other.VoiceAliveOnServer) continue;
                var radio = other.RadioPoint;
                loudest = System.Math.Max(loudest, session.HeardAt(radio, energy));
                Send(Source.Radio, other.MatchId, sender, number, bytes, radio);
            }
            Heard(pawn, loudest);
        }

        // Server: a frame of speech reached her, weighed by the crowd around the talker (the user, 2026-12-05).
        private void Heard(NetworkPlayer pawn, double heard)
        {
            if (heard > 0) session.Rules.GainEnergy(heard * session.CrowdFactor(pawn));
        }

        // A talker sends one frame every 40 ms; a few may bunch up, more than that are dropped.
        private bool Allow(ulong sender)
        {
            float now = Time.realtimeSinceStartup;
            if (!talkers.TryGetValue(sender, out var talker)) talkers[sender] = talker = new Talker { At = now };
            talker.Tokens = Mathf.Min(BurstFrames, talker.Tokens + (now - talker.At) / VoiceCodec.FrameSeconds);
            talker.At = now;
            if (talker.Tokens < 1f) return false;
            talker.Tokens -= 1f;
            return true;
        }

        // To everyone whose ears are near enough to where it comes out, the talker excepted; whom the rules let hear
        // the living at all (MatchRules.VoiceReaches: not those out of the gate).
        private void Send(Source source, ulong from, ulong speaker, ushort number, byte[] bytes, Vector3 at)
        {
            using (var writer = new FastBufferWriter(bytes.Length + 48, Allocator.Temp))
            {
                writer.WriteValueSafe((byte)source);
                writer.WriteValueSafe(from);
                writer.WriteValueSafe(speaker);
                writer.WriteValueSafe(number);
                writer.WriteValueSafe(bytes);
                var rules = session.Rules;
                foreach (ulong client in manager.ConnectedClientsIds)
                {
                    // Who talks and who hears go by the players' numbers in the match (LocalSession.Rejoin.cs).
                    ulong who = session.MatchOf(client);
                    if (rules != null && !rules.VoiceReaches(checked((int)speaker), checked((int)who))) continue;
                    if (who == speaker || !session.VoiceEar(who, out var ear, out float range) ||
                        (ear - at).sqrMagnitude > range * range) continue;
                    if (client == manager.LocalClientId) Play(source, from, speaker, number, bytes);
                    else manager.CustomMessagingManager.SendNamedMessage(DownMessage, client, writer, NetworkDelivery.Unreliable);
                }
            }
        }

        private void SendLobby(ulong speaker, ushort number, byte[] bytes)
        {
            using (var writer = new FastBufferWriter(bytes.Length + 48, Allocator.Temp))
            {
                writer.WriteValueSafe((byte)Source.Lobby);
                writer.WriteValueSafe(speaker);
                writer.WriteValueSafe(speaker);
                writer.WriteValueSafe(number);
                writer.WriteValueSafe(bytes);
                foreach (ulong client in manager.ConnectedClientsIds)
                {
                    if (client == speaker || !session.LobbyMember(client)) continue;
                    if (client == manager.LocalClientId) Play(Source.Lobby, speaker, speaker, number, bytes);
                    else manager.CustomMessagingManager.SendNamedMessage(DownMessage, client, writer, NetworkDelivery.Unreliable);
                }
            }
        }

        // One of the dead talking, or her: to the other dead who watch, wherever they are watching, and to her, as the
        // rules say.
        private void SendDead(ulong speaker, ushort number, byte[] bytes)
        {
            var rules = session.Rules;
            using (var writer = new FastBufferWriter(bytes.Length + 48, Allocator.Temp))
            {
                writer.WriteValueSafe((byte)Source.Dead);
                writer.WriteValueSafe(speaker);
                writer.WriteValueSafe(speaker);
                writer.WriteValueSafe(number);
                writer.WriteValueSafe(bytes);
                foreach (ulong client in manager.ConnectedClientsIds)
                {
                    ulong who = session.MatchOf(client);
                    if (!rules.VoiceReaches(checked((int)speaker), checked((int)who)) || !session.WithTheDead(who)) continue;
                    if (client == manager.LocalClientId) Play(Source.Dead, speaker, speaker, number, bytes);
                    else manager.CustomMessagingManager.SendNamedMessage(DownMessage, client, writer, NetworkDelivery.Unreliable);
                }
            }
        }

        // This screen: an explorer she took, watching now (not one who walked out of the gate).
        private static bool DeadHere => SpectatorView.Current && SpectatorView.Current.Dead;

        // This screen: her, in a match that is not over (her pawn is a NetworkHider; none in the lobby).
        private bool HerHere
        {
            get
            {
                if (!manager || !manager.IsListening || manager.LocalClient == null || !session || session.MatchOver) return false;
                var mine = manager.LocalClient.PlayerObject;
                return mine && mine.GetComponent<NetworkHider>();
            }
        }

        // ---------------------------------------------------------------- playback

        internal void ReceiveDown(ulong sender, FastBufferReader reader)
        {
            if (!manager || manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out byte source);
                reader.ReadValueSafe(out ulong from);
                reader.ReadValueSafe(out ulong speaker);
                reader.ReadValueSafe(out ushort number);
                reader.ReadValueSafe(out byte[] bytes);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                FramesIn++;
                if (source == (byte)Source.Dead) DeadFramesIn++;
#endif
                if (source <= (byte)Source.Dead) Play((Source)source, from, speaker, number, bytes);
            }
            catch (OverflowException) { }
        }

        private void Play(Source source, ulong from, ulong speaker, ushort number, byte[] bytes)
        {
            if (Application.isBatchMode && !tone && !toneRadio) return;
            if (!VoiceCodec.Decode(bytes, decoded)) return;
            var key = (from, source);
            if (!streams.TryGetValue(key, out var stream) || !stream)
            {
                if (source == Source.Lobby)
                {
                    if (!session.LobbyVoice) return;
                    stream = VoiceStream.CreateFlat(transform);
                }
                else if (source == Source.Dead)
                {
                    // Only the dead and she are sent these; any other screen plays none.
                    if (!DeadHere && !HerHere) return;
                    stream = VoiceStream.CreateFlat(transform);
                }
                else
                {
                    var pawn = session.PawnOf((long)from);
                    if (!pawn) return;
                    stream = VoiceStream.Create(pawn, source == Source.Radio, squelch);
                }
                streams[key] = stream;
            }
            stream.Push(speaker, number, decoded);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (source == Source.Radio) RadioFramesHeard++;
            else FramesHeard++;
#endif
        }

        private void UpdateStreams()
        {
            if (streams.Count == 0) return;
            if ((!listener || !listener.isActiveAndEnabled) && Time.unscaledTime - listenerLookedAt > .5f)
            {
                listenerLookedAt = Time.unscaledTime;
                listener = null;
                foreach (var candidate in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
                    if (candidate.isActiveAndEnabled) { listener = candidate; break; }
            }
            var ears = listener ? listener.transform.position : Vector3.zero;
            float range = config.voiceRange;
            var mine = manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            if (mine && mine.GetComponent<NetworkHider>() && session.Hunt && session.Hunt.Out) range *= config.huntVoiceRangeScale;
            gone.Clear();
            foreach (var pair in streams)
            {
                var stream = pair.Value;
                // The lobby's voices: as loud as the setting says, until the match starts.
                if (stream && stream.Flat && pair.Key.Item2 == Source.Lobby && session.LobbyVoice)
                {
                    stream.Set(VoiceSettings.Volume, 22000f, range);
                    continue;
                }
                // The dead's voices (hers among them): as loud as the setting says, kept while this screen is one of
                // the dead, or hers.
                if (stream && stream.Flat && pair.Key.Item2 == Source.Dead && (DeadHere || HerHere))
                {
                    stream.Set(VoiceSettings.Volume, 22000f, range);
                    continue;
                }
                if (!stream || !stream.Pawn)
                {
                    if (stream) Destroy(stream.gameObject);
                    gone.Add(pair.Key);
                    continue;
                }
                var at = stream.Radio ? stream.Pawn.RadioPoint : stream.Pawn.Mouth;
                stream.transform.position = at;
                float cutoff = 22000f, through = listener ? Through(at, ears, out cutoff) : 1f;
                stream.Set(VoiceSettings.Volume * through, cutoff, range);
                if (stream.Radio && stream.InCall && Time.unscaledTime - stream.HeardAt > .25f)
                {
                    stream.InCall = false;
                    stream.Squelch();
                }
            }
            foreach (var key in gone) streams.Remove(key);
        }

        // Walls and floors between (V1.3 7.3's factors): the same room is clear, another room on the floor is half as
        // loud and dull, another floor a quarter and duller.
        private float Through(Vector3 from, Vector3 to, out float cutoff)
        {
            cutoff = 22000f;
            var routes = session.Routes;
            if (!routes) return 1f;
            int a = routes.RoomAt(from), b = routes.RoomAt(to);
            if (a < 0 || b < 0 || a == b) return 1f;
            if (routes.rooms[a].floor == routes.rooms[b].floor)
            {
                cutoff = 2500f;
                return config.wallFactor;
            }
            cutoff = 1000f;
            return config.floorFactor;
        }

        // The teammate column: how loud this explorer is heard right now (0 when not), and whether over the radio.
        internal float Hearing(ulong speaker, out bool radio)
        {
            radio = false;
            float loudest = 0f;
            foreach (var stream in streams.Values)
            {
                if (!stream || stream.Speaker != speaker || Time.unscaledTime - stream.HeardAt > .2f) continue;
                if (stream.Level <= loudest) continue;
                loudest = stream.Level;
                radio = stream.Radio;
            }
            return loudest;
        }

        private void ClearStreams()
        {
            foreach (var stream in streams.Values)
                if (stream) Destroy(stream.gameObject);
            streams.Clear();
        }

        // 【占位】 sounds drawn in code until the real ones are made (rework 4.4 lists them): the key's click, and the
        // click with a short hiss when the far end lets go.
        private static void MakeSounds()
        {
            const int rate = 22050;
            var random = new System.Random(7);
            var tick = new float[(int)(rate * .035f)];
            for (int i = 0; i < tick.Length; i++)
            {
                float t = i / (float)rate;
                tick[i] = (float)(Math.Sin(t * 2 * Math.PI * 1800) * .5 + (random.NextDouble() - .5) * .6) * Mathf.Exp(-t * 140f);
            }
            click = AudioClip.Create("RadioClick", tick.Length, 1, rate, false);
            click.SetData(tick, 0);
            var hiss = new float[(int)(rate * .4f)];
            float low = 0f;
            for (int i = 0; i < hiss.Length; i++)
            {
                float t = i / (float)rate;
                float noise = (float)(random.NextDouble() * 2 - 1);
                low += (noise - low) * .35f;
                float body = (noise - low) * .45f * Mathf.Clamp01(1f - t / .4f) * Mathf.Clamp01(t / .01f);
                hiss[i] = (i < tick.Length ? tick[i] : 0f) + body;
            }
            squelch = AudioClip.Create("RadioSquelch", hiss.Length, 1, rate, false);
            squelch.SetData(hiss, 0);
        }

        // ---------------------------------------------------------------- the HUD

        // Bottom right (the user, 2026-12-05: “讲话和对讲机的状态提示放到右下角去”), under the held thing's lines: the
        // radio's switch while one is carried, and talking / on the radio while the microphone is going out.
        private void OnGUI()
        {
            // Not over the results page either: the match is over and the radio with it.
            if (Event.current.type != EventType.Repaint || GameMenu.Open || (session && session.MatchOver)) return;
            var pawn = manager && manager.IsListening ? LocalPawn() : null;
            // The dead talking to the dead read the same words 【建议】 (not once the results are up). Her own line
            // says that only the dead hear her.
            bool dead = !pawn && manager && manager.IsListening && DeadHere && !session.MatchOver;
            bool her = !pawn && !dead && HerHere;
            if (!pawn && !dead && !her) return;
            bool carries = pawn && pawn.CarriesRadio;
            if (!Talking && !carries) return;
            HudSkin.Begin();
            float right = Screen.width - HudSkin.Px(28), height = HudSkin.Px(28), width = HudSkin.Px(420);
            // Under the held thing's card (NetworkPlayer.HeldPanel.cs), whose paper reaches Px(92) above the bottom edge:
            // the lowest line ends Px(34) above it, level with the bag's row.
            float y = Screen.height - HudSkin.Px(34) - height * ((Talking ? 1 : 0) + (carries ? 1 : 0));
            // Hers sits at the right end of her energy's row, over her room bar (NetworkHider.Hunt.cs DrawHunt,
            // NetworkHider.Views.cs BarTop), out of the way of the bar's keys line.
            if (her) y = Screen.height - HudSkin.Px(NetworkHider.BarTop + 46 + 12);
            // No charge here: it is on the radio's place in the bag (the user, 2026-12-03).
            if (Talking)
            {
                string words = GameText.Get(her ? "hud.voiceToDead" : OnRadio ? "hud.voiceRadio" : "hud.voiceTalking");
                HudSkin.Text(new Rect(right - width, y, width, height), words, 18f,
                    OnRadio ? HudSkin.Pale : HudSkin.Faded(HudSkin.Paper, .85f), TextAnchor.MiddleRight);
                y += height;
            }
            if (carries)
                HudSkin.Keys(new Rect(right - width, y, width, height),
                    GameText.Get(radioOn ? "hud.radioOn" : "hud.radioOff", config.radioKey), 16f,
                    radioOn ? HudSkin.Pale : HudSkin.Faded(HudSkin.Paper, .62f), TextAnchor.MiddleRight);
        }
    }
}
