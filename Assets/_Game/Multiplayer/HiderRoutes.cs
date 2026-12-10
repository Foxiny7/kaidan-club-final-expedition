using System.Collections.Generic;
using HakoOnna.Art;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Where she can go from a container, for her own screen. The rule itself is HouseGraph.CanTransfer (the server checks
    // it too): any container in her room; in a room beside it on the same floor only the one container nearest to hers
    // (the user, 2026-12-04: “每次只可以移动到同一房间的容器，或者隔壁房间离你当前容器最近的一个容器”); up or down the
    // stairs and across the yard only between the crossing pairs (HouseGraph.crossings, the user 2026-12-03).
    internal static class HiderRoutes
    {
        internal static int TransferKind(this HouseGraph graph, int from, int to)
        {
            int a = graph.RoomOf(from), b = graph.RoomOf(to);
            if (a == b) return 0;
            graph.TryGetLink(a, b, out var kind);
            return 1 + (int)kind;
        }

        // The rooms on the bottom bar (the user, 2026-12-03: the adjacent rooms she can go to): every other room holding
        // a container one transfer reaches from `box`. A room up or down the stairs or across the yard is there only while
        // she is in its crossing box. Same floor first, then the stairs and the yard; within each, the scene's room order.
        internal static void ReachableRooms(this HouseGraph graph, int box, List<int> result)
        {
            result.Clear();
            int home = graph.RoomOf(box);
            for (int i = 0; i < graph.containers.Length; i++)
            {
                int room = graph.RoomOf(i);
                if (room >= 0 && room != home && !result.Contains(room) && graph.CanTransfer(box, i)) result.Add(room);
            }
            result.Sort((a, b) =>
            {
                int byKind = Kind(graph, home, a).CompareTo(Kind(graph, home, b));
                return byKind != 0 ? byKind : a.CompareTo(b);
            });
        }

        // Every other room that holds a container, in the order of the bottom bar's number keys (the user, 2026-12-04:
        // “同时开启所有有容器地方的视角”): the rooms one transfer reaches as ReachableRooms has them, then the others by
        // how many transfers away they are (`steps`: HouseGraph.Transfers from `box`), then by the metres from her
        // container to the nearest one there. Returns how many of them one transfer reaches (the first ones).
        // Nothing here counts the rooms: the house may gain some.
        internal static int ViewRooms(this HouseGraph graph, int box, int[] steps, List<int> result)
        {
            graph.ReachableRooms(box, result);
            int reachable = result.Count, home = graph.RoomOf(box);
            var away = new Dictionary<int, (int transfers, float metres)>();
            var from = graph.containers[box].transform.position;
            for (int i = 0; i < graph.containers.Length; i++)
            {
                int room = graph.RoomOf(i);
                if (room < 0 || room == home || result.IndexOf(room, 0, reachable) >= 0) continue;
                int transfers = steps[i] < 0 ? int.MaxValue : steps[i];
                float metres = (graph.containers[i].transform.position - from).sqrMagnitude;
                if (!away.TryGetValue(room, out var known))
                {
                    result.Add(room);
                    known = (int.MaxValue, float.PositiveInfinity);
                }
                away[room] = (System.Math.Min(known.transfers, transfers), System.Math.Min(known.metres, metres));
            }
            result.Sort(reachable, result.Count - reachable, Comparer<int>.Create((a, b) =>
            {
                int byTransfers = away[a].transfers.CompareTo(away[b].transfers);
                if (byTransfers != 0) return byTransfers;
                int byMetres = away[a].metres.CompareTo(away[b].metres);
                return byMetres != 0 ? byMetres : a.CompareTo(b);
            }));
            return reachable;
        }

        // Is `box` one end of a crossing pair (a way upstairs, downstairs, to the storehouse or back)?
        internal static bool IsGate(this HouseGraph graph, int box)
        {
            foreach (var c in graph.crossings)
                if (c.a == box || c.b == box) return true;
            return false;
        }

        // The parts of the house the crossing boxes in `room` lead to (none for a room without one), in AreaOf's order.
        internal static void RoomLeads(this HouseGraph graph, int room, List<int> result)
        {
            result.Clear();
            foreach (var c in graph.crossings)
                for (int end = 0; end < 2; end++)
                {
                    int gate = end == 0 ? c.a : c.b, area = graph.AreaOf(end == 0 ? c.b : c.a);
                    if (graph.RoomOf(gate) == room && area != graph.AreaOf(gate) && !result.Contains(area)) result.Add(area);
                }
            result.Sort();
        }

        // The other parts of the house (HouseGraph.AreaOf) a crossing leads to from the part `box` is in: from the ground
        // floor upstairs and to the storehouse, from either of those back to the ground floor.
        internal static void AreasAcross(this HouseGraph graph, int box, List<int> result)
        {
            result.Clear();
            int here = graph.AreaOf(box);
            foreach (var c in graph.crossings)
            {
                int a = graph.AreaOf(c.a), b = graph.AreaOf(c.b);
                int there = a == here ? b : b == here ? a : -1;
                if (there >= 0 && there != here && !result.Contains(there)) result.Add(there);
            }
            result.Sort();
        }

        // The crossing box on her side of the house that leads to `area` and takes the fewest transfers from `box`
        // (`steps`: HouseGraph.Transfers from `box`); of two as near, the one fewer metres away. -1 without one.
        internal static int NearestGate(this HouseGraph graph, int box, int area, int[] steps)
        {
            int here = graph.AreaOf(box), best = -1;
            float bestMetres = float.PositiveInfinity;
            var from = graph.containers[box].transform.position;
            foreach (var c in graph.crossings)
                for (int end = 0; end < 2; end++)
                {
                    int gate = end == 0 ? c.a : c.b, other = end == 0 ? c.b : c.a;
                    if (graph.AreaOf(gate) != here || graph.AreaOf(other) != area || steps[gate] < 0) continue;
                    float metres = Vector3.Distance(from, graph.containers[gate].transform.position);
                    if (best >= 0 && (steps[gate] > steps[best] || (steps[gate] == steps[best] && metres >= bestMetres))) continue;
                    best = gate;
                    bestMetres = metres;
                }
            return best;
        }

        // The parts of the house the crossing box `gate` leads to (none for an ordinary box).
        internal static void GateLeads(this HouseGraph graph, int gate, List<int> result)
        {
            result.Clear();
            int here = graph.AreaOf(gate);
            foreach (var c in graph.crossings)
            {
                int other = c.a == gate ? c.b : c.b == gate ? c.a : -1;
                if (other < 0) continue;
                int area = graph.AreaOf(other);
                if (area != here && !result.Contains(area)) result.Add(area);
            }
            result.Sort();
        }

        private static HouseGraph.LinkKind Kind(HouseGraph graph, int a, int b)
        {
            graph.TryGetLink(a, b, out var kind);
            return kind;
        }
    }
}
