using System;
using System.Text;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The dead's last words (the user, 2026-12-05: “新增死者的亡语，死亡的玩家可以打字在现在观战的玩家屏幕浮现透明血字体红色的
    // 字在屏幕”). One of the dead who watches a living explorer types a line (LastWordsBox, Enter in SpectatorView); the
    // server sends it to that explorer's screen alone, which lets it float up in translucent blood-red letters round the
    // middle of their first-person picture (LastWordsView). Not to the dead who watch them, the writer included (the
    // user, 2026-12-06), not to her, not to the other living, and no sound in the house. Without a name 【建议】: the
    // living are not told who it was.
    // Only the dead write: not those out of the gate, and not the watchers on the watch seats (the user, 2026-12-08:
    // “观战的不能发亡语”). Their screens never open the box (SpectatorView.Dead is false for them), and the server takes
    // a line only from a player the rules have as taken (LastWordsFrom; a watcher has no part in the rules).
    public sealed partial class LocalSession
    {
        private const string LastWordsMessage = "Hako/LastWords";
        // 【建议】 how long a line may be, and how often one of the dead may write.
        internal const int LastWordsChars = 24;
        private const float LastWordsEvery = 4f;

        private readonly System.Collections.Generic.Dictionary<ulong, float> lastWordsAt = new System.Collections.Generic.Dictionary<ulong, float>();

        // From ListenToRoom.
        private void ListenToLastWords() =>
            manager.CustomMessagingManager.RegisterNamedMessageHandler(LastWordsMessage, ReceiveLastWords);

        // Every screen: what may go over the network and onto a screen (no line breaks or other control characters,
        // the spaces closed up, at most LastWordsChars, never half a character pair).
        internal static string CleanLastWords(string words)
        {
            if (string.IsNullOrEmpty(words)) return "";
            var clean = new StringBuilder(words.Length);
            bool space = false;
            foreach (char c in words)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    space = clean.Length > 0;
                    continue;
                }
                if (space) clean.Append(' ');
                space = false;
                clean.Append(c);
            }
            int most = LastWordsChars;
            if (clean.Length > most)
            {
                if (char.IsHighSurrogate(clean[most - 1])) most--;
                clean.Length = most;
            }
            return clean.ToString().Trim();
        }

        // This screen's player is one of the dead who watch someone: they may write.
        internal bool MayWriteLastWords => roomMode && manager && manager.IsListening && !MatchOver && SpectatorView.Current &&
                                           SpectatorView.Current.Dead && SpectatorView.Current.Target;

        // The box's Enter: off to the server.
        internal void SayLastWords(string words)
        {
            words = CleanLastWords(words);
            if (words.Length == 0 || !MayWriteLastWords) return;
            if (manager.IsServer)
            {
                LastWordsFrom(manager.LocalClientId, words);
                return;
            }
            using (var writer = new FastBufferWriter(256, Allocator.Temp))
            {
                writer.WriteValueSafe(words);
                manager.CustomMessagingManager.SendNamedMessage(LastWordsMessage, NetworkManager.ServerClientId, writer);
            }
        }

        private void ReceiveLastWords(ulong sender, FastBufferReader reader)
        {
            string words;
            try { reader.ReadValueSafe(out words); }
            catch (OverflowException) { return; }
            if (manager.IsServer)
            {
                LastWordsFrom(sender, words);
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            LastWordsHeard++;
            LastWordsLast = CleanLastWords(words);
#endif
            if (!Application.isBatchMode) LastWordsView.Show(CleanLastWords(words));
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // RunLocalNetwork.ps1 -Dead: how many lines reached this screen, and the last.
        internal static int LastWordsHeard;
        internal static string LastWordsLast = "";
#endif

        // Server: one of the dead, watching a living explorer, wrote this.
        private void LastWordsFrom(ulong client, string words)
        {
            words = CleanLastWords(words);
            ulong id = MatchOf(client);
            if (words.Length == 0 || Rules == null || MatchOver || Rules.FateOf(checked((int)id)) != Fate.Taken) return;
            if (!spectators.TryGetValue(id, out var target) || !target || !target.IsSpawned || target.Taken) return;
            float now = Time.realtimeSinceStartup;
            if (lastWordsAt.TryGetValue(id, out float at) && now - at < LastWordsEvery) return;
            lastWordsAt[id] = now;
            // Only the watched explorer's screen (the user, 2026-12-06: “所有正在观战这个人的死者，包括你自己看不到 当时对方看的到”).
            if (!Online(target.MatchId, out ulong living)) return;
            if (living == manager.LocalClientId)
            {
                if (!Application.isBatchMode) LastWordsView.Show(words);
            }
            else if (manager.ConnectedClients.ContainsKey(living))
            {
                using (var writer = new FastBufferWriter(256, Allocator.Temp))
                {
                    writer.WriteValueSafe(words);
                    manager.CustomMessagingManager.SendNamedMessage(LastWordsMessage, living, writer);
                }
            }
            Debug.Log("[Hako] Player " + id + " wrote last words to the screens watching player " + target.MatchId + ".");
        }
    }
}
