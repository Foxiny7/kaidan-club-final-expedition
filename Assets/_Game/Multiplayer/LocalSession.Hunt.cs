using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Her energy and her hunts, as far as the session carries them (rules: MatchRules.Hunt.cs, numbers: GameConfig;
    // the hunt itself: HuntView). The server turns what the explorers do into energy: every sound is weighed by how
    // far it is from the container she hides in, and by the walls and floors between (V1.3 7.3).
    public sealed partial class LocalSession
    {
        internal HuntView Hunt { get; private set; }

        // StartSession, once the network runs (from ListenToLoot).
        private void ListenToHunt()
        {
            if (!Hunt) Hunt = gameObject.AddComponent<HuntView>();
            Hunt.Begin(this, manager);
            manager.CustomMessagingManager.RegisterNamedMessageHandler(HuntView.Message, Hunt.Receive);
            // An explorer opened the container she hides in: every screen is told (HuntView.Caught.cs, 2026-12-04).
            manager.CustomMessagingManager.RegisterNamedMessageHandler(HuntView.CaughtMessage, Hunt.ReceiveCaught);
        }

        // Server, as a match's rules are made (SetUpMatch): the hunt's numbers from the config.
        private void SetUpHunt()
        {
            Rules.Hunt = Config.ToHuntSettings();
            Rules.FinalHuntSpeedBonus = Config.finalHuntSpeedBonus;
            Rules.ClawDamage = Config.clawDamage;                    // MatchRules.Health.cs, HuntView.Claw.cs
            Rules.ClawCooldownSeconds = Config.clawCooldownSeconds;
            ResetCrowd();
        }

        // An explorer's pawn by its player's number in the match (the rules' player id; NetworkPlayer.MatchId, which
        // stays when the pawn's connection is lost or changes); null when it is gone.
        internal NetworkPlayer PawnOf(long client)
        {
            if (client < 0 || !manager || manager.SpawnManager == null) return null;
            foreach (var spawned in manager.SpawnManager.SpawnedObjectsList)
                if (spawned.TryGetComponent<NetworkPlayer>(out var pawn) && pawn.MatchId == (ulong)client) return pawn;
            return null;
        }

        // Server: a sound made at `where` that would be worth `amount` right beside her. `maker`: the explorer who made
        // it, whose sounds count more with others making sounds close by (the crowd, 2026-12-05); null for the house's
        // own sounds, which do not.
        internal void Hear(Vector3 where, double amount, NetworkPlayer maker = null)
        {
            double heard = HeardAt(where, amount);
            if (heard <= 0) return;
            Rules.GainEnergy(heard * CrowdFactor(maker));
        }

        // Server: what of a sound at `where` reaches the container she hides in (0: nothing, or she is not hiding).
        internal double HeardAt(Vector3 where, double amount)
        {
            if (!manager || !manager.IsServer || Rules == null || Rules.Phase != HuntPhase.Hidden) return 0;
            int? box = Rules.HakoOnnaContainer;
            if (!box.HasValue || box.Value < 0 || box.Value >= Containers.Length) return 0;
            var hers = Containers[box.Value].transform.position;
            int from = Routes.RoomAt(where), to = Routes.RoomOf(box.Value);
            bool sameRoom = from >= 0 && from == to;
            bool sameFloor = from >= 0 && to >= 0 ? Routes.rooms[from].floor == Routes.rooms[to].floor : Mathf.Abs(where.y - hers.y) < 2f;
            return Rules.Hunt.Heard(amount, Vector3.Distance(where, hers), sameRoom, sameFloor);
        }

        // ---------------------------------------------------------------- the crowd (the user, 2026-12-05)

        // Server: the explorers whose sounds she heard lately, until when they count as making sounds.
        private readonly System.Collections.Generic.Dictionary<NetworkPlayer, float> soundMakers =
            new System.Collections.Generic.Dictionary<NetworkPlayer, float>();
        private readonly System.Collections.Generic.List<NetworkPlayer> quietAgain = new System.Collections.Generic.List<NetworkPlayer>();

        // Server: `maker` makes a sound she hears now. The multiplier their sound gets: how many sound makers stand
        // within the crowd range of them, themselves included (HuntSettings.Crowd).
        internal double CrowdFactor(NetworkPlayer maker)
        {
            if (!maker || Rules == null) return 1;
            float now = Time.time;
            soundMakers[maker] = now + (float)Rules.Hunt.CrowdWindow;
            float range = (float)Rules.Hunt.CrowdRange;
            var here = maker.transform.position;
            int count = 0;
            quietAgain.Clear();
            foreach (var pair in soundMakers)
            {
                if (!pair.Key || pair.Value < now) { quietAgain.Add(pair.Key); continue; }
                if ((pair.Key.transform.position - here).sqrMagnitude <= range * range) count++;
            }
            foreach (var gone in quietAgain) soundMakers.Remove(gone);
            return Rules.Hunt.Crowd(count);
        }

        // Every new match (from ResetLoot's side, SetUpMatch): nobody has made a sound yet.
        private void ResetCrowd() => soundMakers.Clear();

        // Server, per explorer and fixed update: someone close to the container she hides in, walls or not; crouched,
        // only HuntSettings.ProximityCrouchFactor of it.
        internal void HearNear(Vector3 where, float seconds, bool crouched)
        {
            if (Rules == null || Rules.Phase != HuntPhase.Hidden) return;
            int? box = Rules.HakoOnnaContainer;
            if (!box.HasValue || box.Value < 0 || box.Value >= Containers.Length) return;
            if (Vector3.Distance(where, Containers[box.Value].transform.position) <= Rules.Hunt.ProximityRange)
                Rules.GainEnergy(Rules.Hunt.ProximityPerSecond * seconds * (crouched ? Rules.Hunt.ProximityCrouchFactor : 1.0));
        }

        // Server, from Tell: a padlock or a locked door undone is heard too.
        private void HearHouseEvent(HouseEvent what, int id)
        {
            if (Rules == null) return;
            switch (what)
            {
                case HouseEvent.BoxUnlocked:
                    if (id >= 0 && id < Containers.Length) Hear(Containers[id].transform.position, Rules.Hunt.UnlockEnergy);
                    break;
                case HouseEvent.DoorUnlocked:
                    if (id >= 0 && id < Doors.Length) Hear(Doors[id].transform.position, Rules.Hunt.UnlockEnergy);
                    break;
                case HouseEvent.GateUnlocked:
                    if (Gate) Hear(Gate.Threshold, Rules.Hunt.UnlockEnergy);
                    break;
            }
        }

        // Server, while an explorer hauls at the well (rework 2.2): energy by her straight distance from the well,
        // walls and floors or not, never less than the minimum. Per second of the ten the haul takes.
        internal void HearSalvage(float seconds, float haulSeconds)
        {
            if (Rules == null || Rules.Phase != HuntPhase.Hidden || haulSeconds <= 0f) return;
            int? box = Rules.HakoOnnaContainer;
            if (!box.HasValue || box.Value < 0 || box.Value >= Containers.Length) return;
            float far = Vector3.Distance(Containers[box.Value].transform.position, WellPoint);
            float whole = Mathf.Lerp(Config.salvageEnergyMax, Config.salvageEnergyMin, Mathf.Clamp01(far / Mathf.Max(.1f, Config.salvageEnergyRange)));
            Rules.GainEnergy(whole * seconds / haulSeconds);
        }
    }
}
