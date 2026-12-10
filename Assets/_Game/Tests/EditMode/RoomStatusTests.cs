using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    public sealed class RoomStatusTests
    {
        private static RoomStatus.Info Room(int players, string owner = "大辅", bool started = false) => new RoomStatus.Info
        {
            Version = "0.1.0-1203.2350",
            Owner = owner,
            Players = players,
            Started = started,
        };

        [Test]
        public void QueriesAndClaimsReadBackAndAnythingElseIsIgnored()
        {
            var query = RoomStatus.Request(RoomStatus.Kind.Query, 0xA1B2C3D4);
            Assert.AreEqual(RoomStatus.PacketSize, query.Length);
            Assert.IsTrue(RoomStatus.TryReadRequest(query, query.Length, out var kind, out var token));
            Assert.AreEqual(RoomStatus.Kind.Query, kind);
            Assert.AreEqual(0xA1B2C3D4, token);

            var claim = RoomStatus.Request(RoomStatus.Kind.Claim, 7);
            Assert.IsTrue(RoomStatus.TryReadRequest(claim, claim.Length, out kind, out token));
            Assert.AreEqual(RoomStatus.Kind.Claim, kind);
            Assert.AreEqual(7u, token);

            Assert.IsFalse(RoomStatus.TryReadRequest(query, RoomStatus.PacketSize - 1, out _, out _),
                "a short request would get a longer answer back");
            var foreign = (byte[])query.Clone();
            foreign[0] = (byte)'X';
            Assert.IsFalse(RoomStatus.TryReadRequest(foreign, foreign.Length, out _, out _));
            var newer = (byte[])query.Clone();
            newer[4] = RoomStatus.Format + 1;
            Assert.IsFalse(RoomStatus.TryReadRequest(newer, newer.Length, out _, out _));
            var answer = RoomStatus.Reply(1, Room(2));
            var padded = new byte[RoomStatus.PacketSize];
            System.Buffer.BlockCopy(answer, 0, padded, 0, answer.Length);
            Assert.IsFalse(RoomStatus.TryReadRequest(padded, padded.Length, out _, out _), "an answer is not a request");
            Assert.IsFalse(RoomStatus.TryReadRequest(null, 0, out _, out _));
        }

        [Test]
        public void AnAnswerCarriesTheRoomAndIsNeverLongerThanTheQuestion()
        {
            var room = Room(3, "小林 Ayaka", true);
            room.Claimed = true;
            room.Granted = true;
            var packet = RoomStatus.Reply(42, room);
            Assert.LessOrEqual(packet.Length, RoomStatus.PacketSize);
            Assert.IsTrue(RoomStatus.TryReadReply(packet, packet.Length, out var token, out var read));
            Assert.AreEqual(42u, token);
            Assert.AreEqual("0.1.0-1203.2350", read.Version);
            Assert.AreEqual("小林 Ayaka", read.Owner);
            Assert.AreEqual(3, read.Players);
            Assert.IsTrue(read.Started);
            Assert.IsTrue(read.Claimed);
            Assert.IsTrue(read.Granted);

            Assert.IsFalse(RoomStatus.TryReadReply(packet, packet.Length - 3, out _, out _), "a cut answer");
            var query = RoomStatus.Request(RoomStatus.Kind.Query, 42);
            Assert.IsFalse(RoomStatus.TryReadReply(query, query.Length, out _, out _), "a question is not an answer");
        }

        [Test]
        public void ALongNameOrVersionIsCutToFit()
        {
            var room = Room(LobbyRules.Capacity, new string('龍', 40));
            room.Version = new string('9', 200);
            var packet = RoomStatus.Reply(1, room);
            Assert.LessOrEqual(packet.Length, RoomStatus.PacketSize);
            Assert.IsTrue(RoomStatus.TryReadReply(packet, packet.Length, out _, out var read));
            Assert.AreEqual(LobbyRules.MaxNameLength, read.Owner.Length, "names are cut like the room cuts them");
            Assert.AreEqual(40, read.Version.Length);
            Assert.IsTrue(read.Full);

            // Sixteen characters outside the basic plane: eight pairs, never half of one.
            var emoji = RoomStatus.Reply(1, Room(1, string.Concat(System.Linq.Enumerable.Repeat("\U0001F47B", 8))));
            Assert.IsTrue(RoomStatus.TryReadReply(emoji, emoji.Length, out _, out read));
            Assert.AreEqual(16, read.Owner.Length);
            Assert.IsFalse(char.IsHighSurrogate(read.Owner[read.Owner.Length - 1]));
        }

        [Test]
        public void OnlyRoomsWithPeopleAreListedAndOnlyEmptyUnheldOnesAreFree()
        {
            Assert.IsFalse(Room(0).Listed);
            Assert.IsTrue(Room(0).Free);
            Assert.IsTrue(Room(1).Listed);
            Assert.IsFalse(Room(1).Free);
            var held = Room(0);
            held.Claimed = true;
            Assert.IsFalse(held.Free, "held for someone opening it");
            Assert.IsFalse(Room(0, started: true).Free);
            Assert.IsFalse(Room(6).Full, "a full match leaves room for the two watchers");
            Assert.IsFalse(Room(LobbyRules.Capacity - 1).Full);
            Assert.IsTrue(Room(LobbyRules.Capacity).Full);
        }

        [Test]
        public void AClaimHoldsAnEmptyRoomForItsOwnerAWhile()
        {
            var hold = new RoomStatus.Hold();
            Assert.IsFalse(hold.Active(0));
            Assert.IsTrue(hold.TryClaim(1, 0, 0, false));
            Assert.IsTrue(hold.Active(RoomStatus.ClaimSeconds - .1));
            Assert.IsFalse(hold.TryClaim(2, 1, 0, false), "someone else's claim waits");
            Assert.IsTrue(hold.TryClaim(1, 5, 0, false), "the same claim again renews it");
            Assert.IsTrue(hold.Active(5 + RoomStatus.ClaimSeconds - .1));
            Assert.IsFalse(hold.Active(5 + RoomStatus.ClaimSeconds));
            Assert.IsTrue(hold.TryClaim(2, 5 + RoomStatus.ClaimSeconds, 0, false), "after it runs out, anyone");
            hold.Release();
            Assert.IsFalse(hold.Active(5 + RoomStatus.ClaimSeconds));
            Assert.IsFalse(hold.TryClaim(3, 100, 1, false), "not while someone is in");
            Assert.IsFalse(hold.TryClaim(3, 100, 0, true), "not once the match has started");
        }
    }
}
