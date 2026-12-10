using System;
using System.Collections.Generic;
using HakoOnna.Art;
using UnityEngine;
using UnityEngine.AI;

namespace HakoOnna.Multiplayer
{
    // Rework 7.10: the shortest way on foot to a task's destination, for the explorers' minimap and Tab map.
    //
    // A navigation mesh is built once per loaded house, from the house's own colliders (all boxes, so a player build
    // can read them; nothing is baked into the scene). The doors that can open are left out of it, so a shut sliding
    // door is no wall. The doors a key opens (the three rooms that may be locked, the two glass doors to the main
    // garden) get an area each, which a query leaves out while that door is locked. The doors that only rattle stay
    // walls. A route that cannot get through runs up to the first locked door in the way (7.10 【建议】).
    internal sealed class HouseNav
    {
        // The explorer's capsule (GameConfig: radius .22, height 1.65; NetworkPlayer: step .15). The climb is a little
        // over the step: the voxels round the floors' heights.
        internal const float AgentRadius = .22f, AgentHeight = 1.6f, AgentClimb = .2f, AgentSlope = 50f;
        private const float Voxel = .07f;
        private const int FirstDoorArea = 3;

        private readonly List<int> keyedDoors = new List<int>();
        private readonly List<Bounds> keyedBoxes = new List<Bounds>();
        private readonly NavMeshPath path = new NavMeshPath();
        private DoorVisual[] doors = Array.Empty<DoorVisual>();
        private NavMeshData data;
        private NavMeshDataInstance instance;
        private AsyncOperation building;
        private bool built;
        private int agentType;

        internal bool Started => data != null;
        internal bool Ready => built || (building != null && building.isDone);

        // `keyed`: does door i have a key that opens it (LocalSession.DoorKey). `now`: build at once (tests) instead of
        // in the background over the next frames.
        internal void Build(Transform house, DoorVisual[] houseDoors, Func<int, bool> keyed, Transform skip = null, bool now = false)
        {
            if (Started || !house) return;
            doors = houseDoors ?? Array.Empty<DoorVisual>();
            var settings = NavMesh.GetSettingsByID(0);
            agentType = settings.agentTypeID;
            settings.agentRadius = AgentRadius;
            settings.agentHeight = AgentHeight;
            settings.agentClimb = AgentClimb;
            settings.agentSlope = AgentSlope;
            settings.overrideVoxelSize = true;
            settings.voxelSize = Voxel;
            settings.overrideTileSize = true;
            settings.tileSize = 128;
            settings.minRegionArea = 1f;

            // The colliders are read here rather than by NavMeshBuilder.CollectSources, which in the editor only looks
            // at the main scene's objects (the tests load the house as a preview scene).
            var found = house.GetComponentsInChildren<Collider>(false);
            var sources = new List<NavMeshBuildSource>(found.Length + 8);
            var area = new Bounds();
            bool any = false;
            foreach (var shape in found)
            {
                if (!shape.enabled || shape.isTrigger || (skip && shape.transform.IsChildOf(skip))) continue;
                var door = DoorVisual.FromCollider(shape);
                int index = door ? Array.IndexOf(doors, door) : -1;
                if (index >= 0 && (!door.Locked || keyed(index))) continue;
                if (!Source(shape, out var source)) continue;
                sources.Add(source);
                if (any) area.Encapsulate(shape.bounds);
                else area = shape.bounds;
                any = true;
            }
            for (int i = 0; i < doors.Length && FirstDoorArea + keyedDoors.Count < 32; i++)
            {
                if (!doors[i] || !keyed(i)) continue;
                // The doorway and a little either side of it, from under the sill to over the floor.
                var box = doors[i].WorldOpening;
                box.Expand(new Vector3(.35f, .3f, .35f));
                sources.Add(new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.ModifierBox, transform = Matrix4x4.Translate(box.center), size = box.size,
                    area = FirstDoorArea + keyedDoors.Count,
                });
                keyedDoors.Add(i);
                keyedBoxes.Add(box);
            }
            if (!any) return;
            area.Expand(new Vector3(2f, 2f, 2f));
            data = new NavMeshData(agentType);
            instance = NavMesh.AddNavMeshData(data);
            if (now)
            {
                built = NavMeshBuilder.UpdateNavMeshData(data, settings, sources, area);
                if (!built) Debug.LogWarning("[HouseNav] no walking mesh from " + sources.Count + " shapes in " + area + ": " +
                    string.Join("; ", settings.ValidationReport(area)));
            }
            else building = NavMeshBuilder.UpdateNavMeshDataAsync(data, settings, sources, area);
        }

        // A collider as the mesh builder takes it (the shapes the house uses; others are left out).
        private static bool Source(Collider shape, out NavMeshBuildSource source)
        {
            var world = shape.transform.localToWorldMatrix;
            source = new NavMeshBuildSource { area = 0, component = shape };
            switch (shape)
            {
                case BoxCollider box:
                    source.shape = NavMeshBuildSourceShape.Box;
                    source.transform = world * Matrix4x4.Translate(box.center);
                    source.size = box.size;
                    return true;
                case MeshCollider mesh when mesh.sharedMesh:
                    source.shape = NavMeshBuildSourceShape.Mesh;
                    source.transform = world;
                    source.sourceObject = mesh.sharedMesh;
                    return true;
                case SphereCollider sphere:
                    source.shape = NavMeshBuildSourceShape.Sphere;
                    source.transform = world * Matrix4x4.Translate(sphere.center);
                    source.size = Vector3.one * sphere.radius * 2f;
                    return true;
                case CapsuleCollider capsule:
                    source.shape = NavMeshBuildSourceShape.Capsule;
                    source.transform = world * Matrix4x4.Translate(capsule.center) * Matrix4x4.Rotate(
                        capsule.direction == 0 ? Quaternion.Euler(0f, 0f, 90f) : capsule.direction == 2 ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity);
                    source.size = new Vector3(capsule.radius * 2f, capsule.height, capsule.radius * 2f);
                    return true;
                default:
                    return false;
            }
        }

        internal void Release()
        {
            if (instance.valid) NavMesh.RemoveNavMeshData(instance);
            instance = default;
            data = null;
            building = null;
            built = false;
            keyedDoors.Clear();
            keyedBoxes.Clear();
        }

        // The way from `from` to `to`, as the corners to walk by (first: where one stands). False: no way at all (not
        // built yet, off the mesh). `blocked`: it stops at the first locked door in the way.
        internal bool Route(Vector3 from, Vector3 to, List<Vector3> corners, out bool blocked)
        {
            corners.Clear();
            blocked = false;
            if (!Ready) return false;
            if (!NavMesh.SamplePosition(from + Vector3.up * .1f, out var start, 1.5f, NavMesh.AllAreas)) return false;
            if (!NavMesh.SamplePosition(to, out var end, 2.5f, NavMesh.AllAreas)) return false;
            int open = NavMesh.AllAreas;
            for (int k = 0; k < keyedDoors.Count; k++)
                if (doors[keyedDoors[k]].Locked) open &= ~(1 << (FirstDoorArea + k));
            var filter = new NavMeshQueryFilter { agentTypeID = agentType, areaMask = open };
            if (NavMesh.CalculatePath(start.position, end.position, filter, path) && path.status == NavMeshPathStatus.PathComplete)
            {
                corners.AddRange(path.corners);
                return corners.Count > 0;
            }
            // Only through a locked door: the way up to the first one.
            filter.areaMask = NavMesh.AllAreas;
            if (!NavMesh.CalculatePath(start.position, end.position, filter, path) || path.status != NavMeshPathStatus.PathComplete)
                return false;
            var all = path.corners;
            if (all.Length == 0) return false;
            corners.Add(all[0]);
            for (int i = 1; i < all.Length; i++)
            {
                if (FirstLockedDoor(all[i - 1], all[i], out var stop))
                {
                    corners.Add(stop);
                    blocked = true;
                    return true;
                }
                corners.Add(all[i]);
            }
            return true;
        }

        // Where the line from a to b first enters the doorway of a locked door.
        private bool FirstLockedDoor(Vector3 a, Vector3 b, out Vector3 stop)
        {
            stop = b;
            var along = b - a;
            float length = along.magnitude, nearest = float.MaxValue;
            if (length < 1e-4f) return false;
            var ray = new Ray(a, along / length);
            for (int k = 0; k < keyedDoors.Count; k++)
            {
                if (!doors[keyedDoors[k]].Locked) continue;
                if (!keyedBoxes[k].IntersectRay(ray, out float at) || at > length || at >= nearest) continue;
                nearest = at;
                stop = a + ray.direction * at;
            }
            return nearest < float.MaxValue;
        }

        private static readonly Vector3[] walked = new Vector3[256];

        // How long the walk from `from` to `to` is, without keeping its corners (the guide markers,
        // NetworkPlayer.Marks.cs; nothing is allocated). `through`: one of the house's doors counted as open even while
        // locked, for the way up to that door itself (-1: none). False: no way at all (not built yet, off the mesh).
        // `blocked`: the only way goes through another locked door; the length is then of that whole way.
        internal bool Walk(Vector3 from, Vector3 to, int through, out float length, out bool blocked)
        {
            length = 0f;
            blocked = false;
            if (!Ready) return false;
            if (!NavMesh.SamplePosition(from + Vector3.up * .1f, out var start, 1.5f, NavMesh.AllAreas)) return false;
            if (!NavMesh.SamplePosition(to, out var end, 2.5f, NavMesh.AllAreas)) return false;
            int open = NavMesh.AllAreas;
            for (int k = 0; k < keyedDoors.Count; k++)
                if (keyedDoors[k] != through && doors[keyedDoors[k]].Locked) open &= ~(1 << (FirstDoorArea + k));
            var filter = new NavMeshQueryFilter { agentTypeID = agentType, areaMask = open };
            if (!NavMesh.CalculatePath(start.position, end.position, filter, path) || path.status != NavMeshPathStatus.PathComplete)
            {
                if (open == NavMesh.AllAreas) return false;
                filter.areaMask = NavMesh.AllAreas;
                if (!NavMesh.CalculatePath(start.position, end.position, filter, path) || path.status != NavMeshPathStatus.PathComplete)
                    return false;
                blocked = true;
            }
            int count = path.GetCornersNonAlloc(walked);
            for (int i = 1; i < count; i++) length += Vector3.Distance(walked[i - 1], walked[i]);
            return count > 0;
        }

        // The length of a walk by these corners.
        internal static float Length(List<Vector3> corners)
        {
            float sum = 0f;
            for (int i = 1; i < corners.Count; i++) sum += Vector3.Distance(corners[i - 1], corners[i]);
            return sum;
        }
    }
}
