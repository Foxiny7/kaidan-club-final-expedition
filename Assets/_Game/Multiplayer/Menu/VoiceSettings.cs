using System;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The voice's own settings (V1.3 10.2; UI proposal 5.4 left them for the voice): an open microphone or
    // push-to-talk, how loud the others are, and which microphone. Kept like GameSettings' (same PlayerPrefs prefix),
    // and reset with them.
    internal static class VoiceSettings
    {
        private const string Prefix = "HakoOnna.Settings.";

        internal const bool DefaultOpenMic = true;

        private static bool loaded, openMic;
        private static float volume;
        private static string microphone;

        // True: talk whenever the microphone hears enough. False: only while the push-to-talk key (V) is held. The open
        // microphone is what a player who never chose gets (the user, 2026-12-04, after the first playtest; it was
        // push-to-talk). Whoever chose before keeps their choice.
        internal static bool OpenMic
        {
            get { Load(); return openMic; }
            set { Load(); openMic = value; PlayerPrefs.SetInt(Prefix + "VoiceOpenMic", value ? 1 : 0); }
        }

        // How loud the other players' voices are, 0–1 (on top of the master volume).
        internal static float Volume
        {
            get { Load(); return volume; }
            set { Load(); volume = Mathf.Clamp01(value); PlayerPrefs.SetFloat(Prefix + "VoiceVolume", volume); }
        }

        // The microphone's device name; empty for the system's default.
        internal static string Microphone
        {
            get { Load(); return microphone; }
            set
            {
                Load();
                microphone = value ?? "";
                PlayerPrefs.SetString(Prefix + "VoiceMicrophone", microphone);
                Changed?.Invoke();
            }
        }

        // The microphone changed: VoiceChat starts the new one.
        internal static event Action Changed;

        // The microphones there are, the system's default first (as "").
        internal static string[] Microphones()
        {
            string[] devices;
            try { devices = UnityEngine.Microphone.devices; }
            catch (Exception) { devices = Array.Empty<string>(); }
            var all = new string[devices.Length + 1];
            all[0] = "";
            Array.Copy(devices, 0, all, 1, devices.Length);
            return all;
        }

        // GameSettings.ResetAll.
        internal static void Reset()
        {
            foreach (var key in new[] { "VoiceOpenMic", "VoiceVolume", "VoiceMicrophone" })
                PlayerPrefs.DeleteKey(Prefix + key);
            loaded = false;
            Changed?.Invoke();
        }

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            openMic = PlayerPrefs.GetInt(Prefix + "VoiceOpenMic", DefaultOpenMic ? 1 : 0) != 0;
            volume = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "VoiceVolume", 1f));
            microphone = PlayerPrefs.GetString(Prefix + "VoiceMicrophone", "");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            loaded = false;
            Changed = null;
        }
    }
}
