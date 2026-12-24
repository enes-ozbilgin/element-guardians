using System.Linq;
using EG.Data;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// Blender -> Unity pipeline contract: scale, pivot, forward axis, animation clips, triangle budget (SPEC AC-V3/V4).
    public class ArtImportTests
    {
        static readonly string[] Elements = { "Fire", "Water", "Earth", "Air" };

        [Test] public void MagePrefabsMatchTheContract([ValueSource(nameof(Elements))] string element)
        {
            var prefab = Resources.Load<GameObject>($"Mages/Mage_{element}");
            Assert.IsNotNull(prefab, "run ArtSource/blender/build_mages.py and EG/Run Project Setup");
            var rig = prefab.GetComponent<MageRig>();
            Assert.IsNotNull(rig);
            foreach (var (name, clip) in new[] { ("idle", rig.Idle), ("move", rig.Move), ("cast", rig.Cast), ("dash", rig.Dash), ("hit", rig.Hit), ("death", rig.Death) })
            {
                Assert.IsNotNull(clip, $"{name} clip");
                Assert.Greater(clip.length, 0.1f, name);
            }
            Assert.IsTrue(rig.Idle.isLooping && rig.Move.isLooping, "locomotion loops");
            Assert.IsFalse(rig.Death.isLooping, "death holds");

            var instance = Object.Instantiate(prefab);
            try
            {
                var bounds = new Bounds(instance.transform.position, Vector3.zero);
                int triangles = 0;
                foreach (var r in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    bounds.Encapsulate(r.bounds);
                    triangles += r.sharedMesh.triangles.Length / 3;
                }
                Assert.That(bounds.size.y, Is.InRange(1.85f, 2.3f), "height in metres");
                Assert.That(bounds.min.y, Is.InRange(-0.05f, 0.05f), "pivot at the feet");
                Assert.That(triangles, Is.InRange(3000, 8000), "triangle budget");
                Assert.IsNotNull(rig.CastPoint, "CastPoint empty exported");
                Assert.Greater(rig.CastPoint.position.z, 0.3f, "character faces +Z (cast point in front)");
                Assert.Less(Mathf.Abs(rig.CastPoint.position.x), 0.3f);
            }
            finally { Object.DestroyImmediate(instance); }
        }
    
        [Test] public void SlashMarkMatchesTheServerSector()
        {
            var mesh = EG.Client.WeaponViews.SlashSector(1.8f, 100f);
            float maxR = 0f, minA = 999f, maxA = -999f;
            foreach (var v in mesh.vertices)
            {
                Assert.AreEqual(0f, v.y, 1e-5f, "flat on the ground");
                float r = new Vector2(v.x, v.z).magnitude;
                maxR = Mathf.Max(maxR, r);
                float a = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
                minA = Mathf.Min(minA, a); maxA = Mathf.Max(maxA, a);
            }
            Assert.AreEqual(1.8f, maxR, 1e-4f, "reach");
            Assert.AreEqual(-50f, minA, 1e-3f, "left edge of the 100 degree arc");
            Assert.AreEqual(50f, maxA, 1e-3f, "right edge");
        }

        [Test] public void WeaponModelsFitTheMage()
        {
            var root = new GameObject("WeaponTest");
            try
            {
                var sword = EG.Client.WeaponViews.Sword(root.transform, Color.red);
                var b = sword.GetComponent<MeshFilter>().sharedMesh.bounds;
                Assert.That(b.size.y, Is.InRange(1.0f, 1.3f), "sword length (mage is ~2 m)");
                Assert.Less(b.size.x, 0.4f, "guard width");
                var book = EG.Client.WeaponViews.Book(root.transform, Color.red);
                Assert.That(book.GetComponent<MeshFilter>().sharedMesh.bounds.size.y, Is.InRange(0.2f, 0.4f));
                int tris = 0;
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>()) tris += mf.sharedMesh.triangles.Length / 3;
                Assert.Less(tris, 1500, "props stay cheap");
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// T113 (AC-BM10): the two bosses that walk on legs have them as parts of their own, Leg.L and Leg.R (the boss's left
        /// at +X: it faces -Z), each turning at its hip: the pivot at the leg's top, its foot on the ground, nothing of it
        /// above the hip; the body no longer holds them.
        [TestCase("FrostGiant"), TestCase("MagmaTitan")]
        public void TheWalkingGiantsLegsArePartsOfTheirOwnThatTurnAtTheHip(string boss)
        {
            var model = Resources.Load<GameObject>($"Bosses/{boss}");
            Assert.IsNotNull(model, boss);
            var root = model.transform;
            foreach (var (name, side) in new[] { ("Leg.L", 1f), ("Leg.R", -1f) })
            {
                var leg = root.GetComponentsInChildren<Transform>().SingleOrDefault(t => t.name == name);
                Assert.IsNotNull(leg, $"{boss}: {name}");
                var mesh = leg.GetComponent<MeshFilter>()?.sharedMesh;
                Assert.IsNotNull(mesh, $"{boss}: {name} has a mesh");
                Assert.Less(Quaternion.Angle(Quaternion.identity, leg.localRotation), 0.01f, $"{boss}: {name} turns about the body's own axes");
                var hip = root.InverseTransformPoint(leg.position);
                Assert.AreEqual(side, Mathf.Sign(hip.x), $"{boss}: {name} on the boss's {(side > 0 ? "left" : "right")}");
                Assert.Greater(hip.y, 0.6f, $"{boss}: {name} turns at the hip");
                var ys = mesh.vertices.Select(v => root.InverseTransformPoint(leg.TransformPoint(v)).y).ToList();
                Assert.Less(ys.Min(), 0.1f, $"{boss}: {name}'s foot on the ground");
                Assert.LessOrEqual(ys.Max(), hip.y + 0.25f, $"{boss}: nothing of {name} above its hip");
                var body = leg.parent.GetComponent<MeshFilter>().sharedMesh;
                int held = body.vertices.Select(v => root.InverseTransformPoint(leg.parent.TransformPoint(v)))
                    .Count(p => Mathf.Abs(p.x - hip.x) < 0.3f && p.y > 0.3f && p.y < hip.y - 0.35f);
                Assert.AreEqual(0, held, $"{boss}: the body holds none of {name}");
            }
        }
}

    /// T15: the counters' ground marks are built from the same rule the server hits with (SPEC-v2 §4.3).
    public class CounterMarkTests
    {
        static readonly EG.Core.EmitterDef Quake = new() { Pattern = EG.Core.PatternKind.Shove, Radius = 3.5f, Damage = 15, Push = 6, Duration = 0.35f };
        static readonly EG.Core.EmitterDef Pull = new() { Pattern = EG.Core.PatternKind.Shove, MinRange = 6, Push = -5, Duration = 0.4f };

        static float EdgeRadius(EG.Core.EmitterDef em)
        {
            var go = EG.Client.CounterMarks.Shove(null, em, Vector3.zero, 1.6f, 11f, 0f, 0f, 1f, Color.red);
            try { return go.transform.Find("BandEdge").localScale.x; }
            finally { Object.DestroyImmediate(go); }
        }

        /// Is a player standing `d` m from the boss centre hit by `em`?
        static bool Hit(EG.Core.EmitterDef em, float d)
        {
            var c = TestContent.Build();
            c.Add(new EG.Core.BossAttackDef { Id = 1099, Key = "t", Telegraph = 0.6f, Active = 0.5f, Recovery = 0.5f, Emitters = new[] { em } });
            var sim = TestContent.Sim(content: c);
            sim.Players[0].Pos = sim.Boss.Pos + new System.Numerics.Vector2(0f, -d);
            sim.Players[1].Pos = new System.Numerics.Vector2(-9f, -5f);
            var start = sim.Players[0].Pos;
            sim.StartAttack(1099);
            while (sim.Boss.Current != null) sim.Step();
            return sim.Players[0].Pos != start;
        }

        [Test] public void QuakeMarkEdgeIsWhereThePushStops()
        {
            float r = EdgeRadius(Quake);
            Assert.AreEqual(1.6f + 3.5f, r, 1e-4f);
            Assert.IsTrue(Hit(Quake, r - 0.05f)); Assert.IsFalse(Hit(Quake, r + 0.05f));
        }

        [Test] public void VortexMarkEdgeIsWhereThePullStarts()
        {
            float r = EdgeRadius(Pull);
            Assert.AreEqual(1.6f + 6f, r, 1e-4f);
            Assert.IsTrue(Hit(Pull, r + 0.05f)); Assert.IsFalse(Hit(Pull, r - 0.05f));
        }
    }

    /// T33/T37: each biome's kit (SPEC-v2 §6.2) as Unity sees it after ArtSource/blender/build_<biome>.py and EG/Run Project Setup.
    [TestFixture("Highland")]
    [TestFixture("Forest")]
    [TestFixture("Desert")]
    [TestFixture("Tundra")]
    [TestFixture("Volcano")]
    public class BiomeKitTests
    {
        readonly string _biome;
        readonly string[] _pieces, _carved;   // every piece; those with runes carved on the camera side
        readonly string _tall, _ground;       // a piece over 4 m (placed with a yaw); the 12 m ground tile

        public BiomeKitTests(string biome)
        {
            _biome = biome;
            (_pieces, _carved, _tall, _ground) = biome switch
            {
                "Highland" => (new[] { "Monolith_A", "Monolith_B", "Monolith_C", "Steps_A", "Steps_B", "RuinWall", "RuinArch", "Rock", "Rock_Broken",
                                       "Tree", "Tree_Broken", "Chest", "Ground_Meadow", "Npc_Brute", "Npc_Seer", "Npc_Ram", "Market",
                                       "GrassClump_A", "GrassClump_B", "GrassClump_C", "Flowers", "Gravel", "Bush", "BrokenColumn",   // T56: the detail layer (T89: no log)
                                       "Fence", "Lantern", "Banner", "Cliff_A", "Cliff_B" },
                               new[] { "Monolith_A", "Monolith_B", "Monolith_C", "Rock", "Chest", "Market" }, "Monolith_B", "Ground_Meadow"),
                "Forest" => (new[] { "RootStone_A", "RootStone_B", "RootStone_C", "RuinPillar", "RuinWall", "Mushrooms_A", "Mushrooms_B", "AncientTree",
                                     "Rock", "Rock_Broken", "Tree", "Tree_Broken", "Chest", "Ground_Forest", "Npc_Brute", "Npc_Seer", "Npc_Ram", "Market",
                                     "Fern", "MushroomPatch_A", "MushroomPatch_B", "IvyCurtain", "RootArch", "BrokenStatue",   // T61: the detail layer (T89: no log)
                                     "Lantern", "StonePile", "TreeLine_A", "TreeLine_B" },
                             new[] { "RootStone_A", "RootStone_B", "RootStone_C", "Rock", "Chest", "Market" }, "RootStone_B", "Ground_Forest"),
                "Desert" => (new[] { "Obelisk_A", "Obelisk_B", "Statue", "TempleColumn", "RuinWall", "SunDisc", "Dune",
                                     "Rock", "Rock_Broken", "Tree", "Tree_Broken", "Chest", "Ground_Desert", "Npc_Brute", "Npc_Seer", "Npc_Ram", "Market",
                                     "DryShrub", "Cactus", "Bones", "Pots", "BrokenWall", "AwningPost", "SandPile", "Sundial", "BorderDune_A", "BorderDune_B" },   // T63
                             new[] { "Obelisk_A", "Obelisk_B", "Statue", "Rock", "Chest", "Market" }, "Obelisk_B", "Ground_Desert"),
                "Tundra" => (new[] { "FrostStone_A", "FrostStone_B", "FrostStone_C", "RuinWall", "Crystals_A", "Crystals_B", "FrozenPond", "SnowDrift",
                                     "Rock", "Rock_Broken", "Tree", "Tree_Broken", "Chest", "Ground_Tundra", "Npc_Brute", "Npc_Seer", "Npc_Ram", "Market",
                                     "SnowPile_A", "SnowPile_B", "FrozenShrub", "CrystalCluster", "IcicleRock", "RuinedTent", "RunePole", "LogPile",   // T65
                                     "Glacier_A", "Glacier_B" },
                             new[] { "FrostStone_A", "FrostStone_B", "FrostStone_C", "Rock", "Chest", "Market" }, "FrostStone_B", "Ground_Tundra"),
                _ => (new[] { "Basalt_A", "Basalt_B", "Basalt_C", "RuinWall", "LavaCrack", "Vent", "AshMound",
                              "Rock", "Rock_Broken", "Tree", "Tree_Broken", "Chest", "Ground_Volcano", "Npc_Brute", "Npc_Seer", "Npc_Ram", "Market",
                              "EmberCrack", "AshPile", "LavaCrust", "ObsidianSpike", "BurntLog", "ChainedPillar", "SmokeStack", "BonePile",   // T67
                              "BasaltWall_A", "BasaltWall_B", "Cinders" },   // T68
                      new[] { "Basalt_A", "Basalt_B", "Basalt_C", "Rock", "Chest", "Market" }, "Basalt_B", "Ground_Volcano"),
            };
        }

        GameObject Piece(string name)
        {
            var go = Resources.Load<GameObject>($"Biomes/{_biome}/{name}");
            Assert.IsNotNull(go, $"{name}: run ArtSource/blender/build_{(name == "Market" ? "market" : _biome.ToLowerInvariant())}.py, then EG/Run Project Setup");
            return go;
        }

        static Bounds BoundsOf(GameObject go)
        {
            var rs = go.GetComponentsInChildren<MeshRenderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }


        [Test] public void EveryPieceIsThereWithTheBiomesMaterials()
        {
            foreach (var name in _pieces)
                foreach (var r in Piece(name).GetComponentsInChildren<MeshRenderer>())
                    foreach (var m in r.sharedMaterials)
                    {
                        Assert.IsNotNull(m, name);
                        StringAssert.StartsWith($"M_{_biome}_", m.name, name);
                        // T65, T67: clear ice and lava are EG/Surface (IceSurfaceTests, LavaSurfaceTests), lit and faded the same way
                        bool surface = m.name == $"M_{_biome}_Ice" || m.name == $"M_{_biome}_Lava";
                        Assert.AreEqual(surface ? "EG/Surface" : "EG/Stylized", m.shader.name, $"{name}: {m.name} lights like the rest of the game");
                        Assert.IsTrue(m.HasProperty("_Fade"), $"{name}: {m.name} fades in front of a character");
                    }
            Assert.IsNotNull(Piece("Chest").transform.Find("Lid"), "the lid is its own part, so it can open (T33b)");
        }

        [Test] public void NoPieceIsAnAxisAlignedBox()   // AC-V9
        {
            foreach (var name in _pieces)
                foreach (var f in Piece(name).GetComponentsInChildren<MeshFilter>())
                    Assert.IsFalse(EG.EditorTools.MapBaker.IsBoxy(f.sharedMesh), $"{name}/{f.name}");
        }

        /// AC-V10 as AC-RK7 says (T95; was RuneGlowStaysClearOfTheBossMagenta): danger is the signature, not a colour; the
        /// kit's runes glow and no piece carries the signature.
        [Test] public void RunesGlowWithoutTheDangerSignature()
        {
            int glowing = 0;
            foreach (var name in _pieces)
            {
                Assert.IsEmpty(Piece(name).GetComponentsInChildren<EG.Client.DangerEdge>(true), name);
                foreach (var r in Piece(name).GetComponentsInChildren<MeshRenderer>())
                    foreach (var m in r.sharedMaterials)
                        if (m.GetColor("_EmissionColor").maxColorComponent > 0.01f) glowing++;
            }
            Assert.Greater(glowing, 0, "the kit carries the biome's runes");
        }

        [Test] public void PiecesFitTheirGameplaySizes()
        {
            var rock = BoundsOf(Piece("Rock"));
            Assert.That(Mathf.Max(rock.extents.x, rock.extents.z), Is.InRange(0.7f, 0.95f), "a breakable rock's footprint matches its 0.8 m prop radius");
            Assert.That(BoundsOf(Piece("Chest")).size.y, Is.InRange(0.5f, 1f), "waist high to a 2 m mage");
            Assert.That(BoundsOf(Piece("Npc_Brute")).size.y, Is.InRange(1.4f, 2f));
            Assert.That(BoundsOf(Piece("Npc_Seer")).size.y, Is.InRange(1.7f, 2.4f));
            Assert.That(BoundsOf(Piece("Npc_Ram")).size.y, Is.InRange(0.7f, 1.2f));
            var placed = Object.Instantiate(Piece(_tall), Vector3.zero, Quaternion.Euler(0f, 90f, 0f));   // as a map or a view places it
            try { Assert.Greater(BoundsOf(placed).size.y, 4f, "still standing when placed with a yaw"); }
            finally { Object.DestroyImmediate(placed); }
            var ground = BoundsOf(Piece(_ground));
            Assert.AreEqual(12f, ground.size.x, 0.01f); Assert.AreEqual(12f, ground.size.z, 0.01f);
            Assert.Less(ground.max.y, 0.2f, "the ground stays at the combat plane");
        }

        /// The carved runes are on the side the game camera sees (-Z when placed with no yaw), like the mages' faces.
        [Test] public void RunesFaceTheCamera()
        {
            foreach (var name in _carved)
            {
                var r = Piece(name).GetComponent<MeshRenderer>();
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                int sub = System.Array.FindIndex(r.sharedMaterials, m => m.name == $"M_{_biome}_Rune");
                Assert.GreaterOrEqual(sub, 0, $"{name} has runes");
                var v = mesh.vertices; float z = 0f; int n = 0;
                foreach (int i in mesh.GetTriangles(sub)) { z += v[i].z; n++; }
                Assert.Less(z / n, mesh.bounds.center.z, name);
            }
        }

        [Test] public void TheBiomesNpcsUseTheKitModels()
        {
            var npcs = ContentRegistry.Load().Enemies.FindAll(e => e.Def.Key.StartsWith($"npc.{_biome.ToLowerInvariant()}_"));
            CollectionAssert.AreEquivalent(new[] { EG.Core.Archetype.Melee, EG.Core.Archetype.Ranged, EG.Core.Archetype.Charger, EG.Core.Archetype.Melee }, npcs.ConvertAll(e => e.Def.Archetype));   // + the elite, a Brute (T47)
            foreach (var e in npcs) StringAssert.StartsWith("Npc_", e.Model != null ? e.Model.name : "", e.Def.Key);
            foreach (var e in npcs) Assert.AreEqual($"Biomes/{_biome}", UnityEditor.AssetDatabase.GetAssetPath(e.Model).Replace("Assets/_Project/Resources/", "").Replace($"/{e.Model.name}.prefab", ""), e.Def.Key);
        }

        // ---------- T50: the market house (SPEC-v3 §8.1) ----------

        /// The game camera's directions (CameraRig: pitch 52, yaw 0, orthographic).
        static readonly Quaternion View = Quaternion.Euler(EG.Client.CameraRig.Pitch, 0f, 0f);
        static Vector3 ScreenUp => View * Vector3.up;
        static Vector3 ScreenRight => View * Vector3.right;
        static Vector3 ToCamera => -(View * Vector3.forward);

        /// The points of a mesh's triangles that look at the camera, in the world, and how many such triangles.
        static (System.Collections.Generic.List<Vector3> points, int faces) Facing(MeshFilter f)
        {
            var mesh = f.sharedMesh; var v = mesh.vertices; var n = mesh.normals; var t = mesh.triangles;
            var points = new System.Collections.Generic.List<Vector3>(); int faces = 0;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                var normal = f.transform.TransformDirection(n[t[i]] + n[t[i + 1]] + n[t[i + 2]]).normalized;
                if (Vector3.Dot(normal, ToCamera) < 0.7f) continue;
                faces++;
                for (int k = 0; k < 3; k++) points.Add(f.transform.TransformPoint(v[t[i + k]]));
            }
            return (points, faces);
        }

        /// AC-K6: placed as a level places it (no yaw: the counter and the sign towards the camera), every letter of the
        /// sign's "MARKET" is at least 1.5 % of the screen's height through the game camera, the letters run left to right
        /// on screen, and they are not mirrored (R's bowl is on its right).
        [Test] public void TheMarketSignReadsFromTheGameCamera()
        {
            var market = Object.Instantiate(Piece("Market"));
            try
            {
                var letters = market.GetComponentsInChildren<MeshFilter>().Where(f => f.name.StartsWith("Letter_")).OrderBy(f => f.name).ToList();
                CollectionAssert.AreEqual(new[] { "M", "A", "R", "K", "E", "T" }, letters.Select(f => f.name.Substring(f.name.Length - 1)).ToArray());
                var across = new System.Collections.Generic.List<float>();
                foreach (var f in letters)
                {
                    var (points, faces) = Facing(f);
                    Assert.Greater(faces, 0, $"{f.name} faces the camera");
                    float lo = points.Min(p => Vector3.Dot(p, ScreenUp)), hi = points.Max(p => Vector3.Dot(p, ScreenUp));
                    Assert.GreaterOrEqual((hi - lo) / (2f * EG.Client.CameraRig.OrthoSize), 0.015f, $"{f.name}: its height on screen");
                    across.Add(points.Average(p => Vector3.Dot(p, ScreenRight)));
                }
                for (int i = 1; i < across.Count; i++) Assert.Greater(across[i], across[i - 1], "MARKET reads left to right");

                var (r, _) = Facing(letters[2]);
                float mid = (r.Min(p => Vector3.Dot(p, ScreenUp)) + r.Max(p => Vector3.Dot(p, ScreenUp))) / 2f;
                float centre = (r.Min(p => Vector3.Dot(p, ScreenRight)) + r.Max(p => Vector3.Dot(p, ScreenRight))) / 2f;
                Assert.Greater(r.Where(p => Vector3.Dot(p, ScreenUp) > mid).Average(p => Vector3.Dot(p, ScreenRight)), centre, "R's bowl on its right: not mirrored");
            }
            finally { Object.DestroyImmediate(market); }
        }

        /// What T51 places and the client dresses: the merchant behind the counter, the lantern, the counter's front edge
        /// (the reach ring and the hint hang there) towards the camera; a house that fits beside a level's path; a hero
        /// prop's triangle budget.
        [Test] public void TheMarketHasItsPartsAndFitsItsPlace()
        {
            var market = Piece("Market");
            foreach (var part in new[] { "Merchant", "Lantern", "Counter" }) Assert.IsNotNull(market.transform.Find(part), part);
            var counter = market.transform.Find("Counter").localPosition;
            Assert.Less(counter.z, -1f, "the counter is on the camera side");
            Assert.That(counter.y, Is.InRange(0.9f, 1.4f), "the counter top: a mage's waist");
            Assert.Greater(market.transform.Find("Merchant").localPosition.z, counter.z, "the merchant stands behind the counter");
            var b = BoundsOf(market);
            Assert.That(b.size.x, Is.InRange(4f, 5.5f), "width");
            Assert.That(b.size.z, Is.InRange(2.8f, 4.2f), "depth");
            Assert.That(b.size.y, Is.InRange(3.2f, 4.6f), "height");
            Assert.That(b.min.y, Is.InRange(-0.1f, 0.05f), "on the ground");
            int triangles = market.GetComponentsInChildren<MeshFilter>().Sum(f => f.sharedMesh.triangles.Length / 3);
            Assert.That(triangles, Is.InRange(1500, 9000), "a hero prop's budget");
        }
    }
}

namespace EG.Tests
{
    using System.IO;
    using System.Linq;
    using NUnit.Framework;
    using UnityEngine;

    /// T56, T61, T63, T65, T67 (AC-V2, SPEC-v3 §9.1): a biome kit's detail layer, at least ten new pieces, each under 2 500 triangles. The
    /// plants sway in the wind (EG/Stylized's vertex animation, on the Flora material only); the low ornaments are under
    /// 0.4 m (they need no collision, AC-V3), the rest stand at the sizes the levels place them at; a lying trunk is long and
    /// low; the boundary pieces close the corridor's edge.
    [TestFixture("Highland")]
    [TestFixture("Forest")]
    [TestFixture("Desert")]
    [TestFixture("Tundra")]
    [TestFixture("Volcano")]
    public class DetailKitTests
    {
        readonly string _biome;
        readonly int _kit;                                     // FBX files in the kit with its detail layer
        readonly string[] _plants, _others, _low, _edges;      // swaying; still; under 0.4 m; closing the edge
        readonly string _log;                                  // the trunk lying down (null: the kit has none)
        readonly (string piece, float lo, float hi)[] _standing;

        public DetailKitTests(string biome)
        {
            _biome = biome;
            (_kit, _plants, _others, _low, _edges, _log, _standing) = biome switch
            {
                "Highland" => (27, new[] { "GrassClump_A", "GrassClump_B", "GrassClump_C", "Flowers", "Bush" },
                               new[] { "Gravel", "BrokenColumn", "Fence", "Lantern", "Banner", "Cliff_A", "Cliff_B" },
                               new[] { "GrassClump_A", "GrassClump_B", "GrassClump_C", "Flowers", "Gravel" }, new[] { "Cliff_A", "Cliff_B" }, null,   // T89: the log left
                               new[] { ("Bush", 0.6f, 1.4f), ("BrokenColumn", 0.9f, 2.6f), ("Fence", 0.8f, 1.4f), ("Lantern", 1.6f, 2.6f), ("Banner", 2.5f, 4f) }),
                "Desert" => (27, new[] { "DryShrub" },   // T63
                             new[] { "Cactus", "Bones", "Pots", "BrokenWall", "AwningPost", "SandPile", "Sundial", "BorderDune_A", "BorderDune_B" },
                             new[] { "DryShrub", "Bones", "SandPile" }, new[] { "BorderDune_A", "BorderDune_B" }, null,
                             new[] { ("Cactus", 1.2f, 2.6f), ("Pots", 0.5f, 1.2f), ("BrokenWall", 0.8f, 2f), ("AwningPost", 2f, 3.5f), ("Sundial", 0.8f, 1.6f) }),
                "Tundra" => (28, new[] { "FrozenShrub", "SnowPile_A", "SnowPile_B" },   // T65: the dwarf willow's twigs, the drifts' dead grass
                             new[] { "CrystalCluster", "IcicleRock", "RuinedTent", "RunePole", "LogPile", "Glacier_A", "Glacier_B" },
                             new[] { "SnowPile_A", "SnowPile_B", "FrozenShrub", "CrystalCluster" }, new[] { "Glacier_A", "Glacier_B" }, null,
                             new[] { ("IcicleRock", 1f, 2f), ("RuinedTent", 1.8f, 3.2f), ("RunePole", 2.2f, 3.5f), ("LogPile", 0.6f, 1.4f) }),
                "Volcano" => (27, new string[0],   // T67: nothing grows here
                              new[] { "EmberCrack", "AshPile", "LavaCrust", "ObsidianSpike", "BurntLog", "ChainedPillar", "SmokeStack", "BonePile", "BasaltWall_A", "BasaltWall_B", "Cinders" },
                              new[] { "EmberCrack", "AshPile", "LavaCrust", "Cinders" }, new[] { "BasaltWall_A", "BasaltWall_B" }, "BurntLog",
                              new[] { ("ObsidianSpike", 1.2f, 2.6f), ("ChainedPillar", 2f, 3.5f), ("SmokeStack", 2f, 3.6f), ("BonePile", 0.5f, 1.2f) }),
                _ => (28, new[] { "Fern" },   // T61: the Forest's
                      new[] { "MushroomPatch_A", "MushroomPatch_B", "IvyCurtain", "RootArch", "BrokenStatue", "Lantern", "StonePile", "TreeLine_A", "TreeLine_B" },
                      new[] { "Fern", "MushroomPatch_A", "MushroomPatch_B" }, new[] { "TreeLine_A", "TreeLine_B" }, null,   // T89: the log left
                      new[] { ("IvyCurtain", 1.6f, 3f), ("RootArch", 2.2f, 4f), ("BrokenStatue", 1.2f, 2.6f), ("Lantern", 1.2f, 2.6f), ("StonePile", 0.6f, 1.4f) }),
            };
        }

        GameObject Piece(string name)
        {
            var go = Resources.Load<GameObject>($"Biomes/{_biome}/{name}");
            Assert.IsNotNull(go, $"{name}: run ArtSource/blender/build_{_biome.ToLowerInvariant()}.py, then EG/Run Project Setup");
            return go;
        }

        static Bounds BoundsOf(GameObject go)
        {
            var rs = go.GetComponentsInChildren<MeshRenderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        [Test] public void TheKitHasItsDetailPiecesEachUnderTheBudget()
        {
            int kit = Directory.GetFiles($"Assets/_Project/Art/Biomes/{_biome}", "*.fbx").Length;
            Assert.GreaterOrEqual(kit, _kit, "the kit with its detail layer");
            Assert.GreaterOrEqual(_plants.Length + _others.Length, 10, "ten new pieces at least");
            foreach (var name in _plants.Concat(_others))
            {
                int triangles = Piece(name).GetComponentsInChildren<MeshFilter>().Sum(f => f.sharedMesh.triangles.Length / 3);
                Assert.That(triangles, Is.InRange(40, 2500), name);
            }
        }

        [Test] public void ThePlantsAndOnlyThePlantsSway()
        {
            Assert.GreaterOrEqual(Shader.Find("EG/Stylized").FindPropertyIndex("_Wind"), 0, "EG/Stylized sways in the wind");
            foreach (var name in _plants)
                Assert.IsTrue(Piece(name).GetComponentsInChildren<MeshRenderer>().SelectMany(r => r.sharedMaterials).Any(m => m.name == $"M_{_biome}_Flora" && m.GetFloat("_Wind") > 0f), $"{name} sways");
            foreach (var name in _others)   // T65: a glacier's ice (EG/Surface) has no wind at all
                Assert.IsFalse(Piece(name).GetComponentsInChildren<MeshRenderer>().SelectMany(r => r.sharedMaterials).Any(m => m.HasProperty("_Wind") && m.GetFloat("_Wind") > 0f), $"{name} stands still");
        }

        [Test] public void LowOrnamentsAreUnderTheCollisionLineTheRestStandTall()
        {
            foreach (var name in _low)
                Assert.Less(BoundsOf(Piece(name)).size.y, 0.4f, $"{name}: low, no collision (AC-V3)");
            foreach (var (name, lo, hi) in _standing)
                Assert.That(BoundsOf(Piece(name)).size.y, Is.InRange(lo, hi), name);
            if (_log != null)
            {
                var log = BoundsOf(Piece(_log));
                Assert.Greater(Mathf.Max(log.size.x, log.size.z), 2f, "a fallen trunk"); Assert.Less(log.size.y, 0.8f, "lying down");
            }
            foreach (var name in _edges)
            {
                var edge = BoundsOf(Piece(name));
                Assert.Greater(edge.size.y, 2f, $"{name}: closes the corridor's edge"); Assert.Greater(Mathf.Max(edge.size.x, edge.size.z), 3.5f, name);
            }
        }
    }

    /// T65 (SPEC-v3 §9.1, moving surfaces): the Tundra's clear ice is EG/Surface: lit, shadowed and in the depth-normals
    /// prepass (SSAO) like the ground, fading like the decor, frost drifting over it in the wind. The frozen pond and the
    /// glaciers' faces wear it; how clear the ice is rides in the vertex alpha: deep in the pond's middle, frosted at its shore.
    public class IceSurfaceTests
    {
        static Material Ice => UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Resources/Materials/M_Tundra_Ice.mat");

        [Test] public void TheIceLightsShadowsFadesAndDrifts()
        {
            Assert.IsNotNull(Ice, "run EG/Run Project Setup");
            Assert.AreEqual("EG/Surface", Ice.shader.name);
            foreach (var pass in new[] { "ForwardLit", "ShadowCaster", "DepthOnly", "DepthNormals" })
                Assert.GreaterOrEqual(Ice.FindPass(pass), 0, pass);
            Assert.IsTrue(Ice.HasProperty("_Fade"), "fades in front of a character like the decor");
            Assert.Greater(Ice.GetFloat("_Drift"), 0f, "frost drifts over it in the wind");
        }

        [Test] public void ThePondIsClearInTheMiddleAndFrostedAtItsShore()
        {
            var pond = Resources.Load<GameObject>("Biomes/Tundra/FrozenPond");
            Assert.IsNotNull(pond, "run ArtSource/blender/build_tundra.py, then EG/Run Project Setup");
            var r = pond.GetComponentInChildren<MeshRenderer>();
            int sub = System.Array.IndexOf(r.sharedMaterials, Ice);
            Assert.GreaterOrEqual(sub, 0, "the pond's ice is the clear ice");
            var mesh = r.GetComponent<MeshFilter>().sharedMesh;
            var v = mesh.vertices; var c = mesh.colors;
            var ice = mesh.GetTriangles(sub).Distinct().ToList();
            var mid = ice.Aggregate(Vector3.zero, (s, i) => s + v[i]) / ice.Count;
            float Out(int i) => Vector2.Distance(new Vector2(v[i].x, v[i].z), new Vector2(mid.x, mid.z));
            float far = ice.Max(Out);
            Assert.Greater(ice.Where(i => Out(i) < 0.3f * far).Average(i => c[i].a), 0.8f, "clear in the middle");
            Assert.Less(ice.Where(i => Out(i) > 0.85f * far).Average(i => c[i].a), 0.55f, "frosted at the shore");
        }

        [Test] public void TheGlaciersFacesAreTheClearIce()
        {
            foreach (var name in new[] { "Glacier_A", "Glacier_B" })
            {
                var glacier = Resources.Load<GameObject>($"Biomes/Tundra/{name}");
                Assert.IsNotNull(glacier, name);
                CollectionAssert.Contains(glacier.GetComponentsInChildren<MeshRenderer>().SelectMany(m => m.sharedMaterials).ToList(), Ice, name);
            }
        }
    }

    /// T67 (SPEC-v3 §9.1, moving surfaces): the Volcano's lava is EG/Surface's lava side: it flows and glows from within in
    /// the lava's orange, never the boss's magenta (AC-V10), lit, shadowed and faded like the ice. How molten it is rides in
    /// the vertex alpha: the crack field and the ember crack run molten, the crust has mostly cooled over it.
    public class LavaSurfaceTests
    {
        static Material Lava => UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Resources/Materials/M_Volcano_Lava.mat");

        static float Hue(Color c) { Color.RGBToHSV(c, out float h, out _, out _); return h * 360f; }

        [Test] public void TheLavaFlowsGlowsAndLightsLikeTheIce()
        {
            Assert.IsNotNull(Lava, "run EG/Run Project Setup");
            Assert.AreEqual("EG/Surface", Lava.shader.name);
            Assert.IsTrue(Lava.IsKeywordEnabled("_LAVA"), "the surface's lava side");
            foreach (var pass in new[] { "ForwardLit", "ShadowCaster", "DepthOnly", "DepthNormals" })
                Assert.GreaterOrEqual(Lava.FindPass(pass), 0, pass);
            Assert.IsTrue(Lava.HasProperty("_Fade"), "fades in front of a character like the decor");
            Assert.Greater(Lava.GetFloat("_Flow"), 0f, "it flows");
        }

        /// AC-V10 as AC-RK7 says (T95; was TheLavaGlowsOrangeNeverTheBossMagenta): the lava glows orange and, though it
        /// burns, it is scenery: no lava piece carries the danger signature.
        [Test] public void TheLavaGlowsOrangeWithoutTheDangerSignature()
        {
            Assert.IsNotNull(Lava, "run EG/Run Project Setup");
            var glow = Lava.GetColor("_EmissionColor");
            Assert.Greater(glow.maxColorComponent, 1f, "bright enough to bloom");
            Assert.That(Hue(glow), Is.InRange(10f, 45f), "orange");
            int pieces = 0;
            foreach (var go in Resources.LoadAll<GameObject>("Biomes/Volcano"))
                if (go.GetComponentsInChildren<MeshRenderer>().Any(r => System.Array.IndexOf(r.sharedMaterials, Lava) >= 0))
                {
                    pieces++;
                    Assert.IsEmpty(go.GetComponentsInChildren<EG.Client.DangerEdge>(true), go.name);
                }
            Assert.Greater(pieces, 0, "the lava pieces");
        }

        [Test] public void TheCracksRunMoltenTheCrustHasCooled()
        {
            float Heat(string piece)
            {
                var go = Resources.Load<GameObject>($"Biomes/Volcano/{piece}");
                Assert.IsNotNull(go, $"{piece}: run ArtSource/blender/build_volcano.py, then EG/Run Project Setup");
                var r = go.GetComponentInChildren<MeshRenderer>();
                int sub = System.Array.IndexOf(r.sharedMaterials, Lava);
                Assert.GreaterOrEqual(sub, 0, $"{piece}'s lava is the lava surface");
                var c = r.GetComponent<MeshFilter>().sharedMesh.colors;
                return r.GetComponent<MeshFilter>().sharedMesh.GetTriangles(sub).Distinct().Average(i => c[i].a);
            }
            Assert.Greater(Heat("LavaCrack"), 0.7f, "the crack field runs molten");
            Assert.Greater(Heat("EmberCrack"), 0.7f, "so does the ember crack");
            Assert.Less(Heat("LavaCrust"), 0.5f, "the crust has cooled");
        }
    }
}
