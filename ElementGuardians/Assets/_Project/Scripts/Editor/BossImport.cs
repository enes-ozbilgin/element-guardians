using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EG.Core;
using EG.Data;
using UnityEditor;
using UnityEngine;

namespace EG.EditorTools
{
    /// The levels' bosses (T35+): their data (written once; after that the assets rule), their Blender model as a prefab,
    /// and which level they guard. Run by EG/Run Project Setup.
    public static class BossImport
    {
        const string DataDir = "Assets/_Project/Data/Boss", OutDir = "Assets/_Project/Resources/Bosses";
        static readonly string[] Slots = { "Stone", "Moss", "Rune", "Bark", "Leaf", "Glow", "Core" };

        public static void BuildMaterials(MageImport.LitFactory lit, Func<string, Texture2D> tex)
        {
            var storm = new Color(0.75f, 1f, 0.95f);   // white-mint storm light: well clear of the boss-danger magenta
            lit("M_StormCore", storm, null, 0f, false, null, storm * 4f, 0.8f, 0f, null, 2.2f);
            var heart = new Color(0.78f, 1f, 0.35f);   // green-gold heartwood light, like the Forest's runes
            lit("M_RootCore", heart, null, 0f, false, null, heart * 3.2f, 0.6f, 0f, null, 2f);
            var sun = new Color(1f, 0.78f, 0.35f);     // the sphinx's sun: amber gold, far from the danger magenta
            lit("M_SunCore", sun, null, 0f, false, null, sun * 3.5f, 0.7f, 0f, null, 2.2f);
            var frost = new Color(0.55f, 0.85f, 1f);   // the giant's ice heart: the Tundra's ice blue
            lit("M_FrostCore", frost, null, 0f, false, null, frost * 3.4f, 0.8f, 0f, null, 2.2f);
            var magma = new Color(1f, 0.45f, 0.12f);   // the titan's molten core: ember orange, like the Volcano's runes
            lit("M_MagmaCore", magma, null, 0f, false, null, magma * 4f, 0.7f, 0f, null, 2.4f);
        }

        public static void BuildAll()
        {
            Guard("Highland", StormMonolith());
            Guard("Forest", RootGuardian());
            Guard("Desert", SunSphinx());
            Guard("Tundra", FrostGiant());
            Guard("Volcano", MagmaTitan());
        }

        /// The level's boss, unless one was already chosen there.
        static void Guard(string level, BossAsset boss)
        {
            var map = AssetDatabase.LoadAssetAtPath<MapAsset>($"Assets/_Project/Data/Maps/{level}.asset");
            if (map != null && map.Boss == null) { map.Boss = boss; EditorUtility.SetDirty(map); }
        }

        static BossAttackAsset Attack(string name, BossAttackDef def)
        {
            string path = $"{DataDir}/{name}.asset";
            var a = AssetDatabase.LoadAssetAtPath<BossAttackAsset>(path);
            if (a != null) return a;
            a = ScriptableObject.CreateInstance<BossAttackAsset>(); a.Def = def;
            AssetDatabase.CreateAsset(a, path);
            return a;
        }

        /// The Windswept Highland's boss (SPEC-v2 §6.2): moving tornadoes, lightning marks, a wind fan; the arena wind turns
        /// a quarter every 6 s and blows harder in phase 2. 2 phases; picks with the Bt rule tree (T19).
        static BossAsset StormMonolith()
        {
            var tornado = Attack("storm.tornado", new BossAttackDef { Id = 1031, Key = "storm.tornado", Telegraph = 0.9f, Active = 4.5f, Recovery = 1.2f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Tornado, Count = 2, SpreadDeg = 40f, Speed = 3.2f, Radius = 1.3f, Damage = 6f, Duration = 4.5f } } });
            var lightning = Attack("storm.lightning", new BossAttackDef { Id = 1032, Key = "storm.lightning", Telegraph = 1.1f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Lightning, Count = 3, Radius = 1.6f, MinRange = 3.2f, Damage = 22f } } });
            var gust = Attack("storm.gust", new BossAttackDef { Id = 1033, Key = "storm.gust", Telegraph = 0.8f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Gust, SpreadDeg = 70f, Radius = 8f, Damage = 10f, Push = 5f, Duration = 0.4f } } });
            var tornado2 = Attack("storm.tornado_p2", new BossAttackDef { Id = 1034, Key = "storm.tornado_p2", Telegraph = 0.9f, Active = 4.5f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Tornado, Count = 3, SpreadDeg = 70f, Speed = 3.8f, Radius = 1.3f, Damage = 7f, Duration = 4.5f } } });
            var lightning2 = Attack("storm.lightning_p2", new BossAttackDef { Id = 1035, Key = "storm.lightning_p2", Telegraph = 1f, Active = 0.3f, Recovery = 0.9f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Lightning, Count = 5, Radius = 1.5f, MinRange = 3f, Damage = 22f, StartAngleDeg = 45f } } });

            string path = $"{DataDir}/StormMonolith.asset";
            var boss = AssetDatabase.LoadAssetAtPath<BossAsset>(path);
            if (boss == null)
            {
                boss = ScriptableObject.CreateInstance<BossAsset>();
                boss.Def = new BossDef
                {
                    Id = 1201, Key = "boss.storm_monolith", MaxHp = 1800, BodyRadius = 1.6f, TransitionTime = 2f, IdleGap = 0.7f, FirstAttackDelay = 2f,
                    Policy = BossPolicy.Bt, SummonCap = 0, WindPeriod = 6f, WindTurnDeg = 90f, WindStartDeg = 45f,
                    Phases = new[]
                    {
                        new BossPhaseDef { Wind = 0.8f },
                        new BossPhaseDef { Wind = 1.4f, AtFraction = 0.5f, RecoveryScale = 0.8f },
                    },
                };
                boss.Phases = new List<PhaseAttacks>
                {
                    new() { Attacks = new List<BossAttackAsset> { tornado, lightning, gust } },
                    new() { Attacks = new List<BossAttackAsset> { tornado2, lightning2, gust } },
                };
                AssetDatabase.CreateAsset(boss, path);
            }
            boss.Model = Model("Assets/_Project/Art/Bosses/StormMonolith/StormMonolith.fbx", "Highland", "M_StormCore");
            EditorUtility.SetDirty(boss);
            return boss;
        }

        /// The Ancient Forest's boss (SPEC-v2 §6.2): root spikes in a line, a lingering spore cloud, and saplings that stand
        /// at the arena's edge healing it while they live (with the forest's own boars in phase 2). 2 phases; the Bt rule tree (T19).
        static BossAsset RootGuardian()
        {
            var sapling = Sapling();
            var spikes = Attack("root.spikes", new BossAttackDef { Id = 1041, Key = "root.spikes", Telegraph = 0.9f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Spikes, Count = 7, Radius = 0.75f, Damage = 20f } } });
            var spores = Attack("root.spores", new BossAttackDef { Id = 1042, Key = "root.spores", Telegraph = 1f, Active = 4f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 2.2f, Damage = 5f, Duration = 4f, Pulse = 1f } } });
            var grove = Attack("root.saplings", new BossAttackDef { Id = 1043, Key = "root.saplings", Telegraph = 1f, Active = 0.3f, Recovery = 1.2f, Cooldown = 10f, CooldownGroup = "root.grove",
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Summon, Count = 3, EnemyIds = new[] { sapling.Def.Id } } } });
            var spikes2 = Attack("root.spikes_p2", new BossAttackDef { Id = 1044, Key = "root.spikes_p2", Telegraph = 0.9f, Active = 0.3f, Recovery = 0.9f,
                Emitters = new[] { -30f, 0f, 30f }.Select(a => new EmitterDef { Pattern = PatternKind.Spikes, Count = 7, Radius = 0.75f, Damage = 20f, StartAngleDeg = a }).ToArray() });
            var spores2 = Attack("root.spores_p2", new BossAttackDef { Id = 1045, Key = "root.spores_p2", Telegraph = 1f, Active = 5f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 2.8f, Damage = 6f, Duration = 5f, Pulse = 1f } } });
            var grove2 = Attack("root.grove_call", new BossAttackDef { Id = 1046, Key = "root.grove_call", Telegraph = 1f, Active = 0.3f, Recovery = 1.2f, Cooldown = 10f, CooldownGroup = "root.grove",
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Summon, Count = 4, StartAngleDeg = 45f, EnemyIds = new[] { sapling.Def.Id, (ushort)823 } } } });   // 823: the Forest's root boar

            string path = $"{DataDir}/RootGuardian.asset";
            var boss = AssetDatabase.LoadAssetAtPath<BossAsset>(path);
            if (boss == null)
            {
                boss = ScriptableObject.CreateInstance<BossAsset>();
                boss.Def = new BossDef
                {
                    Id = 1202, Key = "boss.root_guardian", MaxHp = 1800, BodyRadius = 1.6f, TransitionTime = 2f, IdleGap = 0.7f, FirstAttackDelay = 2f,
                    Policy = BossPolicy.Bt, SummonCap = 5,
                    Phases = new[] { new BossPhaseDef { MoveSpeed = 1.5f, PreferredRange = 5f }, new BossPhaseDef { AtFraction = 0.5f, RecoveryScale = 0.8f, MoveSpeed = 1.5f, PreferredRange = 5f } },   // T112: it walks, slowly
                };
                boss.Phases = new List<PhaseAttacks>
                {
                    new() { Attacks = new List<BossAttackAsset> { spikes, spores, grove } },
                    new() { Attacks = new List<BossAttackAsset> { spikes2, spores2, grove2 } },
                };
                AssetDatabase.CreateAsset(boss, path);
            }
            boss.Model = Model("Assets/_Project/Art/Bosses/RootGuardian/RootGuardian.fbx", "Forest", "M_RootCore");
            EditorUtility.SetDirty(boss);
            return boss;
        }

        /// The Sand Desert's boss (SPEC-v2 §6.2): a sun beam that sweeps through its target, a sand whirl that drags players to
        /// its centre, and a burrow: under the sand nothing hurts it, and it bursts out throwing everyone back. Phase 2 brings
        /// the sandstorm (Sight: players see only a few metres). 2 phases; the Bt rule tree (T19).
        static BossAsset SunSphinx()
        {
            var beam = Attack("sun.beam", new BossAttackDef { Id = 1051, Key = "sun.beam", Telegraph = 1f, Active = 3f, Recovery = 1.2f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Beam, Power = 24f, Length = 12f, Width = 1f, Duration = 3f, RotateDegPerSec = 45f, StartAngleDeg = -65f } } });
            var whirl = Attack("sun.whirl", new BossAttackDef { Id = 1052, Key = "sun.whirl", Telegraph = 1f, Active = 4f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 3f, Damage = 3f, Duration = 4f, Pulse = 0.5f, Push = -0.9f } } });
            var burrow = Attack("sun.burrow", new BossAttackDef { Id = 1053, Key = "sun.burrow", Telegraph = 0.8f, Active = 3.4f, Recovery = 1.2f, Cooldown = 10f, CooldownGroup = "sun.burrow",
                Emitters = new[]
                {
                    new EmitterDef { Pattern = PatternKind.Burrow, Duration = 3f },
                    new EmitterDef { Pattern = PatternKind.Shove, Delay = 3f, Radius = 5f, Damage = 18f, Push = 4f, Duration = 0.35f },   // bursting out
                } });
            var beam2 = Attack("sun.beam_p2", new BossAttackDef { Id = 1054, Key = "sun.beam_p2", Telegraph = 1f, Active = 3f, Recovery = 1f,
                Emitters = new[] { -65f, 115f }.Select(a => new EmitterDef { Pattern = PatternKind.Beam, Power = 24f, Length = 12f, Width = 1f, Duration = 3f, RotateDegPerSec = 55f, StartAngleDeg = a }).ToArray() });
            var whirl2 = Attack("sun.whirl_p2", new BossAttackDef { Id = 1055, Key = "sun.whirl_p2", Telegraph = 1f, Active = 5f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 3.6f, Damage = 4f, Duration = 5f, Pulse = 0.5f, Push = -1.2f } } });
            var burrow2 = Attack("sun.burrow_p2", new BossAttackDef { Id = 1056, Key = "sun.burrow_p2", Telegraph = 0.8f, Active = 2.9f, Recovery = 1f, Cooldown = 10f, CooldownGroup = "sun.burrow",
                Emitters = new[]
                {
                    new EmitterDef { Pattern = PatternKind.Burrow, Duration = 2.5f },
                    new EmitterDef { Pattern = PatternKind.Shove, Delay = 2.5f, Radius = 6f, Damage = 22f, Push = 5f, Duration = 0.35f },
                } });

            string path = $"{DataDir}/SunSphinx.asset";
            var boss = AssetDatabase.LoadAssetAtPath<BossAsset>(path);
            if (boss == null)
            {
                boss = ScriptableObject.CreateInstance<BossAsset>();
                boss.Def = new BossDef
                {
                    Id = 1203, Key = "boss.sun_sphinx", MaxHp = 1800, BodyRadius = 1.6f, TransitionTime = 2f, IdleGap = 0.7f, FirstAttackDelay = 2f,
                    Policy = BossPolicy.Bt, SummonCap = 0,
                    Phases = new[] { new BossPhaseDef { PreferredRange = 3f }, new BossPhaseDef { AtFraction = 0.5f, RecoveryScale = 0.8f, Sight = 6.5f, PreferredRange = 3f } },   // T112: it comes up 3 m from its target
                };
                boss.Phases = new List<PhaseAttacks>
                {
                    new() { Attacks = new List<BossAttackAsset> { beam, whirl, burrow } },
                    new() { Attacks = new List<BossAttackAsset> { beam2, whirl2, burrow2 } },
                };
                AssetDatabase.CreateAsset(boss, path);
            }
            boss.Model = Model("Assets/_Project/Art/Bosses/SunSphinx/SunSphinx.fbx", "Desert", "M_SunCore");
            EditorUtility.SetDirty(boss);
            return boss;
        }

        /// The Snowy Tundra's boss (SPEC-v2 §6.2): an icicle line, a freezing field that slows (status.soaked), and a glacier
        /// wall raised behind its target that shuts the way until it melts or breaks. Its arena is frozen ground (Ice): dashes
        /// carry half again as far, but turning round is slow; phase 2 is slicker. 2 phases; the Bt rule tree (T19).
        static BossAsset FrostGiant()
        {
            var icicles = Attack("frost.icicles", new BossAttackDef { Id = 1061, Key = "frost.icicles", Telegraph = 0.9f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Spikes, Count = 7, Radius = 0.8f, Damage = 20f } } });
            var freeze = Attack("frost.freeze", new BossAttackDef { Id = 1062, Key = "frost.freeze", Telegraph = 1f, Active = 4f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 2.6f, Damage = 3f, Duration = 4f, Pulse = 0.5f, StatusId = 2 } } });
            var glacier = Attack("frost.glacier", new BossAttackDef { Id = 1063, Key = "frost.glacier", Telegraph = 1f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Wall, Length = 7f, MinRange = 2.5f, Duration = 5f, Power = 120f } } });
            var icicles2 = Attack("frost.icicles_p2", new BossAttackDef { Id = 1064, Key = "frost.icicles_p2", Telegraph = 0.9f, Active = 0.3f, Recovery = 0.9f,
                Emitters = new[] { -25f, 0f, 25f }.Select(a => new EmitterDef { Pattern = PatternKind.Spikes, Count = 7, Radius = 0.8f, Damage = 20f, StartAngleDeg = a }).ToArray() });
            var freeze2 = Attack("frost.freeze_p2", new BossAttackDef { Id = 1065, Key = "frost.freeze_p2", Telegraph = 1f, Active = 5f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 3.2f, Damage = 4f, Duration = 5f, Pulse = 0.5f, StatusId = 2 } } });
            var glacier2 = Attack("frost.glacier_p2", new BossAttackDef { Id = 1066, Key = "frost.glacier_p2", Telegraph = 1f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { AimMode.Primary, AimMode.Secondary }.Select(aim => new EmitterDef { Pattern = PatternKind.Wall, Aim = aim, Length = 8f, MinRange = 2.5f, Duration = 5f, Power = 150f }).ToArray() });

            string path = $"{DataDir}/FrostGiant.asset";
            var boss = AssetDatabase.LoadAssetAtPath<BossAsset>(path);
            if (boss == null)
            {
                boss = ScriptableObject.CreateInstance<BossAsset>();
                boss.Def = new BossDef
                {
                    Id = 1204, Key = "boss.frost_giant", MaxHp = 1800, BodyRadius = 1.6f, TransitionTime = 2f, IdleGap = 0.7f, FirstAttackDelay = 2f,
                    Policy = BossPolicy.Bt, SummonCap = 0,
                    Phases = new[] { new BossPhaseDef { Ice = 12f, MoveSpeed = 2f, PreferredRange = 5f }, new BossPhaseDef { Ice = 7f, AtFraction = 0.5f, RecoveryScale = 0.8f, MoveSpeed = 2f, PreferredRange = 5f } },   // T112: it walks
                };
                boss.Phases = new List<PhaseAttacks>
                {
                    new() { Attacks = new List<BossAttackAsset> { icicles, freeze, glacier } },
                    new() { Attacks = new List<BossAttackAsset> { icicles2, freeze2, glacier2 } },
                };
                AssetDatabase.CreateAsset(boss, path);
            }
            boss.Model = Model("Assets/_Project/Art/Bosses/FrostGiant/FrostGiant.fbx", "Tundra", "M_FrostCore");
            EditorUtility.SetDirty(boss);
            return boss;
        }

        /// The Volcano's boss and the last (SPEC-v2 §6.2): meteor rain round its target, lava pools that linger and burn, and
        /// rings of blast from its body; each phase hits harder. In the third the lava creeps in from the arena's rim to 5.5 m
        /// and burns anyone in it. 3 phases; LinUCB.
        static BossAsset MagmaTitan()
        {
            BossAttackAsset Meteors(ushort id, string key, int count, float minRange) => Attack(key, new BossAttackDef { Id = id, Key = key, Telegraph = 1.1f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Lightning, Count = count, Radius = 1.4f, MinRange = minRange, Damage = 24f } } });
            BossAttackAsset Pools(ushort id, string key, float radius, float duration) => Attack(key, new BossAttackDef { Id = id, Key = key, Telegraph = 1f, Active = duration, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = radius, Damage = 4f, Duration = duration, Pulse = 0.5f, StatusId = 1 } } });
            BossAttackAsset Blast(ushort id, string key, int repeats, float speed) => Attack(key, new BossAttackDef { Id = id, Key = key, Telegraph = 1f, Active = 0.3f + (repeats - 1) * 0.8f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.ExpandingRing, Speed = speed, Width = 1f, Damage = 22f, Repeats = repeats, Interval = 0.8f } } });

            var p1 = new List<BossAttackAsset> { Meteors(1071, "magma.meteors", 4, 3f), Pools(1072, "magma.pools", 2.4f, 6f), Blast(1073, "magma.blast", 1, 6f) };
            var p2 = new List<BossAttackAsset> { Meteors(1074, "magma.meteors_p2", 6, 3f), Pools(1075, "magma.pools_p2", 2.8f, 7f), Blast(1076, "magma.blast_p2", 2, 6.5f) };
            var p3 = new List<BossAttackAsset> { Meteors(1077, "magma.meteors_p3", 8, 2.5f), Pools(1078, "magma.pools_p3", 2.2f, 6f), Blast(1079, "magma.blast_p3", 3, 7f) };

            string path = $"{DataDir}/MagmaTitan.asset";
            var boss = AssetDatabase.LoadAssetAtPath<BossAsset>(path);
            if (boss == null)
            {
                boss = ScriptableObject.CreateInstance<BossAsset>();
                boss.Def = new BossDef
                {
                    Id = 1205, Key = "boss.magma_titan", MaxHp = 1800, BodyRadius = 1.6f, TransitionTime = 2f, IdleGap = 0.7f, FirstAttackDelay = 2f,
                    Policy = BossPolicy.Model, SummonCap = 0,
                    Phases = new[]
                    {
                        new BossPhaseDef { MoveSpeed = 2.5f, PreferredRange = 5f },
                        new BossPhaseDef { AtFraction = 0.66f, RecoveryScale = 0.85f, MoveSpeed = 2.5f, PreferredRange = 5f },
                        new BossPhaseDef { AtFraction = 0.33f, RecoveryScale = 0.75f, LavaSpeed = 0.35f, LavaMin = 5.5f, LavaDamage = 12f, MoveSpeed = 2.5f, PreferredRange = 5f },
                    },
                };
                boss.Phases = new List<PhaseAttacks> { new() { Attacks = p1 }, new() { Attacks = p2 }, new() { Attacks = p3 } };
                AssetDatabase.CreateAsset(boss, path);
            }
            boss.Model = Model("Assets/_Project/Art/Bosses/MagmaTitan/MagmaTitan.fbx", "Volcano", "M_MagmaCore");
            EditorUtility.SetDirty(boss);
            return boss;
        }

        /// The Root Guardian's minion: rooted (no speed, no aggro, no damage), it heals the boss while it lives.
        static EnemyAsset Sapling()
        {
            string path = "Assets/_Project/Data/Enemies/minion.root_sapling.asset";
            var a = AssetDatabase.LoadAssetAtPath<EnemyAsset>(path);
            if (a == null)
            {
                a = ScriptableObject.CreateInstance<EnemyAsset>();
                a.Def = new EnemyDef { Id = 829, Key = "minion.root_sapling", Archetype = Archetype.Melee, MaxHp = 60, Radius = 0.45f,
                                       Speed = 0f, Damage = 0f, Aggro = 0f, HealBoss = 10f, Gold = 1, Xp = 6 };   // summoned: no gold paid anyway
                AssetDatabase.CreateAsset(a, path);
            }
            a.Model = Model("Assets/_Project/Art/Bosses/RootGuardian/Sapling.fbx", "Forest", "M_RootCore");
            EditorUtility.SetDirty(a);
            var registry = AssetDatabase.LoadAssetAtPath<ContentRegistry>("Assets/_Project/Resources/ContentRegistry.asset");
            if (registry != null && !registry.Enemies.Contains(a)) { registry.Enemies.Add(a); EditorUtility.SetDirty(registry); }
            return a;
        }

        static GameObject Model(string fbx, string biome, string core)
        {
            if (!File.Exists(fbx)) { Debug.LogWarning($"EG_BOSS missing {fbx} (run the ArtSource/blender/build_<boss>.py that makes it)"); return null; }
            var imp = (ModelImporter)AssetImporter.GetAtPath(fbx);
            imp.globalScale = 1f; imp.useFileScale = true; imp.bakeAxisConversion = true;
            imp.animationType = ModelImporterAnimationType.None; imp.importAnimation = false;
            imp.importCameras = false; imp.importLights = false;
            imp.importNormals = ModelImporterNormals.Calculate; imp.normalSmoothingAngle = 50f;
            imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            foreach (var slot in Slots)
            {
                string mat = slot == "Core" ? core : $"M_{biome}_{slot}";
                var m = AssetDatabase.LoadAssetAtPath<Material>($"Assets/_Project/Resources/Materials/{mat}.mat");
                if (m != null) imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), slot), m);
            }
            imp.SaveAndReimport();
            Directory.CreateDirectory(OutDir);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(fbx));
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = Path.GetFileNameWithoutExtension(fbx);
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{OutDir}/{go.name}.prefab");
            UnityEngine.Object.DestroyImmediate(go);
            return prefab;
        }
    }
}
