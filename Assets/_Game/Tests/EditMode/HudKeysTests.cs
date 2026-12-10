using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HakoOnna.Multiplayer;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // Point 37 of the second playtest (the user, 2026-12-05: “游戏里所有的按钮提示都要有QTE的那种边框”): every way the
    // table writes a key line is read into keys on keycaps and the words beside them (HudSkin.Keys.cs).
    public sealed class HudKeysTests
    {
        [TestCase("E  |  开门", "[E] 开门")]
        [TestCase("E  |  Open door", "[E] Open door")]
        [TestCase("空格  |  跳过", "[空格] 跳过")]
        [TestCase("Space  |  Skip", "[Space] Skip")]
        [TestCase("左键  |  按住 3 秒服下", "[左键] 按住 3 秒服下")]
        [TestCase("E：转移   1–9：查看房间   滚轮：翻页   按住 R：感知最近的探索者   右键或 S：返回",
            "[E] 转移 [1–9] 查看房间 [滚轮] 翻页 按住 [R] 感知最近的探索者 [右键] (或) [S] 返回")]
        [TestCase("RMB or S: return   Hold R: sense the nearest explorer", "[RMB] (or) [S] return Hold [R] sense the nearest explorer")]
        [TestCase("Tab / Esc：关闭   WASD：移动地图   Z / X / C：楼层", "[Tab] (/) [Esc] 关闭 [W] [A] [S] [D] 移动地图 [Z] [X] [C] 楼层")]
        [TestCase("左键：扑抓   W/A/S/D：移动", "[左键] 扑抓 [W] [A] [S] [D] 移动")]
        [TestCase("空  |  G：放入  /  E：关闭", "空 | [G] 放入 (/) [E] 关闭")]
        [TestCase("Empty container  |  G: Store  /  E: Close", "Empty container | [G] Store (/) [E] Close")]
        [TestCase("E：取走  /  点击物品", "[E] 取走 (/) 点击物品")]
        [TestCase("1–9 / 滚轮：切换手持物品   |   F：手电筒   |   G：丢弃", "[1–9] (/) [滚轮] 切换手持物品 | [F] 手电筒 | [G] 丢弃")]
        [TestCase("← →  切换队友    T  第一人称视角", "[←] [→] 切换队友 [T] 第一人称视角")]
        [TestCase("对讲机已开启　T  |  关闭", "对讲机已开启 [T] 关闭")]
        [TestCase("Walkie-talkie off   T  |  Switch on", "Walkie-talkie off [T] Switch on")]
        [TestCase("F  |  开关（手持探测仪时 F 只控制探测仪，手电筒保持原状）", "[F] 开关（手持探测仪时 [F] 只控制探测仪，手电筒保持原状）")]
        [TestCase("按住 R 发动猎杀", "按住 [R] 发动猎杀")]
        [TestCase("Hold R to hunt", "Hold [R] to hunt")]
        [TestCase("LMB  |  Click on Ikuko within 5 m while she is out", "[LMB] Click on Ikuko within 5 m while she is out")]
        [TestCase("郁子  |  瞄准 + E：转移", "郁子 | 瞄准 (+) [E] 转移")]
        [TestCase("滚轮：翻页（2 / 3）", "[滚轮] 翻页（2 / 3）")]
        [TestCase("LeftShift  |  Run", "[Shift] Run")]
        [TestCase("A plain line, with I and a in it.", "A plain line, with I and a in it.")]
        public void ReadsEveryFormOfKeyLine(string line, string plan)
        {
            Assert.AreEqual(plan, HudSkin.KeysPlan(line));
        }

        [Test]
        public void TheKeysARowOfHelpStartsWith()
        {
            Assert.IsTrue(HudSkin.SplitLead("E  |  对准上锁的容器按住 3 秒", out string lead, out string rest));
            Assert.AreEqual("E", lead);
            Assert.AreEqual("对准上锁的容器按住 3 秒", rest);
            Assert.IsTrue(HudSkin.SplitLead("1–9 / Wheel: Equip", out lead, out rest));
            Assert.AreEqual("1–9 / Wheel", lead);
            Assert.AreEqual("[1–9] (/) [Wheel]", HudSkin.KeysPlan(lead, true));
            Assert.IsFalse(HudSkin.SplitLead("正在更新到 1.0：3 / 5 MB", out lead, out rest));
            Assert.AreEqual("正在更新到 1.0：3 / 5 MB", rest);
            CollectionAssert.AreEqual(new[] { "F  |  开关", "R  |  换电池" }, HudSkin.HelpGroups("F  |  开关   R  |  换电池"));
        }

        // The rows of the table that name keys (hud.use…, the prompts, her lines, the map's), in both languages: each
        // shows at least one keycap. A row's {0} is a key or a number; either way the line still names a key.
        private static readonly string[] KeyRows =
        {
            "hud.emptyContainer", "hud.takeOrClick", "hud.take", "hud.tryDoor",
            "hud.closeDoor", "hud.openDoor", "hud.searchHint", "corpse.search",
            "hud.unlockBox", "hud.lockedBox", "hud.unlockWith", "safe.enterCode",
            "safe.takeKey", "map.help", "hider.help", "hider.mapHelp",
            "result.skip", "hud.readHint", "hud.fitPart", "hud.salvage",
            "hud.takeWood", "hud.firePut", "hider.huntReady", "hider.huntHelp",
            "hider.finalHelp", "hider.huntReturn", "hud.lightLamp", "hud.useRadio",
            "hud.radioOn", "hud.radioOff", "hud.useOfuda", "hud.useTonic",
            "hud.useTrap", "hud.useBlade", "hud.useIntel", "hud.useCamera",
            "hud.rescueMate", "hud.useFlashlight", "hud.useBatteries", "hud.useBoxKey",
            "hud.useDoorKey", "hud.useGateKey", "hud.useMetalDetector", "hud.useShotgun",
            "hud.useShellBox", "hud.useFilm", "hud.useMatches", "hud.useAtFire",
            "hud.useAtWell", "hider.page", "spectator.viewFirst", "spectator.viewThird",
            "spectator.talk", "spectator.switch",
        };

        private const char Tab = (char)9;

        [Test]
        public void EveryKeyRowOfTheTableHasAKeycap()
        {
            var table = new Dictionary<string, string[]>();
            foreach (string row in File.ReadAllLines("Assets/_Game/Localization/Resources/GameText.txt"))
            {
                var cells = row.Split(Tab);
                if (cells.Length >= 3) table[cells[0]] = cells;
            }
            var missing = new List<string>();
            foreach (string key in KeyRows)
            {
                Assert.IsTrue(table.TryGetValue(key, out var cells), key + " is in the table");
                for (int language = 1; language <= 2; language++)
                {
                    string plan = HudSkin.KeysPlan(Regex.Replace(cells[language], @"\{\d[^}]*\}", "T"));
                    if (!plan.Contains("[")) missing.Add(key + (language == 1 ? " (zh): " : " (en): ") + plan);
                }
            }
            Assert.IsEmpty(missing, string.Join(" / ", missing));
        }
    }
}
