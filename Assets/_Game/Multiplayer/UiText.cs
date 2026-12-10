using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // What the HUD shows, through the zh / en table (GameText, Docs/HakoOnna_Localization.md): the names the game
    // builds a key for, the font, and the labels on the 3D maps.
    internal static class UiText
    {
        // First thing in every OnGUI: the default skin then draws with Noto Sans SC, which has the Chinese and the
        // English both, rather than with whatever font Windows falls back to for Chinese.
        internal static void Begin()
        {
            var font = GameText.UiFont;
            if (font) GUI.skin.font = font;
            HudSkin.Begin();
        }

        internal static string Item(ItemKind kind) => GameText.Get("item." + kind);

        // By the room's id, so the scene keeps its own labels; a room the table lacks shows its scene label.
        internal static string Room(HouseGraph graph, int room)
        {
            var info = graph.rooms[room];
            return GameText.TryGet("room." + info.id, out var name) ? name : info.label;
        }

        // A container as her screen names it: the room, then the kind (from the scene name, "Oku_YofukuTansu_02").
        internal static string Box(HouseGraph graph, int box)
        {
            string room = Room(graph, graph.RoomOf(box));
            var parts = graph.containers[box].transform.parent.name.Split('_');
            if (parts.Length < 2) return room;
            return room + " " + (GameText.TryGet("box." + parts[1], out var kind) ? kind : parts[1]);
        }

        // By the name the map gives the landmark (HouseMapProxy.landmarkLabels).
        internal static string Landmark(string label) => GameText.TryGet("landmark." + label, out var name) ? name : label;

        // A teammate's given name, by look (ExplorerVisual.Names).
        internal static string Explorer(int character) =>
            GameText.Get("explorer." + ExplorerVisual.Names[character % ExplorerVisual.Names.Length]);

        // The same with the name the player typed for the room: 角色名（玩家名） / Character (Player) (the user,
        // 2026-12-04: “游戏内带上游戏ID”). The character alone where there is no such name (the solo test, the quick
        // launches). The one place this format is made.
        internal static string Explorer(int character, string player) =>
            string.IsNullOrWhiteSpace(player) ? Explorer(character) : GameText.Get("hud.nameWithPlayer", Explorer(character), player.Trim());

        // A name on a 3D map, on one line and centred under the point: as wide as its text, since the English names
        // are longer than the old Japanese ones. In the paper white unless the caller set a colour (GUI.color).
        internal static void Tag(float x, float y, string text)
        {
            var tint = GUI.color;
            GUI.color = Color.white;
            var size = HudSkin.Size(text, 20f);
            HudSkin.Text(new Rect(x - size.x / 2, y, size.x, size.y), text, 20f, tint == Color.white ? HudSkin.Paper : tint);
            GUI.color = tint;
        }
    }
}
