using System.Collections.Generic;
using System.Linq;
using EG.Client;
using EG.Core;
using EG.Data;
using NUnit.Framework;
using UnityEngine;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;

namespace EG.Tests
{
    /// SPEC AC-C1 (mouse aim == point on the combat plane) and AC-C2 (decor never hides a character) with the real
    /// game camera settings and the real procedural arena.
    public class CameraReadabilityTests
    {
        Camera _cam;
        RenderTexture _rt;
        readonly List<GameObject> _spawned = new();

        [SetUp] public void SetUp()
        {
            _cam = CameraRig.Create();
            _rt = new RenderTexture(1920, 1080, 16);
            _cam.targetTexture = _rt;
            _spawned.Add(_cam.gameObject);
        }

        [TearDown] public void TearDown()
        {
            foreach (var go in _spawned) if (go != null) Object.DestroyImmediate(go);
            _spawned.Clear();
            _rt.Release();
        }

        /// AC-V11 (the measurable half; the silhouettes themselves are judged by eye): through the game camera each level's
        /// boss stands at least a fifth of the screen tall where it fights.
        [Test] public void EveryLevelBossFillsAFifthOfTheScreenHeight([ValueSource(typeof(LevelMapTests), nameof(LevelMapTests.Biomes))] string biome)
        {
            var map = LevelMapTests.Map(biome);
            var boss = ContentRegistry.Load().BossAssetOf(map.Boss);
            Assert.IsNotNull(boss?.Model, $"{biome}: its boss has a model");
            var content = ContentRegistry.Load().Build();
            var go = Object.Instantiate(boss.Model, new Vector3(content.Arena.BossPosition.X, 0f, content.Arena.BossPosition.Y), Quaternion.identity);
            _spawned.Add(go);
            float lo = 1f, hi = 0f;   // the silhouette's extent: every vertex through the camera
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
                foreach (var v in mf.sharedMesh.vertices)
                {
                    float y = _cam.WorldToViewportPoint(mf.transform.TransformPoint(v)).y;
                    lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                }
            TestContext.WriteLine($"{boss.Def.Key}: {(hi - lo) * 100f:0.0} % of the screen height");
            Assert.GreaterOrEqual(hi - lo, 0.2f, boss.Def.Key);
        }

        [Test] public void MouseRayLandsOnTheAimedGroundPoint()
        {
            float worst = 0f; int samples = 0;
            for (float x = -10.5f; x <= 10.5f; x += 1f)
                for (float z = -10.5f; z <= 10.5f; z += 1f)
                {
                    if (x * x + z * z > 10.55f * 10.55f) continue;
                    var screen = _cam.WorldToScreenPoint(new Vector3(x, 0f, z));
                    Assert.That(screen.x, Is.InRange(0f, 1920f), "arena point on screen");
                    Assert.That(screen.y, Is.InRange(0f, 1080f), "arena point on screen");
                    var ray = _cam.ScreenPointToRay(screen);
                    Assert.IsTrue(Geo.RayToPlane(new System.Numerics.Vector3(ray.origin.x, ray.origin.y, ray.origin.z),
                        new System.Numerics.Vector3(ray.direction.x, ray.direction.y, ray.direction.z), 0f, out var hit));
                    worst = Mathf.Max(worst, Vector2.Distance(new Vector2(hit.X, hit.Y), new Vector2(x, z)));
                    samples++;
                }
            Assert.Greater(samples, 300);
            Assert.Less(worst, 0.05f, $"max aim error {worst:0.0000} m over {samples} points");
        }

        [Test] public void DecorNeverHidesACharacterWithoutFading()
        {
            var content = ContentRegistry.Load().Build();
            var world = new GameObject("World");
            _spawned.Add(world);
            ArenaView.Create(world.transform, content, ContentRegistry.Load());
            var boss = BossView.Create(world.transform, content);
            foreach (var mf in world.GetComponentsInChildren<MeshFilter>())
                if (mf.GetComponent<MeshRenderer>().sharedMaterial.shader.name == "EG/Stylized" && mf.name != "Floor" && mf.name != "BossPlinth" && !mf.name.StartsWith("Rune"))
                    mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;

            Physics.SyncTransforms();
            var occluders = world.GetComponentsInChildren<Occluder>();
            Assert.AreEqual(content.Arena.Pillars.Length + 1, occluders.Length, "pillars + guardian can fade");

            int positions = 0, blockedByNonFading = 0, fadedCases = 0;
            var boss2 = new Vector2(content.Arena.BossPosition.X, content.Arena.BossPosition.Y);
            for (float x = -10.5f; x <= 10.5f; x += 0.5f)
                for (float z = -10.5f; z <= 10.5f; z += 0.5f)
                {
                    var p = new Vector2(x, z);
                    if (p.magnitude > content.Arena.Radius - content.Player.Radius) continue;
                    if (Vector2.Distance(p, boss2) < content.Boss.BodyRadius + content.Player.Radius) continue;
                    if (content.Arena.Pillars.Any(pl => Vector2.Distance(p, new Vector2(pl.Center.X, pl.Center.Y)) < pl.Radius + content.Player.Radius)) continue;
                    positions++;
                    var feet = new Vector3(x, 0f, z);
                    foreach (var h in new[] { 0.3f, 1.1f, 1.9f })
                    {
                        var origin = feet + Vector3.up * h;
                        if (!Physics.Raycast(origin, -_cam.transform.forward, out var hit, 60f)) continue;
                        var occ = hit.collider.GetComponentInParent<Occluder>();
                        if (occ == null) { blockedByNonFading++; break; }
                        Assert.IsTrue(Occluder.Hides(occ.WorldBounds(), feet, _cam.transform), $"occluder must detect a character at {feet}");
                        fadedCases++;
                        break;
                    }
                }
            Assert.Greater(positions, 1200);   // ~pi * 10.1^2 m^2 on a 0.5 m grid
            Assert.AreEqual(0, blockedByNonFading, "rim/ruins/other decor must never cover a character");
            TestContext.WriteLine($"positions={positions} fade-handled={fadedCases}");
        }
    

        // ---------- follow camera on a level map (T31, SPEC-v2 §6.1) ----------

        static readonly Vector2 MapMin = new(0, 0), MapMax = new(200, 30);

        /// T35: the capture tour (capture.py --tour N) stops at N points spread evenly along each level's main path, from its
        /// start to the arena gate.
        [Test] public void TheTourStopsAlongTheMainPath([ValueSource(typeof(LevelMapTests), nameof(LevelMapTests.Biomes))] string biome)
        {
            var c = ContentRegistry.Load().Build();
            var map = new Campaign(c).Levels.First(m => m.Key == "map." + biome.ToLowerInvariant());
            var path = map.MainPath;
            Assert.GreaterOrEqual(path.Length, 2, "the level has a main path");
            var stops = CameraRig.TourStops(map, 5);
            Assert.AreEqual(5, stops.Length);
            Assert.AreEqual(path[0], stops[0]); Assert.AreEqual(path[path.Length - 1], stops[4]);
            float length = 0f;
            for (int i = 1; i < path.Length; i++) length += System.Numerics.Vector2.Distance(path[i - 1], path[i]);
            foreach (var s in stops)
            {
                float off = float.MaxValue;   // every stop lies on the path
                for (int i = 1; i < path.Length; i++) off = Mathf.Min(off, Geo.DistanceToSegment(path[i - 1], path[i], s));
                Assert.Less(off, 1e-3f, $"{s} is on the path");
            }
            for (int i = 1; i < stops.Length; i++)
                Assert.LessOrEqual(System.Numerics.Vector2.Distance(stops[i - 1], stops[i]), length / 4f + 1e-3f, "no stop further than a quarter of the path from the last");
        }

        [Test] public void FollowCameraTracksThePlayerAndStopsAtTheMapEdge()
        {
            Assert.AreEqual(new Vector2(100, 15), CameraRig.Focus(new Vector2(100, 15), MapMin, MapMax, 16f / 9f));
            var corner = CameraRig.Focus(new Vector2(1, 1), MapMin, MapMax, 16f / 9f);
            Assert.Greater(corner.x, 1f); Assert.Greater(corner.y, 1f);
            Assert.AreEqual(10f, CameraRig.Focus(new Vector2(3, 15), MapMin, new Vector2(20, 30), 16f / 9f).x, 1e-4f, "a map narrower than the view: centred");

            // The real camera at the clamped focus: the screen corners land on the map, and the near ones on its edge.
            foreach (var player in new[] { new Vector2(1, 1), new Vector2(199, 29), new Vector2(60, 2) })
            {
                var f = CameraRig.Focus(player, MapMin, MapMax, _cam.aspect);
                _cam.transform.position = new Vector3(f.x, 0f, f.y) - _cam.transform.forward * CameraRig.Distance;
                float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
                foreach (var sc in new[] { new Vector3(0, 0), new Vector3(1920, 0), new Vector3(0, 1080), new Vector3(1920, 1080) })
                {
                    var ray = _cam.ScreenPointToRay(sc);
                    var g = ray.origin + ray.direction * (-ray.origin.y / ray.direction.y);
                    minX = Mathf.Min(minX, g.x); maxX = Mathf.Max(maxX, g.x); minZ = Mathf.Min(minZ, g.z); maxZ = Mathf.Max(maxZ, g.z);
                }
                Assert.GreaterOrEqual(minX, MapMin.x - 0.01f, $"{player}"); Assert.LessOrEqual(maxX, MapMax.x + 0.01f, $"{player}");
                Assert.GreaterOrEqual(minZ, MapMin.y - 0.01f, $"{player}"); Assert.LessOrEqual(maxZ, MapMax.y + 0.01f, $"{player}");
                Assert.IsTrue(Mathf.Abs(minX - MapMin.x) < 0.05f || Mathf.Abs(maxX - MapMax.x) < 0.05f || Mathf.Abs(minZ - MapMin.y) < 0.05f || Mathf.Abs(maxZ - MapMax.y) < 0.05f,
                    $"{player}: the view rests on the edge, not short of it");
            }
        }

        [Test] public void AnAllyOffScreenGetsAnEdgeMarker()
        {
            var size = new Vector2(1920, 1080);
            Assert.IsFalse(GameUi.EdgeMarker(new Vector2(900, 500), size, 60f, out _), "on screen: no marker");
            Assert.IsTrue(GameUi.EdgeMarker(new Vector2(4000, 540), size, 60f, out var right));
            Assert.AreEqual(new Vector2(1860, 540), right);
            Assert.IsTrue(GameUi.EdgeMarker(new Vector2(960, -2000), size, 60f, out var below));
            Assert.AreEqual(new Vector2(960, 60), below);
            Assert.IsTrue(GameUi.EdgeMarker(new Vector2(-960, 2160), size, 60f, out var corner));   // up and left: towards the point, on the inset frame
            Assert.AreEqual(60f, Mathf.Min(corner.x, size.y - corner.y), 1e-3f);
            Assert.AreEqual((corner.y - 540f) / (corner.x - 960f), (2160f - 540f) / (-960f - 960f), 1e-4f);
        }

        /// A stretch of level decor: monoliths, a turned ruin wall, a rock, a tree whose canopy you can stand under, low steps.
        GameObject Decor()
        {
            var root = new GameObject("Decor"); _spawned.Add(root);
            var stone = Vfx.Mat("M_Stone");
            GameObject Piece(string name, PrimitiveType t, Vector3 pos, Vector3 scale, Transform parent = null, float yaw = 0f)
            {
                var g = GameObject.CreatePrimitive(t); g.name = name;
                Object.DestroyImmediate(g.GetComponent<Collider>());
                g.transform.SetParent(parent != null ? parent : root.transform, false);
                g.transform.localPosition = pos; g.transform.localScale = scale; g.transform.localRotation = Quaternion.Euler(0, yaw, 0);
                g.GetComponent<MeshRenderer>().sharedMaterial = stone;
                g.AddComponent<MeshCollider>().sharedMesh = g.GetComponent<MeshFilter>().sharedMesh;
                return g;
            }
            for (int i = 0; i < 5; i++) Piece($"Monolith{i}", PrimitiveType.Cylinder, new Vector3(-12 + i * 6, 2f, i % 2 == 0 ? 4 : -5), new Vector3(1.2f, 2f, 1.2f));
            Piece("RuinWall", PrimitiveType.Cube, new Vector3(4, 1.25f, 1), new Vector3(5, 2.5f, 0.6f), yaw: 25);
            Piece("Rock", PrimitiveType.Sphere, new Vector3(-6, 0.5f, 0), new Vector3(2.2f, 1.4f, 2f));
            var tree = new GameObject("Tree"); tree.transform.SetParent(root.transform, false); tree.transform.localPosition = new Vector3(10, 0, -1);
            Piece("Trunk", PrimitiveType.Capsule, new Vector3(0, 1.5f, 0), new Vector3(0.5f, 1.5f, 0.5f), tree.transform);
            Piece("Canopy", PrimitiveType.Sphere, new Vector3(0, 3.6f, 0), new Vector3(3.4f, 2.2f, 3.4f), tree.transform);
            Piece("Steps", PrimitiveType.Cube, new Vector3(-1, 0.12f, -7), new Vector3(3, 0.24f, 1.2f));
            return root;
        }

        [Test] public void MapDecorThatHidesACharacterFades()   // AC-M3
        {
            var decor = Decor();
            int faders = Occluder.ApplyToDecor(decor.transform);
            Assert.AreEqual(8, faders, "5 monoliths, the wall, the rock and the tree; the steps are too low to hide anyone");
            Physics.SyncTransforms();
            int positions = 0, hidden = 0, caught = 0;
            for (float x = -16f; x <= 16f; x += 1f)
                for (float z = -10f; z <= 8f; z += 1f)
                {
                    var feet = new Vector3(x, 0f, z);
                    if (Physics.CheckCapsule(feet + Vector3.up * 0.45f, feet + Vector3.up * 1.6f, 0.45f)) continue;   // nobody stands inside decor
                    positions++;
                    foreach (var h in new[] { 0.3f, 1.1f, 1.9f })
                    {
                        if (!Physics.Raycast(feet + Vector3.up * h, -_cam.transform.forward, out var hit, 60f)) continue;
                        hidden++;
                        var occ = hit.collider.GetComponentInParent<Occluder>();
                        if (occ != null && Occluder.Hides(occ.WorldBounds(), feet, _cam.transform, occ.InsideHides)) caught++;
                        else TestContext.WriteLine($"missed at {feet} behind {hit.collider.name}");
                        break;
                    }
                }
            TestContext.WriteLine($"positions={positions} hidden={hidden} caught={caught}");
            Assert.Greater(positions, 500); Assert.Greater(hidden, 25, "the decor really is in the way");
            Assert.GreaterOrEqual(caught, 0.95f * hidden);
        }
    

        [Test] public void TheLevelsDecorFadesBeforeItHidesAnyone([ValueSource(typeof(LevelMapTests), nameof(LevelMapTests.Biomes))] string biome)   // AC-M3 on the real levels
        {
            var m = LevelMapTests.Map(biome);
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(LevelMapTests.ScenePath(biome), UnityEditor.SceneManagement.OpenSceneMode.Additive);
            try
            {
                var decor = scene.GetRootGameObjects().First(g => g.name == "Decor");
                Occluder.ApplyToDecor(decor.transform);
                foreach (var mf in decor.GetComponentsInChildren<MeshFilter>()) mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;   // rays need something to hit
                Physics.SyncTransforms();
                float minX = m.Boundary.Min(p => p.X), maxX = m.Boundary.Max(p => p.X), minZ = m.Boundary.Min(p => p.Y), maxZ = m.Boundary.Max(p => p.Y);
                int positions = 0, hidden = 0, caught = 0;
                for (float x = Mathf.Floor(minX) + 0.5f; x < maxX; x += 1f)
                    for (float z = Mathf.Floor(minZ) + 0.5f; z < maxZ; z += 1f)
                    {
                        var p = new System.Numerics.Vector2(x, z);
                        if (!Geo.InsidePolygon(m.Boundary, p)) continue;
                        if (System.Numerics.Vector2.Distance(Movement.Step(p, System.Numerics.Vector2.Zero, SimConstants.Dt, 0.45f, m, false), p) > 1e-4f) continue;   // nobody stands there
                        positions++;
                        var feet = new Vector3(x, 0f, z);
                        foreach (var h in new[] { 0.3f, 1.1f, 1.9f })
                        {
                            if (!Physics.Raycast(feet + Vector3.up * h, -_cam.transform.forward, out var hit, 60f)) continue;
                            hidden++;
                            var occ = hit.collider.GetComponentInParent<Occluder>();
                            if (occ != null && Occluder.Hides(occ.WorldBounds(), feet, _cam.transform, occ.InsideHides)) caught++;
                            else TestContext.WriteLine($"missed at {feet} behind {hit.collider.name}");
                            break;
                        }
                    }
                TestContext.WriteLine($"positions={positions} hidden={hidden} caught={caught}");
                Assert.Greater(positions, 3000);
                Assert.GreaterOrEqual(caught, 0.95f * hidden, $"{caught}/{hidden}");
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
        }
    }
}
