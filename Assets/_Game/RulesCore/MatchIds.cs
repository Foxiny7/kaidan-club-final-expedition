using System.Collections.Generic;

namespace HakoOnna.Rules
{
    // Who is who for the length of a match, whatever connection they are on (the user, 2026-12-04: “掉线中途重连加入”).
    // A player's number in a match is the number of the connection they first came in on (LobbyRules.Member.Id): the
    // rules, the seats, the roster and the teammate column all go by it and never change. A player who comes back
    // after a lost connection is on a new connection with a new number; the server keeps here which match number
    // that connection stands for. Connections that never came back stand for themselves, so nothing is kept for them.
    public sealed class MatchIds
    {
        // Only the connections of players who came back: connection → match number.
        private readonly Dictionary<ulong, ulong> matchOfClient = new Dictionary<ulong, ulong>();

        public int Count => matchOfClient.Count;

        // The match number a connection stands for.
        public ulong MatchOf(ulong client) => matchOfClient.TryGetValue(client, out ulong match) ? match : client;

        // The connection a match number is on now. A player who never came back: their own number (which may be a
        // connection that is gone: the caller asks the network whether it is still there).
        public ulong ClientOf(ulong match)
        {
            foreach (var pair in matchOfClient)
                if (pair.Value == match) return pair.Key;
            return match;
        }

        // `client` is the connection `match` came back on. Whatever connection stood for it before no longer does.
        public void Bind(ulong client, ulong match)
        {
            ulong before = ClientOf(match);
            if (before != match) matchOfClient.Remove(before);
            matchOfClient.Remove(client);
            if (client != match) matchOfClient[client] = match;
        }

        // The connection is gone. False: it stood for itself and nothing was kept.
        public bool Forget(ulong client) => matchOfClient.Remove(client);

        public void Clear() => matchOfClient.Clear();
    }
}
