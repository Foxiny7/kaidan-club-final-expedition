using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Rework 7.10, the explorers' maps on the house's side: the walking routes (HouseNav) and where each route's task
    // leads (the safe, the gate, the well, the woodshed, the incinerator: places anyone can go to).
    public sealed partial class LocalSession
    {
        private HouseNav nav;

        // Built the first time a screen asks for a route, in the background; until it is done there is no route.
        internal HouseNav Nav
        {
            get
            {
                if (nav == null) nav = new HouseNav();
                if (!nav.Started && Routes && Map)
                    nav.Build(Map.transform.root, Doors, door => DoorKey(door).HasValue, Map.transform);
                return nav;
            }
        }

        private void ReleaseNav()
        {
            nav?.Release();
            nav = null;
        }

        // Where the gate route sends one: in the forecourt, in front of the gate's leaves.
        internal Vector3 GatePoint => Gate ? Gate.transform.position + Gate.transform.forward * 1.5f : Vector3.zero;

        // The place the route's current step is done at, as this explorer sees it (`carries`: what is in their own
        // bag). The user (2026-12-03): a way is drawn only once what is done there can be done now, by this explorer;
        // the safe is the one exception, since its code can be guessed. False: no place yet (find things, find her, read
        // a clue, or what the place takes is in someone else's bag).
        internal bool TaskPlace(Ending route, System.Func<ItemKind, bool> carries, out Vector3 place)
        {
            place = Vector3.zero;
            switch (route)
            {
                case Ending.Escape:
                    // The gate: open, or its key in this bag.
                    if (Gate && (Gate.Unlocked || carries(ItemKind.GateKey)))
                    {
                        place = GatePoint;
                        return true;
                    }
                    // The safe, while the key is still in it.
                    if (Safe && !Safe.KeyTaken)
                    {
                        place = Safe.transform.position;
                        return true;
                    }
                    return false;
                case Ending.Burn:
                    if (!Well || !Incinerator) return false;
                    if (RemainsRaised)
                    {
                        var need = FireNeeds;
                        if (!need.HasValue) return false;   // burning: nothing left to bring
                        if (carries(need.Value))
                        {
                            place = FirePoint;
                            return true;
                        }
                        // The woodshed takes nothing: while the fire still lacks its wood, an empty-handed explorer may
                        // fetch an armful (one to a bag), as long as the shed has one left (two a match, 2026-12-05).
                        if (HasShed && !WoodshedEmpty && FireStage <= FireStage.Remains && !carries(ItemKind.Firewood))
                        {
                            place = ShedPoint;
                            return true;
                        }
                        return false;
                    }
                    // The well: with a part it still lacks in this bag, or, all three on, for the salvage.
                    if (CarriesWellPart(carries) || Well.AllInstalled)
                    {
                        place = WellPoint;
                        return true;
                    }
                    return false;
                default:
                    return false;
            }
        }

        // What the incinerator takes next, as the house shows it (MatchRules.FireNeeds on the server).
        private ItemKind? FireNeeds =>
            FireStage == FireStage.Empty ? ItemKind.Remains : FireStage == FireStage.Remains ? ItemKind.Firewood :
            FireStage == FireStage.Wood ? ItemKind.Gasoline : FireStage == FireStage.Gasoline ? ItemKind.Matches : (ItemKind?)null;

        private bool CarriesWellPart(System.Func<ItemKind, bool> carries) =>
            (!Well.IsInstalled(HakoOnna.Art.WellPart.Pulley) && carries(ItemKind.Pulley)) ||
            (!Well.IsInstalled(HakoOnna.Art.WellPart.Rope) && carries(ItemKind.Rope)) ||
            (!Well.IsInstalled(HakoOnna.Art.WellPart.Bucket) && carries(ItemKind.Bucket));
    }
}
