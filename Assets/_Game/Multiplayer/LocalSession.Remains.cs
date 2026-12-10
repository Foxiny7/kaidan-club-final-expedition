using System;
using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The remains route and the diaries, on the house's side (rework 2.2, 第 3 节第 4 条): the well (main garden, since 2026-12-03),
    // the woodshed (by the kura) and the incinerator (back yard), and what every client knows of them. The server's rules decide
    // (MatchRules.Routes.cs); HouseEvents tell the clients, which only show it (WellVisual, IncineratorVisual).
    // A player who comes back after a lost connection is sent this state as it stands (LocalSession.Rejoin.cs,
    // SendMatchState); SendLoot carries the locks, gate and map only.
    public sealed partial class LocalSession
    {
        // The woodshed is part of the garden's merged mesh; the scene marks where the armful is taken
        // (Gameplay/Woodshed_Makidana, on the kura's west wall since 2026-12-03). This is the old spot by the back
        // stairs, used only if a scene has no mark.
        private static readonly Vector3 ShedLocal = new Vector3(6.75f, .9f, 24.6f);

        private readonly List<int> ruledOut = new List<int>();
        private bool shed;

        internal WellVisual Well { get; private set; }
        internal IncineratorVisual Incinerator { get; private set; }
        internal bool HasShed => shed;
        internal Vector3 ShedPoint { get; private set; }
        internal Vector3 WellPoint => Well.transform.position + Vector3.up * .7f;
        internal Vector3 FirePoint => Incinerator.transform.position + Vector3.up * .6f;

        // What every client knows. WoodTaken: armfuls the woodshed has given (it gives Config.firewoodPerMatch).
        internal int WoodTaken { get; private set; }
        internal bool WoodshedEmpty => WoodTaken >= Config.firewoodPerMatch;
        internal bool RemainsRaised { get; private set; }
        internal FireStage FireStage { get; private set; }
        internal int[] RuledOutDigits => ruledOut.ToArray();
        // Rework 7.16: the place (1 to 4) of the code's largest digit, 0 until the calendar page is read.
        internal int LargestPlace { get; private set; }

        // Start, once the house is loaded.
        private void BindRemains(Transform houseRoot)
        {
            var well = houseRoot.Find("Gameplay/Well_Ido");
            var fire = houseRoot.Find("Gameplay/Incinerator_Shokyakuro");
            Well = well ? well.GetComponent<WellVisual>() : null;
            Incinerator = fire ? fire.GetComponent<IncineratorVisual>() : null;
            shed = Well && Incinerator;
            // 2026-12-03: the woodshed moved to the kura; the scene says where one stands (older scenes: the old spot).
            var wood = houseRoot.Find("Gameplay/Woodshed_Makidana");
            ShedPoint = wood ? wood.position : houseRoot.TransformPoint(ShedLocal);
        }

        // A new match, on every machine: nothing on the well, nothing in the incinerator, no notes.
        private void ResetRemains()
        {
            ruledOut.Clear();
            LargestPlace = 0;
            WoodTaken = 0;
            RemainsRaised = false;
            FireStage = FireStage.Empty;
            if (Well)
            {
                Well.SetInstalled(WellPart.Pulley, false);
                Well.SetInstalled(WellPart.Rope, false);
                Well.SetInstalled(WellPart.Bucket, false);
                Well.SalvageProgress = 0f;
                Well.Remains = WellRemains.InWell;
            }
            if (Incinerator) Incinerator.ResetAll();
            StopRemainsLoops();
        }

        // The remains route's sounds (the audio brief 8.3, 8.4; the user, 2026-12-03: "没有声音的部分都做一下声音"), where
        // they happen, on every screen. The salvage's creaking rope only on the salvager's own (ShowSalvage); the others
        // hear the bundle come up.
        private AudioSource salvageLoop, fireLoop;

        private Vector3 WellTop => Well.transform.position + Vector3.up * 1.1f;
        private Vector3 FireTop => Incinerator.transform.position + Vector3.up * .8f;

        private void StopRemainsLoops()
        {
            if (salvageLoop) Destroy(salvageLoop.gameObject);
            if (fireLoop) Destroy(fireLoop.gameObject);
            salvageLoop = fireLoop = null;
        }

        // The salvager's own machine: the rope runs with the held E.
        internal void ShowSalvage(float progress)
        {
            if (Well && !RemainsRaised) Well.SalvageProgress = progress;
            bool hauling = Well && !RemainsRaised && progress > 0f && progress < 1f;
            if (hauling && !salvageLoop) salvageLoop = ItemFoley.Loop(WellTop, "Foley/Well_Salvage_Loop", .7f, 1.5f, 14f);
            else if (!hauling && salvageLoop)
            {
                Destroy(salvageLoop.gameObject);
                salvageLoop = null;
            }
        }

        private bool ApplyRemainsEvent(HouseEvent what, int id)
        {
            switch (what)
            {
                case HouseEvent.DigitRuledOut:
                    if (id >= 0 && id <= 9 && !ruledOut.Contains(id)) ruledOut.Add(id);
                    return true;
                case HouseEvent.LargestPlaceKnown:
                    LargestPlace = Mathf.Clamp(id, 0, 4);
                    return true;
                case HouseEvent.WoodTaken:
                    WoodTaken = Mathf.Max(WoodTaken, id);
                    return true;
                case HouseEvent.WellPartFitted:
                    if (Well)
                    {
                        var part = (ItemKind)id == ItemKind.Pulley ? WellPart.Pulley : (ItemKind)id == ItemKind.Rope ? WellPart.Rope : WellPart.Bucket;
                        Well.SetInstalled(part, true);
                        ItemFoley.At(WellTop, "Foley/Well_Install_" + part, .75f, 1.5f, 14f);
                    }
                    return true;
                case HouseEvent.RemainsRaised:
                    RemainsRaised = true;
                    if (Well)
                    {
                        Well.SalvageProgress = 1f;
                        Well.Remains = WellRemains.Taken;
                        if (salvageLoop) Destroy(salvageLoop.gameObject);
                        salvageLoop = null;
                        ItemFoley.At(WellTop, "Foley/Well_HaulUp", .85f, 1.5f, 16f);
                    }
                    return true;
                case HouseEvent.FireFed:
                    var before = FireStage;
                    FireStage = (FireStage)Mathf.Clamp(id, 0, (int)FireStage.Burning);
                    if (Incinerator)
                    {
                        Incinerator.SetRemains(FireStage >= FireStage.Remains);
                        Incinerator.SetWood(FireStage >= FireStage.Wood);
                        Incinerator.SetGasoline(FireStage >= FireStage.Gasoline);
                        if (FireStage == FireStage.Burning && !Incinerator.IsBurning) Incinerator.Ignite();
                        if (FireStage != before) FeedSound(FireStage);
                    }
                    return true;
            }
            return false;
        }

        // The remains, the wood, the gasoline going in; a match struck, the drum catching and burning on.
        private void FeedSound(FireStage stage)
        {
            switch (stage)
            {
                case FireStage.Remains: ItemFoley.At(FireTop, "Foley/Burn_PlaceRemains", .8f, 1.5f, 14f); break;
                case FireStage.Wood: ItemFoley.At(FireTop, "Foley/Burn_PlaceWood", .8f, 1.5f, 14f); break;
                case FireStage.Gasoline: ItemFoley.At(FireTop, "Foley/Burn_PourGasoline", .75f, 1.5f, 12f); break;
                case FireStage.Burning:
                    ItemFoley.At(FireTop, "Foley/Burn_StrikeMatch", .7f, 1.2f, 10f);
                    ItemFoley.At(FireTop, "Foley/Burn_Ignite", 1f, 2.5f, 30f, IgniteAfterMatch);
                    if (!fireLoop) fireLoop = ItemFoley.Loop(FireTop, "Foley/Burn_Loop", .85f, 2.5f, 30f, IgniteAfterMatch + FireAfterIgnite);
                    break;
            }
        }

        // The drum catches this long after the match is struck: just after the match's flare, which is .52 s into
        // Burn_StrikeMatch (Tools~/sfx_items.py prints it). The steady fire comes in as Burn_Ignite's roar dies away.
        private const float IgniteAfterMatch = .6f, FireAfterIgnite = 1f;
    }
}
