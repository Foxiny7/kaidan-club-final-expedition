using System.Linq;
using HakoOnna.Multiplayer;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HakoOnna.Tests
{
    // The dead explorer's view (SpectatorView, Docs/HakoOnna_Spectator_Design.md).
    public sealed class SpectatorViewTests
    {
        [Test]
        public void ChangingTeammateWrapsRoundBothWays()
        {
            Assert.AreEqual(-1, SpectatorView.Next(-1, 0, 1), "nobody to watch");
            Assert.AreEqual(0, SpectatorView.Next(-1, 3, 1));
            Assert.AreEqual(2, SpectatorView.Next(-1, 3, -1));
            Assert.AreEqual(1, SpectatorView.Next(0, 3, 1));
            Assert.AreEqual(0, SpectatorView.Next(2, 3, 1));
            Assert.AreEqual(2, SpectatorView.Next(0, 3, -1));
            Assert.AreEqual(0, SpectatorView.Next(0, 1, -1), "the only one left stays");
            Assert.AreEqual(HakoOnna.Art.ExplorerVisual.Names.Length, SpectatorView.DisplayNames.Length);
        }

        // Through the watched teammate's eyes (the user, 2026-12-04): their yaw and pitch, never rolled.
        [Test]
        public void TheFirstPersonViewLooksWhereTheTeammateLooks()
        {
            var look = SpectatorView.EyeLook(30f, 90f);
            Assert.That(Vector3.Angle(look * Vector3.forward, Quaternion.Euler(30f, 90f, 0f) * Vector3.forward), Is.LessThan(.01f));
            Assert.That(Vector3.Dot(look * Vector3.forward, Vector3.down), Is.GreaterThan(0f), "a positive pitch looks down");
            Assert.That(Vector3.Dot(look * Vector3.right, Vector3.up), Is.EqualTo(0f).Within(1e-4f), "level");
            Assert.That(Vector3.Angle(SpectatorView.EyeLook(140f, 0f) * Vector3.forward, Vector3.down), Is.LessThan(.01f),
                "never past straight down");
        }

        // Behind the head of an explorer standing at any container in the house, turned all the way round and over the
        // whole pitch range, the camera never ends up on the far side of a wall, ceiling, closed door or piece of
        // furniture, and never inside one: the dead see only the teammate's side.
        [Test]
        public void OrbitCameraStaysOnTheTeammatesSideOfWallsAndCeilings()
        {
            var house = EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            try
            {
                Physics.SyncTransforms();
                var physics = house.GetPhysicsScene();
                var config = AssetDatabase.LoadAssetAtPath<GameConfig>("Assets/_Game/Config/GameConfig.asset");
                var root = System.Array.Find(house.GetRootGameObjects(), o => o.name == "House_Blockout");
                var graph = root.GetComponentInChildren<HakoOnna.Art.HouseGraph>();
                var stands = graph.containers.Select(c => c.transform.parent.Find("InteractPoint"))
                    .Select(marker => marker.position + marker.forward * .22f)
                    .Concat(root.transform.Find("Gameplay/ExplorerSpawnPoints").Cast<Transform>().Select(t => t.position))
                    .ToArray();
                Assert.That(stands.Length, Is.GreaterThan(20));
                var hits = new RaycastHit[16];
                var inside = new Collider[4];
                int pulledIn = 0, open = 0;
                foreach (var stand in stands)
                {
                    var pivot = stand + Vector3.up * (config.EyeHeight + SpectatorView.HeadClearance);
                    foreach (float pitch in new[] { SpectatorView.MinPitch, SpectatorView.StartPitch, SpectatorView.MaxPitch })
                        for (float yaw = 0f; yaw < 360f; yaw += 30f)
                        {
                            var back = Quaternion.Euler(pitch, yaw, 0f) * Vector3.back;
                            float clear = SpectatorView.Clearance(physics, pivot, back, SpectatorView.Distance,
                                SpectatorView.Radius, hits);
                            Assert.That(clear, Is.InRange(0f, SpectatorView.Distance));
                            var camera = pivot + back * clear;
                            string where = $"standing at {stand}, yaw {yaw}, pitch {pitch}";
                            Assert.IsFalse(physics.Raycast(pivot, back, out var blocked, clear, Physics.DefaultRaycastLayers,
                                QueryTriggerInteraction.Ignore), $"{blocked.collider?.name} between head and camera, {where}");
                            Assert.AreEqual(0, physics.OverlapSphere(camera, .06f, inside, Physics.DefaultRaycastLayers,
                                QueryTriggerInteraction.Ignore), $"camera inside {inside[0]?.name}, {where}");
                            if (clear < SpectatorView.Distance - .01f) pulledIn++;
                            else open++;
                        }
                }
                // Both cases happen: rooms are small and ceilings low, but there is space round some of them.
                Assert.That(pulledIn, Is.GreaterThan(0));
                Assert.That(open, Is.GreaterThan(0));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(house);
            }
        }
    }
}
