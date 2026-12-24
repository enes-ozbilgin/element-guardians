using System.IO;
using EG.Client;
using EG.Data;
using UnityEngine;
using UnityEngine.Rendering;

namespace EG.EditorTools
{
    /// The art gate's evidence (T33, T37): three 1920x1080 shots of a biome kit through the game's own camera rig
    /// (pitch 52, ortho 9.2), lighting and post FX, with two mages for scale, and one of its breakables and chests
    /// (standing / broken, shut / open). Needs a GPU, so run it without -nographics:
    ///     Unity -batchmode -projectPath . -executeMethod EG.EditorTools.KitPreview.Capture -quit         (Highland)
    ///     Unity -batchmode -projectPath . -executeMethod EG.EditorTools.KitPreview.CaptureForest -quit
    ///     Unity -batchmode -projectPath . -executeMethod EG.EditorTools.KitPreview.CaptureDesert -quit
    ///     Unity -batchmode -projectPath . -executeMethod EG.EditorTools.KitPreview.CaptureTundra -quit
    ///     Unity -batchmode -projectPath . -executeMethod EG.EditorTools.KitPreview.CaptureVolcano -quit
    /// Output: ../Build/Captures/t33-highland_0N.png + t33b-props_00.png, t37-forest_0N.png + t37-forest-props_00.png
    public static class KitPreview
    {
        static readonly (Vector3 look, (string piece, float x, float z, float yaw)[] set)[] HighlandShots =
        {
            (new Vector3(0, 0, 0), new[]
            {
                ("Monolith_B", -6.5f, 7.5f, 10f), ("Monolith_A", 4.5f, 8.5f, -25f), ("Monolith_C", 11.5f, 3.5f, 40f), ("Steps_A", -0.5f, 5f, 180f),
                ("RuinWall", -12f, 2.5f, 170f), ("Tree", 9f, -3f, 0f), ("Rock", 3.2f, -0.5f, 30f), ("Rock", -8.5f, -4.5f, 200f),
                ("Chest", -4.5f, -2.2f, 180f), ("Npc_Brute", -2.5f, -6.5f, 180f), ("Npc_Seer", 1f, -7.2f, 180f), ("Npc_Ram", 4.2f, -6.2f, 200f),
                ("Mage_Fire", -1.2f, -1.5f, 180f), ("Mage_Water", 1.2f, -1.8f, 165f),
            }),
            (new Vector3(60, 0, 0), new[]
            {
                ("RuinArch", 60f, 6f, 180f), ("Steps_B", 60f, 2f, 180f), ("Monolith_C", 53f, 7f, 0f), ("Monolith_A", 68f, 6.5f, 120f),
                ("Tree", 51f, -2f, 0f), ("Tree_Broken", 66f, -3.5f, 30f), ("Rock_Broken", 56f, -4.5f, 0f), ("Rock", 70f, 1f, 80f),
                ("RuinWall", 72f, -7f, 160f), ("Mage_Fire", 59f, -2f, 200f), ("Mage_Water", 61.5f, -2.5f, 160f), ("Npc_Seer", 64f, -8f, 180f),
            }),
            (new Vector3(120, 0, 0), new[]
            {
                ("Monolith_B", 113f, 6f, 5f), ("Monolith_A", 117f, 8f, 0f), ("Monolith_C", 125f, 7f, 60f), ("Rock", 114.5f, -1f, 0f),
                ("Rock", 116.2f, -3f, 120f), ("Rock_Broken", 118.4f, -1.6f, 0f), ("Chest", 112.5f, -5.5f, 160f), ("Chest", 127f, -2f, 200f),
                ("Steps_A", 126f, 3f, 200f), ("Tree", 130f, -6f, 0f), ("Npc_Ram", 121f, -2.5f, 220f), ("Npc_Brute", 124f, -5f, 180f),
                ("Mage_Water", 119f, -6.5f, 180f), ("Mage_Fire", 121f, -7.5f, 170f),
            }),
            (new Vector3(150, 0, 0), new[]   // T56: the detail layer, round two mages for scale
            {
                ("Cliff_A", 140.5f, 6.5f, 0f), ("Cliff_B", 158.5f, 6f, 180f), ("BrokenColumn", 146f, 3.5f, 20f), ("Banner", 151.5f, 4.5f, 0f),
                ("Lantern", 155f, 2.2f, 0f), ("Fence", 144.5f, -3.5f, 10f),("Bush", 141.5f, -0.5f, 0f),
                ("Bush", 159f, 0.5f, 90f), ("GrassClump_A", 148f, -1f, 0f), ("GrassClump_B", 150.5f, -4.5f, 40f), ("GrassClump_C", 152.5f, -1.5f, 80f),
                ("GrassClump_B", 143f, 1.5f, 200f), ("Flowers", 149f, 1f, 0f), ("Flowers", 147f, -6f, 120f), ("Gravel", 153.5f, -5.5f, 0f),
                ("Mage_Fire", 149.5f, -2f, 180f), ("Mage_Water", 151.8f, -2.4f, 165f),
            }),
        };

        static readonly (Vector3 look, (string piece, float x, float z, float yaw)[] set)[] ForestShots =
        {
            (new Vector3(0, 0, 0), new[]
            {
                ("RootStone_B", -6.5f, 7.5f, 10f), ("RootStone_A", 4.5f, 8.5f, -25f), ("RootStone_C", 11.5f, 3.5f, 40f), ("RuinPillar", -0.5f, 5.5f, 180f),
                ("RuinWall", -12f, 2.5f, 170f), ("Tree", 9f, -3f, 0f), ("Rock", 3.2f, -0.5f, 30f), ("Rock", -8.5f, -4.5f, 200f),
                ("Mushrooms_A", -6.5f, -0.5f, 0f), ("Mushrooms_B", 6.5f, 2f, 90f), ("Chest", -4.5f, -2.2f, 180f),
                ("Npc_Brute", -2.5f, -6.5f, 180f), ("Npc_Seer", 1f, -7.2f, 180f), ("Npc_Ram", 4.2f, -6.2f, 200f),
                ("Mage_Fire", -1.2f, -1.5f, 180f), ("Mage_Water", 1.2f, -1.8f, 165f),
            }),
            (new Vector3(60, 0, 0), new[]
            {
                ("AncientTree", 60f, 10f, 0f), ("RuinPillar", 52f, 5f, 180f), ("RootStone_C", 68.5f, 6f, 120f), ("Mushrooms_A", 56.5f, 1f, 0f),
                ("Mushrooms_B", 64f, 0.5f, 40f), ("Tree", 50.5f, -2f, 0f), ("Tree_Broken", 66f, -3.5f, 30f), ("Rock_Broken", 56f, -4.5f, 0f),
                ("Rock", 70f, 1f, 80f), ("RuinWall", 72f, -7f, 160f), ("Mage_Fire", 59f, -2f, 200f), ("Mage_Water", 61.5f, -2.5f, 160f), ("Npc_Seer", 64f, -8f, 180f),
            }),
            (new Vector3(120, 0, 0), new[]
            {
                ("AncientTree", 108f, 8f, 60f), ("RootStone_B", 117f, 7f, 5f), ("RootStone_A", 125f, 7.5f, 0f), ("AncientTree", 134f, 6f, 200f),
                ("Rock", 114.5f, -1f, 0f), ("Rock", 116.2f, -3f, 120f), ("Rock_Broken", 118.4f, -1.6f, 0f), ("Chest", 112.5f, -5.5f, 160f), ("Chest", 127f, -2f, 200f),
                ("Mushrooms_B", 123f, 2.5f, 0f), ("Mushrooms_A", 110f, -2f, 0f), ("Npc_Ram", 121f, -2.5f, 220f), ("Npc_Brute", 124f, -5f, 180f),
                ("Mage_Water", 119f, -6.5f, 180f), ("Mage_Fire", 121f, -7.5f, 170f),
            }),
            (new Vector3(150, 0, 0), new[]   // T61: the detail layer, round two mages for scale
            {
                ("TreeLine_A", 141f, 8f, 0f), ("TreeLine_B", 158.5f, 7.5f, 180f), ("RootArch", 150.5f, 5f, 0f), ("IvyCurtain", 144f, 3f, 15f),
                ("BrokenStatue", 156f, 2.5f, 200f), ("Lantern", 147f, 0.5f, 0f), ("StonePile", 155.5f, -1.5f, 0f),
                ("Fern", 148f, -1.5f, 0f), ("Fern", 153.5f, -5f, 60f), ("Fern", 141.5f, 0f, 120f), ("MushroomPatch_A", 152.5f, -1f, 0f),
                ("MushroomPatch_B", 146.5f, -6f, 90f), ("MushroomPatch_A", 157.5f, -4.5f, 200f),
                ("Mage_Fire", 149.5f, -2.5f, 180f), ("Mage_Water", 151.8f, -2.9f, 165f),
            }),
        };

        static readonly (Vector3 look, (string piece, float x, float z, float yaw)[] set)[] DesertShots =
        {
            (new Vector3(0, 0, 0), new[]
            {
                ("Obelisk_B", -6.5f, 7.5f, 10f), ("Obelisk_A", 4.5f, 8.5f, -25f), ("Statue", 11.5f, 4f, 20f), ("TempleColumn", -0.5f, 5.5f, 180f),
                ("RuinWall", -12f, 2.5f, 170f), ("Tree", 9f, -3f, 0f), ("Rock", 3.2f, -0.5f, 30f), ("Rock", -8.5f, -4.5f, 200f),
                ("SunDisc", -6.5f, -0.5f, 0f), ("Chest", -4.5f, -2.2f, 180f),
                ("Npc_Brute", -2.5f, -6.5f, 180f), ("Npc_Seer", 1f, -7.2f, 180f), ("Npc_Ram", 4.2f, -6.2f, 200f),
                ("Mage_Fire", -1.2f, -1.5f, 180f), ("Mage_Water", 1.2f, -1.8f, 165f),
            }),
            (new Vector3(60, 0, 0), new[]
            {
                ("Statue", 60f, 9f, 0f), ("TempleColumn", 52f, 5f, 180f), ("Obelisk_A", 68.5f, 6f, 120f), ("SunDisc", 56.5f, 1f, 0f),
                ("Dune", 70f, 9f, 20f), ("Tree", 50.5f, -2f, 0f), ("Tree_Broken", 66f, -3.5f, 30f), ("Rock_Broken", 56f, -4.5f, 0f),
                ("Rock", 70f, 1f, 80f), ("RuinWall", 72f, -7f, 160f), ("Mage_Fire", 59f, -2f, 200f), ("Mage_Water", 61.5f, -2.5f, 160f), ("Npc_Seer", 64f, -8f, 180f),
            }),
            (new Vector3(120, 0, 0), new[]
            {
                ("Dune", 108f, 8f, 60f), ("Obelisk_B", 117f, 7f, 5f), ("Obelisk_A", 125f, 7.5f, 0f), ("Dune", 134f, 6f, 200f),
                ("Rock", 114.5f, -1f, 0f), ("Rock", 116.2f, -3f, 120f), ("Rock_Broken", 118.4f, -1.6f, 0f), ("Chest", 112.5f, -5.5f, 160f), ("Chest", 127f, -2f, 200f),
                ("SunDisc", 123f, 2.5f, 0f), ("Tree", 110f, -2f, 0f), ("Npc_Ram", 121f, -2.5f, 220f), ("Npc_Brute", 124f, -5f, 180f),
                ("Mage_Water", 119f, -6.5f, 180f), ("Mage_Fire", 121f, -7.5f, 170f),
            }),
            (new Vector3(150, 0, 0), new[]   // T63: the detail layer, round two mages for scale
            {
                ("BorderDune_A", 141f, 8.5f, 0f), ("BorderDune_B", 158.5f, 8f, 180f), ("AwningPost", 150.5f, 5f, 0f), ("BrokenWall", 143.5f, 2.5f, 10f),
                ("Sundial", 156.5f, 2f, 0f), ("Cactus", 146.5f, 0.5f, 30f), ("Cactus", 158f, -3.5f, 200f), ("Pots", 154.5f, -1.5f, 20f),
                ("SandPile", 143f, -3f, 0f), ("Bones", 147.5f, -5.5f, 40f), ("DryShrub", 148.5f, -1.5f, 0f), ("DryShrub", 153.5f, -5f, 60f),
                ("DryShrub", 141.5f, -0.5f, 120f), ("SandPile", 156f, -6f, 90f),
                ("Mage_Fire", 149.5f, -2.5f, 180f), ("Mage_Water", 151.8f, -2.9f, 165f),
            }),
        };

        static readonly (Vector3 look, (string piece, float x, float z, float yaw)[] set)[] TundraShots =
        {
            (new Vector3(0, 0, 0), new[]
            {
                ("FrostStone_B", -6.5f, 7.5f, 10f), ("FrostStone_A", 4.5f, 8.5f, -25f), ("FrostStone_C", 11.5f, 3.5f, 40f), ("Crystals_A", -0.5f, 5.5f, 0f),
                ("RuinWall", -12f, 2.5f, 170f), ("Tree", 9f, -3f, 0f), ("Rock", 3.2f, -0.5f, 30f), ("Rock", -8.5f, -4.5f, 200f),
                ("Crystals_B", -6.5f, -0.5f, 0f), ("Chest", -4.5f, -2.2f, 180f),
                ("Npc_Brute", -2.5f, -6.5f, 180f), ("Npc_Seer", 1f, -7.2f, 180f), ("Npc_Ram", 4.2f, -6.2f, 200f),
                ("Mage_Fire", -1.2f, -1.5f, 180f), ("Mage_Water", 1.2f, -1.8f, 165f),
            }),
            (new Vector3(60, 0, 0), new[]
            {
                ("FrozenPond", 60f, 8f, 0f), ("Tree", 52f, 5f, 0f), ("FrostStone_C", 68.5f, 6f, 120f), ("Crystals_A", 56.5f, 1f, 0f),
                ("SnowDrift", 71f, 9f, 20f), ("Tree", 50.5f, -2f, 0f), ("Tree_Broken", 66f, -3.5f, 30f), ("Rock_Broken", 56f, -4.5f, 0f),
                ("Rock", 70f, 1f, 80f), ("RuinWall", 72f, -7f, 160f), ("Mage_Fire", 59f, -2f, 200f), ("Mage_Water", 61.5f, -2.5f, 160f), ("Npc_Seer", 64f, -8f, 180f),
            }),
            (new Vector3(120, 0, 0), new[]
            {
                ("SnowDrift", 108f, 8f, 60f), ("FrostStone_B", 117f, 7f, 5f), ("FrostStone_A", 125f, 7.5f, 0f), ("Tree", 134f, 6f, 0f),
                ("Rock", 114.5f, -1f, 0f), ("Rock", 116.2f, -3f, 120f), ("Rock_Broken", 118.4f, -1.6f, 0f), ("Chest", 112.5f, -5.5f, 160f), ("Chest", 127f, -2f, 200f),
                ("Crystals_B", 123f, 2.5f, 0f), ("Tree", 110f, -2f, 0f), ("Npc_Ram", 121f, -2.5f, 220f), ("Npc_Brute", 124f, -5f, 180f),
                ("Mage_Water", 119f, -6.5f, 180f), ("Mage_Fire", 121f, -7.5f, 170f),
            }),
            (new Vector3(150, 0, 0), new[]   // T65: the detail layer and the clear ice, round two mages for scale
            {
                ("Glacier_A", 140f, 8.5f, 0f), ("Glacier_B", 159.5f, 8f, 180f), ("RuinedTent", 150.5f, 5f, 0f), ("RunePole", 145.5f, 3f, 0f),
                ("LogPile", 155.5f, 2.5f, 15f), ("IcicleRock", 142.5f, -2.5f, 10f), ("FrozenPond", 156.5f, -4.5f, 0f),
                ("CrystalCluster", 147.5f, -0.5f, 0f), ("CrystalCluster", 159f, 0.5f, 70f), ("SnowPile_A", 146f, -5.5f, 0f),
                ("SnowPile_B", 152f, 1.5f, 0f), ("FrozenShrub", 148.5f, -3f, 0f), ("FrozenShrub", 153.5f, -1f, 60f), ("FrozenShrub", 141.5f, 1f, 120f),
                ("Mage_Fire", 149.5f, -2.5f, 180f), ("Mage_Water", 151.8f, -2.9f, 165f),
            }),
        };

        public static void Capture() => Capture("Highland", "Ground_Meadow", HighlandShots, "t33-highland", "t33b-props");

        public static void CaptureForest() => Capture("Forest", "Ground_Forest", ForestShots, "t37-forest", "t37-forest-props");

        public static void CaptureDesert() => Capture("Desert", "Ground_Desert", DesertShots, "t39-desert", "t39-desert-props");

        static readonly (Vector3 look, (string piece, float x, float z, float yaw)[] set)[] VolcanoShots =
        {
            (new Vector3(0, 0, 0), new[]
            {
                ("Basalt_B", -6.5f, 7.5f, 10f), ("Basalt_A", 4.5f, 8.5f, -25f), ("Basalt_C", 11.5f, 3.5f, 40f), ("Vent", -0.5f, 6f, 0f),
                ("RuinWall", -12f, 2.5f, 170f), ("Tree", 9f, -3f, 0f), ("Rock", 3.2f, -0.5f, 30f), ("Rock", -8.5f, -4.5f, 200f),
                ("Chest", -4.5f, -2.2f, 180f),
                ("Npc_Brute", -2.5f, -6.5f, 180f), ("Npc_Seer", 1f, -7.2f, 180f), ("Npc_Ram", 4.2f, -6.2f, 200f),
                ("Mage_Fire", -1.2f, -1.5f, 180f), ("Mage_Water", 1.2f, -1.8f, 165f),
            }),
            (new Vector3(60, 0, 0), new[]
            {
                ("LavaCrack", 60f, 8f, 0f), ("Tree", 52f, 5f, 0f), ("Basalt_C", 68.5f, 6f, 120f), ("Vent", 56.5f, 1f, 0f),
                ("AshMound", 71f, 9f, 20f), ("Tree", 50.5f, -2f, 0f), ("Tree_Broken", 66f, -3.5f, 30f), ("Rock_Broken", 56f, -4.5f, 0f),
                ("Rock", 70f, 1f, 80f), ("RuinWall", 72f, -7f, 160f), ("Mage_Fire", 59f, -2f, 200f), ("Mage_Water", 61.5f, -2.5f, 160f), ("Npc_Seer", 64f, -8f, 180f),
            }),
            (new Vector3(120, 0, 0), new[]
            {
                ("AshMound", 108f, 8f, 60f), ("Basalt_B", 117f, 7f, 5f), ("Basalt_A", 125f, 7.5f, 0f), ("Tree", 134f, 6f, 0f),
                ("Rock", 114.5f, -1f, 0f), ("Rock", 116.2f, -3f, 120f), ("Rock_Broken", 118.4f, -1.6f, 0f), ("Chest", 112.5f, -5.5f, 160f), ("Chest", 127f, -2f, 200f),
                ("LavaCrack", 123f, 2.5f, 0f), ("Tree", 110f, -2f, 0f), ("Npc_Ram", 121f, -2.5f, 220f), ("Npc_Brute", 124f, -5f, 180f),
                ("Mage_Water", 119f, -6.5f, 180f), ("Mage_Fire", 121f, -7.5f, 170f),
            }),
            (new Vector3(150, 0, 0), new[]   // T67: the detail layer and the lava, round two mages for scale
            {
                ("BasaltWall_A", 140f, 8.5f, 0f), ("BasaltWall_B", 160f, 8.5f, 10f), ("SmokeStack", 150.5f, 7f, 0f), ("ChainedPillar", 145f, 3f, 0f),
                ("BonePile", 155.5f, 3f, 0f), ("ObsidianSpike", 141.5f, -1.5f, 10f), ("BurntLog", 157f, -3.5f, 15f), ("LavaCrust", 146f, -6f, 0f),
                ("LavaCrack", 160.5f, -7.5f, 0f), ("EmberCrack", 152.5f, -0.5f, 0f), ("EmberCrack", 138.5f, 2.5f, 70f), ("AshPile", 148f, 0f, 0f),
                ("AshPile", 160f, -1f, 60f),
                ("Mage_Fire", 149.5f, -2.5f, 180f), ("Mage_Water", 151.8f, -2.9f, 165f),
            }),
        };

        public static void CaptureTundra() => Capture("Tundra", "Ground_Tundra", TundraShots, "t41-tundra", "t41-tundra-props");

        /// AC-V11 (T45): the five level bosses side by side as black silhouettes on white, once through the game camera
        /// (pitch 52, as players see them) and once from the side. A pixel that differs from the same shot without them is boss.
        ///     Unity -batchmode -projectPath . -executeMethod EG.EditorTools.KitPreview.CaptureBossSilhouettes -quit
        /// Output: ../Build/Captures/t45-silhouettes-game.png, t45-silhouettes-side.png
        public static void CaptureBossSilhouettes()
        {
            var root = new GameObject("Silhouettes");
            try
            {
                RenderSettings.fog = false;
                string[] bosses = { "StormMonolith", "RootGuardian", "SunSphinx", "FrostGiant", "MagmaTitan" };
                for (int i = 0; i < bosses.Length; i++)
                    Object.Instantiate(UnityEditor.AssetDatabase.LoadAssetAtPath<BossAsset>($"Assets/_Project/Data/Boss/{bosses[i]}.asset").Model,
                                       new Vector3((i - 2) * 11f, 0f, 0f), Quaternion.identity, root.transform);
                var cam = CameraRig.Create();
                cam.transform.SetParent(root.transform, true);
                Object.DestroyImmediate(cam.GetComponent<CameraRig>());
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.white;
                var rt = new RenderTexture(3840, 1080, 24) { antiAliasing = 1 };
                cam.targetTexture = rt;
                string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Build", "Captures"));
                Directory.CreateDirectory(dir);
                var look = new Vector3(0f, 2f, 0f);
                cam.transform.position = look - cam.transform.forward * CameraRig.Distance;
                Silhouette(cam, rt, root, Path.Combine(dir, "t45-silhouettes-game.png"));
                cam.transform.rotation = Quaternion.Euler(8f, 0f, 0f);
                cam.orthographicSize = 7.5f;   // all five across a 3840 x 1080 frame
                cam.transform.position = look - cam.transform.forward * 40f;
                Silhouette(cam, rt, root, Path.Combine(dir, "t45-silhouettes-side.png"));
                cam.targetTexture = null;
                rt.Release();
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static void Silhouette(Camera cam, RenderTexture rt, GameObject root, string path)
        {
            Color[] Shoot(bool bosses)
            {
                foreach (Transform t in root.transform) if (t != cam.transform) t.gameObject.SetActive(bosses);
                var request = new RenderPipeline.StandardRequest { destination = rt };
                if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                else cam.Render();
                RenderTexture.active = rt;
                var shot = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                shot.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                RenderTexture.active = null;
                var colors = shot.GetPixels();
                Object.DestroyImmediate(shot);
                return colors;
            }
            var plate = Shoot(false); var px = Shoot(true);
            for (int i = 0; i < px.Length; i++)
            {
                var d = px[i] - plate[i];
                px[i] = Mathf.Abs(d.r) + Mathf.Abs(d.g) + Mathf.Abs(d.b) > 0.06f ? Color.black : Color.white;
            }
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.SetPixels(px);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Debug.Log($"EG_KIT capture {path}");
        }

        public static void CaptureVolcano() => Capture("Volcano", "Ground_Volcano", VolcanoShots, "t43-volcano", "t43-volcano-props");

        static void Capture(string biome, string groundPiece, (Vector3 look, (string piece, float x, float z, float yaw)[] set)[] shots, string file, string propsFile)
        {
            var root = new GameObject("KitPreview");
            try
            {
                Lighting.Setup(root.transform);
                UnityEditor.AssetDatabase.LoadAssetAtPath<BiomeAsset>($"Assets/_Project/Data/Biomes/{biome}.asset")?.ApplyLighting(root.GetComponentInChildren<Light>());
                RenderSettings.fogStartDistance = 60f; RenderSettings.fogEndDistance = 120f;
                var ground = Resources.Load<GameObject>($"Biomes/{biome}/{groundPiece}");
                for (int i = -2; i <= 17; i++)
                    for (int j = -2; j <= 2; j++)
                        Object.Instantiate(ground, new Vector3(i * 12f, 0f, j * 12f), Quaternion.Euler(0f, (i * 7 + j * 3) % 4 * 90f, 0f), root.transform);
                foreach (var (_, set) in shots)
                    foreach (var (piece, x, z, yaw) in set)
                    {
                        var prefab = piece.StartsWith("Mage_") ? Resources.Load<GameObject>($"Mages/{piece}") : Resources.Load<GameObject>($"Biomes/{biome}/{piece}");
                        var go = Object.Instantiate(prefab, new Vector3(x, 0f, z), Quaternion.Euler(0f, yaw, 0f), root.transform);
                        var rig = go.GetComponent<EG.Data.MageRig>();
                        if (rig != null && rig.Idle != null) rig.Idle.SampleAnimation(go, 0.4f);   // not the bind pose
                    }

                // T33b: the breakables and chests as the client draws them, before and after (shot 3).
                var map = ScriptableObject.CreateInstance<MapAsset>();
                map.Id = 99;
                var rock = UnityEditor.AssetDatabase.LoadAssetAtPath<PropAsset>($"Assets/_Project/Data/Props/{biome}_Rock.asset");
                var tree = UnityEditor.AssetDatabase.LoadAssetAtPath<PropAsset>($"Assets/_Project/Data/Props/{biome}_Tree.asset");
                var chest = UnityEditor.AssetDatabase.LoadAssetAtPath<ChestAsset>($"Assets/_Project/Data/Chests/{biome}_Chest.asset");
                map.Props = new[]
                {
                    new PropPlace { Prop = rock, Pos = new Vector2(174, 3) }, new PropPlace { Prop = rock, Pos = new Vector2(178, 3) },
                    new PropPlace { Prop = tree, Pos = new Vector2(184, 1) }, new PropPlace { Prop = tree, Pos = new Vector2(190, 1) },
                };
                map.Chests = new[] { new ChestPlace { Chest = chest, Pos = new Vector2(176, -3) }, new ChestPlace { Chest = chest, Pos = new Vector2(181, -3) } };
                var props = new PropViews(root.transform);
                props.Build(map);
                props.Break(2); props.Break(4);
                props.Open(MapAsset.ChestKey(99, 1), instant: true);
                foreach (var (piece, x, z, yaw) in new[] { ("Mage_Fire", 179f, -5f, 180f), ("Mage_Water", 183f, -4.5f, 160f) })
                {
                    var go = Object.Instantiate(Resources.Load<GameObject>($"Mages/{piece}"), new Vector3(x, 0f, z), Quaternion.Euler(0f, yaw, 0f), root.transform);
                    go.GetComponent<EG.Data.MageRig>()?.Idle?.SampleAnimation(go, 0.4f);
                }
                var looks = new System.Collections.Generic.List<Vector3>();
                foreach (var (look, _) in shots) looks.Add(look);
                looks.Add(new Vector3(181, 0, 0));

                var cam = CameraRig.Create();
                cam.transform.SetParent(root.transform, true);
                Object.DestroyImmediate(cam.GetComponent<CameraRig>());   // its LateUpdate would put the arena view back
                var rt = new RenderTexture(1920, 1080, 24) { antiAliasing = 1 };
                cam.targetTexture = rt;
                for (int i = 0; i < looks.Count; i++)
                    Shoot(cam, rt, looks[i], i < shots.Length ? $"{file}_{i:00}.png" : $"{propsFile}_00.png");
                cam.targetTexture = null;
                rt.Release();
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// T50 (AC-K6, AC-K8): the market house of each biome on the biome's ground and light, two mages at its counter for
        /// scale, through the game camera (pitch 52, ortho 9.2) and once closer (ortho 4.5). Needs a GPU, like the rest:
        ///     Unity -batchmode -projectPath . -executeMethod EG.EditorTools.KitPreview.CaptureMarkets -quit
        /// Output: ../Build/Captures/t50-market-<biome>_game.png and t50-market-<biome>_close.png
        public static void CaptureMarkets()
        {
            foreach (var (biome, groundPiece) in new[] { ("Highland", "Ground_Meadow"), ("Forest", "Ground_Forest"), ("Desert", "Ground_Desert"),
                                                         ("Tundra", "Ground_Tundra"), ("Volcano", "Ground_Volcano") })
            {
                var root = new GameObject("MarketPreview");
                try
                {
                    Lighting.Setup(root.transform);
                    UnityEditor.AssetDatabase.LoadAssetAtPath<BiomeAsset>($"Assets/_Project/Data/Biomes/{biome}.asset")?.ApplyLighting(root.GetComponentInChildren<Light>());
                    RenderSettings.fogStartDistance = 60f; RenderSettings.fogEndDistance = 120f;
                    var ground = Resources.Load<GameObject>($"Biomes/{biome}/{groundPiece}");
                    for (int i = -2; i <= 2; i++)
                        for (int j = -2; j <= 2; j++)
                            Object.Instantiate(ground, new Vector3(i * 12f, 0f, j * 12f), Quaternion.Euler(0f, (i * 7 + j * 3) % 4 * 90f, 0f), root.transform);
                    Object.Instantiate(Resources.Load<GameObject>($"Biomes/{biome}/Market"), Vector3.zero, Quaternion.identity, root.transform);
                    foreach (var (piece, x, z, yaw) in new[] { ("Mage_Fire", -1.1f, -2.7f, 15f), ("Mage_Water", 1.4f, -3.1f, 160f) })
                    {
                        var go = Object.Instantiate(Resources.Load<GameObject>($"Mages/{piece}"), new Vector3(x, 0f, z), Quaternion.Euler(0f, yaw, 0f), root.transform);
                        go.GetComponent<EG.Data.MageRig>()?.Idle?.SampleAnimation(go, 0.4f);
                    }
                    var cam = CameraRig.Create();
                    cam.transform.SetParent(root.transform, true);
                    Object.DestroyImmediate(cam.GetComponent<CameraRig>());
                    var rt = new RenderTexture(1920, 1080, 24) { antiAliasing = 1 };
                    cam.targetTexture = rt;
                    string name = $"t50-market-{biome.ToLowerInvariant()}";
                    Shoot(cam, rt, new Vector3(0f, 0f, 0f), $"{name}_game.png");
                    cam.orthographicSize = 4.5f;
                    Shoot(cam, rt, new Vector3(0f, 1.8f, 0f), $"{name}_close.png");
                    cam.targetTexture = null;
                    rt.Release();
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
        }

        /// One image through `cam` looking at `look`, into ../Build/Captures/`file`.
        static void Shoot(Camera cam, RenderTexture rt, Vector3 look, string file)
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Build", "Captures"));
            Directory.CreateDirectory(dir);
            cam.transform.position = look - cam.transform.forward * CameraRig.Distance;
            var request = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
            else cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = null;
            string path = Path.Combine(dir, file);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Debug.Log($"EG_KIT capture {path}");
        }
    }
}
