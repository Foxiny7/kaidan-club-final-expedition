using System;
using HakoOnna.Localization;
using UnityEngine;
using UnityEngine.UIElements;

namespace HakoOnna.Multiplayer
{
    // The way back into a match after a lost connection (the user, 2026-12-04: “掉线中途重连加入”;
    // LocalSession.Rejoin.cs keeps which room it was and for how long the seat may still be held).
    // 重新加入对局 is the first word of the main menu while such a match is remembered and is not there otherwise;
    // and when the menu comes back because the connection was lost, its notice offers the same at once.
    internal sealed partial class GameMenu
    {
        private Item rejoinItem;

        // BuildMain, before the other words.
        private void AddRejoin(Page page, VisualElement list)
        {
            rejoinItem = Word(page, list, "menu.rejoin", Rejoin);
            ShowRejoin(false);
            page.refresh.Add(() => ShowRejoin(ready && session && !session.InRoom && session.RejoinLeft > 0f));
        }

        // Hidden as the room list hides its unused rows: not drawn, and skipped by the keys.
        private void ShowRejoin(bool on)
        {
            var word = rejoinItem.element;
            if (word.enabledSelf == on) return;
            word.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            word.SetEnabled(on);
        }

        private void Rejoin()
        {
            creating = false;
            if (!session.Rejoin())
            {
                Notice("dialog.rejoinGone");
                return;
            }
            connectingKey = "menu.rejoining";
            connectingTo = "";
            Reset(PageId.Connecting);
        }

        // HouseReady: the menu is back because the connection was lost. True: the match may still be going on, and
        // the notice offered the way back instead of only saying so.
        private bool OfferRejoin(string notice)
        {
            if (notice != "dialog.lost" || !session || session.RejoinLeft <= 0f) return false;
            // The same few words as any lost connection; the button says the rest (the user, 2026-12-06: “这个的提示词只保留
            // 与房间的连接断开”).
            ShowDialog(GameText.Get("dialog.lost"), ("menu.rejoin", (Action)Rejoin), ("dialog.cancel", (Action)null));
            return true;
        }
    }
}
