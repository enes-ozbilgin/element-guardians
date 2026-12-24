using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;

namespace EG.Tests
{
    /// world-map (SPEC-v2 §6.1, §13.1): a level's collision shapes, the boss arena ring and the waypoint graph.
    public class MapTests
    {
        const float R = 0.45f, Dt = SimConstants.Dt;

        /// A 40 × 20 room with a wall across part of it, a rock, and an arena at its east end.
        static MapDef Room() => new()
        {
            Boundary = new[] { new Vector2(0, 0), new Vector2(40, 0), new Vector2(40, 20), new Vector2(0, 20) },
            Walls = new[] { new WallSeg(new Vector2(15, 0), new Vector2(15, 12), 0.5f) },
            Circles = new[] { new Pillar(new Vector2(8, 10), 1.5f) },
            ArenaCenter = new Vector2(33, 10), ArenaRadius = 5f,
        };

        static Vector2 Walk(MapDef map, Vector2 from, Vector2 velocity, float seconds, bool npc = false)
        {
            var p = from;
            for (int i = 0; i < seconds / Dt; i++) p = Movement.Step(p, velocity, Dt, R, map, npc);
            return p;
        }

        [Test] public void BoundaryKeepsYouInside()
        {
            var p = Walk(Room(), new Vector2(2, 2), new Vector2(-5, -5), 2f);
            Assert.GreaterOrEqual(p.X, R - 1e-3f); Assert.GreaterOrEqual(p.Y, R - 1e-3f);
            Assert.IsTrue(Geo.InsidePolygon(Room().Boundary, p));
        }

        [Test] public void YouSlideAlongTheBoundary()
        {
            var p = Walk(Room(), new Vector2(5, 2), new Vector2(3, -3), 1f);   // pressed into the south edge, moving east
            Assert.Greater(p.X, 7f, "kept the sideways part of the move");
            Assert.AreEqual(R, p.Y, 0.05f);
        }

        [Test] public void SegmentWallBlocksAndCanBeWalkedAround()
        {
            var stopped = Walk(Room(), new Vector2(13, 5), new Vector2(5, 0), 2f);
            Assert.LessOrEqual(stopped.X, 15f - 0.25f - R + 1e-3f);
            var around = Walk(Room(), new Vector2(13, 16), new Vector2(5, 0), 2f);   // past the wall's end at y = 12
            Assert.Greater(around.X, 20f);
        }

        [Test] public void CircleObstaclePushesOut()
        {
            var p = Walk(Room(), new Vector2(5, 10), new Vector2(5, 0), 1f);
            Assert.GreaterOrEqual(Vector2.Distance(p, new Vector2(8, 10)), 1.5f + R - 1e-3f);
        }

        [Test] public void ArenaRingStopsNpcsButNotPlayers()   // AC-M7 (movement part)
        {
            var npc = Walk(Room(), new Vector2(24, 10), new Vector2(5, 0), 2f, npc: true);
            Assert.GreaterOrEqual(Vector2.Distance(npc, Room().ArenaCenter), 5f + R - 1e-3f, "an NPC never steps into the arena");
            var player = Walk(Room(), new Vector2(24, 10), new Vector2(5, 0), 2f);
            Assert.Less(Vector2.Distance(player, Room().ArenaCenter), 5f);
        }

        /// Waypoints: a corridor north round the wall (0-1-2-3), a long detour south (0-4-5-3) and an island (6).
        static MapDef Graph()
        {
            var m = Room();
            m.Waypoints = new[] { new Vector2(5, 15), new Vector2(15, 16), new Vector2(25, 15), new Vector2(30, 10),
                                  new Vector2(5, 1), new Vector2(30, 1), new Vector2(38, 18) };
            m.Links = new[] { new Link(0, 1), new Link(1, 2), new Link(2, 3), new Link(0, 4), new Link(4, 5), new Link(5, 3) };
            return m;
        }

        [Test] public void AStarTakesTheShortRoute()
        {
            var path = Graph().FindPath(new Vector2(4, 15), new Vector2(31, 10));
            CollectionAssert.AreEqual(new[] { new Vector2(5, 15), new Vector2(15, 16), new Vector2(25, 15), new Vector2(30, 10), new Vector2(31, 10) }, path);
        }

        [Test] public void AStarReturnsNothingForAClosedRegion()
        {
            Assert.IsEmpty(Graph().FindPath(new Vector2(4, 15), new Vector2(38, 18)));
        }

        [Test] public void AStarHandlesTwoHundredNodes()
        {
            var m = Room();
            m.Waypoints = Enumerable.Range(0, 200).Select(i => new Vector2(i % 20 * 2f, i / 20 * 2f)).ToArray();
            m.Links = Enumerable.Range(0, 200).SelectMany(i => new[] { i % 20 < 19 ? new Link(i, i + 1) : new Link(-1, -1), i < 180 ? new Link(i, i + 20) : new Link(-1, -1) })
                .Where(l => l.A >= 0).ToArray();
            var path = m.FindPath(Vector2.Zero, new Vector2(38, 18));
            Assert.AreEqual(29 + 1, path.Count, "19 steps east and 9 north through the grid, then the goal");
            Assert.Throws<System.ArgumentException>(() => new MapDef { Waypoints = new Vector2[201] }.FindPath(Vector2.Zero, Vector2.One));
        }
    }
}

namespace EG.Tests
{
    using System.Collections.Generic;
    using EG.Data;
    using EG.EditorTools;
    using UnityEngine;
    using Vector2 = UnityEngine.Vector2;
    using Vector3 = UnityEngine.Vector3;
    using V2 = System.Numerics.Vector2;

    /// MapBaker (SPEC-v2 §6.1, §13.1, AC-M2, AC-V9): scene markers become the MapAsset the server plays on.
    public class MapBakerTests
    {
        readonly List<Object> _made = new();

        [TearDown] public void TearDown() { foreach (var o in _made) if (o) Object.DestroyImmediate(o); _made.Clear(); }

        GameObject Make(string name, Vector3 pos, GameObject parent = null, PrimitiveType? shape = null)
        {
            var g = shape.HasValue ? GameObject.CreatePrimitive(shape.Value) : new GameObject();
            g.name = name;
            if (parent != null) g.transform.SetParent(parent.transform, false); else _made.Add(g);
            g.transform.position = pos;
            return g;
        }

        static MapMarker Mark(GameObject g, MarkerKind kind) { var m = g.AddComponent<MapMarker>(); m.Kind = kind; return m; }

        T Asset<T>() where T : ScriptableObject { var a = ScriptableObject.CreateInstance<T>(); _made.Add(a); return a; }

        /// A 30 × 20 field: a scaled, turned group with a rock in it, a standing pillar and a log lying on its side.
        GameObject Field()
        {
            var root = Make("Map", Vector3.zero);
            var edge = Make("Boundary", Vector3.zero, root); Mark(edge, MarkerKind.Boundary);
            foreach (var c in new[] { new Vector3(0, 0, 0), new Vector3(30, 0, 0), new Vector3(30, 0, 20), new Vector3(0, 0, 20) }) Make("corner", c, edge);
            var rocks = Make("Rocks", new Vector3(8.3f, 0, 6.2f), root); Mark(rocks, MarkerKind.Obstacle);
            rocks.transform.localScale = new Vector3(1.5f, 1f, 1.5f); rocks.transform.rotation = Quaternion.Euler(0, 30, 0);
            var rock = Make("rock", Vector3.zero, rocks, PrimitiveType.Sphere);
            rock.transform.localPosition = new Vector3(1.2f, 0.5f, 0); rock.transform.localScale = Vector3.one * 2.3f;   // r = 0.5 · 2.3 · 1.5
            var pillar = Make("pillar", new Vector3(20.4f, 0.5f, 14.7f), root, PrimitiveType.Capsule); Mark(pillar, MarkerKind.Obstacle);
            pillar.transform.localScale = new Vector3(2.6f, 3f, 2.6f);
            var log = Make("log", new Vector3(15.3f, 0.5f, 5.4f), root, PrimitiveType.Capsule); Mark(log, MarkerKind.Obstacle);
            log.transform.rotation = Quaternion.Euler(0, 20, 90); log.transform.localScale = new Vector3(1.4f, 3.1f, 1.4f);
            return root;
        }

        List<string> Bake(GameObject root, out MapAsset map) { map = Asset<MapAsset>(); return MapBaker.Bake(map, root); }

        [Test] public void ServerCollisionMatchesTheSceneOnAOneMetreGrid()   // AC-M2
        {
            var root = Field();
            CollectionAssert.IsEmpty(Bake(root, out var asset));
            var map = asset.ToCore();
            Assert.AreEqual(2, map.Circles.Length); Assert.AreEqual(1, map.Walls.Length);
            Physics.SyncTransforms();
            int blocked = 0, mismatched = 0;
            for (float x = 0.5f; x < 30f; x += 1f)
                for (float z = 0.5f; z < 20f; z += 1f)
                {
                    var p = new V2(x, z);
                    bool server = V2.Distance(EG.Core.Movement.Step(p, V2.Zero, EG.Core.SimConstants.Dt, 1e-3f, map, false), p) > 1e-4f;
                    bool scene = Physics.CheckSphere(new Vector3(x, 0.5f, z), 1e-3f);
                    if (server) blocked++;
                    if (server != scene) { mismatched++; Debug.Log($"mismatch at {x},{z}: server {server}, scene {scene}"); }
                }
            Assert.AreEqual(0, mismatched, "every grid cell agrees");
            Assert.Greater(blocked, 15, "the shapes cover real ground");
        }

        [Test] public void MarkersBecomeMapData()
        {
            var root = Field();
            var chest = Asset<ChestAsset>(); chest.Def = new EG.Core.ChestDef { Id = 871, Key = "chest.test", Gold = 10 };
            var prop = Asset<PropAsset>(); prop.Def = new EG.Core.PropDef { Id = 851, Key = "prop.test" };
            var shop = Asset<ShopAsset>(); shop.Def = new EG.Core.ShopDef { Id = 952, Key = "shop.test" };
            Mark(Make("spawn0", new Vector3(2, 0, 3), root), MarkerKind.Spawn); Mark(Make("spawn1", new Vector3(3, 0, 3), root), MarkerKind.Spawn);
            var w = new MapMarker[3];
            for (int i = 0; i < 3; i++) w[i] = Mark(Make("wp", new Vector3(5 + 10 * i, 0, 15), root), MarkerKind.Waypoint);
            w[0].Links = new[] { w[1] }; w[1].Links = new[] { w[0], w[2] };   // 0-1 twice: one link
            var path = Make("MainPath", Vector3.zero, root); Mark(path, MarkerKind.MainPath);
            foreach (var x in new[] { 1f, 10f, 28f }) Make("p", new Vector3(x, 0, 10), path);
            var zone = Mark(Make("fight", new Vector3(12, 0, 12), root), MarkerKind.Zone); zone.Radius = 6; zone.Zone = EG.Core.ZoneKind.Encounter;
            var wolf = Asset<EnemyAsset>(); wolf.Def = new EG.Core.EnemyDef { Id = 801, Key = "npc.wolf" };
            zone.Enemies = new[] { wolf, wolf };
            var arena = Mark(Make("arena", Vector3.zero, root), MarkerKind.Arena); arena.Radius = 5;
            Mark(Make("chestA", new Vector3(2, 0, 18), root), MarkerKind.Chest).Chest = chest;
            Mark(Make("chestB", new Vector3(4, 0, 18), root), MarkerKind.Chest).Chest = chest;
            Mark(Make("stone", new Vector3(6, 0, 18), root), MarkerKind.Prop).Prop = prop;
            Mark(Make("altar", new Vector3(22, 0, 18), root), MarkerKind.Altar).Shop = shop;
            Mark(Make("gate", new Vector3(21, 0, 5), root), MarkerKind.Gate);

            CollectionAssert.IsEmpty(Bake(root, out var asset));
            asset.Id = 7; asset.Key = "map.field";
            var m = asset.ToCore();
            Assert.AreEqual(7, m.Id);
            CollectionAssert.AreEqual(new[] { new V2(0, 0), new V2(30, 0), new V2(30, 20), new V2(0, 20) }, m.Boundary);
            CollectionAssert.AreEqual(new[] { new V2(2, 3), new V2(3, 3) }, m.Spawns);
            CollectionAssert.AreEqual(new[] { new V2(1, 10), new V2(10, 10), new V2(28, 10) }, m.MainPath);
            Assert.AreEqual(3, m.Waypoints.Length); Assert.AreEqual(2, m.Links.Length);
            Assert.AreEqual(3, m.FindPath(new V2(5, 15), new V2(25, 15)).Count - 1, "0-1-2 joined");
            Assert.AreEqual(EG.Core.ZoneKind.Encounter, m.Zones[0].Kind); Assert.AreEqual(new V2(12, 12), m.Zones[0].Center); Assert.AreEqual(6f, m.Zones[0].Radius);
            CollectionAssert.AreEqual(new ushort[] { 801, 801 }, m.Zones[0].Enemies);
            Assert.AreEqual(V2.Zero, m.ArenaCenter); Assert.AreEqual(5f, m.ArenaRadius);
            Assert.AreEqual(2, m.Chests.Length);
            Assert.AreEqual(871, m.Chests[1].Def); Assert.AreEqual(new V2(4, 18), m.Chests[1].Pos);
            Assert.AreNotEqual(m.Chests[0].Key, m.Chests[1].Key);
            Assert.AreEqual(MapAsset.ChestKey(7, 1), m.Chests[1].Key, "save keys are unique across the campaign's maps");
            Assert.AreEqual(851, m.Props[0].Def); Assert.AreEqual(new V2(6, 18), m.Props[0].Pos);
            Assert.AreEqual(new V2(22, 18), m.Altar); Assert.AreEqual(952, m.Shop); Assert.AreEqual(new V2(21, 5), m.Gate);

            var reg = Asset<ContentRegistry>(); reg.Maps.Add(asset);
            var c = reg.Build();
            Assert.AreSame(chest.Def, c.Chest(871)); Assert.AreSame(prop.Def, c.Prop(851)); Assert.IsNotNull(c.Map(7));
            uint before = c.ComputeHash();
            c.Map(7).Chests[0] = new EG.Core.Placement(871, new V2(2, 17), m.Chests[0].Key);
            Assert.AreNotEqual(before, c.ComputeHash(), "the map is part of the content hash");
            before = c.ComputeHash();
            c.Map(7).Walls[0] = new EG.Core.WallSeg(m.Walls[0].A, m.Walls[0].B, 9f);
            Assert.AreNotEqual(before, c.ComputeHash());
        }

        [Test] public void ShapesTheServerCannotPlayAreRefused()
        {
            var root = Field();
            var crate = Make("crate", new Vector3(3, 0.5f, 3), root, PrimitiveType.Cube); Mark(crate, MarkerKind.Obstacle);
            crate.GetComponent<MeshFilter>().sharedMesh = Make("ball", Vector3.zero, null, PrimitiveType.Sphere).GetComponent<MeshFilter>().sharedMesh;
            var leaning = Make("leaning", new Vector3(12, 0.5f, 15), root, PrimitiveType.Capsule); Mark(leaning, MarkerKind.Obstacle);
            leaning.transform.rotation = Quaternion.Euler(0, 0, 40);
            Mark(Make("empty chest", new Vector3(5, 0, 5), root), MarkerKind.Chest);
            Mark(Make("far arena", new Vector3(20, 0, 10), root), MarkerKind.Arena);
            var errors = Bake(root, out _);
            Assert.IsTrue(errors.Exists(e => e.Contains("crate") && e.Contains("BoxCollider")), string.Join("\n", errors));
            Assert.That(errors, Has.Some.Contains("leaning"));
            Assert.That(errors, Has.Some.Contains("empty chest"));
            Assert.That(errors, Has.Some.Contains("far arena").And.Contains("origin"));
            Assert.AreEqual(4, errors.Count, string.Join("\n", errors));
        }

        [Test] public void BoxMeshesInTheDecorAreCaught()   // AC-V9, with a deliberate bad example
        {
            var root = Field();
            var crate = Make("crate", new Vector3(3, 0.5f, 3), root, PrimitiveType.Cube);
            Object.DestroyImmediate(crate.GetComponent<Collider>());
            crate.transform.rotation = Quaternion.Euler(0, 45, 0);   // turning a box does not hide it
            var ground = Make("ground", Vector3.zero, root, PrimitiveType.Plane);
            Object.DestroyImmediate(ground.GetComponent<Collider>());
            var errors = Bake(root, out _);
            Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
            StringAssert.Contains("crate", errors[0]);
            Mesh Of(PrimitiveType t) { var g = Make("m", Vector3.zero, null, t); return g.GetComponent<MeshFilter>().sharedMesh; }
            Assert.IsTrue(MapBaker.IsBoxy(Of(PrimitiveType.Cube)));
            foreach (var t in new[] { PrimitiveType.Sphere, PrimitiveType.Capsule, PrimitiveType.Cylinder, PrimitiveType.Plane, PrimitiveType.Quad })
                Assert.IsFalse(MapBaker.IsBoxy(Of(t)), t.ToString());
        }
    }
}

namespace EG.Tests
{
    using System.Collections.Generic;
    using System.Linq;
    using EG.Core;
    using EG.Data;
    using UnityEditor;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using V2 = System.Numerics.Vector2;

    /// T34, T37: each biome's level (SPEC-v2 §13.1, AC-M2, AC-M6) as baked from Biome_<biome>.unity.
    [TestFixture("Highland")]
    [TestFixture("Forest")]
    [TestFixture("Desert")]
    [TestFixture("Tundra")]
    [TestFixture("Volcano")]
    public class LevelMapTests
    {
        public static readonly string[] Biomes = { "Highland", "Forest", "Desert", "Tundra", "Volcano" };   // campaign order
        readonly string _biome;
        public LevelMapTests(string biome) => _biome = biome;

        public static string ScenePath(string biome) => $"Assets/_Project/Scenes/Biome_{biome}.unity";

        static MapAsset Asset(string biome)
        {
            var a = AssetDatabase.LoadAssetAtPath<MapAsset>($"Assets/_Project/Data/Maps/{biome}.asset");
            Assert.IsNotNull(a, $"run EG.EditorTools.LevelMap.Build{biome}");
            return a;
        }

        public static MapDef Map(string biome) => Asset(biome).ToCore();
        MapDef Map() => Map(_biome);

        static float ToPath(V2[] path, V2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < path.Length; i++) best = System.Math.Min(best, V2.Distance(Geo.ClosestOnSegment(path[i], path[i + 1], p, out _), p));
            return best;
        }

        [Test] public void ItIsACorridorWithEncountersAndTreasurePockets()   // AC-M6
        {
            var asset = Asset(_biome);
            var m = Map();
            float length = 0f;
            for (int i = 0; i + 1 < m.MainPath.Length; i++) length += V2.Distance(m.MainPath[i], m.MainPath[i + 1]);
            Assert.GreaterOrEqual(length, 150f, "the main path runs at least 150 m");
            Assert.Less(V2.Distance(m.MainPath[^1], m.Gate), 1f, "and ends at the arena gate");
            Assert.That(m.Zones.Count(z => z.Kind == ZoneKind.Encounter), Is.InRange(3, 4));
            Assert.IsTrue(m.Zones.All(z => z.Enemies.Length > 0), "every encounter has its group");
            Assert.That(m.Chests.Length, Is.InRange(3, 5));
            Assert.GreaterOrEqual(m.Chests.Count(c => ToPath(m.MainPath, c.Pos) >= 10f), 3, "at least three chests in side pockets");
            Assert.AreEqual(V2.Zero, m.ArenaCenter); Assert.AreEqual(11f, m.ArenaRadius);
            Assert.AreNotEqual(0, m.Shop, "the Market Altar sells");
            foreach (var p in m.Spawns.Concat(m.Zones.Select(z => z.Center)).Concat(m.Chests.Select(c => c.Pos)).Append(m.Altar).Append(m.Gate))
                Assert.IsTrue(Geo.InsidePolygon(m.Boundary, p), $"{p} is inside the level");
            Assert.AreEqual($"Biome_{_biome}", asset.Scene);
            Assert.AreEqual(_biome, asset.Biome.name, "its light and palette");
            string lower = _biome.ToLowerInvariant();
            Assert.AreEqual($"shop.{lower}", asset.Shop.Def.Key, "the altar sells the biome's own stock");
            Assert.IsTrue(asset.Chests.All(ch => ch.Chest.Def.Key == $"chest.{lower}"), "the biome's chests");
            Assert.IsTrue(asset.Props.All(p => p.Prop.name.StartsWith(_biome + "_")), "the biome's breakables");
            var registry = ContentRegistry.Load();
            Assert.IsTrue(asset.Zones.All(z => z.Enemies.All(id => registry.Enemies.Find(e => e.Def.Id == id).Def.Key.StartsWith($"npc.{lower}_"))), "the biome's NPCs");
            Assert.IsTrue(registry.Maps.Contains(asset), "the campaign plays it");
            var levels = new Campaign(registry.Build()).Levels;
            Assert.AreEqual(asset.Id, levels[System.Array.IndexOf(Biomes, _biome)].Id, "in biome order");
        }

        [Test] public void TheWaypointGraphReachesEveryPlace()
        {
            var m = Map();
            var targets = m.Zones.Select(z => z.Center).Concat(m.Chests.Select(c => c.Pos)).Append(m.Altar).Append(m.Gate).Append(V2.Zero);
            foreach (var t in targets) Assert.IsNotEmpty(m.FindPath(m.Spawns[0], t), $"route to {t}");
            var seen = new HashSet<int> { 0 }; var todo = new Queue<int>(seen);
            while (todo.Count > 0) { int n = todo.Dequeue(); foreach (var l in m.Links) foreach (var (a, b) in new[] { (l.A, l.B), (l.B, l.A) }) if (a == n && seen.Add(b)) todo.Enqueue(b); }
            Assert.AreEqual(m.Waypoints.Length, seen.Count, "one connected graph");
        }

        /// Walking (player radius, 0.5 m steps) from the spawn: a pocket's chest is out of reach until its rock breaks.
        [Test] public void PocketsOpenOnlyWhenTheirRockBreaks()
        {
            var m = Map();
            var c = ContentRegistry.Load().Build();
            var props = m.Props.Select(p => (p.Pos, c.Prop(p.Def).Radius)).ToList();
            var pocketed = m.Chests.Where(ch => ToPath(m.MainPath, ch.Pos) >= 10f).ToList();
            var reach = Flood(m, props, c.Player.Radius);
            foreach (var ch in pocketed) Assert.IsFalse(Reached(reach, ch.Pos), $"chest {ch.Key} is sealed off while the rocks stand");
            reach = Flood(m, new List<(V2, float)>(), c.Player.Radius);
            foreach (var ch in pocketed) Assert.IsTrue(Reached(reach, ch.Pos), $"chest {ch.Key} can be reached once they break");
        }

        static bool Reached(HashSet<(int, int)> cells, V2 p)
        {
            for (int dx = -2; dx <= 2; dx++) for (int dz = -2; dz <= 2; dz++) if (cells.Contains(((int)System.MathF.Round(p.X * 2) + dx, (int)System.MathF.Round(p.Y * 2) + dz))) return true;
            return false;
        }

        static HashSet<(int, int)> Flood(MapDef m, List<(V2 pos, float radius)> props, float r)
        {
            bool Free(V2 p) => V2.Distance(Movement.Step(p, V2.Zero, SimConstants.Dt, r, m, false), p) < 1e-4f && props.All(pr => V2.Distance(pr.pos, p) >= pr.radius + r);
            var start = ((int)System.MathF.Round(m.Spawns[0].X * 2), (int)System.MathF.Round(m.Spawns[0].Y * 2));
            var seen = new HashSet<(int, int)> { start }; var todo = new Queue<(int, int)>(seen);
            while (todo.Count > 0)
            {
                var (x, z) = todo.Dequeue();
                foreach (var n in new[] { (x + 1, z), (x - 1, z), (x, z + 1), (x, z - 1) })
                    if (!seen.Contains(n) && Free(new V2(n.Item1 * 0.5f, n.Item2 * 0.5f))) { seen.Add(n); todo.Enqueue(n); }
            }
            return seen;
        }

        [Test] public void ServerCollisionMatchesTheSceneOnAOneMetreGrid()   // AC-M2 on the real level
        {
            var m = Map();
            var scene = EditorSceneManager.OpenScene(ScenePath(_biome), OpenSceneMode.Additive);
            try
            {
                Physics.SyncTransforms();
                float minX = m.Boundary.Min(p => p.X), maxX = m.Boundary.Max(p => p.X), minZ = m.Boundary.Min(p => p.Y), maxZ = m.Boundary.Max(p => p.Y);
                int blocked = 0, mismatched = 0, cells = 0;
                for (float x = Mathf.Floor(minX) + 0.5f; x < maxX; x += 1f)
                    for (float z = Mathf.Floor(minZ) + 0.5f; z < maxZ; z += 1f)
                    {
                        var p = new V2(x, z);
                        if (!Geo.InsidePolygon(m.Boundary, p) || ToPath(m.Boundary.Append(m.Boundary[0]).ToArray(), p) < 0.01f) continue;
                        cells++;
                        bool server = V2.Distance(Movement.Step(p, V2.Zero, SimConstants.Dt, 1e-3f, m, false), p) > 1e-4f;
                        bool sceneHit = Physics.CheckCapsule(new Vector3(x, 0.05f, z), new Vector3(x, 4f, z), 1e-3f);   // anything standing in this column
                        if (server) blocked++;
                        if (server != sceneHit) { mismatched++; if (mismatched < 10) Debug.Log($"mismatch at {x},{z}: server {server}, scene {sceneHit}"); }
                    }
                TestContext.WriteLine($"cells={cells} blocked={blocked}");
                Assert.AreEqual(0, mismatched, "every walkable cell agrees with the scene");
                Assert.Greater(blocked, 30);
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        /// T51 (AC-K5, SPEC-v3 §8.1): one market house where the altar stood, its counter at the altar point and its sign
        /// towards the camera (no yaw, T50). On a half-metre grid the server blocks what the house stands on and nothing
        /// just around it; a player fits at the altar point; the main path passes it by.
        [Test] public void TheMarketStandsBesideThePathItsCounterAtTheAltar()
        {
            var m = Map();
            var scene = EditorSceneManager.OpenScene(ScenePath(_biome), OpenSceneMode.Additive);
            try
            {
                var markets = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>()).Where(t => t.name == "Market").ToList();
                Assert.AreEqual(1, markets.Count, "one market house");
                var market = markets[0];
                Assert.AreEqual(0f, Mathf.DeltaAngle(market.eulerAngles.y, 0f), 0.5f, "no yaw: its sign reads from the camera");
                var counter = market.Find("Counter").position;
                Assert.That(counter.z - m.Altar.Y, Is.InRange(0.3f, 1.5f), "the counter just north of the altar point");
                Assert.AreEqual(m.Altar.X, counter.x, 0.01f);

                var rs = market.GetComponentsInChildren<Renderer>();
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                float Outside(float x, float z) => new Vector2(Mathf.Max(b.min.x - x, 0f, x - b.max.x), Mathf.Max(b.min.z - z, 0f, z - b.max.z)).magnitude;
                float Depth(float x, float z) => Mathf.Min(Mathf.Min(x - b.min.x, b.max.x - x), Mathf.Min(z - b.min.z, b.max.z - z));
                bool Blocked(float x, float z, float radius) => V2.Distance(Movement.Step(new V2(x, z), V2.Zero, SimConstants.Dt, radius, m, false), new V2(x, z)) > 1e-4f;
                int under = 0;
                for (float x = Mathf.Floor(b.min.x) - 2f; x <= b.max.x + 2f; x += 0.5f)
                    for (float z = Mathf.Floor(b.min.z) - 2f; z <= b.max.z + 2f; z += 0.5f)
                    {
                        if (Depth(x, z) >= 0.4f) { Assert.IsTrue(Blocked(x, z, 1e-3f), $"{x},{z} is under the house: the server blocks it"); under++; }
                        else if (Outside(x, z) >= 0.6f) Assert.IsFalse(Blocked(x, z, 1e-3f), $"{x},{z} is beside the house: the server lets it be");
                    }
                Assert.Greater(under, 20, "the house covers ground");

                float radius = ContentRegistry.Load().Build().Player.Radius;
                Assert.IsFalse(Blocked(m.Altar.X, m.Altar.Y, radius), "a player stands at the altar point");
                for (int i = 0; i + 1 < m.MainPath.Length; i++)
                    for (float t = 0f; t <= 1f; t += 0.05f)
                    {
                        var p = V2.Lerp(m.MainPath[i], m.MainPath[i + 1], t);
                        Assert.Greater(Outside(p.X, p.Y), radius + 0.5f, $"the main path at {p} keeps clear of the house");
                    }
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }
    }
}

namespace EG.Tests
{
    using System.Collections.Generic;
    using System.Linq;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using V2 = System.Numerics.Vector2;

    /// T55 (SPEC-v3 §9.1): a level's ground is one mesh, not tiles, so no seam can show. It lies under all the camera can
    /// see (the view stops at the map's bounding box, CameraRig.Focus), flat where players walk, with no collider (the
    /// server's walls are the map's). Its vertex colours are EG/Ground's masks: red the stone path along the main path,
    /// green the walkable edge and beyond it, blue bare earth under the decor. The other biomes join as they get theirs.
    [TestFixture("Highland")]
    [TestFixture("Forest")]   // T62
    [TestFixture("Desert")]   // T64
    [TestFixture("Tundra")]   // T66
    [TestFixture("Volcano")]   // T68
    public class GroundTests
    {
        readonly string _biome;
        public GroundTests(string biome) => _biome = biome;

        /// The scene's one EG/Ground renderer and its mesh's colours by position (a vertex a metre).
        static (GameObject ground, Dictionary<(int, int), Color> colours) Ground(UnityEngine.SceneManagement.Scene scene)
        {
            var grounds = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true))
                .Where(r => r.sharedMaterial != null && r.sharedMaterial.shader.name == "EG/Ground").ToList();
            Assert.AreEqual(1, grounds.Count, "one ground, drawn with EG/Ground");
            var mesh = grounds[0].GetComponent<MeshFilter>().sharedMesh;
            var at = grounds[0].transform;
            var colours = new Dictionary<(int, int), Color>();
            var v = mesh.vertices; var c = mesh.colors;
            Assert.AreEqual(v.Length, c.Length, "a colour for every vertex");
            for (int i = 0; i < v.Length; i++)
            {
                var w = at.TransformPoint(v[i]);
                colours[(Mathf.RoundToInt(w.x), Mathf.RoundToInt(w.z))] = c[i];
            }
            return (grounds[0].gameObject, colours);
        }

        static Color At(Dictionary<(int, int), Color> colours, float x, float z) => colours[(Mathf.RoundToInt(x), Mathf.RoundToInt(z))];

        [Test] public void OneMeshNoTilesUnderAllTheCameraSees()
        {
            var m = LevelMapTests.Map(_biome);
            var scene = EditorSceneManager.OpenScene(LevelMapTests.ScenePath(_biome), OpenSceneMode.Additive);
            try
            {
                var names = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Select(t => t.name).ToList();
                CollectionAssert.IsEmpty(names.Where(n => n.StartsWith("Ground_")), "no ground tiles left");
                var (ground, _) = Ground(scene);
                Assert.IsNull(ground.GetComponentInChildren<Collider>(), "no collider: the server's walls are the map's");
                var b = ground.GetComponent<MeshRenderer>().bounds;
                float minX = m.Boundary.Min(p => p.X), maxX = m.Boundary.Max(p => p.X), minZ = m.Boundary.Min(p => p.Y), maxZ = m.Boundary.Max(p => p.Y);
                Assert.LessOrEqual(b.min.x, minX - 4f); Assert.GreaterOrEqual(b.max.x, maxX + 4f);
                Assert.LessOrEqual(b.min.z, minZ - 4f); Assert.GreaterOrEqual(b.max.z, maxZ + 4f);
                var mesh = ground.GetComponent<MeshFilter>().sharedMesh;
                foreach (var w in mesh.vertices.Select(p => ground.transform.TransformPoint(p)))
                    if (Geo.InsidePolygon(m.Boundary, new V2(w.x, w.z)) && new Vector2(w.x, w.z).magnitude > 14f)   // the arena's floor lies over it inside
                        Assert.AreEqual(0f, w.y, 0.001f, $"flat where players walk: {w}");
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        /// T56 found Project Setup's texture pass clamping the ground's photos and taking their mipmaps: they repeat across the
        /// level and are mipmapped (BiomeImport.Ground owns their settings).
        [Test] public void ItsPhotosRepeatAndAreMipmapped()
        {
            var material = Resources.Load<Material>($"Materials/M_{_biome}_Ground");
            Assert.IsNotNull(material);
            foreach (var name in new[] { "_GrassMap", "_GrassNormal", "_DirtMap", "_DirtNormal", "_PathMap", "_PathNormal" })
            {
                var texture = (Texture2D)material.GetTexture(name);
                Assert.IsNotNull(texture, name);
                Assert.AreEqual(TextureWrapMode.Repeat, texture.wrapMode, $"{name} repeats");
                Assert.Greater(texture.mipmapCount, 1, $"{name} has mipmaps");
            }
        }

        [Test] public void ItsColoursMarkThePathTheEdgeAndTheEarthUnderTheDecor()
        {
            var m = LevelMapTests.Map(_biome);
            var scene = EditorSceneManager.OpenScene(LevelMapTests.ScenePath(_biome), OpenSceneMode.Additive);
            try
            {
                var (_, colours) = Ground(scene);
                var path = m.MainPath;
                for (int i = 0; i + 1 < path.Length; i++)
                {
                    if (path[i].Y > -20f) continue;   // the gate's mouth: the arena floor takes over
                    var p = path[i];
                    Assert.GreaterOrEqual(At(colours, p.X, p.Y).r, 0.9f, $"stone path at {p}");
                    Assert.LessOrEqual(At(colours, p.X, p.Y).g, 0.1f, $"no edge in the corridor's middle at {p}");
                    var side = new V2(p.X + (m.Altar.X > 0f ? -8f : 8f), p.Y);   // away from the market's spur (T62: the Forest's goes right)
                    if (Geo.InsidePolygon(m.Boundary, side)) Assert.LessOrEqual(At(colours, side.X, side.Y).r, 0.1f, $"grass 8 m off the path at {side}");
                }
                int outside = 0;
                float minX = m.Boundary.Min(p => p.X), maxX = m.Boundary.Max(p => p.X);
                for (float z = -190f; z <= -20f; z += 10f)
                    foreach (float x in new[] { minX - 4f, maxX + 4f })
                        if (!Geo.InsidePolygon(m.Boundary, new V2(x, z))) { Assert.GreaterOrEqual(At(colours, x, z).g, 0.9f, $"beyond the edge at {x},{z}"); outside++; }
                Assert.Greater(outside, 20);
                var house = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>()).First(t => t.name == "Market").position;
                Assert.GreaterOrEqual(At(colours, house.x, house.z).b, 0.8f, "bare earth under the market house");
                Assert.LessOrEqual(At(colours, path[2].X + 3f, path[2].Y).b, 0.2f, "grass in the open corridor");
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }
    }
}

namespace EG.Tests
{
    using System.Collections.Generic;
    using System.Linq;
    using EG.Core;
    using EG.Data;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using V2 = System.Numerics.Vector2;

    /// T57 (SPEC-v3 §9.1, AC-V2, AC-V3): a level's detail layers. Low ornaments (grass, flowers, gravel) under their own
    /// root "Detail": under 0.4 m, no collision, no fade, away from the path's middle. Mid decor near the corridor's edges,
    /// each with the server's collision, clear of the path, the fights, the chests and the props. The boundary closed by
    /// cliffs and a tree line beyond the walkable edge, the cliffs wholly outside. At least six detail pieces to 100 m².
    /// T62: the Forest's, with its own pieces (ferns and mushroom patches low; logs, cairns, a shrine lantern, a statue, an
    /// ivy-hung doorway, a root arch and the glowing mushroom clusters mid; its tree lines along the edge).
    [TestFixture("Highland")]
    [TestFixture("Forest")]
    [TestFixture("Desert")]
    [TestFixture("Tundra")]
    [TestFixture("Volcano")]
    public class DetailLayoutTests
    {
        readonly string _biome;
        readonly string[] Low, Mid, Edge;   // low ornaments; mid decor; what is laid along the edge (trees stand between)
        public DetailLayoutTests(string biome)
        {
            _biome = biome;
            (Low, Mid, Edge) = biome switch
            {
                "Highland" => (new[] { "GrassClump_A", "GrassClump_B", "GrassClump_C", "Flowers", "Gravel" },
                               new[] { "Bush", "BrokenColumn", "Fence", "Lantern", "Banner" }, new[] { "Cliff_A", "Cliff_B" }),   // T89: no log
                "Desert" => (new[] { "DryShrub", "Bones", "SandPile" },   // T64
                             new[] { "Cactus", "Pots", "BrokenWall", "AwningPost", "Sundial" }, new[] { "BorderDune_A", "BorderDune_B" }),
                "Tundra" => (new[] { "SnowPile_A", "SnowPile_B", "FrozenShrub", "CrystalCluster" },   // T66
                             new[] { "IcicleRock", "RuinedTent", "RunePole", "LogPile" }, new[] { "Glacier_A", "Glacier_B" }),
                "Volcano" => (new[] { "Cinders", "EmberCrack", "LavaCrust" },   // T68
                              new[] { "ObsidianSpike", "BurntLog", "ChainedPillar", "SmokeStack", "BonePile" }, new[] { "BasaltWall_A", "BasaltWall_B" }),
                _ => (new[] { "Fern", "MushroomPatch_A", "MushroomPatch_B" },
                      new[] { "Mushrooms_A", "Mushrooms_B", "StonePile", "Lantern", "BrokenStatue", "IvyCurtain", "RootArch" }, new[] { "TreeLine_A", "TreeLine_B" }),   // T89: no log
            };
        }

        static string Kind(Transform t) => t.name.Split(' ')[0];

        static Bounds BoundsOf(Transform t)
        {
            var rs = t.GetComponentsInChildren<MeshRenderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        static float ToLine(V2[] line, V2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < line.Length; i++) best = System.Math.Min(best, V2.Distance(Geo.ClosestOnSegment(line[i], line[i + 1], p, out _), p));
            return best;
        }

        static float Area(V2[] polygon)
        {
            float twice = 0f;
            for (int i = 0; i < polygon.Length; i++) { var a = polygon[i]; var b = polygon[(i + 1) % polygon.Length]; twice += a.X * b.Y - b.X * a.Y; }
            return System.Math.Abs(twice) * 0.5f;
        }

        static V2 At(Transform t) => new(t.position.x, t.position.z);

        (MapDef map, UnityEngine.SceneManagement.Scene scene, List<Transform> detail, List<Transform> decor) Open()
        {
            var m = LevelMapTests.Map(_biome);
            var scene = EditorSceneManager.OpenScene(LevelMapTests.ScenePath(_biome), OpenSceneMode.Additive);
            var roots = scene.GetRootGameObjects();
            var detail = roots.FirstOrDefault(g => g.name == "Detail");
            Assert.IsNotNull(detail, "the low ornaments' own root");
            var decor = roots.First(g => g.name == "Decor");
            return (m, scene, detail.transform.Cast<Transform>().ToList(), decor.transform.Cast<Transform>().ToList());
        }

        [Test] public void SixDetailPiecesToAHundredSquareMetres()   // AC-V2
        {
            var (m, scene, detail, decor) = Open();
            try
            {
                int inside = detail.Concat(decor.Where(t => Mid.Contains(Kind(t)))).Count(t => Geo.InsidePolygon(m.Boundary, At(t)));
                float area = Area(m.Boundary);
                TestContext.WriteLine($"{inside} detail pieces on {area:0} m2");
                Assert.GreaterOrEqual(inside / area * 100f, 6f);
                Assert.Greater(decor.Count(t => Mid.Contains(Kind(t))), 15, "mid decor");
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        [Test] public void TallPiecesInTheWalkableAreaCollideLowOnesDoNot()   // AC-V3
        {
            var (m, scene, detail, decor) = Open();
            try
            {
                foreach (var t in detail)
                {
                    Assert.Contains(Kind(t), Low, t.name);
                    Assert.Less(BoundsOf(t).size.y, 0.4f, $"{t.name}: low");
                    Assert.IsNull(t.GetComponentInChildren<Collider>(), $"{t.name}: no collision");
                    Assert.GreaterOrEqual(ToLine(m.MainPath, At(t)), 1.8f, $"{t.name} at {At(t)}: off the path's middle");
                    Assert.GreaterOrEqual(At(t).Length(), 13f, $"{t.name}: not under the arena's floor");
                }
                foreach (var t in decor.Where(t => Geo.InsidePolygon(m.Boundary, At(t)) && BoundsOf(t).size.y > 0.4f))
                {
                    Assert.IsNotNull(t.GetComponentInChildren<Collider>(), $"{t.name} at {At(t)}: tall, in the walkable area, so it collides");
                    Assert.IsNotNull(t.GetComponent<MapMarker>(), $"{t.name}: baked as an obstacle");
                }
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        [Test] public void MidDecorKeepsThePathTheFightsAndThePlacesClear()
        {
            var (m, scene, _, decor) = Open();
            try
            {
                foreach (var t in decor.Where(t => Mid.Contains(Kind(t))))
                {
                    var p = At(t);
                    Assert.GreaterOrEqual(ToLine(m.MainPath, p), 6f, $"{t.name} at {p}: clear of the main path");
                    foreach (var z in m.Zones) Assert.GreaterOrEqual(V2.Distance(z.Center, p), z.Radius, $"{t.name} at {p}: out of the fight at {z.Center}");
                    foreach (var c in m.Chests) Assert.GreaterOrEqual(V2.Distance(c.Pos, p), 3f, $"{t.name} at {p}: clear of a chest");
                    foreach (var pr in m.Props) Assert.GreaterOrEqual(V2.Distance(pr.Pos, p), 3f, $"{t.name} at {p}: clear of a prop");
                    Assert.GreaterOrEqual(V2.Distance(m.Altar, p), 6f, $"{t.name} at {p}: clear of the market");
                }
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        [Test] public void TheCorridorsEdgesAreClosedByCliffsAndTrees()
        {
            var (m, scene, _, decor) = Open();
            try
            {
                // Edge pieces and trees; and anything else over 2 m tall beyond the edge (T64: the Desert's columns and sun discs
                // from the surroundings close stretches of its edge between the dunes).
                var closers = decor.Where(t => (Edge.Contains(Kind(t)) || Kind(t) == "Tree" || BoundsOf(t).size.y > 2f) && !Geo.InsidePolygon(m.Boundary, At(t))).ToList();
                int stretches = 0;
                for (int i = 0; i < m.Boundary.Length; i++)
                {
                    V2 a = m.Boundary[i], b = m.Boundary[(i + 1) % m.Boundary.Length];
                    if (a.Y > -20f || b.Y > -20f || a.Y < -190f) continue;   // the corridor, not the arena's rim nor the way back
                    for (float s = 3f; s < V2.Distance(a, b); s += 6f)
                    {
                        var q = V2.Lerp(a, b, s / V2.Distance(a, b));
                        stretches++;
                        Assert.IsTrue(closers.Any(c => V2.Distance(At(c), q) < 7f), $"the edge at {q} is closed");
                    }
                }
                Assert.Greater(stretches, 40);
                var ring = m.Boundary.Append(m.Boundary[0]).ToArray();
                foreach (var cliff in closers.Where(t => Edge.Contains(Kind(t))))
                    foreach (var mf in cliff.GetComponentsInChildren<MeshFilter>())
                        foreach (var v in mf.sharedMesh.vertices)
                        {
                            var w = mf.transform.TransformPoint(v);
                            if (w.y > 1.5f) continue;   // what a character could walk into
                            var q = new V2(w.x, w.z);
                            Assert.IsFalse(Geo.InsidePolygon(m.Boundary, q) && ToLine(ring, q) > 0.3f, $"{cliff.name} at {At(cliff)}: wholly beyond the edge ({q})");
                        }
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }
    }

    /// T89 (SPEC-v4 AC-HR9, G12): the Highland's fallen log read as something else on the ground, and the Forest's mossy log
    /// has the same shape (a plain tube, its root plate at one end). Both left their kits (Blender script, FBX, prefab, kit
    /// preview) and their maps' mid decor; a bush and a mushroom cluster took their places. The Tundra's woodpile and the
    /// Volcano's burning log stay (our decision).
    public class RemovedLogTests
    {
        [TestCase("Highland", "FallenLog")]
        [TestCase("Forest", "MossyLog")]
        public void TheLogIsGone(string biome, string log)
        {
            Assert.IsFalse(System.IO.File.Exists($"Assets/_Project/Art/Biomes/{biome}/{log}.fbx"), "the FBX");
            Assert.IsNull(Resources.Load<GameObject>($"Biomes/{biome}/{log}"), "the prefab");
            foreach (var source in new[] { "Assets/_Project/Scripts/Editor/LevelMap.cs", "Assets/_Project/Scripts/Editor/KitPreview.cs", $"../ArtSource/blender/build_{biome.ToLowerInvariant()}.py" })
                StringAssert.DoesNotContain(log, System.IO.File.ReadAllText(source), source);
            var scene = EditorSceneManager.OpenScene(LevelMapTests.ScenePath(biome), OpenSceneMode.Additive);
            try
            {
                var placed = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Count(t => t.name.Split(' ')[0] == log);
                Assert.AreEqual(0, placed, $"logs laid in the {biome}");
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }
    }
}
