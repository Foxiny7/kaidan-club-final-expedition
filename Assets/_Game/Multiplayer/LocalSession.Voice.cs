using System.Collections.Generic;
using System.Linq;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The voice (VoiceChat) as far as the session carries it: who hears from where, and who starts with a walkie-talkie
    // (rework 7.4). Built on the game's own connection, so it works with rooms by address and needs nothing online
    // (the user, 2026-12-03: “还是自己做吧 因为玩家还得连外网”).
    public sealed partial class LocalSession
    {
        private int radioSeed;
        private List<int> radioSeats;

        internal VoiceChat Voice { get; private set; }

        // StartSession and the rooms, once the network runs (from ListenToLoot).
        private void ListenToVoice()
        {
            if (!Voice) Voice = gameObject.AddComponent<VoiceChat>();
            Voice.Begin(this, manager);
            var messages = manager.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(VoiceChat.UpMessage, Voice.ReceiveUp);
            messages.RegisterNamedMessageHandler(VoiceChat.DownMessage, Voice.ReceiveDown);
            ListenToTeam();   // the teammate column (LocalSession.Team.cs, rework 7.11)
        }

        // Clients and server: in a room's lobby, before its match. Everyone in it talks to everyone there, her seat too
        // (the user, 2026-12-04: "在游戏房间大厅就可以开麦说话", all may talk); the match's rules take over at its start.
        internal bool LobbyVoice => roomMode && lobby != null && !lobby.Started && manager && manager.IsListening;

        // Server: this client is in the lobby, so its voice goes to the lobby and the lobby's comes to it.
        internal bool LobbyMember(ulong client) => LobbyVoice && lobby.Find(client) != null;

        // The lobby's microphone mark (GameMenu.Lobby.cs): this player is heard talking right now (oneself: is sending).
        internal bool Speaking(ulong client) =>
            Voice && (client == LocalId ? Voice.Talking : Voice.Hearing(client, out _) > 0f);

        // Server: an explorer's client whose pawn is gone and who watches (taken by her, or out of the gate; the rules
        // tell the two apart). Only then do the dead talk to the dead (VoiceChat.Relay).
        internal bool Spectating(ulong client) => spectators.ContainsKey(client);

        // Server: this client is on the dead's channel now: one of the dead who watch, or her (the user, 2026-12-05:
        // “现在死者能和郁子对话”; VoiceChat.Relay / SendDead).
        internal bool WithTheDead(ulong client) => Spectating(client) || hiderClient == client;

        // Server: where a client's ears are, and how far a voice may be from them and still be sent. Her ears are in
        // the container she hides in, or on her while she is out, when they reach further (V1.3 10.1). The dead hear
        // what the teammate they watch hears (Spectator design 4.3); each other they hear from nowhere, apart from
        // this (the user, 2026-12-04; VoiceChat.SendDead). Those who got out of the gate are out of the voice
        // altogether: they neither talk nor hear (the user, 2026-12-03: “逃出去的人不能继续通话”), though they still
        // watch. False: this client hears nobody now.
        internal bool VoiceEar(ulong client, out Vector3 ear, out float range)
        {
            ear = default;
            range = Config.voiceRange;
            if (Rules != null && Rules.FateOf(checked((int)client)) == Fate.Escaped) return false;
            if (hiderClient == client)
            {
                if (Rules == null) return false;
                if (Rules.Phase == HuntPhase.Hidden)
                {
                    int? box = Rules.HakoOnnaContainer;
                    if (!box.HasValue || box.Value < 0 || box.Value >= Containers.Length) return false;
                    ear = Containers[box.Value].transform.position + Vector3.up * .6f;
                    return true;
                }
                if (!Hunt) return false;
                ear = Hunt.ServerPosition + Vector3.up * Config.huntEyeHeight;
                range *= Config.huntVoiceRangeScale;
                return true;
            }
            if (spectators.TryGetValue(client, out var watched))
            {
                if (!watched || !watched.IsSpawned) return false;
                ear = watched.Head;
                return true;
            }
            var pawn = PawnOf((long)client);
            if (!pawn || pawn.Taken) return false;
            ear = pawn.Head;
            return true;
        }

        // Server, as each explorer's pawn comes (NetworkPlayer.InitializeItems): does this seat start with a
        // walkie-talkie? `Radios` seats of those taken, the same for the whole match, drawn first among the explorers
        // who bring no thing of their own (the user, 2026-12-04: “对讲机固定俩台 优先给没自带道具的”). Not in the quick
        // test launches, which place nothing.
        internal bool StartsWithRadio(int seat)
        {
            if (LootSeed == 0 || Rules == null) return false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // The two-process voice check: everyone has one.
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-hakoAllRadios") >= 0) return true;
#endif
            if (radioSeats == null || radioSeed != LootSeed)
            {
                radioSeed = LootSeed;
                var seats = roomMode && lobby != null
                    ? lobby.Members.Where(member => member.IsExplorer).Select(member => member.Seat).ToList()
                    : Enumerable.Range(0, 3).ToList();   // the quick launches with -hakoLoot set up three explorers
                radioSeats = MatchRules.PickRadioSeats(seats, Rules.Items.Radios, new System.Random(LootSeed ^ 0x7AD10));
            }
            return radioSeats.Contains(seat);
        }
    }
}
