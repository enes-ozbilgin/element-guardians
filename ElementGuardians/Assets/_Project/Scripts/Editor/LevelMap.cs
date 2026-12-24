using System.Collections.Generic;
using System.IO;
using System.Linq;
using EG.Core;
using EG.Data;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EG.EditorTools
{
    /// Lays out a biome's level (SPEC-v2 §13.1; T34 Highland, T37 Forest) from its kit and bakes it. The layout is code so
    /// it can be rebuilt and reviewed; the saved scene stays an ordinary scene to touch up by hand and re-bake (EG/Bake Map).
    ///     Unity -batchmode -nographics -quit -projectPath . -executeMethod EG.EditorTools.LevelMap.BuildHighland
    /// A ~190 m corridor runs north into the boss arena at the origin: three encounters, three side pockets whose mouths
    /// a breakable rock closes (a chest in each), the Market Altar before the gate, rocks and cover along the way.
    public static class LevelMap
    {
        /// What one level is made of: its kit pieces, its places, its id (maps: 1101.. in biome order).
        sealed class Level
        {
            public string Name, Ground; public ushort Id; public int Seed, GroundTiles = 3;
            public float Half, Bend, BendLength;                  // corridor half width; the centre line's sway (m) and its wave (m per radian)
            public (float z, int side)[] Pockets;
            public (float z, string[] group)[] Encounters;        // archetypes: Brute, Seer, Ram; one Elite a level (T47)
            public (float z, int side)[] Cover, Trees; public (float x, float z)[] Rocks;
            public string[] CoverPieces, PocketBack, Surround, BackRow, Ring;
            public string PocketSide, MouthWall; public float MouthScale, CoverRadius;
            public (string piece, float x, float z, float yaw)[] Framing;
            public Vector2 AltarChest; public (string piece, float x, float z, float yaw) ChestCover;
            public float MarketX;   // the altar point's side of the path (T51): across the plaza from its chest
            public string Boss;
            /// T57, T62: the detail layers' pieces (DetailLayers; none: the level has none yet): low ornaments, mid decor (those in
            /// Facing turned towards the camera), and what closes the edge with trees between.
            public string[] LowKinds, MidKinds, Facing, EdgeKinds;
            public float EdgeOut = 2.1f;   // how far out of the edge its edge pieces stand (T64: the Desert's dunes are deeper)
        }

        static readonly Level Highland = new()
        {
            Name = "Highland", Ground = "Meadow", Id = 1101, Seed = 34, Half = 14f, Bend = 4f, BendLength = 28f,
            Pockets = new[] { (-150f, 1), (-102f, -1), (-60f, 1) },
            Encounters = new[] { (-172f, new[] { "Brute", "Brute" }), (-124f, new[] { "Brute", "Seer", "Ram", "Elite" }), (-80f, new[] { "Seer", "Seer", "Ram", "Brute" }) },
            Cover = new[] { (-186f, -1), (-160f, 1), (-138f, -1), (-112f, 1), (-90f, -1), (-70f, -1), (-44f, 1), (-36f, 1) },
            Trees = new[] { (-178f, 1), (-142f, -1), (-96f, 1), (-52f, -1) },
            Rocks = new[] { (2.5f, -110f), (-3f, -66f), (5f, -186f) },
            CoverPieces = new[] { "Monolith_A", "Monolith_B", "Monolith_C" }, PocketBack = new[] { "Monolith_A", "Monolith_C" },
            Surround = new[] { "Monolith_A", "Monolith_B", "Monolith_C", "Tree", "Tree", "Rock", "Rock", "RuinWall", "Steps_A" },
            BackRow = new[] { "Tree", "Monolith_C" }, Ring = new[] { "Monolith_B", "Monolith_A", "Tree", "RuinArch" },
            PocketSide = "Steps_B", MouthWall = "RuinWall", MouthScale = 0.78f, CoverRadius = 0.7f,
            Framing = new[] { ("Steps_A", -17.5f, -30f, 0f), ("RuinArch", 17.5f, -24f, 90f) },
            MarketX = -6f, AltarChest = new Vector2(9f, -34f), ChestCover = ("Monolith_B", 9f, -31.5f, 10f),
            Boss = "Assets/_Project/Data/Boss/StormMonolith.asset",
            LowKinds = new[] { "GrassClump_A", "GrassClump_B", "GrassClump_C", "GrassClump_A", "GrassClump_B", "Flowers", "Flowers", "Gravel" },
            MidKinds = new[] { "Bush", "Bush", "Bush", "Bush", "BrokenColumn", "Fence", "Lantern", "Banner" },
            Facing = new[] { "Lantern", "Banner" }, EdgeKinds = new[] { "Cliff_A", "Cliff_B" },   // a lantern's light, a banner's cloth
        };

        /// Narrower and more winding than the Highland, under old trees; the pockets open on the other sides.
        static readonly Level Forest = new()
        {
            Name = "Forest", Ground = "Forest", Id = 1102, Seed = 37, GroundTiles = 4, Half = 13f, Bend = 6f, BendLength = 22f,
            Pockets = new[] { (-158f, -1), (-114f, 1), (-66f, -1) },
            Encounters = new[] { (-176f, new[] { "Ram", "Ram" }), (-136f, new[] { "Brute", "Seer", "Ram", "Elite" }), (-90f, new[] { "Brute", "Brute", "Seer", "Seer" }) },
            Cover = new[] { (-188f, 1), (-166f, -1), (-146f, 1), (-124f, -1), (-100f, 1), (-78f, 1), (-48f, -1), (-38f, 1) },
            Trees = new[] { (-182f, -1), (-150f, 1), (-106f, -1), (-56f, 1) },
            Rocks = new[] { (-3f, -128f), (3f, -84f), (-4f, -190f) },
            CoverPieces = new[] { "RootStone_A", "RootStone_B", "RootStone_C" }, PocketBack = new[] { "RootStone_A", "RootStone_C" },
            Surround = new[] { "AncientTree", "AncientTree", "Tree", "Tree", "RootStone_A", "RootStone_C", "Rock", "Mushrooms_A", "Mushrooms_B", "RuinWall", "RuinPillar" },
            BackRow = new[] { "AncientTree", "Tree" }, Ring = new[] { "AncientTree", "RootStone_B", "RuinPillar", "Tree" },
            PocketSide = "Mushrooms_A", MouthWall = "RuinWall", MouthScale = 0.8f, CoverRadius = 0.8f,
            Framing = new[] { ("RuinPillar", -17f, -30f, 0f), ("AncientTree", 17.5f, -24f, 40f), ("Mushrooms_B", -15.5f, -24f, 0f) },
            MarketX = 6f, AltarChest = new Vector2(-9f, -34f), ChestCover = ("RootStone_B", -9f, -31.5f, -10f),
            Boss = "Assets/_Project/Data/Boss/RootGuardian.asset",
            LowKinds = new[] { "Fern", "Fern", "Fern", "Fern", "MushroomPatch_A", "MushroomPatch_B" },
            MidKinds = new[] { "Mushrooms_A", "Mushrooms_B", "Mushrooms_B", "StonePile", "StonePile", "Lantern", "BrokenStatue", "IvyCurtain", "RootArch" },
            Facing = new[] { "Lantern", "BrokenStatue", "IvyCurtain", "RootArch" }, EdgeKinds = new[] { "TreeLine_A", "TreeLine_B" },   // a doorway, an arch: across the view
        };

        /// Wide and open, one long sweep between the dunes; obelisks give cover, palms break, buried statues line the edge.
        static readonly Level Desert = new()
        {
            Name = "Desert", Ground = "Desert", Id = 1103, Seed = 39, GroundTiles = 4, Half = 16f, Bend = 8f, BendLength = 34f,
            Pockets = new[] { (-156f, 1), (-110f, 1), (-64f, -1) },
            Encounters = new[] { (-178f, new[] { "Ram", "Ram", "Brute" }), (-132f, new[] { "Seer", "Seer", "Ram", "Elite" }), (-86f, new[] { "Brute", "Brute", "Seer", "Ram" }) },
            Cover = new[] { (-188f, -1), (-166f, 1), (-144f, -1), (-120f, -1), (-98f, 1), (-74f, 1), (-48f, -1), (-38f, 1) },
            Trees = new[] { (-184f, 1), (-150f, -1), (-104f, -1), (-56f, 1) },
            Rocks = new[] { (3f, -124f), (-4f, -80f), (4f, -192f) },
            CoverPieces = new[] { "Obelisk_A", "Obelisk_B", "Obelisk_A" }, PocketBack = new[] { "Statue", "Obelisk_B" },
            Surround = new[] { "Dune", "Dune", "Dune", "Statue", "TempleColumn", "Obelisk_A", "Tree", "Rock", "RuinWall", "SunDisc" },
            BackRow = new[] { "Dune", "TempleColumn" }, Ring = new[] { "Obelisk_B", "TempleColumn", "Statue", "SunDisc" },
            PocketSide = "SunDisc", MouthWall = "RuinWall", MouthScale = 0.72f, CoverRadius = 0.75f,
            Framing = new[] { ("SunDisc", -17.5f, -30f, 0f), ("Statue", 19f, -25f, -30f), ("TempleColumn", -17.8f, -22f, 40f) },   // T64: the column off the edge line
            MarketX = -6f, AltarChest = new Vector2(8f, -34f), ChestCover = ("Obelisk_A", 8f, -31.5f, 15f),   // nearer the path than the pockets (the wider bend)
            Boss = "Assets/_Project/Data/Boss/SunSphinx.asset",
            LowKinds = new[] { "DryShrub", "DryShrub", "DryShrub", "Bones" },   // no sand heaps: a smooth mound on the photo ground reads as an egg
            MidKinds = new[] { "Cactus", "Cactus", "Pots", "BrokenWall", "AwningPost", "Sundial" },
            Facing = new[] { "AwningPost" }, EdgeKinds = new[] { "BorderDune_A", "BorderDune_B" }, EdgeOut = 2.8f,   // its cloth towards the camera; a dune is 4.9 m deep
        };

        /// A zigzag between snowdrifts and frozen ponds; rune stones give cover, pines break, ice crystals light the edge.
        static readonly Level Tundra = new()
        {
            Name = "Tundra", Ground = "Tundra", Id = 1104, Seed = 41, GroundTiles = 4, Half = 15f, Bend = 5f, BendLength = 18f,
            Pockets = new[] { (-162f, -1), (-120f, 1), (-74f, 1) },
            Encounters = new[] { (-180f, new[] { "Ram", "Ram", "Brute" }), (-140f, new[] { "Seer", "Brute", "Ram", "Elite" }), (-96f, new[] { "Brute", "Seer", "Seer", "Ram" }) },
            Cover = new[] { (-190f, 1), (-168f, 1), (-150f, -1), (-128f, -1), (-104f, 1), (-82f, -1), (-50f, 1), (-40f, -1) },
            Trees = new[] { (-186f, -1), (-156f, 1), (-110f, -1), (-58f, -1) },
            Rocks = new[] { (-3f, -132f), (3f, -88f), (-4f, -192f) },
            CoverPieces = new[] { "FrostStone_A", "FrostStone_B", "FrostStone_A" }, PocketBack = new[] { "FrostStone_A", "FrostStone_C" },
            Surround = new[] { "SnowDrift", "SnowDrift", "FrozenPond", "Tree", "Tree", "FrostStone_A", "FrostStone_C", "Crystals_A", "Crystals_B", "Rock", "RuinWall" },
            BackRow = new[] { "Tree", "SnowDrift" }, Ring = new[] { "FrostStone_B", "Crystals_A", "Tree", "FrostStone_C" },
            PocketSide = "Crystals_B", MouthWall = "RuinWall", MouthScale = 0.85f, CoverRadius = 0.75f,
            Framing = new[] { ("Crystals_A", -17f, -30f, 0f), ("FrozenPond", 20f, -25f, 30f), ("Tree", -16f, -22f, 0f) },
            MarketX = -6f, AltarChest = new Vector2(8.5f, -34f), ChestCover = ("FrostStone_A", 8.5f, -31.5f, 10f),
            Boss = "Assets/_Project/Data/Boss/FrostGiant.asset",
            LowKinds = new[] { "FrozenShrub", "FrozenShrub", "FrozenShrub", "SnowPile_A", "SnowPile_B", "CrystalCluster" },
            MidKinds = new[] { "IcicleRock", "IcicleRock", "LogPile", "RuinedTent", "RunePole" },
            // The rock's icicles, the logs' cut ends, the tent's open side, the pole's runes: towards the camera. A glacier is
            // 5.3-5.7 m deep.
            Facing = new[] { "IcicleRock", "LogPile", "RuinedTent", "RunePole" }, EdgeKinds = new[] { "Glacier_A", "Glacier_B" }, EdgeOut = 2.9f,
        };

        /// The last biome: a wide sweep between ash heaps and lava fields; basalt columns give cover, charred trees break,
        /// fumaroles glow along the edge. Tougher encounters than before (difficulty scaling itself is T45).
        static readonly Level Volcano = new()
        {
            Name = "Volcano", Ground = "Volcano", Id = 1105, Seed = 43, GroundTiles = 4, Half = 14f, Bend = 7f, BendLength = 26f,
            Pockets = new[] { (-160f, 1), (-116f, -1), (-70f, 1) },
            Encounters = new[] { (-178f, new[] { "Ram", "Brute", "Seer" }), (-138f, new[] { "Brute", "Brute", "Seer", "Ram", "Elite" }), (-94f, new[] { "Brute", "Seer", "Seer", "Ram" }) },
            Cover = new[] { (-190f, -1), (-168f, -1), (-148f, 1), (-126f, 1), (-104f, -1), (-84f, 1), (-50f, -1), (-40f, 1) },
            Trees = new[] { (-184f, 1), (-152f, -1), (-108f, 1), (-58f, 1) },
            Rocks = new[] { (3f, -130f), (-3f, -86f), (4f, -192f) },
            CoverPieces = new[] { "Basalt_A", "Basalt_C", "Basalt_A" }, PocketBack = new[] { "Basalt_A", "Basalt_C" },
            Surround = new[] { "AshMound", "AshMound", "LavaCrack", "Tree", "Tree", "Basalt_A", "Basalt_C", "Vent", "Vent", "Rock", "RuinWall" },
            BackRow = new[] { "Basalt_B", "AshMound" }, Ring = new[] { "Basalt_B", "Vent", "Tree", "Basalt_C" },
            PocketSide = "Vent", MouthWall = "RuinWall", MouthScale = 0.85f, CoverRadius = 0.8f,
            Framing = new[] { ("Vent", -17f, -30f, 0f), ("LavaCrack", 20f, -25f, 30f), ("Basalt_B", -16f, -22f, 0f) },
            MarketX = -6f, AltarChest = new Vector2(8.5f, -34f), ChestCover = ("Basalt_A", 8.5f, -31.5f, 10f),
            Boss = "Assets/_Project/Data/Boss/MagmaTitan.asset",
            // Cinders; the glowing pieces few and far between, a crack or two and a crust a screen (T68: dozens of bright cracks a
            // screen drowned the floor). No ash heaps: under the low sun a dome on the photo ground reads as an egg (as the
            // Desert's sand heaps).
            LowKinds = Enumerable.Repeat("Cinders", 26).Concat(new[] { "EmberCrack", "EmberCrack", "LavaCrust" }).ToArray(),
            MidKinds = new[] { "ObsidianSpike", "ObsidianSpike", "BurntLog", "ChainedPillar", "SmokeStack", "BonePile" },
            // The pillar's runes, the skull, the hornito's glowing foot: towards the camera. A basalt wall reaches 2.7 m from its
            // pivot on the side of its fallen columns.
            Facing = new[] { "ChainedPillar", "BonePile", "SmokeStack" }, EdgeKinds = new[] { "BasaltWall_A", "BasaltWall_B" }, EdgeOut = 2.8f,
        };

        const float PocketDepth = 12f, PocketHalf = 5f, GapHalf = 1.3f, WallRadius = 0.45f, Start = -198f, End = -14f;

        static Level _lv;
        static Transform _ground, _decor, _markers;
        static System.Random _rng;

        /// The corridor's centre line: gentle bends, straight for the last 30 m into the arena.
        static float Cx(float z) => _lv.Bend * Mathf.Sin(z / _lv.BendLength) * Mathf.Clamp01((-z - 30f) / 30f);

        [MenuItem("EG/Build Highland Map")] public static void BuildHighland() => Build(Highland);
        [MenuItem("EG/Build Forest Map")] public static void BuildForest() => Build(Forest);
        [MenuItem("EG/Build Desert Map")] public static void BuildDesert() => Build(Desert);
        [MenuItem("EG/Build Tundra Map")] public static void BuildTundra() => Build(Tundra);
        [MenuItem("EG/Build Volcano Map")] public static void BuildVolcano() => Build(Volcano);
        /// Batchmode: -executeMethod EG.EditorTools.LevelMap.BuildAll
        public static void BuildAll() { foreach (var lv in new[] { Highland, Forest, Desert, Tundra, Volcano }) Build(lv); }

        static void Build(Level lv)
        {
            _lv = lv;
            string scenePath = $"Assets/_Project/Scenes/Biome_{lv.Name}.unity", mapPath = $"Assets/_Project/Data/Maps/{lv.Name}.asset", lower = lv.Name.ToLowerInvariant();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            _rng = new System.Random(lv.Seed);
            _ground = new GameObject("Ground").transform;
            _decor = new GameObject("Decor").transform;
            _markers = new GameObject("Markers").transform;

            var boundary = Boundary();
            var edge = Mark("Boundary", MarkerKind.Boundary, 0f, 0f);
            foreach (var p in boundary) Point(edge.transform, p);

            var path = Mark("MainPath", MarkerKind.MainPath, 0f, 0f);
            var waypoints = new List<MapMarker>();
            for (float z = Start + 4f; z <= -26f; z += 12f) { Point(path.transform, new Vector2(Cx(z), z)); waypoints.Add(Mark("Waypoint", MarkerKind.Waypoint, Cx(z), z)); }
            Point(path.transform, new Vector2(0f, -12f));
            waypoints.Add(Mark("Waypoint", MarkerKind.Waypoint, 0f, -12f));
            waypoints.Add(Mark("Waypoint", MarkerKind.Waypoint, 0f, 0f));
            for (int i = 0; i + 1 < waypoints.Count; i++) waypoints[i].Links = new[] { waypoints[i + 1] };

            Mark("Spawn0", MarkerKind.Spawn, Cx(-194f) - 1f, -194f); Mark("Spawn1", MarkerKind.Spawn, Cx(-194f) + 1f, -194f);
            Mark("Arena", MarkerKind.Arena, 0f, 0f).Radius = 11f;
            Mark("Gate", MarkerKind.Gate, 0f, -12f);
            var altar = new Vector2(lv.MarketX, -27f);
            Mark("Altar", MarkerKind.Altar, altar.x, altar.y).Shop = Load<ShopAsset>($"Assets/_Project/Data/Shops/shop.{lower}.asset");
            Market(altar);
            foreach (var (z, group) in lv.Encounters)
            {
                var zone = Mark("Encounter", MarkerKind.Zone, Cx(z), z);
                zone.Zone = ZoneKind.Encounter; zone.Radius = 8f;
                zone.Enemies = System.Array.ConvertAll(group, n => Load<EnemyAsset>($"Assets/_Project/Data/Enemies/{lv.Name}_{n}.asset"));
            }

            var rock = Load<PropAsset>($"Assets/_Project/Data/Props/{lv.Name}_Rock.asset");
            var tree = Load<PropAsset>($"Assets/_Project/Data/Props/{lv.Name}_Tree.asset");
            var chest = Load<ChestAsset>($"Assets/_Project/Data/Chests/{lv.Name}_Chest.asset");
            foreach (var (z0, side) in lv.Pockets)
            {
                float edgeX = Cx(z0) + side * lv.Half;
                // The mouth: ruined walls either side of a gap a breakable rock fills (SPEC-v2 §13.1).
                foreach (int dir in new[] { -1, 1 })
                {
                    float zc = z0 + dir * (GapHalf + (PocketHalf - GapHalf) / 2f);
                    var wall = Piece(lv.MouthWall, edgeX, zc, 90f, lv.MouthScale);
                    Obstacle(wall, new Vector3(edgeX, 0.5f, zc), PocketHalf - GapHalf, horizontalAlongZ: true);
                }
                Mark("PocketRock", MarkerKind.Prop, edgeX, z0).Prop = rock;
                Mark("PocketChest", MarkerKind.Chest, edgeX + side * 7.5f, z0).Chest = chest;
                var mouth = Mark("Waypoint", MarkerKind.Waypoint, edgeX - side * 2f, z0);
                var inner = Mark("Waypoint", MarkerKind.Waypoint, edgeX + side * 6f, z0);
                mouth.Links = new[] { inner, Nearest(waypoints, new Vector2(edgeX - side * 2f, z0)) };
                Piece(lv.PocketBack[_rng.NextDouble() < 0.5 ? 0 : 1], edgeX + side * (PocketDepth + 1.8f), z0 + 2f, 90f * side);   // the pocket's back
                Piece(lv.PocketSide, edgeX + side * 10f, z0 - PocketHalf - 1.6f, side > 0 ? 0f : 180f);
            }
            Mark("AltarChest", MarkerKind.Chest, lv.AltarChest.x, lv.AltarChest.y).Chest = chest;   // one on the way, behind the altar plaza's cover

            // Cover inside the corridor (stones that stop shots) and breakables.
            foreach (var (z, side) in lv.Cover)
            {
                string piece = lv.CoverPieces[_rng.Next(3)];
                var stone = Piece(piece, Cx(z) + side * 7.5f, z, (float)_rng.NextDouble() * 50f - 25f);
                Obstacle(stone, new Vector3(Cx(z) + side * 7.5f, 2f, z), 0f, horizontalAlongZ: false, radius: lv.CoverRadius);
            }
            foreach (var (z, side) in lv.Trees) Mark("Tree", MarkerKind.Prop, Cx(z) + side * (lv.Half - 3.5f), z).Prop = tree;
            foreach (var (x, z) in lv.Rocks) Mark("Rock", MarkerKind.Prop, Cx(z) + x, z).Prop = rock;

            Surroundings();
            if (lv.LowKinds != null) DetailLayers(boundary);   // T57, T62: a kit with its detail layer
            Ground(boundary);   // last: its colours know where the decor stands

            Directory.CreateDirectory(Path.GetDirectoryName(scenePath));
            EditorSceneManager.SaveScene(scene, scenePath);

            var map = AssetDatabase.LoadAssetAtPath<MapAsset>(mapPath);
            if (map == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(mapPath));
                map = ScriptableObject.CreateInstance<MapAsset>();
                AssetDatabase.CreateAsset(map, mapPath);
            }
            var errors = MapBaker.Bake(map, scene.GetRootGameObjects());
            int tier = lv.Id - 1101;   // biome order (SPEC-v2 §6.2): each one ×1.25 HP, ×1.08 damage over the one before
            map.HpScale = Mathf.Pow(1.25f, tier); map.DamageScale = Mathf.Pow(1.08f, tier);
            map.Id = lv.Id; map.Key = $"map.{lower}"; map.Scene = $"Biome_{lv.Name}"; map.Biome = BiomeImport.Biome(lv.Name);
            if (lv.Boss != null) map.Boss = Load<BossAsset>(lv.Boss);
            EditorUtility.SetDirty(map);
            var registry = AssetDatabase.LoadAssetAtPath<ContentRegistry>("Assets/_Project/Resources/ContentRegistry.asset");
            if (!registry.Maps.Contains(map)) { registry.Maps.Add(map); EditorUtility.SetDirty(registry); }
            AssetDatabase.SaveAssets();
            foreach (var e in errors) Debug.LogError($"EG_MAP {lv.Name}: {e}");
            Debug.Log($"EG_MAP {lv.Name}: {map.Boundary.Length} boundary points, {map.Circles.Length} rocks, {map.Walls.Length} walls, {map.Zones.Length} zones, " +
                      $"{map.Props.Length} props, {map.Chests.Length} chests, {map.Waypoints.Length} waypoints, errors={errors.Count}");
            if (errors.Count > 0 && Application.isBatchMode) EditorApplication.Exit(1);
        }

        /// The walkable outline: the corridor's two edges (with the pockets cut into them) and the arena's far side.
        static List<Vector2> Boundary()
        {
            // Walked in rising z; a pocket on this side is cut in as four corners: out, along, and back to the edge.
            List<Vector2> Edge(int side)
            {
                var pts = new List<Vector2>();
                var cut = new HashSet<float>();
                for (float z = Start; z <= End + 0.01f; z += 4f)
                {
                    var pocket = System.Array.Find(_lv.Pockets, p => p.side == side && z > p.z - PocketHalf - 0.01f && z < p.z + PocketHalf + 0.01f);
                    if (pocket.side == 0) { pts.Add(new Vector2(Cx(z) + side * _lv.Half, z)); continue; }
                    if (!cut.Add(pocket.z)) continue;
                    float edgeX = Cx(pocket.z) + side * _lv.Half, outer = edgeX + side * PocketDepth;   // the mouth walls stand on edgeX
                    pts.Add(new Vector2(edgeX, pocket.z - PocketHalf)); pts.Add(new Vector2(outer, pocket.z - PocketHalf));
                    pts.Add(new Vector2(outer, pocket.z + PocketHalf)); pts.Add(new Vector2(edgeX, pocket.z + PocketHalf));
                }
                return pts;
            }
            var left = Edge(-1); var right = Edge(1);
            var outline = new List<Vector2>(left);
            for (int k = 0; k <= 22; k++)   // round the arena's far side, 13.5 m out
            {
                float a = (200f - k * 220f / 22f) * Mathf.Deg2Rad;
                outline.Add(new Vector2(Mathf.Cos(a) * 13.5f, Mathf.Sin(a) * 13.5f));
            }
            right.Reverse();
            outline.AddRange(right);
            return outline;
        }

        /// T55: one mesh with EG/Ground where the biome has its ground photos (BiomeImport.Ground), else the kit's tiles.
        static void Ground(List<Vector2> boundary)
        {
            var material = BiomeImport.Ground(_lv.Name);
            if (material != null) { OnePieceGround(material, boundary); return; }
            var tile = Kit($"Ground_{_lv.Ground}"); var flat = Kit($"Ground_{_lv.Ground}_Flat");
            for (int i = -_lv.GroundTiles; i <= _lv.GroundTiles; i++)
                for (int j = -18; j <= 2; j++)
                {
                    float x = i * 12f, z = j * 12f;
                    bool nearArena = Mathf.Abs(x) <= 12f && Mathf.Abs(z) <= 12f;   // flat, just under the arena floor
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(nearArena ? flat : tile, _ground);
                    go.transform.SetPositionAndRotation(new Vector3(x, nearArena ? -0.05f : 0f, z), Quaternion.Euler(0f, (i * 7 + j * 3 + 400) % 4 * 90f, 0f));
                }
        }

        /// T55 (SPEC-v3 §9.1): one mesh under the corridor and all the camera can see round it (the view stops at the
        /// boundary's box, CameraRig.Focus; 8 m more), a vertex a metre: no tile, no seam. Its colours are EG/Ground's masks:
        /// red the stone path (the main path, and the way to the market's counter), green the walkable edge and beyond it,
        /// blue bare earth under the decor, the props and the chests. Flat where players walk, a little lower under the
        /// arena's floor; no collider: the server's walls are the map's.
        static void OnePieceGround(Material material, List<Vector2> boundary)
        {
            const float Margin = 8f, PathHalf = 1.4f, PathSoft = 1.2f, ArenaFloor = 13f;   // the arena's carved floor ends at 11.7 m
            float minX = Mathf.Floor(boundary.Min(p => p.x) - Margin), maxX = Mathf.Ceil(boundary.Max(p => p.x) + Margin);
            float minZ = Mathf.Floor(boundary.Min(p => p.y) - Margin), maxZ = Mathf.Ceil(boundary.Max(p => p.y) + Margin);
            int nx = (int)(maxX - minX) + 1, nz = (int)(maxZ - minZ) + 1;

            var path = new List<Vector2>();
            for (float z = Start; z <= -12f; z += 1f) path.Add(new Vector2(Cx(z), z));
            var spur = (a: new Vector2(Cx(-27f), -27f), b: new Vector2(_lv.MarketX, -27f));
            var edge = boundary.Select(p => new System.Numerics.Vector2(p.x, p.y)).ToArray();
            var spots = new List<(Vector2 at, float r)>();
            foreach (Transform piece in _decor)
            {
                var rs = piece.GetComponentsInChildren<Renderer>();
                if (rs.Length == 0) continue;
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                spots.Add((new Vector2(b.center.x, b.center.z), Mathf.Max(b.extents.x, b.extents.z)));
            }
            foreach (var m in _markers.GetComponentsInChildren<MapMarker>())
                if (m.Kind is MarkerKind.Prop or MarkerKind.Chest) spots.Add((new Vector2(m.transform.position.x, m.transform.position.z), m.Kind == MarkerKind.Chest ? 0.9f : 1.3f));

            var vertices = new Vector3[nx * nz];
            var colours = new Color[nx * nz];
            for (int iz = 0; iz < nz; iz++)
                for (int ix = 0; ix < nx; ix++)
                {
                    var p = new Vector2(minX + ix, minZ + iz);
                    float fromArena = p.magnitude;
                    float y = fromArena < ArenaFloor ? -0.05f : fromArena < ArenaFloor + 1f ? -0.05f * (ArenaFloor + 1f - fromArena) : 0f;
                    vertices[iz * nx + ix] = new Vector3(p.x, y, p.y);
                    float toPath = Segment(spur.a, spur.b, p);
                    for (int k = 0; k + 1 < path.Count; k++) toPath = Mathf.Min(toPath, Segment(path[k], path[k + 1], p));
                    float toEdge = float.MaxValue;
                    for (int k = 0; k < boundary.Count; k++) toEdge = Mathf.Min(toEdge, Segment(boundary[k], boundary[(k + 1) % boundary.Count], p));
                    bool inside = Geo.InsidePolygon(edge, new System.Numerics.Vector2(p.x, p.y));
                    float bare = 0f;
                    foreach (var (at, r) in spots) bare = Mathf.Max(bare, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(r * 0.8f, r * 1.5f + 0.6f, Vector2.Distance(at, p))));
                    colours[iz * nx + ix] = new Color(1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(PathHalf, PathHalf + PathSoft, toPath)),
                                                      Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-1.5f, 1f, inside ? -toEdge : toEdge)), bare, 1f);
                }
            var triangles = new int[(nx - 1) * (nz - 1) * 6];
            for (int iz = 0, t = 0; iz + 1 < nz; iz++)
                for (int ix = 0; ix + 1 < nx; ix++, t += 6)
                {
                    int v = iz * nx + ix;   // up-facing: (x, z), (x, z + 1), (x + 1, z) and (x + 1, z), (x, z + 1), (x + 1, z + 1)
                    (triangles[t], triangles[t + 1], triangles[t + 2], triangles[t + 3], triangles[t + 4], triangles[t + 5]) = (v, v + nx, v + 1, v + 1, v + nx, v + nx + 1);
                }

            string assetPath = $"Assets/_Project/Art/Biomes/{_lv.Name}/GroundMesh.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);   // the same asset filled again: the scene keeps its reference
            if (mesh == null) { mesh = new Mesh(); AssetDatabase.CreateAsset(mesh, assetPath); }
            mesh.Clear();
            mesh.name = $"Ground_{_lv.Name}";
            mesh.indexFormat = vertices.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.vertices = vertices;
            mesh.colors = colours;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);

            var go = new GameObject("Terrain", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(_ground, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // flat: it only receives
        }

        static float Segment(Vector2 a, Vector2 b, Vector2 p)
        {
            var ab = b - a;
            float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector2.Distance(a + ab * t, p);
        }

        /// T57, T62 (SPEC-v3 §9.1, AC-V2, AC-V3): the detail layers, from a random stream of their own (the rest of the level
        /// keeps its layout). Low ornaments (the Highland's grass, flowers, gravel; the Forest's ferns and mushroom patches; under
        /// 0.4 m) go under their own root "Detail": no collision, no
        /// fade (Occluder.ApplyToDecor only looks under "Decor"), no shadow, off the path's middle, in patches. Mid decor stands
        /// near the corridor's edges with the server's collision (Collide), clear of the path, the fights, the pockets, the
        /// market, the chests, the props and every route. The edges are closed beyond the walkable area by the level's edge pieces
        /// (cliffs, tree lines) laid along them and by trees, every 4.5 m; one that would reach into the walkable area gives way
        /// to a tree.
        static void DetailLayers(List<Vector2> boundary)
        {
            var rng = new System.Random(_lv.Seed * 7 + 57);
            var edge = boundary.Select(p => new System.Numerics.Vector2(p.x, p.y)).ToArray();
            bool Inside(Vector2 p) => Geo.InsidePolygon(edge, new System.Numerics.Vector2(p.x, p.y));
            float ToEdge(Vector2 p) { float d = float.MaxValue; for (int k = 0; k < boundary.Count; k++) d = Mathf.Min(d, Segment(boundary[k], boundary[(k + 1) % boundary.Count], p)); return d; }
            float ToPath(Vector2 p) { float d = float.MaxValue; for (float z = Start; z < -12f; z += 2f) d = Mathf.Min(d, Segment(new Vector2(Cx(z), z), new Vector2(Cx(z + 2f), z + 2f), p)); return d; }
            Vector2 Flat(Vector3 v) => new(v.x, v.z);
            // The map's own main path (a point every 12 m): on the Forest's sharper bends it strays from Cx by half a metre.
            var main = _markers.GetComponentsInChildren<MapMarker>().First(m => m.Kind == MarkerKind.MainPath).transform.Cast<Transform>().Select(t => Flat(t.position)).ToList();
            float ToMain(Vector2 p) { float d = float.MaxValue; for (int k = 0; k + 1 < main.Count; k++) d = Mathf.Min(d, Segment(main[k], main[k + 1], p)); return d; }

            // What already stands, and what must stay free: the decor, the markers' places, the routes between waypoints.
            var taken = new List<(Vector2 at, float r)>();
            foreach (Transform piece in _decor) { var b = Footprint(piece.gameObject); taken.Add((Flat(b.center), Mathf.Max(b.extents.x, b.extents.z))); }
            var markers = _markers.GetComponentsInChildren<MapMarker>();
            foreach (var m in markers)
                if (m.Kind is MarkerKind.Prop or MarkerKind.Chest or MarkerKind.Spawn) taken.Add((Flat(m.transform.position), m.Kind == MarkerKind.Spawn ? 6f : 1.5f));
            var zones = markers.Where(m => m.Kind == MarkerKind.Zone).Select(m => (at: Flat(m.transform.position), r: m.Radius)).ToList();
            var routes = new List<(Vector2 a, Vector2 b)>();
            foreach (var m in markers)
                if (m.Kind == MarkerKind.Waypoint && m.Links != null) foreach (var l in m.Links) routes.Add((Flat(m.transform.position), Flat(l.transform.position)));
            var altar = new Vector2(_lv.MarketX, -27f);

            // Mid decor, near the edges.
            foreach (int side in new[] { -1, 1 })
                for (float z = Start + 12f; z <= -38f; z += 6.5f + (float)rng.NextDouble() * 3f)
                {
                    string kind = _lv.MidKinds[rng.Next(_lv.MidKinds.Length)];
                    var p = new Vector2(Cx(z) + side * (_lv.Half - 2.2f - (float)rng.NextDouble() * 3f), z);
                    float yaw = System.Array.IndexOf(_lv.Facing, kind) >= 0 ? (float)rng.NextDouble() * 50f - 25f : (float)rng.NextDouble() * 360f;
                    if (!Inside(p) || ToEdge(p) < 1.8f || ToPath(p) < 7f || Vector2.Distance(p, altar) < 9f) continue;
                    if (System.Array.Exists(_lv.Pockets, k => k.side == side && Mathf.Abs(z - k.z) < PocketHalf + 4f)) continue;   // a pocket's mouth
                    if (zones.Exists(q => Vector2.Distance(q.at, p) < q.r + 1.5f)) continue;   // a fight
                    if (taken.Exists(t => Vector2.Distance(t.at, p) < t.r + 2.5f)) continue;
                    if (routes.Exists(r => Segment(r.a, r.b, p) < 3f)) continue;
                    var piece = Piece(kind, p.x, p.y, yaw);
                    Collide(piece);
                    var f = Footprint(piece);
                    taken.Add((Flat(f.center), Mathf.Max(f.extents.x, f.extents.z)));
                }

            // The edges, closed beyond the walkable area: cliffs along them, trees between (not round the arena's far side).
            for (int k = 0; k < boundary.Count; k++)
            {
                Vector2 a = boundary[k], b = boundary[(k + 1) % boundary.Count];
                if (a.y > -18f && b.y > -18f) continue;
                var along = (b - a).normalized;
                var outward = new Vector2(along.y, -along.x);
                if (Inside((a + b) * 0.5f + outward * 0.5f)) outward = -outward;
                float length = Vector2.Distance(a, b);
                for (float s = 2f; s < length; s += 4.5f)
                {
                    var q = a + along * s;
                    bool cliff = rng.NextDouble() < 0.6;
                    string kind = cliff ? _lv.EdgeKinds[rng.NextDouble() < 0.5 ? 0 : 1] : "Tree";
                    float yaw = cliff ? Mathf.Atan2(-along.y, along.x) * Mathf.Rad2Deg + (rng.NextDouble() < 0.5 ? 0f : 180f) : (float)rng.NextDouble() * 360f;
                    var p = q + outward * (cliff ? _lv.EdgeOut : 1.8f);
                    if (taken.Exists(t => Vector2.Distance(t.at, p) < 1.8f) || Inside(p)) continue;   // T62: a pocket's inner corner turns "outward" in
                    var piece = Piece(kind, p.x, p.y, yaw);
                    if (cliff && Intrudes(piece, Inside, ToEdge))
                    {
                        Object.DestroyImmediate(piece);
                        piece = Piece("Tree", p.x, p.y, (float)rng.NextDouble() * 360f);
                    }
                    var f = Footprint(piece);
                    taken.Add((Flat(f.center), Mathf.Min(f.extents.x, f.extents.z)));
                }
            }

            // Low ornaments, under their own root, in patches; fewer beyond the edge, none far out.
            var detail = new GameObject("Detail").transform;
            float minX = boundary.Min(v => v.x) - 6f, maxX = boundary.Max(v => v.x) + 6f, minZ = boundary.Min(v => v.y) - 6f, maxZ = boundary.Max(v => v.y) + 6f;
            const float Step = 2.6f;
            for (float z = minZ; z <= maxZ; z += Step)
                for (float x = minX; x <= maxX; x += Step)
                {
                    var p = new Vector2(x + ((float)rng.NextDouble() - 0.5f) * Step * 0.8f, z + ((float)rng.NextDouble() - 0.5f) * Step * 0.8f);
                    bool inside = Inside(p);
                    float keep = (inside ? 0.72f : 0.22f) * (0.45f + Mathf.PerlinNoise(p.x * 0.08f + 13f, p.y * 0.08f + 7f));
                    if (rng.NextDouble() > keep) continue;
                    if (p.magnitude < 13.5f || ToPath(p) < 2f || ToMain(p) < 1.8f || (!inside && ToEdge(p) > 6f)) continue;
                    if (taken.Exists(t => Vector2.Distance(t.at, p) < t.r * 0.8f + 0.3f)) continue;   // not inside a stone or a trunk
                    var piece = Piece(_lv.LowKinds[rng.Next(_lv.LowKinds.Length)], p.x, p.y, (float)rng.NextDouble() * 360f, 0.85f + (float)rng.NextDouble() * 0.25f);
                    piece.transform.SetParent(detail, true);
                    foreach (var r in piece.GetComponentsInChildren<MeshRenderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
        }

        /// A piece's extent on the ground, from its meshes (world, axis aligned).
        static Bounds Footprint(GameObject piece)
        {
            var rs = piece.GetComponentsInChildren<Renderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// Whether a piece's low part (where a character walks) reaches more than 0.3 m into the walkable area.
        static bool Intrudes(GameObject piece, System.Func<Vector2, bool> inside, System.Func<Vector2, float> toEdge)
        {
            foreach (var mf in piece.GetComponentsInChildren<MeshFilter>())
                foreach (var v in mf.sharedMesh.vertices)
                {
                    var w = mf.transform.TransformPoint(v);
                    if (w.y > 1.5f) continue;
                    var q = new Vector2(w.x, w.z);
                    if (inside(q) && toEdge(q) > 0.3f) return true;
                }
            return false;
        }

        /// The server's collision for a mid-decor piece, in its own frame (it turns with the piece; MapBaker reads it so): a
        /// capsule lying along its long side when it is long (a fence, a log, a lantern's arm, a banner), else one standing
        /// (a bush, a column) no taller than the piece.
        static void Collide(GameObject piece)
        {
            var toLocal = piece.transform.worldToLocalMatrix;
            Bounds b = default; bool first = true;
            foreach (var mf in piece.GetComponentsInChildren<MeshFilter>())
            {
                var m = toLocal * mf.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    var q = m.MultiplyPoint3x4(v);
                    if (first) { b = new Bounds(q, Vector3.zero); first = false; } else b.Encapsulate(q);
                }
            }
            var go = new GameObject("Collision");
            go.transform.SetParent(piece.transform, false);
            var c = go.AddComponent<CapsuleCollider>();
            float along = Mathf.Max(b.size.x, b.size.z), across = Mathf.Min(b.size.x, b.size.z);
            if (along > 1.6f * across)
            {
                c.direction = b.size.x >= b.size.z ? 0 : 2;
                c.radius = Mathf.Clamp(across * 0.5f, 0.25f, 0.6f);
                c.height = along;
                c.center = new Vector3(b.center.x, 0.5f, b.center.z);
            }
            else
            {
                c.direction = 1;
                c.radius = Mathf.Clamp(along * 0.5f * 0.85f, 0.25f, 0.9f);
                c.height = Mathf.Max(b.max.y, 2f * c.radius);
                c.center = new Vector3(b.center.x, c.height * 0.5f, b.center.z);
            }
            piece.AddComponent<MapMarker>().Kind = MarkerKind.Obstacle;
        }

        /// Dressing beyond the walkable edge, so the edge reads as land, not a wall.
        static void Surroundings()
        {
            var kinds = _lv.Surround;
            foreach (int side in new[] { -1, 1 })
                for (float z = Start - 4f; z <= -16f; z += 4.5f + (float)_rng.NextDouble() * 2f)
                {
                    var pocket = System.Array.Find(_lv.Pockets, p => p.side == side && Mathf.Abs(z - p.z) < PocketHalf + 2f);
                    float depth = pocket.side != 0 ? PocketDepth + 2f : 2f;
                    float x = Cx(z) + side * (_lv.Half + depth + (float)_rng.NextDouble() * 3.5f);
                    Piece(kinds[_rng.Next(kinds.Length)], x, z, (float)_rng.NextDouble() * 360f);
                    if (_rng.NextDouble() < 0.5) Piece(kinds[_rng.Next(kinds.Length)], x + side * (5f + (float)_rng.NextDouble() * 4f), z + 2f, (float)_rng.NextDouble() * 360f);
                }
            for (float x = -14f; x <= 14f; x += 5f) Piece(_lv.BackRow[_rng.NextDouble() < 0.5 ? 0 : 1], x, Start - 5f, (float)_rng.NextDouble() * 360f);   // the way back
            for (int k = 0; k < 14; k++)   // round the arena, behind its rim
            {
                float a = (-30f + k * 240f / 13f) * Mathf.Deg2Rad;
                float r = 17f + (float)_rng.NextDouble() * 4f;
                Piece(_lv.Ring[_rng.Next(4)], Mathf.Cos(a) * r, Mathf.Sin(a) * r + 2f, (float)_rng.NextDouble() * 360f);
            }
            foreach (var (piece, x, z, yaw) in _lv.Framing) Piece(piece, x, z, yaw);   // framing the altar plaza, beyond the edge
            var (name, cx, cz, cyaw) = _lv.ChestCover;                                  // hides the plaza's chest from the path
            Obstacle(Piece(name, cx, cz, cyaw), new Vector3(cx, 2f, cz), 0f, horizontalAlongZ: false, radius: _lv.CoverRadius);
        }

        /// The market house (T51, SPEC-v3 §8.1) where the altar was: no yaw, so its sign reads from the camera (T50), and its
        /// counter's front just north of the altar point, where players stand to buy. The server's collision covers what it
        /// stands on: capsules lying along x, side by side as deep as the house, their round ends inside it.
        static void Market(Vector2 altar)
        {
            float counter = Kit("Market").transform.Find("Counter").localPosition.z;
            var house = Piece("Market", altar.x, altar.y + 0.8f - counter, 0f);
            var rs = house.GetComponentsInChildren<Renderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            const int Rows = 4;
            float radius = b.size.z / (2f * Rows);
            for (int k = 0; k < Rows; k++)
            {
                var go = new GameObject("Collision");
                go.transform.SetParent(house.transform, false);
                go.transform.position = new Vector3(b.center.x, 0.5f, b.min.z + radius * (2 * k + 1));
                var c = go.AddComponent<CapsuleCollider>();
                (c.direction, c.radius, c.height) = (0, radius, b.size.x);
            }
            house.AddComponent<MapMarker>().Kind = MarkerKind.Obstacle;
        }

        static GameObject Kit(string name) => Resources.Load<GameObject>($"Biomes/{_lv.Name}/{name}");

        static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path);

        static GameObject Piece(string name, float x, float z, float yaw, float scale = 1f)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(Kit(name), _decor);
            go.transform.SetPositionAndRotation(new Vector3(x, 0f, z), Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = new Vector3(scale, 1f, scale);
            return go;
        }

        /// The collision the server plays: a capsule standing (radius) or lying along Z (`length` between its round ends).
        static void Obstacle(GameObject piece, Vector3 at, float length, bool horizontalAlongZ, float radius = WallRadius)
        {
            var go = new GameObject("Collision");
            go.transform.SetParent(piece.transform, true);
            go.transform.SetPositionAndRotation(at, Quaternion.identity);
            go.transform.localScale = new Vector3(1f / piece.transform.lossyScale.x, 1f, 1f / piece.transform.lossyScale.z);
            var c = go.AddComponent<CapsuleCollider>();
            c.radius = radius;
            c.direction = horizontalAlongZ ? 2 : 1;
            c.height = horizontalAlongZ ? length + 2f * radius : 4f;
            if (!horizontalAlongZ)   // no taller than the piece: an invisible cap above a short stone is not cover (AC-M3)
            {
                float top = 0f;
                foreach (var r in piece.GetComponentsInChildren<Renderer>()) top = Mathf.Max(top, r.bounds.max.y);
                if (top > 0f && top < 4f) { c.height = Mathf.Max(top, 2f * radius); c.center = new Vector3(0f, c.height * 0.5f - at.y, 0f); }
            }
            if (piece.GetComponent<MapMarker>() == null) piece.AddComponent<MapMarker>().Kind = MarkerKind.Obstacle;
        }

        static MapMarker Mark(string name, MarkerKind kind, float x, float z)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_markers, false);
            go.transform.position = new Vector3(x, 0f, z);
            var m = go.AddComponent<MapMarker>();
            m.Kind = kind;
            return m;
        }

        static void Point(Transform parent, Vector2 p)
        {
            var go = new GameObject("p");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(p.x, 0f, p.y);
        }

        static MapMarker Nearest(List<MapMarker> list, Vector2 p)
        {
            MapMarker best = null; float bestD = float.MaxValue;
            foreach (var m in list)
            {
                float d = Vector2.Distance(new Vector2(m.transform.position.x, m.transform.position.z), p);
                if (d < bestD) { best = m; bestD = d; }
            }
            return best;
        }
    }
}
