using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    public sealed class LobbyRulesTests
    {
        private const ulong Host = 0, Ann = 1, Ben = 2, Cid = 3, Dee = 4, Eve = 5, Fay = 6, Gus = 7, Hal = 8;

        private static LobbyRules Room() => new LobbyRules(LobbyRules.DefaultMinExplorers, true);

        [Test]
        public void TheFirstToJoinOwnsTheRoomAndTheLongestHereTakesOver()
        {
            var room = Room();
            Assert.IsNull(room.Owner);
            Assert.IsTrue(room.Join(Ann, "Ann"));
            Assert.IsTrue(room.Join(Ben, "Ben"));
            Assert.IsTrue(room.Join(Cid, "Cid"));
            Assert.IsFalse(room.Join(Ben, "Ben again"), "one place per player");
            Assert.AreEqual(Ann, room.Owner);
            Assert.IsTrue(room.Leave(Ann));
            Assert.AreEqual(Ben, room.Owner);
            Assert.IsTrue(room.Leave(Cid));
            Assert.AreEqual(Ben, room.Owner);
            Assert.IsTrue(room.Leave(Ben));
            Assert.IsNull(room.Owner);
            Assert.IsFalse(room.Leave(Ben));
        }

        [Test]
        // Eight (the user, 2026-12-08: “上限改成8人”): a full match and both watchers.
        public void TheRoomHoldsEightAndShutsOnceTheMatchStarts()
        {
            Assert.AreEqual(8, LobbyRules.Capacity);
            var room = new LobbyRules(0, false);
            foreach (var id in new[] { Host, Ann, Ben, Cid, Dee, Eve, Fay, Gus })
                Assert.IsTrue(room.Join(id, "p" + id));
            Assert.AreEqual(LobbyRules.JoinCheck.Full, room.CanJoin());
            Assert.IsFalse(room.Join(Hal, "Hal"));
            room.Leave(Gus);
            Assert.AreEqual(LobbyRules.JoinCheck.Ok, room.CanJoin());
            foreach (var member in room.Members)
            {
                Assert.IsTrue(room.TakeSeat(member.Id, (int)member.Id));
                Assert.IsTrue(room.SetReady(member.Id, true));
            }
            Assert.IsTrue(room.Join(Gus, "Gus"));
            Assert.IsTrue(room.TakeSeat(Gus, LobbyRules.FirstWatchSeat + 1));
            Assert.IsTrue(room.SetReady(Gus, true));
            Assert.AreEqual(5, room.ExplorerCount, "two watchers and her, and still five explorers");
            Assert.AreEqual(LobbyRules.JoinCheck.Full, room.CanJoin());
            Assert.IsTrue(room.Start(Host));
            Assert.AreEqual(LobbyRules.JoinCheck.Started, room.CanJoin());
            Assert.IsFalse(room.Join(Hal, "Hal"));
            Assert.IsFalse(room.TakeSeat(Host, LobbyRules.GhostSeat), "the line-up is fixed once it starts");
            Assert.IsFalse(room.StandUp(Ann));
        }

        [Test]
        public void ASeatHoldsOnePlayerAndMovingTakesBackReady()
        {
            var room = Room();
            room.Join(Ann, "Ann");
            room.Join(Ben, "Ben");
            Assert.IsTrue(room.TakeSeat(Ann, 2));
            Assert.IsFalse(room.TakeSeat(Ben, 2), "no two players on one character");
            Assert.IsTrue(room.TakeSeat(Ben, LobbyRules.GhostSeat));
            Assert.IsTrue(room.SetReady(Ann, true));
            Assert.IsTrue(room.TakeSeat(Ann, 2), "sitting where you sit changes nothing");
            Assert.IsTrue(room.Find(Ann).Ready);
            Assert.IsTrue(room.TakeSeat(Ann, 4));
            Assert.IsFalse(room.Find(Ann).Ready);
            Assert.IsNull(room.SeatedAt(2), "moving frees the old seat");
            Assert.AreEqual(Ann, room.SeatedAt(4).Id);
            Assert.IsFalse(room.TakeSeat(Ann, LobbyRules.SeatCount));
            Assert.IsFalse(room.TakeSeat(Ann, LobbyRules.NoSeat));
            Assert.IsFalse(room.TakeSeat(Cid, 0), "only players in the room sit");
            Assert.IsTrue(room.StandUp(Ann));
            Assert.IsFalse(room.Find(Ann).Seated);
            Assert.IsFalse(room.SetReady(Ann, true), "ready needs a seat");
            Assert.IsTrue(room.Leave(Ben));
            Assert.IsNull(room.SeatedAt(LobbyRules.GhostSeat), "leaving frees the seat");
        }

        [Test]
        public void StartingNeedsHerThreeExplorersEveryoneSeatedAndTheOthersReady()
        {
            var room = Room();
            foreach (var id in new[] { Host, Ann, Ben, Cid })
                room.Join(id, "p" + id);
            Assert.AreEqual(LobbyRules.StartCheck.NotOwner, room.CanStart(Ann));
            Assert.AreEqual(LobbyRules.StartCheck.Unseated, room.CanStart(Host));
            room.TakeSeat(Host, 0);
            room.TakeSeat(Ann, 1);
            room.TakeSeat(Ben, 2);
            room.TakeSeat(Cid, 3);
            Assert.AreEqual(LobbyRules.StartCheck.NotReady, room.CanStart(Host));
            foreach (var id in new[] { Ann, Ben, Cid })
                room.SetReady(id, true);
            Assert.AreEqual(LobbyRules.StartCheck.NoGhost, room.CanStart(Host));
            room.TakeSeat(Cid, LobbyRules.GhostSeat);
            Assert.AreEqual(LobbyRules.StartCheck.NotReady, room.CanStart(Host), "Cid moved, so Cid is not ready");
            room.SetReady(Cid, true);
            Assert.AreEqual(LobbyRules.StartCheck.Ok, room.CanStart(Host));
            Assert.AreEqual(3, room.ExplorerCount);
            room.Leave(Ben);
            Assert.AreEqual(LobbyRules.StartCheck.TooFewExplorers, room.CanStart(Host));
            room.Join(Dee, "Dee");
            room.TakeSeat(Dee, 4);
            room.SetReady(Dee, true);
            Assert.IsFalse(room.Start(Ann), "only the owner starts");
            Assert.IsTrue(room.Start(Host));
            Assert.IsTrue(room.Started);
            Assert.AreEqual(LobbyRules.StartCheck.Started, room.CanStart(Host));
        }

        [Test]
        public void DevelopmentRoomsStartWithWhoeverIsSeated()
        {
            var room = new LobbyRules(0, false);
            room.Join(Host, "Host");
            Assert.AreEqual(LobbyRules.StartCheck.Unseated, room.CanStart(Host));
            room.TakeSeat(Host, LobbyRules.GhostSeat);
            Assert.IsTrue(room.Start(Host), "a room of one, for testing");
        }

        [Test]
        public void RequestsGoThroughTheSameRules()
        {
            var room = new LobbyRules(1, false);
            room.Join(Host, "Host");
            room.Join(Ann, "Ann");
            Assert.IsTrue(room.Apply(Ann, LobbyRules.Ask.Seat, 3));
            Assert.IsFalse(room.Apply(Host, LobbyRules.Ask.Seat, 3));
            Assert.IsTrue(room.Apply(Host, LobbyRules.Ask.Seat, 0));
            Assert.IsFalse(room.Apply(Host, LobbyRules.Ask.Start, 0), "Ann is not ready");
            Assert.IsTrue(room.Apply(Ann, LobbyRules.Ask.Ready, 1));
            Assert.IsFalse(room.Apply(Ann, LobbyRules.Ask.Start, 0));
            Assert.IsTrue(room.Apply(Ann, LobbyRules.Ask.Stand, 0));
            Assert.IsFalse(room.Find(Ann).Ready);
            Assert.IsFalse(room.Apply(Ann, (LobbyRules.Ask)99, 0));
            Assert.IsTrue(room.Apply(Ann, LobbyRules.Ask.Seat, 1));
            Assert.IsTrue(room.Apply(Ann, LobbyRules.Ask.Ready, 1));
            Assert.IsTrue(room.Apply(Host, LobbyRules.Ask.Start, 0));
        }

        [Test]
        public void ClientsGetAnExactCopy()
        {
            var room = Room();
            room.Join(Ann, "Ann");
            room.Join(Ben, "小野");
            room.Join(Cid, "");
            room.TakeSeat(Ann, LobbyRules.GhostSeat);
            room.TakeSeat(Ben, 1);
            room.SetReady(Ben, true);
            room.Leave(Ann);
            var copy = LobbyRules.Read(room.Write());
            Assert.IsNotNull(copy);
            Assert.AreEqual(room.Owner, copy.Owner);
            Assert.AreEqual(room.Started, copy.Started);
            Assert.AreEqual(room.MinExplorers, copy.MinExplorers);
            Assert.AreEqual(room.NeedsGhost, copy.NeedsGhost);
            Assert.AreEqual(room.Members.Count, copy.Members.Count);
            for (int i = 0; i < room.Members.Count; i++)
            {
                Assert.AreEqual(room.Members[i].Id, copy.Members[i].Id);
                Assert.AreEqual(room.Members[i].Name, copy.Members[i].Name);
                Assert.AreEqual(room.Members[i].Seat, copy.Members[i].Seat);
                Assert.AreEqual(room.Members[i].Ready, copy.Members[i].Ready);
            }
            Assert.IsNull(LobbyRules.Read(null));
            Assert.IsNull(LobbyRules.Read(new byte[] { 1, 2 }));
            Assert.IsNull(LobbyRules.Read(new byte[] { 9, 3, 1, 0, 0 }));
        }

        [Test]
        public void TheJoinRequestCarriesTheBuildAndTheNameAndIsToldApartFromTheTestByte()
        {
            Assert.IsTrue(LobbyRules.TryReadJoin(LobbyRules.JoinPayload("0.1.0", "  由香 "), out var version, out var name));
            Assert.AreEqual("0.1.0", version);
            Assert.AreEqual("由香", name);
            Assert.IsFalse(LobbyRules.TryReadJoin(new byte[] { 1 }, out _, out _), "the -hakoMode launches send one byte");
            Assert.IsFalse(LobbyRules.TryReadJoin(new byte[] { 0 }, out _, out _));
            Assert.IsFalse(LobbyRules.TryReadJoin(null, out _, out _));
            var older = LobbyRules.JoinPayload("0.1.0", "Ann");
            older[2] = LobbyRules.ProtocolVersion + 1;
            Assert.IsFalse(LobbyRules.TryReadJoin(older, out _, out _));
            var cut = LobbyRules.JoinPayload("0.1.0", "Ann");
            System.Array.Resize(ref cut, 5);
            Assert.IsFalse(LobbyRules.TryReadJoin(cut, out _, out _));
        }

        [Test]
        public void AddressesTakeAnOptionalPort()
        {
            Assert.IsTrue(LobbyRules.TryParseAddress(" 192.168.1.5 ", 7777, out var host, out var port));
            Assert.AreEqual(("192.168.1.5", (ushort)7777), (host, port));
            Assert.IsTrue(LobbyRules.TryParseAddress("hako.example.com:9000", 7777, out host, out port));
            Assert.AreEqual(("hako.example.com", (ushort)9000), (host, port));
            Assert.IsTrue(LobbyRules.TryParseAddress("[::1]:7000", 7777, out host, out port));
            Assert.AreEqual(("::1", (ushort)7000), (host, port));
            Assert.IsTrue(LobbyRules.TryParseAddress("[fe80::1]", 7777, out host, out port));
            Assert.AreEqual(("fe80::1", (ushort)7777), (host, port));
            Assert.IsTrue(LobbyRules.TryParseAddress("fe80::1", 7777, out host, out port), "IPv6 without brackets keeps the default port");
            Assert.AreEqual(("fe80::1", (ushort)7777), (host, port));
            foreach (var bad in new[] { "", "   ", null, ":7777", "host:", "host:0", "host:65536", "host:77a", "a b", "[::1", "[]:1", "[::1]7777", "http://x" })
                Assert.IsFalse(LobbyRules.TryParseAddress(bad, 7777, out _, out _), bad ?? "null");
            Assert.IsTrue(LobbyRules.TryParsePort("65535", out port));
            Assert.AreEqual(65535, port);
            Assert.IsFalse(LobbyRules.TryParsePort("-1", out _));
            Assert.IsFalse(LobbyRules.TryParsePort("+80", out _));
        }

        // Point 26 of the second playtest (the user, 2026-12-05): two seats that only watch, and the way back to the room.
        [Test]
        public void TheTwoWatchSeatsTakeNoPartInTheMatch()
        {
            var room = new LobbyRules(1, true);
            Assert.IsTrue(room.Join(Host, "Host", "install-host"));
            Assert.IsTrue(room.Join(Ann, "Ann", "install-ann"));
            Assert.IsTrue(room.Join(Ben, "Ben", "install-ben"));
            Assert.IsTrue(room.Join(Cid, "Cid", "install-cid"));
            Assert.IsTrue(room.TakeSeat(Host, 0));
            Assert.IsTrue(room.TakeSeat(Ann, LobbyRules.GhostSeat));
            Assert.IsTrue(room.TakeSeat(Ben, LobbyRules.FirstWatchSeat));
            Assert.IsFalse(room.TakeSeat(Cid, LobbyRules.FirstWatchSeat), "one watcher per watch seat");
            Assert.IsTrue(room.TakeSeat(Cid, LobbyRules.FirstWatchSeat + 1));
            Assert.AreEqual(LobbyRules.SeatCount, LobbyRules.FirstWatchSeat + LobbyRules.WatchSeats);
            Assert.IsFalse(room.TakeSeat(Cid, LobbyRules.SeatCount));
            var watcher = room.Find(Ben);
            Assert.IsTrue(watcher.IsWatcher && watcher.Seated && !watcher.IsExplorer && !watcher.IsGhost);
            Assert.IsTrue(room.Find(Host).IsExplorer && !room.Find(Ann).IsExplorer);
            Assert.AreEqual(1, room.ExplorerCount, "watchers are not explorers");
            Assert.AreEqual(LobbyRules.StartCheck.NotReady, room.CanStart(Host), "watchers say they are ready too");
            foreach (var id in new[] { Ann, Ben, Cid }) Assert.IsTrue(room.SetReady(id, true));
            Assert.IsTrue(room.Start(Host));
            Assert.IsFalse(room.Hold(Ben, 100), "nothing of a watcher's waits in the match");
            Assert.IsTrue(room.Hold(Host, 100));
            Assert.AreEqual(LobbyRules.JoinCheck.Gone, room.CanRejoin("install-ben", 0));
            // Coming back to watch (2026-12-05): a watcher's seat is held as one who only watches; never hers.
            Assert.IsFalse(room.HoldToWatch(Ann, 100), "her seat is not one that only watches");
            Assert.IsTrue(room.HoldToWatch(Ben, double.MaxValue));
            Assert.AreEqual(LobbyRules.JoinCheck.Ok, room.CanRejoin("install-ben", 1e9));
            Assert.IsTrue(ReferenceEquals(watcher, room.Rejoin("install-ben", 1e9)));
            Assert.IsFalse(watcher.Away);
            Assert.AreEqual(LobbyRules.Capacity, LobbyRules.SeatCount, "the room holds a full match and both watchers");
        }

        [Test]
        public void AfterTheMatchEveryoneAsksToGoBack()
        {
            var room = new LobbyRules(0, false);
            Assert.IsFalse(room.GoBack(Host), "nobody in the room");
            foreach (var id in new[] { Host, Ann, Ben })
            {
                Assert.IsTrue(room.Join(id, "p" + id, "install-" + id));
                Assert.IsTrue(room.TakeSeat(id, (int)id));
                if (id != Host) Assert.IsTrue(room.SetReady(id, true));
            }
            Assert.IsFalse(room.Apply(Ann, LobbyRules.Ask.Back, 0), "not before the match");
            Assert.IsTrue(room.Start(Host));
            Assert.IsFalse(room.EveryoneBack);
            Assert.IsTrue(room.Apply(Ann, LobbyRules.Ask.Back, 0));
            Assert.IsTrue(room.GoBack(Host));
            Assert.IsFalse(room.EveryoneBack);
            Assert.IsTrue(room.Hold(Ben, 100));
            Assert.IsTrue(room.EveryoneBack, "one whose connection is lost is not waited for");
            var copy = LobbyRules.Read(room.Write());
            Assert.IsTrue(copy.Find(Ann).Back && copy.Find(Host).Back && !copy.Find(Ben).Back, "the clients see who asked");
            Assert.AreEqual(LobbyRules.FirstWatchSeat, LobbyRules.Read(Watching()).Members[0].Seat);
        }

        [Test]
        public void TheOwnerGetsTheRoomBackAfterTheReload()
        {
            var room = new LobbyRules(0, false);
            Assert.IsTrue(room.Join(Ann, "Ann", "install-ann"));
            Assert.IsTrue(room.Join(Host, "Host", "install-host"));
            Assert.AreEqual(Ann, room.Owner, "the first to come back owns the room for now");
            Assert.IsFalse(room.HandOwner(Ben), "not in the room");
            Assert.IsTrue(room.HandOwner(Host));
            Assert.AreEqual(Host, room.Owner);
            Assert.AreEqual(Host, LobbyRules.Read(room.Write()).Owner);
            Assert.IsTrue(room.TakeSeat(Ann, 1) && room.TakeSeat(Host, 0) && room.SetReady(Ann, true) && room.Start(Host));
            Assert.IsFalse(room.HandOwner(Ann), "not once the match has begun");
        }

        private static byte[] Watching()
        {
            var room = new LobbyRules(0, false);
            room.Join(Ann, "Ann");
            room.TakeSeat(Ann, LobbyRules.FirstWatchSeat);
            return room.Write();
        }

        [Test]
        public void NamesAreOneShortLine()
        {
            Assert.AreEqual("", LobbyRules.CleanName(null));
            Assert.AreEqual("", LobbyRules.CleanName(" \t\n "));
            Assert.AreEqual("Kenta Ono", LobbyRules.CleanName(" Kenta\t\tOno\n"));
            Assert.AreEqual(LobbyRules.MaxNameLength, LobbyRules.CleanName(new string('a', 40)).Length);
            // A character outside the BMP straddling the limit is dropped whole, not cut in half.
            var name = new string('a', LobbyRules.MaxNameLength - 1) + "\U0001F47B";
            Assert.AreEqual(new string('a', LobbyRules.MaxNameLength - 1), LobbyRules.CleanName(name));
        }
    }
}
