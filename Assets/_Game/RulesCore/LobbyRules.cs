using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HakoOnna.Rules
{
    // The room before a match (Docs/HakoOnna_UI_Proposal.md 3.3 and 8.5). Everyone who joins picks a seat, first come
    // first served: one of the five explorers (seat = the character, in ExplorerVisual.Names order) or her seat. The
    // owner starts the match once everyone sits and the others are ready. The first to join owns the room: the host
    // when a player hosts, the first player when it runs on a dedicated server; when the owner leaves, whoever has been
    // in the room longest takes over.
    //
    // The server keeps the real room and sends a copy (Write / Read) to every client after each change; clients ask for
    // changes (Apply on the server) and show the copy.
    //
    // Once the match has started nobody new comes in, but a player whose connection is lost keeps their place for a
    // while (the user, 2026-12-04: “掉线中途重连加入”): the server holds the seat (Hold) and lets back in only the
    // install that sat there (Rejoin), until the hold runs out (Expired). A member keeps its Id for the whole match,
    // whatever connection it is on: the Id is the match's number for that player.
    //
    // Two more seats after hers watch the match without playing in it (the user, 2026-12-05, point 26 of the second
    // playtest: “观战位 2 个”): no pawn, no part in the rules; they watch the explorers as the dead do (SpectatorView).
    // The room holds a full match and both watchers (the user, 2026-12-08: “上限改成8人”), so a watcher never takes a
    // player's place. A watcher writes no last words (the same day: “观战的不能发亡语”; LocalSession.LastWords.cs). A
    // watcher's seat is not held when the connection goes (Hold): there is nothing of theirs in the match to come back to.
    // After the match (the same point: “结束对局后所有人都留在房间”) each player asks to go back to the room (Ask.Back);
    // the server opens the room again for everyone once all have asked, or after a while (LocalSession.Again.cs).
    public sealed class LobbyRules
    {
        public const int ExplorerSeats = 5;
        public const int GhostSeat = ExplorerSeats;
        public const int WatchSeats = 2;
        public const int FirstWatchSeat = GhostSeat + 1;
        public const int SeatCount = FirstWatchSeat + WatchSeats;
        // Everyone a room holds: the five explorers, her and the two watchers.
        public const int Capacity = SeatCount;
        public const int NoSeat = -1;
        public const int MaxNameLength = 16;
        // 【占位】 her and at least three explorers (V1.2 暂定, UI proposal 8.5). Development builds start with anyone.
        public const int DefaultMinExplorers = 3;
        // Bump when a build can no longer play with the one before it.
        public const byte ProtocolVersion = 1;

        // 2: the watch seats and Back (2026-12-05).
        private const byte SnapshotVersion = 2;
        private static readonly byte[] JoinMarker = { (byte)'H', (byte)'K' };

        public enum Ask : byte { Seat = 1, Stand = 2, Ready = 3, Start = 4, Back = 5 }
        public const int MaxInstallLength = 64;
        // Gone: no seat is held for that install (CanRejoin).
        public enum JoinCheck { Ok, Full, Started, Gone }
        public enum StartCheck { Ok, Started, NotOwner, Unseated, NotReady, NoGhost, TooFewExplorers }

        public sealed class Member
        {
            internal Member(ulong id, string name)
            {
                Id = id;
                Name = name;
            }

            public ulong Id { get; }
            public string Name { get; }
            public int Seat { get; internal set; } = NoSeat;
            public bool Ready { get; internal set; }
            public bool Seated => Seat != NoSeat;
            public bool IsGhost => Seat == GhostSeat;
            // On one of the two seats that only watch.
            public bool IsWatcher => Seat >= FirstWatchSeat;
            // One of the five explorers.
            public bool IsExplorer => Seated && Seat < ExplorerSeats;
            // After the match: has asked to go back to the room (Ask.Back).
            public bool Back { get; internal set; }
            // Server only, never in the copy the clients get: the install this player joined from ("" = none: an
            // older build, or a second player from the same install), and whether the connection is lost and the
            // seat held for it, until when (the server's clock, in seconds).
            public string Install { get; internal set; } = "";
            public bool Away { get; internal set; }
            public double HeldUntil { get; internal set; }
        }

        // In the order they joined: the next owner is the first here.
        private readonly List<Member> members = new List<Member>();

        public LobbyRules(int minExplorers, bool needsGhost)
        {
            if (minExplorers < 0 || minExplorers > ExplorerSeats)
                throw new ArgumentOutOfRangeException(nameof(minExplorers));
            MinExplorers = minExplorers;
            NeedsGhost = needsGhost;
        }

        public int MinExplorers { get; }
        public bool NeedsGhost { get; }
        public bool Started { get; private set; }
        public ulong? Owner { get; private set; }
        public IReadOnlyList<Member> Members => members;
        public int ExplorerCount => members.FindAll(m => m.IsExplorer).Count;

        public Member Find(ulong id) => members.Find(m => m.Id == id);

        public Member SeatedAt(int seat) => seat == NoSeat ? null : members.Find(m => m.Seat == seat);

        public JoinCheck CanJoin() => Started ? JoinCheck.Started : members.Count >= Capacity ? JoinCheck.Full : JoinCheck.Ok;

        public bool Join(ulong id, string name) => Join(id, name, "");

        // `install`: the id the player's install made for itself once (the join payload carries it). Two players
        // with the same one (a copied profile, two copies of the game on one PC): the second joins as a player
        // without one, whose seat cannot be held.
        public bool Join(ulong id, string name, string install)
        {
            if (Find(id) != null || CanJoin() != JoinCheck.Ok)
                return false;
            install = CleanInstall(install);
            if (install.Length > 0 && FindInstall(install) != null) install = "";
            members.Add(new Member(id, CleanName(name)) { Install = install });
            if (!Owner.HasValue) Owner = id;
            return true;
        }

        // Back to the room after the match (LocalSession.Again.cs): the room is opened afresh and its players come back
        // in whatever order their screens reconnect; the one who owned it before gets it back on arrival.
        public bool HandOwner(ulong id)
        {
            if (Started || Find(id) == null)
                return false;
            Owner = id;
            return true;
        }

        // ---- A lost connection during the match ----

        public Member FindInstall(string install)
        {
            install = CleanInstall(install);
            return install.Length == 0 ? null : members.Find(m => m.Install == install);
        }

        public bool AnyAway => members.Exists(m => m.Away);

        // The connection of `id` is lost during the match: the seat is held until `until`. False when there is
        // nothing to hold (no match yet, no seat, or a player without an install id): the caller lets them go.
        public bool Hold(ulong id, double until)
        {
            var member = Find(id);
            if (member == null || !Started || !member.Seated || member.IsWatcher || member.Install.Length == 0)
                return false;
            member.Away = true;
            member.HeldUntil = until;
            return true;
        }

        // The same for a player who only watches the match by now: a watch seat, or an explorer taken by her or out of
        // the gate (the user, 2026-12-05: “我已经死亡了当时观战我突然退游戏了 再启动就无法继续观战”). Nothing of
        // theirs waits in the house; the caller says until when they may come back to watch.
        public bool HoldToWatch(ulong id, double until)
        {
            var member = Find(id);
            if (member == null || !Started || !member.Seated || member.IsGhost || member.Install.Length == 0)
                return false;
            member.Away = true;
            member.HeldUntil = until;
            return true;
        }

        // May this install come back into the match now? Ok only while its seat is held.
        public JoinCheck CanRejoin(string install, double now)
        {
            var member = FindInstall(install);
            return Started && member != null && member.Away && now < member.HeldUntil ? JoinCheck.Ok : JoinCheck.Gone;
        }

        // The install is back: its member, with the Id it always had. Null when no seat is held for it.
        public Member Rejoin(string install, double now)
        {
            if (CanRejoin(install, now) != JoinCheck.Ok)
                return null;
            var member = FindInstall(install);
            member.Away = false;
            return member;
        }

        // The seats whose hold has run out. The caller clears up after each and then lets it go (Leave).
        public List<Member> Expired(double now) => members.FindAll(m => m.Away && now >= m.HeldUntil);

        public bool Leave(ulong id)
        {
            var member = Find(id);
            if (member == null)
                return false;
            members.Remove(member);
            if (Owner == id) Owner = members.Count > 0 ? members[0].Id : (ulong?)null;
            return true;
        }

        // Sit down, or move to another free seat. Moving takes back "ready": the others agreed to the old line-up.
        public bool TakeSeat(ulong id, int seat)
        {
            var member = Find(id);
            if (member == null || Started || seat < 0 || seat >= SeatCount)
                return false;
            if (member.Seat == seat)
                return true;
            if (SeatedAt(seat) != null)
                return false;
            member.Seat = seat;
            member.Ready = false;
            return true;
        }

        public bool StandUp(ulong id)
        {
            var member = Find(id);
            if (member == null || Started)
                return false;
            member.Seat = NoSeat;
            member.Ready = false;
            return true;
        }

        public bool SetReady(ulong id, bool ready)
        {
            var member = Find(id);
            if (member == null || Started || !member.Seated)
                return false;
            member.Ready = ready;
            return true;
        }

        // What still stops `by` from starting, first thing first. The owner's own "ready" is the start itself.
        public StartCheck CanStart(ulong by)
        {
            if (Started) return StartCheck.Started;
            if (Owner != by) return StartCheck.NotOwner;
            if (members.Exists(m => !m.Seated)) return StartCheck.Unseated;
            if (members.Exists(m => m.Id != by && !m.Ready)) return StartCheck.NotReady;
            if (NeedsGhost && SeatedAt(GhostSeat) == null) return StartCheck.NoGhost;
            if (ExplorerCount < MinExplorers) return StartCheck.TooFewExplorers;
            return StartCheck.Ok;
        }

        public bool Start(ulong by)
        {
            if (CanStart(by) != StartCheck.Ok)
                return false;
            Started = true;
            foreach (var member in members) member.Back = false;
            return true;
        }

        // After the match: `id` asks to go back to the room. The caller (the server) knows whether the match is over.
        public bool GoBack(ulong id)
        {
            var member = Find(id);
            if (member == null || !Started)
                return false;
            member.Back = true;
            return true;
        }

        // Everyone still connected has asked to go back (and somebody is there to ask).
        public bool EveryoneBack => members.Exists(m => !m.Away) && members.TrueForAll(m => m.Away || m.Back);

        // A request from a client, checked here on the server.
        public bool Apply(ulong from, Ask ask, int argument)
        {
            switch (ask)
            {
                case Ask.Seat: return TakeSeat(from, argument);
                case Ask.Stand: return StandUp(from);
                case Ask.Ready: return SetReady(from, argument != 0);
                case Ask.Start: return Start(from);
                case Ask.Back: return GoBack(from);
                default: return false;
            }
        }

        // One line, no control characters, at most MaxNameLength characters (never half of a surrogate pair). An empty
        // name stays empty: each client shows its own word for a player without one.
        public static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "";
            var text = new StringBuilder(name.Length);
            foreach (char c in name)
                text.Append(char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c);
            var clean = text.ToString().Trim();
            while (clean.Contains("  ")) clean = clean.Replace("  ", " ");
            if (clean.Length > MaxNameLength)
                clean = clean.Substring(0, char.IsHighSurrogate(clean[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength);
            return clean.TrimEnd();
        }

        // What the player typed to join: a name or an address, with ":port" if it is not the default; an IPv6 address
        // takes its port in brackets ("[::1]:7777"). False if nothing usable is there.
        public static bool TryParseAddress(string text, ushort defaultPort, out string host, out ushort port)
        {
            host = "";
            port = defaultPort;
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.IndexOfAny(new[] { ' ', '\t', '/', '\\' }) >= 0)
                return false;
            if (text[0] == '[')
            {
                int close = text.IndexOf(']');
                if (close < 2) return false;
                host = text.Substring(1, close - 1);
                var rest = text.Substring(close + 1);
                return rest.Length == 0 || rest[0] == ':' && TryParsePort(rest.Substring(1), out port);
            }
            int colon = text.IndexOf(':');
            if (colon >= 0 && colon == text.LastIndexOf(':'))
            {
                host = text.Substring(0, colon);
                return host.Length > 0 && TryParsePort(text.Substring(colon + 1), out port);
            }
            // A name, an IPv4 address, or an IPv6 one without brackets (which keeps the default port).
            host = text;
            return true;
        }

        public static bool TryParsePort(string text, out ushort port)
        {
            port = 0;
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > 5) return false;
            foreach (char c in text)
                if (c < '0' || c > '9') return false;
            int value = int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (value < 1 || value > ushort.MaxValue) return false;
            port = (ushort)value;
            return true;
        }

        // ---- What travels ----

        // The room as the server sends it to the clients.
        public byte[] Write()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(SnapshotVersion);
                writer.Write((byte)MinExplorers);
                writer.Write(NeedsGhost);
                writer.Write(Started);
                writer.Write(Owner.HasValue);
                writer.Write(Owner ?? 0UL);
                writer.Write((byte)members.Count);
                foreach (var member in members)
                {
                    writer.Write(member.Id);
                    writer.Write(member.Name);
                    writer.Write((sbyte)member.Seat);
                    writer.Write(member.Ready);
                    writer.Write(member.Back);
                }
                writer.Flush();
                return stream.ToArray();
            }
        }

        // A client's copy of the room; null if the bytes are not one.
        public static LobbyRules Read(byte[] data)
        {
            if (data == null)
                return null;
            try
            {
                using (var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8))
                {
                    if (reader.ReadByte() != SnapshotVersion)
                        return null;
                    int minExplorers = reader.ReadByte();
                    bool needsGhost = reader.ReadBoolean();
                    if (minExplorers > ExplorerSeats)
                        return null;
                    var room = new LobbyRules(minExplorers, needsGhost) { Started = reader.ReadBoolean() };
                    bool owned = reader.ReadBoolean();
                    ulong owner = reader.ReadUInt64();
                    room.Owner = owned ? owner : (ulong?)null;
                    int count = reader.ReadByte();
                    if (count > Capacity)
                        return null;
                    for (int i = 0; i < count; i++)
                    {
                        var member = new Member(reader.ReadUInt64(), CleanName(reader.ReadString()));
                        int seat = reader.ReadSByte();
                        member.Seat = seat >= 0 && seat < SeatCount ? seat : NoSeat;
                        member.Ready = reader.ReadBoolean();
                        member.Back = reader.ReadBoolean();
                        room.members.Add(member);
                    }
                    return room;
                }
            }
            catch (EndOfStreamException) { return null; }
            catch (IOException) { return null; }
            catch (ArgumentException) { return null; }
        }

        // What a client sends with its connection request: a marker, the protocol, the build's version and the
        // player's name. The quick test launches (-hakoMode) send a single byte instead, which this tells apart.
        public static byte[] JoinPayload(string buildVersion, string name) => JoinPayload(buildVersion, name, "", false);

        // With the install's own id, and whether this is a knock to come back into a match that is running (the
        // menu's 重新加入对局) rather than a new join. A payload without the two is a new player without an id.
        public static byte[] JoinPayload(string buildVersion, string name, string install, bool rejoin)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(JoinMarker);
                writer.Write(ProtocolVersion);
                writer.Write(buildVersion ?? "");
                writer.Write(CleanName(name));
                install = CleanInstall(install);
                if (install.Length > 0 || rejoin)
                {
                    writer.Write(install);
                    writer.Write(rejoin);
                }
                writer.Flush();
                return stream.ToArray();
            }
        }

        // An install's id as it is kept: letters, digits and dashes (a GUID), at most MaxInstallLength of them;
        // anything else is no id.
        public static string CleanInstall(string install)
        {
            if (string.IsNullOrEmpty(install) || install.Length > MaxInstallLength)
                return "";
            foreach (char c in install)
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c == '-'))
                    return "";
            return install;
        }

        public static bool TryReadJoin(byte[] payload, out string buildVersion, out string name) =>
            TryReadJoin(payload, out buildVersion, out name, out _, out _);

        // False for anything that is not a join from this protocol (the quick launches' byte, an older build, noise).
        public static bool TryReadJoin(byte[] payload, out string buildVersion, out string name, out string install, out bool rejoin)
        {
            install = "";
            rejoin = false;
            buildVersion = "";
            name = "";
            if (payload == null || payload.Length < JoinMarker.Length + 1 || payload.Length > 256 ||
                payload[0] != JoinMarker[0] || payload[1] != JoinMarker[1] || payload[2] != ProtocolVersion)
                return false;
            try
            {
                using (var reader = new BinaryReader(new MemoryStream(payload, 3, payload.Length - 3), Encoding.UTF8))
                {
                    buildVersion = reader.ReadString();
                    name = CleanName(reader.ReadString());
                    // The install's id and the knock to come back: not in a payload from before them.
                    if (reader.BaseStream.Position < reader.BaseStream.Length)
                    {
                        install = CleanInstall(reader.ReadString());
                        rejoin = reader.ReadBoolean();
                    }
                    return true;
                }
            }
            catch (EndOfStreamException) { return false; }
            catch (IOException) { return false; }
            catch (ArgumentException) { return false; }
        }
    }
}
