using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // The settings page (Docs/HakoOnna_UI_Proposal.md 5.4, decided 2026-11-29; no key rebinding yet). Each value is
    // saved in PlayerPrefs the moment it changes and applied at once; ApplyAll runs at every start. The language is
    // GameText's own setting (GameText.Set) and is not kept here.
    internal static class GameSettings
    {
        private const string Prefix = "HakoOnna.Settings.";

        // A multiplier on GameConfig.mouseSensitivity, so the config keeps the designed speed as 1×.
        internal const float MinLookSpeed = .2f, MaxLookSpeed = 3f;
        internal const float MinFieldOfView = 60f, MaxFieldOfView = 100f, DefaultFieldOfView = 75f;
        // How far the dark end of the picture is lifted or pressed: the gamma of a LiftGammaGain override on top of
        // every other volume (0 = the picture as the art was set up).
        // The brightest is the picture as graded (the user, 2026-12-05: “亮度设置的最大亮度改成0”, or the flashlight and
        // the matches would do next to nothing); only darker settings are left. Saved brighter values read back as 0.
        internal const float MinBrightness = -.5f, MaxBrightness = 0f;
        // The frame caps offered when vertical sync is off; 0 = none. 60 is what the game always ran at.
        internal static readonly int[] FrameCaps = { 30, 60, 120, 144, 0 };
        internal static readonly FullScreenMode[] WindowModes =
            { FullScreenMode.FullScreenWindow, FullScreenMode.ExclusiveFullScreen, FullScreenMode.Windowed };

        internal static event Action Changed;

        private static bool loaded;
        private static float lookSpeed, fieldOfView, volume, music, brightness;
        private static bool invertY, vSync;
        private static int frameCap, width, height;
        private static FullScreenMode windowMode;
        private static Volume brightnessVolume;
        private static LiftGammaGain gamma;

        internal static float LookSpeed
        {
            get { Load(); return lookSpeed; }
            set => Save("LookSpeed", lookSpeed = Mathf.Clamp(value, MinLookSpeed, MaxLookSpeed));
        }

        internal static bool InvertY
        {
            get { Load(); return invertY; }
            set => Save("InvertY", (invertY = value) ? 1 : 0);
        }

        internal static float FieldOfView
        {
            get { Load(); return fieldOfView; }
            set => Save("FieldOfView", fieldOfView = Mathf.Round(Mathf.Clamp(value, MinFieldOfView, MaxFieldOfView)));
        }

        internal static float MasterVolume
        {
            get { Load(); return volume; }
            set
            {
                Save("Volume", volume = Mathf.Clamp01(value));
                AudioListener.volume = volume;
            }
        }

        // The music's own loudness (the menu's, MenuMusic; her hunt's, HuntMusic), under the master volume. The music
        // reads it every frame, so it is heard at once.
        internal static float MusicVolume
        {
            get { Load(); return music; }
            set => Save("MusicVolume", music = Mathf.Clamp01(value));
        }

        internal static float Brightness
        {
            get { Load(); return brightness; }
            set
            {
                Save("Brightness", brightness = Mathf.Clamp(value, MinBrightness, MaxBrightness));
                ApplyBrightness();
            }
        }

        internal static FullScreenMode WindowMode
        {
            get { Load(); return windowMode; }
            set
            {
                Save("WindowMode", (int)(windowMode = Array.IndexOf(WindowModes, value) >= 0 ? value : WindowModes[0]));
                ApplyDisplay();
            }
        }

        internal static Vector2Int Resolution
        {
            get { Load(); return new Vector2Int(width, height); }
            set
            {
                width = Mathf.Max(640, value.x);
                height = Mathf.Max(360, value.y);
                PlayerPrefs.SetInt(Prefix + "Width", width);
                Save("Height", height);
                ApplyDisplay();
            }
        }

        internal static bool VSync
        {
            get { Load(); return vSync; }
            set
            {
                Save("VSync", (vSync = value) ? 1 : 0);
                ApplyFrameRate();
            }
        }

        internal static int FrameCap
        {
            get { Load(); return frameCap; }
            set
            {
                Save("FrameCap", frameCap = Array.IndexOf(FrameCaps, value) >= 0 ? value : 60);
                ApplyFrameRate();
            }
        }

        // The mouse movement of this frame turned into degrees of look: the config's speed times the player's, with
        // the vertical flipped when asked. Everyone who looks around with the mouse goes through here.
        internal static Vector2 Look(Vector2 delta, GameConfig config)
        {
            var look = delta * (config.MouseSensitivity * LookSpeed);
            if (InvertY) look.y = -look.y;
            return look;
        }

        // The sizes the display offers, largest first, each once.
        internal static List<Vector2Int> Resolutions()
        {
            var sizes = new List<Vector2Int>();
            foreach (var mode in Screen.resolutions)
            {
                var size = new Vector2Int(mode.width, mode.height);
                if (size.x >= 1024 && size.y >= 576 && !sizes.Contains(size)) sizes.Add(size);
            }
            var current = Resolution;
            if (!sizes.Contains(current)) sizes.Add(current);
            sizes.Sort((a, b) => b.x != a.x ? b.x.CompareTo(a.x) : b.y.CompareTo(a.y));
            return sizes;
        }

        // At start: the saved window, frame rate, volume and brightness. Servers without a screen keep the old 60 fps.
        internal static void ApplyAll()
        {
            if (Application.isBatchMode) return;
            Load();
            ApplyDisplay();
            ApplyFrameRate();
            AudioListener.volume = volume;
            ApplyBrightness();
        }

        private static void ApplyDisplay()
        {
            // The editor's game view keeps its own size; a window asked for on the command line (-screen-width and the
            // like, for tests) wins over the saved one.
            if (Application.isBatchMode || Application.isEditor || WindowFromCommandLine()) return;
            Screen.SetResolution(width, height, windowMode);
        }

        private static bool WindowFromCommandLine()
        {
            foreach (var argument in Environment.GetCommandLineArgs())
                if (argument == "-screen-width" || argument == "-screen-height" || argument == "-screen-fullscreen" ||
                    argument == "-window-mode" || argument == "-popupwindow")
                    return true;
            return false;
        }

        private static void ApplyFrameRate()
        {
            if (Application.isBatchMode) return;
            QualitySettings.vSyncCount = vSync ? 1 : 0;
            Application.targetFrameRate = vSync || frameCap <= 0 ? -1 : frameCap;
        }

        private static void ApplyBrightness()
        {
            if (!brightnessVolume)
            {
                var holder = new GameObject("Settings_Brightness");
                UnityEngine.Object.DontDestroyOnLoad(holder);
                brightnessVolume = holder.AddComponent<Volume>();
                brightnessVolume.isGlobal = true;
                brightnessVolume.priority = 100;
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                gamma = profile.Add<LiftGammaGain>();
                brightnessVolume.sharedProfile = profile;
            }
            gamma.gamma.Override(new Vector4(1f, 1f, 1f, brightness));
            brightnessVolume.enabled = !Mathf.Approximately(brightness, 0f);
        }

        // Back to how the game first starts (the settings page's 恢复默认).
        internal static void ResetAll()
        {
            foreach (var key in new[] { "LookSpeed", "InvertY", "FieldOfView", "Volume", "MusicVolume", "Brightness",
                         "WindowMode", "Width", "Height", "VSync", "FrameCap" })
                PlayerPrefs.DeleteKey(Prefix + key);
            VoiceSettings.Reset();
            PlayerPrefs.Save();
            loaded = false;
            ApplyAll();
            Changed?.Invoke();
        }

        // The sound page's 默认: the volumes and the voice chat only, the rest as it is.
        internal static void ResetSound()
        {
            PlayerPrefs.DeleteKey(Prefix + "Volume");
            PlayerPrefs.DeleteKey(Prefix + "MusicVolume");
            VoiceSettings.Reset();
            PlayerPrefs.Save();
            loaded = false;
            Load();
            if (!Application.isBatchMode) AudioListener.volume = volume;
            Changed?.Invoke();
        }

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            lookSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "LookSpeed", 1f), MinLookSpeed, MaxLookSpeed);
            invertY = PlayerPrefs.GetInt(Prefix + "InvertY", 0) != 0;
            fieldOfView = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "FieldOfView", DefaultFieldOfView), MinFieldOfView, MaxFieldOfView);
            volume = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "Volume", 1f));
            music = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "MusicVolume", 1f));
            brightness = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "Brightness", 0f), MinBrightness, MaxBrightness);
            windowMode = (FullScreenMode)PlayerPrefs.GetInt(Prefix + "WindowMode", (int)FullScreenMode.FullScreenWindow);
            if (Array.IndexOf(WindowModes, windowMode) < 0) windowMode = WindowModes[0];
            var display = Screen.mainWindowDisplayInfo;
            width = PlayerPrefs.GetInt(Prefix + "Width", display.width > 0 ? display.width : Screen.currentResolution.width);
            height = PlayerPrefs.GetInt(Prefix + "Height", display.height > 0 ? display.height : Screen.currentResolution.height);
            vSync = PlayerPrefs.GetInt(Prefix + "VSync", 0) != 0;
            frameCap = PlayerPrefs.GetInt(Prefix + "FrameCap", 60);
            if (Array.IndexOf(FrameCaps, frameCap) < 0) frameCap = 60;
        }

        // Written to disk when the settings page closes (a slider changes the value every frame it is dragged) and by
        // Unity when the game quits.
        internal static void Flush() => PlayerPrefs.Save();

        private static void Save(string key, float value)
        {
            PlayerPrefs.SetFloat(Prefix + key, value);
            Changed?.Invoke();
        }

        private static void Save(string key, int value)
        {
            PlayerPrefs.SetInt(Prefix + key, value);
            Changed?.Invoke();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            loaded = false;
            brightnessVolume = null;
            gamma = null;
            Changed = null;
        }
    }
}
