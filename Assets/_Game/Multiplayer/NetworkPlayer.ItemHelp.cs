using System;
using System.Collections.Generic;
using System.Globalization;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // What the thing in hand is for and how it is used, on the right of the screen (the user, 2026-12-04: “每个道具都会
    // 在屏幕右侧显示该道具的用处和使用方法”): for every kind that can lie in a bag, one line of purpose (hud.about…)
    // and one line of keys (hud.use…), drawn by DrawItemStatus (NetworkPlayer.Items.cs) as the lowest of the Side
    // lines, just above the bag's row.
    //   - Every number in a line is an argument read from the config here, never written into the table: the numbers
    //     are playtest placeholders and change.
    //   - The keys are named literally (never put together from the kind's name), so GameTextTests finds a row that is missing.
    //   - A kind without a row (the old things no match places any more) shows nothing.
    // Also here: SideLines, which breaks a line that is wider than its room (the Side lines, the safe's clues).
    public sealed partial class NetworkPlayer
    {
        // A number as a line shows it: 2, 1.5, 0.65. Never 2,5 (the invariant culture), never 1.35000002.
        private static string Num(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        // A length of time as a line shows it: whole minutes as minutes (6 分钟), anything else in seconds (90 秒).
        private static string Lasting(float seconds) =>
            seconds >= 60f && Mathf.Abs(seconds / 60f - Mathf.Round(seconds / 60f)) < .001f
                ? GameText.Get("hud.spanMinutes", Num(seconds / 60f)) : GameText.Get("hud.spanSeconds", Num(seconds));

        // The shotgun's barrels as the rules count them (ItemSettings: the config has no field of its own for them).
        private int helpChambers;
        private int Chambers => helpChambers > 0 ? helpChambers : helpChambers = Mathf.Max(1, config.ToItemSettings().Chambers);

        // The two lines for a kind. False: it has none.
        private bool ItemHelp(ItemKind kind, out string about, out string keys)
        {
            about = keys = null;
            switch (kind)
            {
                case ItemKind.Flashlight:
                    about = GameText.Get("hud.aboutFlashlight", Lasting(config.flashlightChargeSeconds));
                    keys = GameText.Get("hud.useFlashlight");
                    break;
                case ItemKind.Batteries:
                    about = GameText.Get("hud.aboutBatteries");
                    keys = GameText.Get("hud.useBatteries", Num(config.batterySwapSeconds));
                    break;
                case ItemKind.Radio:
                    about = GameText.Get("hud.aboutRadio", Lasting(config.radioChargeSeconds));
                    keys = GameText.Get("hud.useRadio", VoiceChat.KeyName(config.radioKey));
                    break;
                case ItemKind.Diary:
                    about = GameText.Get("hud.aboutDiary");
                    keys = GameText.Get("hud.readHint");
                    break;
                case ItemKind.CalendarPage:
                    about = GameText.Get("hud.aboutCalendarPage");
                    keys = GameText.Get("hud.readHint");
                    break;
                case ItemKind.BoxKey:
                    about = GameText.Get("hud.aboutBoxKey");
                    keys = GameText.Get("hud.useBoxKey", Num(config.unlockSeconds / (float)Stats.Unlock));
                    break;
                case ItemKind.RoomKey:
                    about = GameText.Get("hud.aboutRoomKey");
                    keys = GameText.Get("hud.useDoorKey", Num(DoorUnlockSeconds));
                    break;
                case ItemKind.GardenKey:
                    about = GameText.Get("hud.aboutGardenKey");
                    keys = GameText.Get("hud.useDoorKey", Num(DoorUnlockSeconds));
                    break;
                case ItemKind.GateKey:
                    about = GameText.Get("hud.aboutGateKey");
                    keys = GameText.Get("hud.useGateKey", Num(DoorUnlockSeconds));
                    break;
                case ItemKind.Ofuda:
                    about = GameText.Get("hud.aboutOfuda", Num(config.sealSeconds));
                    keys = GameText.Get("hud.useOfuda", Num(config.ofudaStickSeconds), Num(config.ofudaReach));
                    break;
                case ItemKind.Omamori:
                    about = GameText.Get("hud.aboutOmamori", Num(config.selfRescueSeconds), Num(config.openRescueSeconds));
                    keys = GameText.Get("hud.useCarried");
                    break;
                case ItemKind.Bandage:
                    about = GameText.Get("hud.aboutBandage", config.bandageHealth);
                    keys = GameText.Get("hud.useHeal", Num(config.bandageSeconds), Num(config.healReach));
                    break;
                case ItemKind.FirstAidKit:
                    about = GameText.Get("hud.aboutFirstAid");
                    keys = GameText.Get("hud.useHeal", Num(config.firstAidSeconds), Num(config.healReach));
                    break;
                case ItemKind.Tonic:
                    about = GameText.Get("hud.aboutTonic", Num(config.tonicSeconds));
                    keys = GameText.Get("hud.useTonic", Num(config.tonicHoldSeconds));
                    break;
                case ItemKind.DipNeedle:
                    about = GameText.Get("hud.aboutDipNeedle", Lasting(config.dipNeedleCooldown));
                    keys = GameText.Get("hud.useIntel");
                    break;
                case ItemKind.BloodMirror:
                    about = GameText.Get("hud.aboutBloodMirror", Num(config.mirrorNearRange), Num(config.mirrorMidRange),
                        Lasting(config.bloodMirrorCooldown));
                    keys = GameText.Get("hud.useIntel");
                    break;
                case ItemKind.Thermometer:
                    about = GameText.Get("hud.aboutThermometer");
                    keys = GameText.Get("hud.useCarried");
                    break;
                case ItemKind.PhotoFrame:
                    about = GameText.Get("hud.aboutPhotoFrame", Num(config.hearingRange), Lasting(config.photoFrameCooldown));
                    keys = GameText.Get("hud.useIntel");
                    break;
                case ItemKind.Kokkuri:
                    about = GameText.Get("hud.aboutKokkuri", Num(config.hearingRange), Lasting(config.kokkuriCooldown));
                    keys = GameText.Get("hud.useIntel");
                    break;
                case ItemKind.MetalDetector:
                    about = GameText.Get("hud.aboutMetalDetector", Lasting(config.detectorChargeSeconds));
                    keys = GameText.Get("hud.useMetalDetector");
                    break;
                case ItemKind.Nata:
                    about = GameText.Get("hud.aboutBlade", Num(config.nataDamage), Num(config.nataReach));
                    keys = GameText.Get("hud.useBlade", Num(config.nataSeconds));
                    break;
                case ItemKind.Kama:
                    about = GameText.Get("hud.aboutBlade", Num(config.kamaDamage), Num(config.kamaReach));
                    keys = GameText.Get("hud.useBlade", Num(config.kamaSeconds));
                    break;
                case ItemKind.Bokken:
                    about = GameText.Get("hud.aboutBlade", Num(config.bokkenDamage), Num(config.bokkenReach));
                    keys = GameText.Get("hud.useBlade", Num(config.bokkenSeconds));
                    break;
                case ItemKind.Shotgun:
                    about = GameText.Get("hud.aboutShotgun", Num(config.shellDamage), Num(config.shotgunRange),
                        Chambers);
                    keys = GameText.Get("hud.useShotgun");
                    break;
                case ItemKind.ShellBox:
                    about = GameText.Get("hud.aboutShellBox", config.shellsPerBox);
                    keys = GameText.Get("hud.useShellBox");
                    break;
                case ItemKind.Trap:
                    about = GameText.Get("hud.aboutTrap", Mathf.RoundToInt(config.trapSpeed * 100f), Num(config.trapSeconds));
                    keys = GameText.Get("hud.useTrap", Num(config.trapSetSeconds));
                    break;
                case ItemKind.Camera:
                    about = GameText.Get("hud.aboutCamera", Num(config.photoRange), config.shotsPerRoll);
                    keys = GameText.Get("hud.useCamera", Num(config.filmLoadSeconds));
                    break;
                case ItemKind.Film:
                    about = GameText.Get("hud.aboutFilm", config.shotsPerRoll);
                    keys = GameText.Get("hud.useFilm", Num(config.filmLoadSeconds));
                    break;
                case ItemKind.Matches:
                    about = GameText.Get("hud.aboutMatches");
                    keys = GameText.Get("hud.useMatches");
                    break;
                case ItemKind.Gasoline:
                    about = GameText.Get("hud.aboutGasoline");
                    keys = GameText.Get("hud.useAtFire");
                    break;
                case ItemKind.Firewood:
                    about = GameText.Get("hud.aboutFirewood");
                    keys = GameText.Get("hud.useAtFire");
                    break;
                case ItemKind.Remains:
                    about = GameText.Get("hud.aboutRemains");
                    keys = GameText.Get("hud.useAtFire");
                    break;
                case ItemKind.Bucket:
                case ItemKind.Rope:
                case ItemKind.Pulley:
                    about = GameText.Get("hud.aboutWellPart");
                    keys = GameText.Get("hud.useAtWell");
                    break;
                case ItemKind.CarKey:
                    about = GameText.Get("hud.aboutCarKey", UiText.Explorer(Naoki));
                    keys = GameText.Get("hud.useCarKey");
                    break;
                default:
                    return false;
            }
            return true;
        }

        // What the thing in hand says about itself just now, above its two lines; null: nothing.
        private string ItemStateLine(ItemKind kind)
        {
            switch (kind)
            {
                case ItemKind.Shotgun:
                    return GameText.Get("hud.gunShells", LoadedShells, SpareShells + Carried(ItemKind.ShellBox) * config.shellsPerBox);
                case ItemKind.Camera: return GameText.Get("hud.cameraShots", ShotsLeft);
                case ItemKind.MetalDetector: return DetectorLine();
                default: return null;
            }
        }

        // ---------------------------------------------------------------- lines that are too long

        // The lines already broken, by their words, size and room; thrown away when the screen changes or it grows
        // (a countdown makes a new line every second).
        private static readonly Dictionary<(string words, int size, int room), string[]> sideWrapped =
            new Dictionary<(string words, int size, int room), string[]>();
        private static int sideWrappedFor;
        private static readonly string[] SideGroups = { "   " };

        // `words` in as many lines as it needs to stay within `room` pixels at `size`. The keys of a prompt are groups
        // set three spaces apart ("F  |  开关   R  |  …"): a line ends between two groups before it ends inside one.
        // Inside a group or a sentence the notes' own rule breaks it (Wrap, NetworkPlayer.Corpse.cs): at a space, or
        // between two Chinese characters, never before a closing mark.
        // Keys: the lines are drawn by HudSkin.Keys (keycaps), so they are measured as it draws them.
        private static string[] SideLines(string words, float size, float room, HudSkin.Face face = HudSkin.Face.Serif, bool keys = false)
        {
            words ??= "";
            if (sideWrappedFor != Screen.height || sideWrapped.Count > 96)
            {
                sideWrapped.Clear();
                sideWrappedFor = Screen.height;
            }
            var key = (words, Mathf.RoundToInt(size * 4f) + (int)face * 100000 + (keys ? 1000000 : 0), Mathf.RoundToInt(room));
            if (sideWrapped.TryGetValue(key, out var known)) return known;
            float Wide(string part) => keys ? HudSkin.KeysWidth(part, size, face) : HudSkin.Size(part, size, face).x;
            var lines = new List<string>();
            if (Wide(words) <= room) lines.Add(words);
            else
            {
                string line = "";
                foreach (string group in words.Split(SideGroups, StringSplitOptions.RemoveEmptyEntries))
                {
                    string part = group.Trim();
                    if (part.Length == 0) continue;
                    string longer = line.Length == 0 ? part : line + SideGroups[0] + part;
                    if (Wide(longer) <= room)
                    {
                        line = longer;
                        continue;
                    }
                    if (line.Length > 0) lines.Add(line);
                    line = part;
                    if (Wide(part) <= room) continue;
                    var broken = Wrap(part, size, room, 0f);
                    for (int i = 0; i < broken.Count - 1; i++) lines.Add(broken[i]);
                    line = broken.Count > 0 ? broken[broken.Count - 1] : "";
                }
                if (line.Length > 0) lines.Add(line);
            }
            if (lines.Count == 0) lines.Add("");
            return sideWrapped[key] = lines.ToArray();
        }
    }
}
