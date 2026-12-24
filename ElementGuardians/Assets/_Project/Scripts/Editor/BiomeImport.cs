using System;
using System.IO;
using EG.Core;
using EG.Data;
using UnityEditor;
using UnityEngine;

namespace EG.EditorTools
{
    /// Blender kits (ArtSource/blender/build_<biome>.py) -> Resources/Biomes/<Biome>/<Piece>.prefab with the biome's
    /// materials, plus each biome's NPCs, breakables and chest wearing the kit's models (T33, T37).
    public static class BiomeImport
    {
        const string EnemyDir = "Assets/_Project/Data/Enemies";
        static readonly string[] Slots = { "Stone", "Moss", "Rune", "Bark", "Leaf", "Wood", "Metal", "Glow", "Cloth", "Canvas", "Lamp", "Flora", "Ice", "Lava", "Obsidian" };
        /// The market house's own (T50, SPEC-v3 §8.1): the awning's red and cream and one warm light in every biome, so the
        /// market reads as the same house wherever it stands (the Tundra's own Glow is ice blue).
        static readonly Color MarketCloth = new(0.7f, 0.25f, 0.18f), MarketCanvas = new(0.92f, 0.86f, 0.72f), MarketLamp = new(1f, 0.68f, 0.32f);

        /// A biome's kit: its ids (Brute, Seer, Ram, Elite = Npc .. Npc+3; rock, tree = Prop, Prop+1), the chest's altar item
        /// (0: none yet), the weapon its elite drops, its NPCs' element (SPEC-v3 §5.1) and the palette a new BiomeAsset starts from. The numbers are written once; then the assets rule.
        sealed class Kit
        {
            public string Name; public ushort Npc, Prop, Chest, ChestItem, EliteDrop; public Element Element; public Action<BiomeAsset> Palette = _ => { };
            public string Lower => Name.ToLowerInvariant();
            public string ModelDir => $"Assets/_Project/Art/Biomes/{Name}";
            public string OutDir => $"Assets/_Project/Resources/Biomes/{Name}";
            public string BiomePath => $"Assets/_Project/Data/Biomes/{Name}.asset";
        }

        static readonly Kit[] Kits =
        {
            new() { Name = "Highland", Npc = 811, Prop = 861, Chest = 871, ChestItem = 961, EliteDrop = 705, Element = Element.Air },   // the BiomeAsset defaults are its palette
            new() { Name = "Forest", Npc = 821, Prop = 863, Chest = 872, ChestItem = 962, EliteDrop = 708, Element = Element.Earth, Palette = b =>
            {
                b.Key = "biome.forest";
                b.Rune = new Color(0.78f, 0.95f, 0.32f); b.RuneIntensity = 1.7f;   // green-gold
                b.Stone = new Color(0.74f, 0.71f, 0.65f); b.Moss = new Color(0.42f, 0.5f, 0.27f); b.Bark = new Color(0.3f, 0.22f, 0.16f);
                b.Leaf = new Color(0.24f, 0.42f, 0.2f); b.Wood = new Color(0.42f, 0.29f, 0.18f); b.Metal = new Color(0.62f, 0.52f, 0.3f);
                b.Glow = new Color(1f, 0.74f, 0.28f);   // warm amber mushroom light
                b.AmbientSky = new Color(0.48f, 0.58f, 0.46f); b.AmbientEquator = new Color(0.34f, 0.42f, 0.3f); b.AmbientGround = new Color(0.14f, 0.16f, 0.11f);
                b.Fog = new Color(0.5f, 0.56f, 0.46f); b.Sun = new Color(1f, 0.92f, 0.72f); b.SunIntensity = 1.3f;
            } },
            new() { Name = "Desert", Npc = 831, Prop = 865, Chest = 873, ChestItem = 703, EliteDrop = 703, Element = Element.Fire, Palette = b =>
            {
                b.Key = "biome.desert";
                b.Rune = new Color(1f, 0.66f, 0.22f); b.RuneIntensity = 1.6f;   // amber, well clear of the boss magenta
                b.Stone = new Color(1f, 0.87f, 0.66f); b.Moss = new Color(0.67f, 0.53f, 0.35f);   // sandstone; Moss is drifted sand here: the ground's colour (T64)
                b.Bark = new Color(0.46f, 0.34f, 0.23f); b.Leaf = new Color(0.44f, 0.52f, 0.24f); b.Wood = new Color(0.55f, 0.38f, 0.22f);
                b.Metal = new Color(0.78f, 0.6f, 0.3f); b.Glow = new Color(1f, 0.8f, 0.42f);   // bronze; the sun discs' light
                b.AmbientSky = new Color(0.7f, 0.66f, 0.58f); b.AmbientEquator = new Color(0.6f, 0.52f, 0.42f); b.AmbientGround = new Color(0.3f, 0.24f, 0.17f);
                b.Fog = new Color(0.86f, 0.76f, 0.6f); b.Sun = new Color(1f, 0.9f, 0.74f); b.SunIntensity = 1.5f;
            } },
            new() { Name = "Tundra", Npc = 841, Prop = 867, Chest = 874, ChestItem = 963, EliteDrop = 709, Element = Element.Water, Palette = b =>
            {
                b.Key = "biome.tundra";
                b.Rune = new Color(0.45f, 0.8f, 1f); b.RuneIntensity = 1.6f;   // ice blue, well clear of the boss magenta
                b.Stone = new Color(0.62f, 0.66f, 0.72f); b.Moss = new Color(0.84f, 0.88f, 0.95f);   // blue-grey stone; Moss is snow here (not paper white: it glares)
                b.Bark = new Color(0.3f, 0.24f, 0.2f); b.Leaf = new Color(0.2f, 0.34f, 0.3f); b.Wood = new Color(0.45f, 0.36f, 0.28f);
                b.Metal = new Color(0.55f, 0.6f, 0.65f); b.Glow = new Color(0.62f, 0.86f, 1f);   // iron; the ice's cold light
                b.AmbientSky = new Color(0.62f, 0.7f, 0.82f); b.AmbientEquator = new Color(0.52f, 0.58f, 0.68f); b.AmbientGround = new Color(0.26f, 0.28f, 0.32f);
                b.Fog = new Color(0.78f, 0.84f, 0.92f); b.Sun = new Color(0.92f, 0.95f, 1f); b.SunIntensity = 1.1f;
            } },
            new() { Name = "Volcano", Npc = 851, Prop = 869, Chest = 875, ChestItem = 964, EliteDrop = 706, Element = Element.Fire, Palette = b =>
            {
                b.Key = "biome.volcano";
                b.Rune = new Color(1f, 0.5f, 0.15f); b.RuneIntensity = 1.8f;   // ember orange, well clear of the boss magenta
                b.Stone = new Color(0.4f, 0.39f, 0.4f); b.Moss = new Color(0.5f, 0.5f, 0.52f);   // basalt; Moss is cool grey ash here (warm reads as mud)
                b.Bark = new Color(0.13f, 0.11f, 0.1f); b.Leaf = new Color(0.3f, 0.2f, 0.15f); b.Wood = new Color(0.4f, 0.28f, 0.2f);
                b.Metal = new Color(0.4f, 0.38f, 0.37f); b.Glow = new Color(1f, 0.45f, 0.12f);   // dark iron; the lava's light
                b.AmbientSky = new Color(0.52f, 0.5f, 0.52f); b.AmbientEquator = new Color(0.44f, 0.38f, 0.36f); b.AmbientGround = new Color(0.24f, 0.16f, 0.12f);
                b.Fog = new Color(0.36f, 0.33f, 0.34f); b.Sun = new Color(1f, 0.86f, 0.74f); b.SunIntensity = 1.25f;
                b.Fall = new Color(0.62f, 0.6f, 0.58f, 0.85f);   // ash rain
            } },
        };

        public static BiomeAsset Biome(string name) => Biome(Array.Find(Kits, k => k.Name == name));

        static BiomeAsset Biome(Kit kit)
        {
            var b = AssetDatabase.LoadAssetAtPath<BiomeAsset>(kit.BiomePath);
            if (b != null) return b;
            Directory.CreateDirectory(Path.GetDirectoryName(kit.BiomePath));
            b = ScriptableObject.CreateInstance<BiomeAsset>();
            kit.Palette(b);
            AssetDatabase.CreateAsset(b, kit.BiomePath);
            return b;
        }

        public static void BuildMaterials(MageImport.LitFactory lit, Func<string, Texture2D> tex)
        {
            foreach (var kit in Kits)
            {
                var b = Biome(kit);
                string m = $"M_{kit.Name}_";
                lit(m + "Stone", b.Stone, tex("T_Stone"), 0f, true, null, null, 0.15f, 0f, null, 0f);
                lit(m + "Moss", b.Moss, null, 0f, true, null, null, 0.05f, 0f, null, 0f);   // grass and moss: the vertex tint carries the variation
                lit(m + "Rune", new Color(0.16f, 0.19f, 0.19f), null, 0f, false, tex("T_Runes"), b.Rune * b.RuneIntensity, 0.3f, 0f, null, 1.2f);
                lit(m + "Bark", b.Bark, tex("T_Cloth"), 0f, true, null, null, 0.1f, 0f, null, 0f);
                lit(m + "Leaf", b.Leaf, null, 0f, true, null, null, 0.08f, 0f, null, 0f);
                lit(m + "Wood", b.Wood, tex("T_Cloth"), 0f, true, null, null, 0.25f, 0f, null, 0f);
                lit(m + "Metal", b.Metal, null, 0f, false, null, null, 0.55f, 0.85f, null, 0f);
                lit(m + "Glow", b.Glow * 0.75f, null, 0f, true, null, b.Glow * 0.45f, 0.4f, 0f, null, 0f);   // lit from within: mushroom lamps
                lit(m + "Cloth", MarketCloth, tex("T_Cloth"), 0f, true, null, null, 0.12f, 0f, null, 0f);
                lit(m + "Canvas", MarketCanvas, tex("T_Cloth"), 0f, true, null, null, 0.12f, 0f, null, 0f);
                lit(m + "Lamp", MarketLamp * 0.9f, null, 0f, false, null, MarketLamp * 1.1f, 0.5f, 0f, null, 0f);   // the lantern and the sign's letters
                // T56: the detail layer's plants (grass, flowers, bushes): white, their colours in the vertices; they sway (EG/Stylized).
                var flora = lit(m + "Flora", Color.white, null, 0f, true, null, null, 0.08f, 0f, null, 0f);
                flora.SetFloat("_Wind", 0.07f); flora.SetFloat("_WindSpeed", 1.7f); flora.SetFloat("_WindHeight", 0.6f);
                EditorUtility.SetDirty(flora);
                if (kit.Name == "Tundra") Ice(m + "Ice", b);
                if (kit.Name != "Volcano") continue;
                Lava(m + "Lava", b);
                lit(m + "Obsidian", new Color(0.05f, 0.045f, 0.06f), null, 0f, true, null, null, 0.92f, 0f, null, 0f);   // T67: black volcanic glass
            }
        }

        /// T65 (SPEC-v3 §9.1): the Tundra's clear ice, EG/Surface: its frozen ponds and its glaciers' faces. How clear the
        /// ice is rides in each piece's vertex alpha; the shader's defaults are the look, the frost is the biome's snow.
        static void Ice(string name, BiomeAsset b)
        {
            var mat = Surface(name);
            mat.SetColor("_FrostColor", b.Moss);
            mat.SetColor("_EmissionColor", b.Glow * 0.08f);   // a faint cold light from within, the kit's ice blue
            EditorUtility.SetDirty(mat);
        }

        /// An EG/Surface material back at the shader's defaults, so a change to them reaches the asset.
        static Material Surface(string name)
        {
            var shader = Shader.Find("EG/Surface");
            string path = $"Assets/_Project/Resources/Materials/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = shader;
            var look = new Material(shader);
            mat.CopyPropertiesFromMaterial(look);
            UnityEngine.Object.DestroyImmediate(look);
            return mat;
        }

        /// T67 (SPEC-v3 §9.1): the Volcano's lava, EG/Surface's lava side: its crack fields, the ember cracks, the crust.
        /// How molten it is rides in each piece's vertex alpha; it glows in the kit's lava light (Glow), the crust is basalt.
        static void Lava(string name, BiomeAsset b)
        {
            var mat = Surface(name);
            mat.SetFloat("_Lava", 1f);
            mat.EnableKeyword("_LAVA");
            mat.SetColor("_EmissionColor", b.Glow * 1.6f);   // orange through the tonemapping, bright enough to bloom (AC-V10: never the boss magenta)
            mat.SetColor("_CrustColor", b.Stone * 0.3f);
            mat.SetFloat("_CrackSize", 0.5f); mat.SetFloat("_CrackWidth", 0.05f); mat.SetFloat("_Sparkle", 1f);
            EditorUtility.SetDirty(mat);
        }

        const string GroundDir = "Assets/_Project/Art/Textures/Ground";
        /// The size on the ground (m) of each ground photo (T55): grass, earth, path, as the CC0 sources give them; the
        /// grass's tint (the Highland's photo is a dry olive: greener here, as the kit's meadow was); and a tint for all three
        /// (T66: the Tundra's photos are snow, all of it greyer than the kit's). The Forest's "grass" is moss, its "dirt" fallen
        /// leaves; the Volcano's are ash and cinders.
        static readonly System.Collections.Generic.Dictionary<string, (float grass, float dirt, float path, Color grassTint, Color tint)> GroundSizes = new()
        {
            ["Highland"] = (2.5f, 1.3f, 2f, new Color(0.86f, 1.12f, 0.7f), Color.white),
            ["Forest"] = (3f, 1.5f, 3.15f, new Color(0.78f, 1f, 0.72f), Color.white),   // T62: moss, fallen leaves, a pebbly earth trail; the moss greener
            ["Desert"] = (1.8f, 1.5f, 3f, new Color(1.15f, 1.05f, 0.9f), Color.white),   // T63: sand, cracked dry earth, sandstone paving; T64: warmer
            // T65: snow, snow trodden through to grass and mud, packed snow with footprints. T66: the smooth snow 4 m (at 2 m its
            // dark marks made a pattern); the tint makes the photos' mean the kit's snow (Moss), lin(Moss) / lin(photo), so a
            // snow heap's foot is the ground's colour.
            ["Tundra"] = (4f, 2f, 2f, Color.white, new Color(1.29f, 1.35f, 1.44f)),
            // T67: fine ash, black cinders, basalt cobbles. T68: the cobbles and cinders a little cooler; the ash photo is a warm
            // beige, its tint (times the other) a cool grey under the Volcano's warm light (the kit's Moss made it lilac).
            ["Volcano"] = (3.2f, 2f, 1.8f, new Color(1f, 1.06f, 1.08f), new Color(1f, 1.08f, 1.2f)),
        };

        /// T55 (SPEC-v3 §9.1): a biome's ground material, EG/Ground on its three CC0 photos in Art/Textures/Ground
        /// (T_<Biome>_Grass, _Dirt, _Path, each with its _N normal map; docs/ASSETS.md). Null while the biome has none: its
        /// level keeps the kit's tiles.
        public static Material Ground(string biome)
        {
            if (!GroundSizes.TryGetValue(biome, out var size) || !File.Exists($"{GroundDir}/T_{biome}_Grass.jpg")) return null;
            var shader = Shader.Find("EG/Ground");
            string path = $"Assets/_Project/Resources/Materials/M_{biome}_Ground.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = shader;
            foreach (var (part, metres) in new[] { ("Grass", size.grass), ("Dirt", size.dirt), ("Path", size.path) })
            {
                mat.SetTexture($"_{part}Map", GroundTexture($"{GroundDir}/T_{biome}_{part}.jpg", normal: false));
                mat.SetTexture($"_{part}Normal", GroundTexture($"{GroundDir}/T_{biome}_{part}_N.jpg", normal: true));
                mat.SetFloat($"_{part}Size", metres);
            }
            mat.SetColor("_GrassTint", size.grassTint * size.tint);
            mat.SetColor("_DirtTint", size.tint);
            mat.SetColor("_PathTint", size.tint);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// A ground photo as the shader reads it: repeating, mipmapped, sharp at the camera's slant (anisotropic), 1k.
        static Texture2D GroundTexture(string path, bool normal)
        {
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != type || imp.sRGBTexture == normal || imp.wrapMode != TextureWrapMode.Repeat || imp.anisoLevel != 4 || imp.maxTextureSize != 1024)
            {
                (imp.textureType, imp.sRGBTexture, imp.wrapMode, imp.mipmapEnabled, imp.anisoLevel, imp.maxTextureSize) = (type, !normal, TextureWrapMode.Repeat, true, 4, 1024);
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        public static void BuildAll()
        {
            foreach (var kit in Kits)
            {
                if (!Directory.Exists(kit.ModelDir)) { Debug.LogWarning($"EG_KIT missing {kit.ModelDir} (run ArtSource/blender/build_{kit.Lower}.py)"); continue; }
                Directory.CreateDirectory(kit.OutDir);
                foreach (var fbx in Directory.GetFiles(kit.ModelDir, "*.fbx"))
                {
                    var path = fbx.Replace('\\', '/');
                    Configure(kit, path);
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
                    PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    go.name = Path.GetFileNameWithoutExtension(path);
                    PrefabUtility.SaveAsPrefabAsset(go, $"{kit.OutDir}/{go.name}.prefab");
                    UnityEngine.Object.DestroyImmediate(go);
                }
                BuildNpcs(kit);
                BuildProps(kit);
                Debug.Log($"EG_KIT {kit.Name}: {Directory.GetFiles(kit.ModelDir, "*.fbx").Length} pieces");
            }
        }

        static void Configure(Kit kit, string fbx)
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(fbx);
            imp.globalScale = 1f;
            imp.useFileScale = true;
            imp.bakeAxisConversion = true;   // identity root: maps and views place pieces with a yaw of their own
            imp.animationType = ModelImporterAnimationType.None;
            imp.importAnimation = false;
            imp.importCameras = false; imp.importLights = false;
            imp.importNormals = ModelImporterNormals.Calculate;   // smooth stone, hard where the bevels turn
            imp.normalSmoothingAngle = 50f;
            imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            foreach (var slot in Slots)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>($"Assets/_Project/Resources/Materials/M_{kit.Name}_{slot}.mat");
                if (mat != null) imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), slot), mat);
            }
            imp.SaveAndReimport();
        }

        /// The biome's breakables and chest (SPEC-v2 §13.3–13.4). The numbers are written once; after that the asset rules.
        static void BuildProps(Kit kit)
        {
            PropAsset Prop(string name, PropDef def, string model)
            {
                string path = $"Assets/_Project/Data/Props/{name}.asset";
                var a = AssetDatabase.LoadAssetAtPath<PropAsset>(path);
                if (a == null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    a = ScriptableObject.CreateInstance<PropAsset>(); a.Def = def;
                    AssetDatabase.CreateAsset(a, path);
                }
                a.Model = AssetDatabase.LoadAssetAtPath<GameObject>($"{kit.OutDir}/{model}.prefab");
                a.Broken = AssetDatabase.LoadAssetAtPath<GameObject>($"{kit.OutDir}/{model}_Broken.prefab");
                EditorUtility.SetDirty(a);
                return a;
            }
            Prop($"{kit.Name}_Rock", new PropDef { Id = kit.Prop, Key = $"prop.{kit.Lower}_rock", Radius = 0.8f, MaxHp = 40, GoldChance = 0.35f, Gold = 4, PotionChance = 0.1f }, "Rock");
            Prop($"{kit.Name}_Tree", new PropDef { Id = (ushort)(kit.Prop + 1), Key = $"prop.{kit.Lower}_tree", Radius = 0.45f, MaxHp = 60, GoldChance = 0.25f, Gold = 3, PotionChance = 0.05f }, "Tree");

            string chestPath = $"Assets/_Project/Data/Chests/{kit.Name}_Chest.asset";
            var chest = AssetDatabase.LoadAssetAtPath<ChestAsset>(chestPath);
            if (chest == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(chestPath));
                chest = ScriptableObject.CreateInstance<ChestAsset>();
                chest.Def = new ChestDef { Id = kit.Chest, Key = $"chest.{kit.Lower}", Gold = 30, PotionChance = 0.8f,
                                           ItemChance = kit.ChestItem != 0 ? 0.15f : 0f, Item = kit.ChestItem };   // the item: the biome altar's own stock
                AssetDatabase.CreateAsset(chest, chestPath);
            }
            chest.Model = AssetDatabase.LoadAssetAtPath<GameObject>($"{kit.OutDir}/Chest.prefab");
            EditorUtility.SetDirty(chest);
        }

        /// Brute, Seer and Ram on the arena NPCs' rules (biome difficulty scaling is T45), wearing the kit's models.
        static void BuildNpcs(Kit kit)
        {
            var registry = AssetDatabase.LoadAssetAtPath<ContentRegistry>("Assets/_Project/Resources/ContentRegistry.asset");
            string[] kinds = { "Brute", "Seer", "Ram" };
            for (int i = 0; i < kinds.Length; i++)
            {
                string kind = kinds[i].ToLowerInvariant(), path = $"{EnemyDir}/{kit.Name}_{kinds[i]}.asset";
                var asset = AssetDatabase.LoadAssetAtPath<EnemyAsset>(path);
                if (asset == null)
                {
                    var rules = AssetDatabase.LoadAssetAtPath<EnemyAsset>($"{EnemyDir}/npc.rune_{kind}.asset");
                    asset = ScriptableObject.CreateInstance<EnemyAsset>();
                    asset.Def = JsonUtility.FromJson<EnemyDef>(JsonUtility.ToJson(rules.Def));
                    asset.Def.Id = (ushort)(kit.Npc + i); asset.Def.Key = $"npc.{kit.Lower}_{kind}";
                    AssetDatabase.CreateAsset(asset, path);
                }
                asset.Model = AssetDatabase.LoadAssetAtPath<GameObject>($"{kit.OutDir}/Npc_{kinds[i]}.prefab");
                asset.Def.Element = kit.Element;
                EditorUtility.SetDirty(asset);
                if (registry != null && !registry.Enemies.Contains(asset)) { registry.Enemies.Add(asset); EditorUtility.SetDirty(registry); }
            }
            // The biome's elite (T47, Should): a bigger, harder Brute that drops a weapon of the biome's tier 30 % of the time.
            string elitePath = $"{EnemyDir}/{kit.Name}_Elite.asset";
            var elite = AssetDatabase.LoadAssetAtPath<EnemyAsset>(elitePath);
            if (elite == null)
            {
                var brute = AssetDatabase.LoadAssetAtPath<EnemyAsset>($"{EnemyDir}/{kit.Name}_Brute.asset");
                elite = ScriptableObject.CreateInstance<EnemyAsset>();
                var d = elite.Def = JsonUtility.FromJson<EnemyDef>(JsonUtility.ToJson(brute.Def));
                d.Id = (ushort)(kit.Npc + 3); d.Key = $"npc.{kit.Lower}_elite";
                d.MaxHp *= 3; d.Damage *= 1.5f; d.Radius *= EliteScale; d.Gold *= 4; d.Xp *= 4;
                d.Drop = kit.EliteDrop; d.DropChance = 0.3f;
                AssetDatabase.CreateAsset(elite, elitePath);
            }
            elite.Model = AssetDatabase.LoadAssetAtPath<GameObject>($"{kit.OutDir}/Npc_Brute.prefab");
            elite.ModelScale = EliteScale;
            elite.Def.Element = kit.Element;
            EditorUtility.SetDirty(elite);
            if (registry != null && !registry.Enemies.Contains(elite)) { registry.Enemies.Add(elite); EditorUtility.SetDirty(registry); }
        }

        const float EliteScale = 1.3f;

        /// Batchmode: -executeMethod EG.EditorTools.BiomeImport.BuildElites (the NPC assets only, no model reimport).
        public static void BuildElites()
        {
            foreach (var kit in Kits) BuildNpcs(kit);
            AssetDatabase.SaveAssets();
        }
    }
}
