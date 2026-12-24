using System;
using System.IO;
using System.Linq;
using EG.Data;
using UnityEditor;
using UnityEngine;

namespace EG.EditorTools
{
    /// Blender FBX (ArtSource/blender) -> Resources/Mages/Mage_{Element}.prefab with MageRig, clips and URP materials.
    public static class MageImport
    {
        public const string ModelDir = "Assets/_Project/Art/Models/Mages";
        const string OutDir = "Assets/_Project/Resources/Mages";
        static readonly string[] Elements = { "Fire", "Water", "Earth", "Air" };
        static readonly string[] Slots = { "Robe", "Cloth2", "Trim", "Mask", "Glow", "Stone", "Wood" };
        static readonly string[] Clips = { "idle", "move", "cast", "dash", "hit", "death" };

        // Palette per element: robe, secondary cloth, trim, mask, glow (emission).
        static (Color robe, Color cloth2, Color trim, Color mask, Color glow) Palette(string e) => e switch
        {
            "Fire" => (new Color(0.42f, 0.07f, 0.05f), new Color(0.13f, 0.1f, 0.1f), new Color(0.78f, 0.47f, 0.2f), new Color(0.86f, 0.8f, 0.68f), new Color(1f, 0.42f, 0.1f)),
            "Water" => (new Color(0.05f, 0.16f, 0.33f), new Color(0.55f, 0.66f, 0.74f), new Color(0.8f, 0.83f, 0.88f), new Color(0.92f, 0.94f, 0.97f), new Color(0.2f, 0.65f, 1f)),
            "Earth" => (new Color(0.27f, 0.21f, 0.11f), new Color(0.42f, 0.23f, 0.1f), new Color(0.3f, 0.29f, 0.28f), new Color(0.72f, 0.6f, 0.42f), new Color(0.95f, 0.7f, 0.25f)),
            _ => (new Color(0.8f, 0.81f, 0.75f), new Color(0.4f, 0.58f, 0.48f), new Color(0.86f, 0.74f, 0.45f), new Color(0.82f, 0.9f, 0.85f), new Color(0.55f, 1f, 0.82f)),
        };

        public delegate Material LitFactory(string name, Color baseColor, Texture2D baseMap, float worldUv, bool vertexColor,
            Texture2D emissionMap, Color? emission, float smoothness, float metallic, Vector2? emissionTiling, float pulse);

        public static void BuildMaterials(LitFactory lit, Func<string, Texture2D> tex)
        {
            foreach (var e in Elements)
            {
                var p = Palette(e);
                lit($"M_{e}_Robe", p.robe, tex("T_Cloth"), 0f, false, null, null, 0.15f, 0f, null, 0f);
                lit($"M_{e}_Cloth2", p.cloth2, tex("T_Cloth"), 0f, false, null, null, 0.2f, 0f, null, 0f);
                lit($"M_{e}_Trim", p.trim, null, 0f, false, null, null, 0.6f, 0.85f, null, 0f);
                lit($"M_{e}_Mask", p.mask, null, 0f, false, null, null, 0.55f, 0f, null, 0f);
                lit($"M_{e}_Glow", p.glow, null, 0f, false, null, p.glow * 3.2f, 0.5f, 0f, null, 2.5f);
                lit($"M_{e}_Stone", new Color(0.55f, 0.5f, 0.45f), tex("T_Stone"), 0f, false, tex("T_Cracks"), p.glow * 1.2f, 0.15f, 0f, null, 1.5f);
                lit($"M_{e}_Wood", new Color(0.24f, 0.16f, 0.1f), tex("T_Cloth"), 0f, false, null, null, 0.3f, 0f, null, 0f);
            }
        }

        public static void BuildAll()
        {
            foreach (var e in Elements)
            {
                string fbx = $"{ModelDir}/Mage_{e}.fbx";
                if (!File.Exists(fbx)) { Debug.LogWarning($"EG_MAGE missing {fbx} (run ArtSource/blender/build_mages.py)"); continue; }
                ConfigureImporter(fbx, e);
                BuildPrefab(fbx, e);
            }
        }

        static void ConfigureImporter(string fbx, string element)
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(fbx);
            imp.globalScale = 1f;
            imp.useFileScale = true;
            imp.animationType = ModelImporterAnimationType.Generic;
            imp.importAnimation = true;
            imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            foreach (var slot in Slots)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>($"Assets/_Project/Resources/Materials/M_{element}_{slot}.mat");
                if (mat != null) imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), slot), mat);
            }
            var takes = imp.importedTakeInfos;
            imp.clipAnimations = takes.Select(t =>
            {
                string n = ClipName(t.name);
                return new ModelImporterClipAnimation
                {
                    name = n, takeName = t.name, firstFrame = t.startTime * t.sampleRate, lastFrame = t.stopTime * t.sampleRate,
                    loopTime = n is "idle" or "move", lockRootPositionXZ = true, keepOriginalPositionXZ = true,
                };
            }).ToArray();
            imp.SaveAndReimport();
        }

        static string ClipName(string take)
        {
            string lower = take.ToLowerInvariant();
            foreach (var c in Clips) if (lower.EndsWith(c) || lower.Contains("|" + c) || lower.Contains("_" + c)) return c;
            return lower;
        }

        static void BuildPrefab(string fbx, string element)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var clips = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToArray();
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = $"Mage_{element}";
            if (go.GetComponent<Animator>() == null) go.AddComponent<Animator>();
            go.GetComponent<Animator>().applyRootMotion = false;
            var rig = go.AddComponent<MageRig>();
            AnimationClip Find(string n) => clips.FirstOrDefault(c => c.name == n);
            rig.Idle = Find("idle"); rig.Move = Find("move"); rig.Cast = Find("cast"); rig.Dash = Find("dash"); rig.Hit = Find("hit"); rig.Death = Find("death");
            rig.CastPoint = go.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "CastPoint");
            rig.Renderers = go.GetComponentsInChildren<Renderer>();
            foreach (var r in rig.Renderers) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            Directory.CreateDirectory(OutDir);
            PrefabUtility.SaveAsPrefabAsset(go, $"{OutDir}/Mage_{element}.prefab");
            UnityEngine.Object.DestroyImmediate(go);
            Debug.Log($"EG_MAGE built Mage_{element}: clips={string.Join(",", clips.Select(c => c.name))} renderers={rig.Renderers.Length} castPoint={(rig.CastPoint != null)}");
        }
    }
}
