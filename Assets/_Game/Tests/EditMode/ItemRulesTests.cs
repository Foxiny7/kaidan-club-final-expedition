using System;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // What the things in the bag do (MatchRules.Items.cs): rework 2.1, 2.6, section 3, 7.6–7.15.
    public sealed class ItemRulesTests
    {
        private const int Ghost = 1, Explorer = 2, Other = 3, Box = 0, Elsewhere = 1;

        private MatchRules rules;
        private MatchRules.Player explorer, other;
        private double clock;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            rules.AddContainer(Box);
            rules.AddContainer(Elsewhere);
            explorer = rules.AddExplorer(Explorer);
            other = rules.AddExplorer(Other);
            rules.PlaceHakoOnna(Ghost, Box);
            clock = 0;
            rules.AdvanceTo(clock);
        }

        private void Wait(double seconds) => rules.AdvanceTo(clock += seconds);

        private void Give(MatchRules.Player player, ItemKind kind, int times = 1)
        {
            for (int i = 0; i < times; i++) Assert.GreaterOrEqual(player.Receive(kind, 1), 0, kind.ToString());
        }

        // Energy to the cap, out of the container and through the climb.
        private void BringHerOut()
        {
            rules.GainEnergy(1000);
            Assert.IsTrue(rules.StartHunt(Ghost));
            Wait(rules.Hunt.EmergeSeconds + .01);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
        }

        [Test]
        public void TwoTalismansOnHerContainerEndHer()
        {
            Give(explorer, ItemKind.Ofuda, 2);
            Assert.AreEqual(OfudaResult.Sealed, rules.StickOfuda(Explorer, Box));
            Assert.AreEqual(Box, rules.SealedContainer);
            Assert.AreEqual(20, rules.SealLeft, 1e-9);
            Wait(5);
            Assert.AreEqual(OfudaResult.Banished, rules.StickOfuda(Explorer, Box));
            Assert.AreEqual(Ending.Seal, rules.Ending);
            Assert.AreEqual(Rating.S, rules.RatingOf(Explorer), "whoever stuck the second one ended her");
            Assert.AreEqual(Rating.A, rules.RatingOf(Other));
            Assert.IsFalse(explorer.Has(ItemKind.Ofuda));
        }

        [Test]
        public void ATalismanOnTheWrongContainerIsWasted()
        {
            Give(explorer, ItemKind.Ofuda);
            Assert.AreEqual(OfudaResult.Wasted, rules.StickOfuda(Explorer, Elsewhere));
            Assert.AreEqual(-1, rules.SealedContainer);
            Assert.IsFalse(explorer.Has(ItemKind.Ofuda));
            Assert.AreEqual(OfudaResult.Rejected, rules.StickOfuda(Explorer, Box), "none left to stick");
        }

        [Test]
        public void TheSealHoldsHerAndRunsOut()
        {
            Give(explorer, ItemKind.Ofuda);
            rules.GainEnergy(1000);
            Wait(10);
            Assert.IsTrue(rules.CanHunt);
            Assert.AreEqual(OfudaResult.Sealed, rules.StickOfuda(Explorer, Box));
            Assert.IsFalse(rules.CanHunt, "she cannot come out");
            Assert.IsFalse(rules.StartHunt(Ghost));
            Assert.IsFalse(rules.TryTransfer(Ghost, Elsewhere), "she cannot move");
            Assert.IsFalse(rules.ReserveSearch(Other, Box), "nobody opens a sealed container");
            Assert.IsTrue(rules.ReserveSearch(Other, Elsewhere));
            Assert.IsTrue(rules.EndSearch(Other, Elsewhere));
            Wait(20.01);
            Assert.AreEqual(-1, rules.SealedContainer, "the first talisman burned away");
            Assert.IsTrue(rules.CanHunt);
            Assert.IsTrue(rules.TryTransfer(Ghost, Elsewhere));
            // The second one now starts over: she moved, so it is wasted on the old container.
            Give(other, ItemKind.Ofuda);
            Assert.AreEqual(OfudaResult.Wasted, rules.StickOfuda(Other, Box));
        }

        [Test]
        public void SealingPushesOffWhoeverWasOpeningHerContainer()
        {
            Give(explorer, ItemKind.Ofuda);
            Assert.IsTrue(rules.BeginSearch(Other, Box));
            Assert.AreEqual(OfudaResult.Sealed, rules.StickOfuda(Explorer, Box));
            Wait(5);
            Assert.AreEqual(Role.Explorer, other.Role, "the search ended with the seal: nobody is taken");
        }

        [Test]
        public void NoSealOnceTheFireIsLit()
        {
            Give(explorer, ItemKind.Ofuda);
            Give(other, ItemKind.Remains);
            Give(other, ItemKind.Firewood);
            Give(other, ItemKind.Gasoline);
            Give(other, ItemKind.Matches);
            for (int i = 0; i < 4; i++) Assert.IsTrue(rules.FeedFire(Other));
            Assert.IsTrue(rules.SealVoid);
            Assert.AreEqual(OfudaResult.Rejected, rules.StickOfuda(Explorer, Box));
            Assert.IsTrue(explorer.Has(ItemKind.Ofuda), "kept for a rescue");
        }

        [Test]
        public void ATalismanOnHerIsSpentOnlyWhileSheIsOut()
        {
            Give(explorer, ItemKind.Ofuda, 2);
            Assert.IsFalse(rules.SpendOfudaOnHer(Explorer), "she hides");
            BringHerOut();
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Assert.IsTrue(rules.SpendOfudaOnHer(Explorer));
            Assert.AreEqual(Other, rules.Repel());
            Assert.AreEqual(1, explorer.CountOf(ItemKind.Ofuda));
            Assert.IsFalse(rules.SpendOfudaOnHer(Other), "none carried");
        }

        [Test]
        public void TheOneSheHoldsCannotStickATalismanOnHer()
        {
            Give(other, ItemKind.Ofuda);
            BringHerOut();
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Assert.IsFalse(rules.SpendOfudaOnHer(Other), "only the row of keys frees them");
        }

        [Test]
        public void TheRowOfKeysFreesTheOneSheHoldsAndSpendsTheCharmFirst()
        {
            Give(other, ItemKind.Omamori);
            Give(other, ItemKind.Ofuda);
            BringHerOut();
            Assert.IsNull(rules.OfferSelfRescue(new Random(1)), "she holds nobody");
            Assert.IsTrue(rules.Grab(Ghost, Other));
            var keys = rules.OfferSelfRescue(new Random(1));
            Assert.AreEqual(3, keys.Length);
            Assert.IsNull(rules.OfferSelfRescue(new Random(2)), "one try a grab");
            Assert.AreEqual(-1, rules.PressSelfRescue(Explorer, keys[0]), "not the one she holds");
            Wait(.5);
            Assert.AreEqual(0, rules.PressSelfRescue(Other, keys[0]));
            Assert.AreEqual(0, rules.PressSelfRescue(Other, keys[1]));
            Assert.AreEqual(1, rules.PressSelfRescue(Other, keys[2]));
            Assert.IsFalse(other.Has(ItemKind.Omamori));
            Assert.IsTrue(other.Has(ItemKind.Ofuda), "the talisman is kept for the route");
            Assert.IsFalse(rules.SelfRescueSpentOfuda, "a charm");
            Assert.AreEqual(Other, rules.Repel(rules.SelfRescueSpentOfuda));
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase, "freed by a charm, the hunt goes on");
        }

        // The user, 2026-12-10: “改成主动使用符纸还是被动使用符纸都能结束她的猎杀”.
        [Test]
        public void FreedByTheirOwnTalismanTheHuntIsOver()
        {
            Give(other, ItemKind.Ofuda);
            BringHerOut();
            Assert.IsTrue(rules.Grab(Ghost, Other));
            var keys = rules.OfferSelfRescue(new Random(3));
            Assert.AreEqual(0, rules.PressSelfRescue(Other, keys[0]));
            Assert.AreEqual(0, rules.PressSelfRescue(Other, keys[1]));
            Assert.AreEqual(1, rules.PressSelfRescue(Other, keys[2]));
            Assert.IsFalse(other.Has(ItemKind.Ofuda), "the talisman is spent");
            Assert.IsTrue(rules.SelfRescueSpentOfuda);
            Assert.AreEqual(Other, rules.Repel(rules.SelfRescueSpentOfuda));
            Assert.AreEqual(HuntPhase.Returning, rules.Phase, "the hunt is over");
            Assert.AreEqual(Fate.Alive, rules.FateOf(Other));
        }

        [Test]
        public void AWrongKeyOrALateOneFailsAndSpendsNothing()
        {
            Give(other, ItemKind.Ofuda);
            BringHerOut();
            Assert.IsTrue(rules.Grab(Ghost, Other));
            var keys = rules.OfferSelfRescue(new Random(3));
            Assert.AreEqual(-1, rules.PressSelfRescue(Other, (keys[0] + 1) % 4));
            Assert.AreEqual(-1, rules.PressSelfRescue(Other, keys[0]), "no second try this grab");
            Assert.IsTrue(other.Has(ItemKind.Ofuda));
            // Freed by a teammate and caught again: another try.
            rules.Repel();
            Wait(rules.Hunt.StunSeconds + .01);
            Assert.IsTrue(rules.Grab(Ghost, Other));
            keys = rules.OfferSelfRescue(new Random(4));
            Assert.IsNotNull(keys);
            // 1.8 s (the user, 2026-12-09: 60 % of the 3 s): 1.5 s is still in time, 2.1 s is past the grace too.
            Wait(1.5);
            Assert.AreEqual(0, rules.PressSelfRescue(Other, keys[0]), "inside the 1.8 seconds");
            Wait(.6);
            Assert.AreEqual(-1, rules.PressSelfRescue(Other, keys[1]), "past the 1.8 seconds and the grace");
            Assert.IsTrue(other.Has(ItemKind.Ofuda));
        }

        [Test]
        public void TheRowIsGivenSixtyPercentOfThreeSeconds()
        {
            Assert.AreEqual(1.8, rules.Items.SelfRescueSeconds, 1e-9, "the user, 2026-12-09: 60 % of the 3 s of 2026-12-04");
            Assert.AreEqual(.9, rules.Items.OpenRescueSeconds, 1e-9, "60 % of the 1.5 s");
            Assert.AreEqual(3, rules.Items.SelfRescueKeyCount, "still three keys");
        }

        [Test]
        public void NothingToFreeOneselfWithMeansNoRow()
        {
            BringHerOut();
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Assert.IsNull(rules.OfferSelfRescue(new Random(1)));
        }

        [Test]
        public void TheTonicLastsFifteenSeconds()
        {
            Assert.IsFalse(rules.DrinkTonic(Explorer));
            Give(explorer, ItemKind.Tonic);
            Assert.IsTrue(rules.DrinkTonic(Explorer));
            Assert.IsFalse(explorer.Has(ItemKind.Tonic));
            Assert.IsTrue(rules.Tireless(Explorer));
            Assert.IsFalse(rules.Tireless(Other));
            Wait(15.01);
            Assert.IsFalse(rules.Tireless(Explorer));
        }

        [Test]
        public void TheTellingThingsWaitBetweenUsesWhoeverCarriesThem()
        {
            Assert.IsFalse(rules.UseIntel(Explorer, ItemKind.DipNeedle), "not carried");
            Give(explorer, ItemKind.DipNeedle);
            Assert.IsTrue(rules.UseIntel(Explorer, ItemKind.DipNeedle));
            Assert.IsFalse(rules.UseIntel(Explorer, ItemKind.DipNeedle));
            Assert.AreEqual(60, rules.UseLeft(ItemKind.DipNeedle), 1e-9);
            Give(other, ItemKind.DipNeedle);
            Wait(30);
            Assert.IsFalse(rules.UseIntel(Other, ItemKind.DipNeedle), "the wait goes with the thing");
            Wait(30.01);
            Assert.IsTrue(rules.UseIntel(Other, ItemKind.DipNeedle));
            // The user, 2026-12-04: a minute each (three before), like the dip needle.
            foreach (var kind in new[] { ItemKind.BloodMirror, ItemKind.PhotoFrame, ItemKind.Kokkuri })
            {
                Give(explorer, kind);
                Assert.IsTrue(rules.UseIntel(Explorer, kind));
                Assert.AreEqual(60, rules.UseLeft(kind), 1e-9, kind.ToString());
            }
            Wait(59.99);
            Assert.IsFalse(rules.UseIntel(Explorer, ItemKind.BloodMirror), "not before the minute is up");
            Wait(.02);
            foreach (var kind in new[] { ItemKind.BloodMirror, ItemKind.PhotoFrame, ItemKind.Kokkuri })
                Assert.IsTrue(rules.UseIntel(Explorer, kind), kind + " again after a minute");
            Give(explorer, ItemKind.Thermometer);
            Assert.IsFalse(rules.UseIntel(Explorer, ItemKind.Thermometer), "the thermometer is only carried");
        }

        [Test]
        public void TheThermometerShowsThreeStepsNeverTheNumber()
        {
            Assert.AreEqual(0, rules.EnergyStep);
            rules.GainEnergy(30);
            Assert.AreEqual(1, rules.EnergyStep);
            rules.GainEnergy(30);
            Assert.AreEqual(2, rules.EnergyStep);
        }

        [Test]
        public void BladesKeepTheirPaceAndOnlyHurtHerInTheOpen()
        {
            Give(explorer, ItemKind.Kama);
            Assert.IsTrue(rules.Swing(Explorer, ItemKind.Kama), "one may swing at nothing");
            Assert.IsFalse(rules.Damage(Explorer, rules.DamageOf(ItemKind.Kama)), "she hides");
            Assert.IsFalse(rules.Swing(Explorer, ItemKind.Kama), "too soon");
            Wait(rules.Items.KamaSeconds + .01);
            BringHerOut();
            Assert.IsTrue(rules.Swing(Explorer, ItemKind.Kama));
            Assert.IsTrue(rules.Damage(Explorer, rules.DamageOf(ItemKind.Kama)));
            // The user, 2026-12-04: sickle 20, wooden sword 20, nata 30, a shell 50 (2, 2, 3 and 10 before).
            Assert.AreEqual(280, rules.GhostHealth, 1e-9);
            Assert.IsFalse(rules.Swing(Other, ItemKind.Kama), "not carried");
            Assert.AreEqual(20, rules.DamageOf(ItemKind.Kama), 1e-9);
            Assert.AreEqual(30, rules.DamageOf(ItemKind.Nata), 1e-9);
            Assert.AreEqual(20, rules.DamageOf(ItemKind.Bokken), 1e-9);
            Assert.AreEqual(50, rules.DamageOf(ItemKind.Shotgun), 1e-9);
        }

        // The user, 2026-12-04: a box holds two shells (four before), so a box is one filling of the two barrels.
        [Test]
        public void TheShotgunTakesTwoShellsAndABoxIsOneFilling()
        {
            Assert.AreEqual(2, rules.Items.ShellsPerBox);
            Give(explorer, ItemKind.Shotgun);
            Assert.IsFalse(rules.Swing(Explorer, ItemKind.Shotgun), "it lies unloaded");
            Assert.IsFalse(rules.CanReload(Explorer), "no shells");
            Give(explorer, ItemKind.ShellBox, 2);
            Assert.IsTrue(rules.Reload(Explorer));
            Assert.AreEqual(2, rules.Loaded);
            Assert.AreEqual(0, rules.LooseShells, "a box holds two: none over");
            Assert.AreEqual(1, explorer.CountOf(ItemKind.ShellBox), "one box opened, the other kept");
            Assert.IsFalse(rules.CanReload(Explorer), "full");
            Assert.IsTrue(rules.Swing(Explorer, ItemKind.Shotgun));
            Assert.IsFalse(rules.Swing(Explorer, ItemKind.Shotgun), "too soon");
            // One barrel empty: the second box is opened for one shell, the other stays loose with the gun.
            Assert.IsTrue(rules.Reload(Explorer));
            Assert.AreEqual(2, rules.Loaded);
            Assert.AreEqual(1, rules.LooseShells);
            Assert.IsFalse(explorer.Has(ItemKind.ShellBox));
            Wait(rules.Items.ShotSeconds + .01);
            Assert.IsTrue(rules.Swing(Explorer, ItemKind.Shotgun));
            Wait(rules.Items.ShotSeconds + .01);
            Assert.IsTrue(rules.Swing(Explorer, ItemKind.Shotgun));
            Wait(rules.Items.ShotSeconds + .01);
            Assert.IsFalse(rules.Swing(Explorer, ItemKind.Shotgun), "empty");
            Assert.IsTrue(rules.Reload(Explorer));
            Assert.AreEqual(1, rules.Loaded, "the last loose shell");
            Assert.AreEqual(0, rules.LooseShells);
            Assert.IsTrue(rules.Reload(Explorer) == false, "one barrel empty but no shells left");
            Assert.IsTrue(rules.Swing(Explorer, ItemKind.Shotgun));
            Wait(rules.Items.ShotSeconds + .01);
            Assert.IsFalse(rules.Swing(Explorer, ItemKind.Shotgun), "four shells from two boxes, all fired");
        }

        [Test]
        public void TheLastBlowEndsHerAndRatesTheStriker()
        {
            Give(explorer, ItemKind.Nata);
            BringHerOut();
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Assert.IsTrue(rules.Damage(Explorer, 299));
            Assert.AreEqual(Other, rules.Held, "a blow does not free anyone");
            Assert.IsTrue(rules.Damage(Explorer, rules.DamageOf(ItemKind.Nata)));
            Assert.AreEqual(Ending.Kill, rules.Ending);
            Assert.AreEqual(Rating.S, rules.RatingOf(Explorer));
            Assert.AreEqual(Role.Explorer, other.Role, "whoever she held lives");
        }

        [Test]
        public void TheFlashlightRunsDownAndABatteryFillsIt()
        {
            Assert.AreEqual(1, rules.LampCharge(Explorer), 1e-9);
            Assert.IsFalse(rules.SwapBattery(Explorer), "full already");
            Assert.IsTrue(rules.BurnLamp(Explorer, 180));
            Assert.AreEqual(.5, rules.LampCharge(Explorer), 1e-9);
            Assert.AreEqual(1, rules.LampCharge(Other), 1e-9, "each explorer's own");
            Assert.IsFalse(rules.SwapBattery(Explorer), "no battery");
            Assert.IsFalse(rules.BurnLamp(Explorer, 500), "flat: it goes out");
            Assert.AreEqual(0, rules.LampCharge(Explorer), 1e-9);
            Give(explorer, ItemKind.Batteries, 2);
            Assert.IsTrue(rules.SwapBattery(Explorer));
            Assert.AreEqual(1, rules.LampCharge(Explorer), 1e-9);
            Assert.AreEqual(1, explorer.CountOf(ItemKind.Batteries));
        }

        [Test]
        public void ATrapSlowsHerForFiveSeconds()
        {
            Assert.IsFalse(rules.SetTrap(Explorer));
            Give(explorer, ItemKind.Trap);
            Assert.IsTrue(rules.SetTrap(Explorer));
            Assert.IsFalse(explorer.Has(ItemKind.Trap));
            rules.SnareHer();
            Assert.IsFalse(rules.Snared, "nothing to catch while she hides");
            BringHerOut();
            Assert.AreEqual(1, rules.HuntSpeedFactor, 1e-9);
            rules.SnareHer();
            Assert.AreEqual(.4, rules.HuntSpeedFactor, 1e-9);
            Wait(5.01);
            Assert.AreEqual(1, rules.HuntSpeedFactor, 1e-9);
        }

        // The user, 2026-12-04: one picture to a roll (three before).
        [Test]
        public void TheCameraNeedsFilmAndARollIsOnePicture()
        {
            Give(explorer, ItemKind.Camera);
            Assert.IsFalse(rules.TakePicture(Explorer), "empty");
            Assert.IsFalse(rules.LoadFilm(Explorer), "no film");
            Give(explorer, ItemKind.Film);
            Assert.IsTrue(rules.LoadFilm(Explorer));
            Assert.AreEqual(1, rules.Shots);
            Give(explorer, ItemKind.Film);
            Assert.IsFalse(rules.LoadFilm(Explorer), "a roll is in it");
            Assert.IsTrue(rules.TakePicture(Explorer));
            Assert.AreEqual(0, rules.Shots);
            Assert.IsFalse(rules.TakePicture(Explorer), "the roll is used up after one picture");
            Assert.IsTrue(rules.LoadFilm(Explorer));
            Assert.IsFalse(explorer.Has(ItemKind.Film));
            Assert.IsFalse(rules.TakePicture(Other), "not carried");
        }

        [Test]
        public void TheFirstThingOfARouteIsSeenInAnyBag()
        {
            Assert.IsFalse(rules.AnyoneCarries(ItemKind.Ofuda));
            Give(other, ItemKind.Rope);
            Assert.IsTrue(rules.AnyoneCarries(ItemKind.Bucket, ItemKind.Rope, ItemKind.Pulley));
            Assert.IsFalse(rules.AnyoneCarries(ItemKind.Nata, ItemKind.Kama));
        }

        [Test]
        public void WhatIsLeftInTheHouseCountsBoxesAndBags()
        {
            Assert.AreEqual(0, rules.CountInHouse(ItemKind.Ofuda));
            rules.PutInContainer(Elsewhere, 0, ItemKind.Ofuda);
            Give(other, ItemKind.Ofuda);
            Assert.AreEqual(2, rules.CountInHouse(ItemKind.Ofuda));
        }

        // Matches and omamori lie in one place since 2026-12-04: every one on the pile still counts, and each use
        // takes one off it.
        [Test]
        public void AStackOfMatchesIsCountedAndSpentOneByOne()
        {
            Give(explorer, ItemKind.Matches, 3);
            Give(other, ItemKind.Matches);
            rules.PutInContainer(Elsewhere, 2, ItemKind.Matches);
            Assert.AreEqual(3, explorer.CountOf(ItemKind.Matches));
            Assert.AreEqual(5, rules.CountInHouse(ItemKind.Matches), "three on one pile, one in another bag, one in a container");

            // The fire takes one match, not the pile.
            Give(explorer, ItemKind.Remains);
            Give(explorer, ItemKind.Firewood);
            Give(explorer, ItemKind.Gasoline);
            for (int i = 0; i < 3; i++) Assert.IsTrue(rules.FeedFire(Explorer));
            Assert.AreEqual(ItemKind.Matches, rules.FireNeeds);
            Assert.IsTrue(rules.FeedFire(Explorer));
            Assert.AreEqual(FireStage.Burning, rules.Fire);
            Assert.AreEqual(2, explorer.CountOf(ItemKind.Matches));
            Assert.AreEqual(4, rules.CountInHouse(ItemKind.Matches));
        }

        [Test]
        public void TheBurnRouteLastsAsLongAsOneMatchOfAStackIsLeft()
        {
            ItemKind[] rest = { ItemKind.Pulley, ItemKind.Rope, ItemKind.Bucket, ItemKind.Gasoline };
            Func<ItemKind, int> onTheFloor = kind => Array.IndexOf(rest, kind) >= 0 ? 1 : 0;
            Give(explorer, ItemKind.Matches, 2);
            Assert.IsFalse(rules.RouteVoid(Ending.Burn, onTheFloor));
            // A lamp lit: one match off the pile (NetworkPlayer.LightLampRpc spends it the same way).
            Assert.IsTrue(explorer.TryConsume(ItemKind.Matches));
            Assert.IsFalse(rules.RouteVoid(Ending.Burn, onTheFloor), "one match left on the pile");
            Assert.IsTrue(explorer.TryConsume(ItemKind.Matches));
            Assert.IsTrue(rules.RouteVoid(Ending.Burn, onTheFloor), "the last match is gone");
        }

        [Test]
        public void AStackOfOmamoriIsCountedWhole()
        {
            Give(other, ItemKind.Omamori, 2);
            Assert.AreEqual(2, other.CountOf(ItemKind.Omamori));
            Assert.AreEqual(2, other.Count(1), "both in the one place");
            Assert.AreEqual(2, rules.CountInHouse(ItemKind.Omamori));
            Assert.IsTrue(rules.AnyoneCarries(ItemKind.Omamori));
            // Freeing oneself spends one charm (PressSelfRescue: TryConsume); the other is kept for the next grab.
            Assert.IsTrue(other.TryConsume(ItemKind.Omamori));
            Assert.IsTrue(other.Has(ItemKind.Omamori));
            Assert.AreEqual(1, rules.CountInHouse(ItemKind.Omamori));
        }

        [Test]
        public void TheSealRouteIsVoidWithoutTwoTalismans()
        {
            Assert.IsTrue(rules.RouteVoid(Ending.Seal));
            Give(explorer, ItemKind.Ofuda);
            Assert.IsTrue(rules.RouteVoid(Ending.Seal), "one is not enough to begin");
            Assert.IsFalse(rules.RouteVoid(Ending.Seal, kind => kind == ItemKind.Ofuda ? 1 : 0), "one more on the floor");
            rules.PutInContainer(Elsewhere, 1, ItemKind.Ofuda);
            Assert.IsFalse(rules.RouteVoid(Ending.Seal));
            Assert.AreEqual(OfudaResult.Sealed, rules.StickOfuda(Explorer, Box));
            Assert.IsFalse(rules.RouteVoid(Ending.Seal), "one is enough while the first holds");
            Wait(rules.Items.SealSeconds + .01);
            Assert.IsTrue(rules.RouteVoid(Ending.Seal), "the seal broke and one is left");
        }

        [Test]
        public void TheKillRouteIsVoidWithoutAWeapon()
        {
            Assert.IsTrue(rules.RouteVoid(Ending.Kill));
            Give(other, ItemKind.Shotgun);
            Assert.IsFalse(rules.RouteVoid(Ending.Kill), "the gun counts without shells");
            Assert.IsTrue(rules.RouteVoid(Ending.Kill, null, true), "every other way out is gone");
            Give(explorer, ItemKind.Ofuda, 2);
            Assert.IsFalse(rules.RouteVoid(Ending.Kill, null, true), "the seal is still possible");
        }

        [Test]
        public void TheBurnRouteIsVoidOnceAPieceIsGone()
        {
            Assert.IsTrue(rules.RouteVoid(Ending.Burn));
            ItemKind[] needed = { ItemKind.Pulley, ItemKind.Rope, ItemKind.Bucket, ItemKind.Gasoline, ItemKind.Matches };
            for (int i = 0; i < needed.Length; i++)
            {
                int missing = i;
                Assert.IsTrue(rules.RouteVoid(Ending.Burn, kind => kind != needed[missing] && Array.IndexOf(needed, kind) >= 0 ? 1 : 0),
                    needed[i] + " missing");
            }
            Assert.IsFalse(rules.RouteVoid(Ending.Burn, kind => Array.IndexOf(needed, kind) >= 0 ? 1 : 0));
            // The well is in the main garden (2026-12-03): its doors still locked and no garden key left, nobody gets to it.
            Assert.IsTrue(rules.RouteVoid(Ending.Burn, kind => Array.IndexOf(needed, kind) >= 0 ? 1 : 0, false, true), "the garden shut, its keys gone");
            Assert.IsFalse(rules.RouteVoid(Ending.Burn, kind => kind == ItemKind.GardenKey || Array.IndexOf(needed, kind) >= 0 ? 1 : 0, false, true), "a garden key left");
            Assert.IsFalse(rules.RouteVoid(Ending.Escape));
            Assert.IsTrue(rules.RouteVoid(Ending.Escape, null, true));
        }

        [Test]
        public void TheBurnRouteIsVoidOnceTheWoodshedIsEmptyAndNoArmfulIsLeft()
        {
            ItemKind[] needed = { ItemKind.Pulley, ItemKind.Rope, ItemKind.Bucket, ItemKind.Gasoline, ItemKind.Matches };
            Func<ItemKind, int> rest = kind => Array.IndexOf(needed, kind) >= 0 ? 1 : 0;
            Assert.IsFalse(rules.RouteVoid(Ending.Burn, rest), "the shed still has wood");
            Assert.GreaterOrEqual(rules.TakeFirewood(Explorer, 1), 0);
            Assert.IsTrue(explorer.TryConsume(ItemKind.Firewood));
            Assert.GreaterOrEqual(rules.TakeFirewood(Explorer, 1), 0);
            Assert.IsTrue(rules.WoodshedEmpty);
            Assert.IsFalse(rules.RouteVoid(Ending.Burn, rest), "the second armful is still carried");
            Assert.IsFalse(rules.RouteVoid(Ending.Burn, kind => kind == ItemKind.Firewood ? 0 : rest(kind)), "carried counts");
            Assert.IsTrue(explorer.TryConsume(ItemKind.Firewood));
            Assert.IsTrue(rules.RouteVoid(Ending.Burn, rest), "both armfuls are gone");
            Assert.IsFalse(rules.RouteVoid(Ending.Burn, kind => kind == ItemKind.Firewood ? 1 : rest(kind)), "one lies on the floor");
        }
    }
}
