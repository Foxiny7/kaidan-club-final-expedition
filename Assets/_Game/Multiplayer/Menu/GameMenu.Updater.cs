using HakoOnna.Localization;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The update at launch on the menu's side (GameUpdater; the user, 2026-12-04: forced, before the main menu). The
    // check runs while the house loads behind the loading page; the main menu waits for it. The loading page shows
    // what it does (checking, MB come down so far); a release that is ready goes in at once: the updater starts and the
    // game quits, to start again as the new one. A download that fails asks 重试 or 退出游戏. No answer from the
    // server: the menu comes as it would have.
    internal sealed partial class GameMenu
    {
        private GameUpdater updater;
        private bool houseWaiting, updateFailedShown, updateInstalling;
        private UnityEngine.UIElements.Label loadingLabel;

        private void BeginUpdateCheck() => updater = GameUpdater.Begin();

        // HouseReady: true while the update has not decided; HouseReady runs again once it has.
        private bool HoldForUpdate()
        {
            if (updater == null || updater.State == GameUpdater.Phase.Off || updater.State == GameUpdater.Phase.Current)
                return false;
            houseWaiting = true;
            return true;
        }

        // Every frame.
        private void TickUpdater()
        {
            if (updater == null) return;
            switch (updater.State)
            {
                case GameUpdater.Phase.Off:
                case GameUpdater.Phase.Current:
                    if (houseWaiting)
                    {
                        houseWaiting = false;
                        HouseReady();
                    }
                    break;
                case GameUpdater.Phase.Ready:
                    if (updateInstalling) break;
                    updateInstalling = true;
                    if (updater.Install()) Application.Quit();
                    break;
                case GameUpdater.Phase.Failed:
                    if (updateFailedShown) break;
                    updateFailedShown = true;
                    updateInstalling = false;
                    // The loading page's line under the notice stops counting.
                    if (loadingLabel != null) loadingLabel.text = GameText.Get(loadingKey);
                    ShowDialog(GameText.Get("update.failed", updater.Failure ?? ""),
                        ("update.retry", () =>
                        {
                            updateFailedShown = false;
                            updater.Retry();
                        }),
                        ("menu.quit", () => Application.Quit()));
                    break;
            }
        }

        // The loading page's line while the update works; null for the page's own.
        private string UpdateLine()
        {
            if (updater == null) return null;
            switch (updater.State)
            {
                case GameUpdater.Phase.Checking:
                    return houseWaiting ? GameText.Get("update.checking") : null;
                case GameUpdater.Phase.Downloading:
                    return GameText.Get("update.downloading", updater.NewVersion ?? "",
                        Megabytes(updater.Done), Megabytes(updater.Total));
                case GameUpdater.Phase.Ready:
                    return GameText.Get("update.installing");
                default:
                    return null;
            }
        }

        private static string Megabytes(long bytes) =>
            (bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
    }
}
