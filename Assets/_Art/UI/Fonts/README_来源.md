# 界面字体来源（2026-11-29）

三种字体都是 **SIL Open Font License 1.1**：免费、可以商用、可以随游戏一起发。不能单独卖字体文件；改了字形再发要换名字。
许可全文跟字体放在一起：`LICENSE_NotoCJK.txt`（两种 Noto 共用）、`OFL_ShareTechMono.txt`。

| 文件 | 大小（字节） | 来源 | 谁在用 |
|---|---|---|---|
| NotoSansSC-Regular.otf | 8,331,336 | github.com/notofonts/noto-cjk `Sans/SubsetOTF/SC/` | 现在所有 IMGUI 界面的中文和英文（`Assets/_Game/Localization/Resources/GameTextFont.asset` 指向它） |
| NotoSerifSC-Regular.otf | 11,625,800 | github.com/notofonts/noto-cjk `Serif/SubsetOTF/SC/` | 界面会话：主菜单标题和正文（还没接） |
| ShareTechMono-Regular.ttf | 43,272 | github.com/google/fonts `ofl/sharetechmono/` | 界面会话：日期和数字（还没接） |
| LICENSE_NotoCJK.txt | 4,301 | noto-cjk `Sans/LICENSE`（和 `Serif/LICENSE` 一字不差） | — |
| OFL_ShareTechMono.txt | 4,429 | google/fonts `ofl/sharetechmono/OFL.txt` | — |
| ZhiMangXing-Regular.ttf | 4,063,532 | github.com/google/fonts `ofl/zhimangxing/` | 亡语的血字（`LastWords.cs`，经 `Assets/_Game/Multiplayer/Menu/Resources/LastWordsFont.asset`）；缺的字（常用 6,763 个汉字以外）回落到 Noto Sans SC |
| OFL_ZhiMangXing.txt | 4,397 | google/fonts `ofl/zhimangxing/OFL.txt` | — |

- 下载后用 `git hash-object` 核对过，和 GitHub 上的文件一致。
- Noto Sans SC 是简体中文字库，拉丁字母、数字、箭头、日文假名也都带着。对照表里用到的每个字，`GameTextTests` 都会查这套字体里有没有。
- 字体导入设置（字号、渲染方式）由 `Assets/_Game/Localization/Editor/GameTextSetup.cs` 设置，菜单 HakoOnna → Localization → Set Up Font。
- 用户 2026-11-29 批准下载（“都按推荐，可以下载”）；三种都只要 Regular（界面会话）。
- 志莽行书（Zhi Mang Xing）：用户 2026-12-06 看过四种毛笔字样张后选定（“志莽但是字体要小一点，更细一点”），只下载这一种；`git hash-object` 和 GitHub 上的一致。
