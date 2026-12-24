using System.IO;
using EG.Net;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Managing.Server;
using FishNet.Managing.Transporting;
using FishNet.Object;
using FishNet.Transporting.Tugboat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EG.EditorTools
{
    /// Rebuilds everything that is wired by code: texture import settings, runtime materials, network prefabs,
    /// the Boot scene and mage prefabs. Idempotent. Batchmode: -executeMethod EG.EditorTools.ProjectSetup.Run
    public static class ProjectSetup
    {
        const string Art = "Assets/_Project/Art";
        const string Tex = Art + "/Textures";
        const string ResMaterials = "Assets/_Project/Resources/Materials";
        const string Prefabs = "Assets/_Project/Prefabs";

        [MenuItem("EG/Run Project Setup")]
        public static void Run()
        {
            EditorUserBuildSettings.standaloneBuildSubtarget = StandaloneBuildSubtarget.Player;
            ImportTmpEssentials();
            ConfigureTextures();
            BuildMaterials();
            var (avatar, match) = BuildNetworkPrefabs();
            BuildBootScene(avatar, match);
            MageImport.BuildAll();
            BiomeImport.BuildAll();
            BossImport.BuildAll();
            AssetDatabase.SaveAssets();
            Debug.Log("EG_SETUP done");
        }

        /// TMP essentials are committed under Assets/TextMesh Pro. (AssetDatabase.ImportPackage is asynchronous and
        /// does nothing in batchmode; the one-time import used the -importPackage command-line switch.)
        static void ImportTmpEssentials()
        {
            if (!AssetDatabase.IsValidFolder("Assets/TextMesh Pro"))
                Debug.LogError("EG_SETUP: Assets/TextMesh Pro missing. Run Unity once with -importPackage \"<ugui package>/Package Resources/TMP Essential Resources.unitypackage\"");
        }

        static void ConfigureTextures()
        {
            AssetDatabase.Refresh();
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Tex }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.StartsWith(Tex + "/Ground/")) continue;   // the ground's photos repeat with mipmaps: BiomeImport.Ground sets them (T55)
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                string name = Path.GetFileNameWithoutExtension(path);
                bool repeat = name is "T_Stone" or "T_Cracks" or "T_Cloth" or "T_Runes";
                imp.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                if (name is "T_Runes") imp.wrapModeV = TextureWrapMode.Clamp;
                imp.mipmapEnabled = repeat;
                imp.alphaIsTransparency = !repeat;
                imp.sRGBTexture = true;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                imp.SaveAndReimport();
            }
        }

        static Texture2D T(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>($"{Tex}/{name}.png");

        static Material Mat(string name, string shader)
        {
            Directory.CreateDirectory(ResMaterials);
            string path = $"{ResMaterials}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find(shader);
            return m;
        }

        static void Effect(string name, Texture2D tex, Color color, bool additive)
        {
            var m = Mat(name, "EG/Effect");
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", color);
            m.SetFloat("_SrcBlend", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.renderQueue = additive ? 3100 : 3000;
            EditorUtility.SetDirty(m);
        }

        static Material Lit(string name, Color baseColor, Texture2D baseMap = null, float worldUv = 0f, bool vertexColor = false,
            Texture2D emissionMap = null, Color? emission = null, float smoothness = 0.25f, float metallic = 0f, Vector2? emissionTiling = null, float pulse = 0f)
        {
            var m = Mat(name, "EG/Stylized");
            m.SetColor("_BaseColor", baseColor);
            m.SetTexture("_BaseMap", baseMap);
            m.SetFloat("_WorldUV", worldUv);
            m.SetFloat("_VertexColor", vertexColor ? 1f : 0f);
            m.SetTexture("_EmissionMap", emissionMap != null ? emissionMap : Texture2D.whiteTexture);
            m.SetTextureScale("_EmissionMap", emissionTiling ?? Vector2.one);
            m.SetColor("_EmissionColor", emission ?? Color.black);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Pulse", pulse);
            m.SetColor("_RimColor", Color.black);
            EditorUtility.SetDirty(m);
            return m;
        }

        static void BuildMaterials()
        {
            Effect("M_Glow", T("T_Glow"), Color.white, true);
            Effect("M_Particle", T("T_Particle"), Color.white, true);
            Effect("M_Flake", T("T_Particle"), Color.white, false);   // T66: snow, drawn over the ground (Vfx.Fall)
            Effect("M_Beam", T("T_Beam"), Color.white, true);
            Effect("M_Line", T("T_Beam"), Color.white, true);
            Effect("M_Decal", T("T_DiscFill"), Color.white, false);
            Effect("M_DecalAdd", T("T_RingBand"), Color.white, true);
            Effect("M_RuneGlow", T("T_Runes"), Color.white, true);

            Lit("M_Stone", new Color(0.78f, 0.76f, 0.74f), T("T_Stone"), worldUv: 0.28f, vertexColor: true, smoothness: 0.18f);
            Lit("M_StoneDark", new Color(0.12f, 0.12f, 0.14f), T("T_Stone"), worldUv: 0.2f, smoothness: 0.1f);
            Lit("M_Rune", new Color(0.18f, 0.18f, 0.2f), null, emissionMap: T("T_Runes"), emission: Color.black, smoothness: 0.3f, pulse: 1.2f);
            Lit("M_GuardianStone", new Color(0.62f, 0.6f, 0.66f), T("T_Stone"), smoothness: 0.25f, emissionMap: T("T_Cracks"), emission: Color.black, emissionTiling: new Vector2(0.9f, 0.9f));
            Lit("M_GuardianCore", Color.white, null, emission: Color.white, smoothness: 0.9f);
            Lit("M_GuardianRing", new Color(0.45f, 0.43f, 0.48f), T("T_Stone"), emissionMap: T("T_Runes"), emission: new Color(0.9f, 0.35f, 1f) * 1.4f, smoothness: 0.3f, emissionTiling: new Vector2(4f, 1f));
            Lit("M_SpellCore", Color.white, null, emission: Color.white, smoothness: 0.6f);
            MageImport.BuildMaterials(Lit, T);
            BiomeImport.BuildMaterials(Lit, T);
            BossImport.BuildMaterials(Lit, T);
        }

        static (PlayerAvatar, MatchServer) BuildNetworkPrefabs()
        {
            Directory.CreateDirectory(Prefabs);

            var avatarGo = new GameObject("PlayerAvatar");
            avatarGo.AddComponent<NetworkObject>();
            // No NetworkTransform: poses come from MatchServer snapshots (see SnapshotClock).
            avatarGo.AddComponent<PlayerAvatar>();
            var avatar = PrefabUtility.SaveAsPrefabAsset(avatarGo, $"{Prefabs}/PlayerAvatar.prefab").GetComponent<PlayerAvatar>();
            Object.DestroyImmediate(avatarGo);

            var matchGo = new GameObject("MatchServer");
            matchGo.AddComponent<NetworkObject>();
            var ms = matchGo.AddComponent<MatchServer>();
            var mso = new SerializedObject(ms);
            mso.FindProperty("_avatarPrefab").objectReferenceValue = avatar;
            mso.ApplyModifiedPropertiesWithoutUndo();
            var match = PrefabUtility.SaveAsPrefabAsset(matchGo, $"{Prefabs}/MatchServer.prefab").GetComponent<MatchServer>();
            Object.DestroyImmediate(matchGo);

            string listPath = $"{Prefabs}/SpawnablePrefabs.asset";
            var list = AssetDatabase.LoadAssetAtPath<SinglePrefabObjects>(listPath);
            if (list == null) { list = ScriptableObject.CreateInstance<SinglePrefabObjects>(); AssetDatabase.CreateAsset(list, listPath); }
            list.Clear();
            list.AddObject(match.GetComponent<NetworkObject>());
            list.AddObject(avatar.GetComponent<NetworkObject>());
            EditorUtility.SetDirty(list);
            AssetDatabase.SaveAssets();
            return (avatar, match);
        }

        static void BuildBootScene(PlayerAvatar avatar, MatchServer match)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("NetworkManager");
            var nm = go.AddComponent<NetworkManager>();
            var tm = go.AddComponent<TransportManager>();
            var tugboat = go.AddComponent<Tugboat>();
            tm.Transport = tugboat;
            var server = go.AddComponent<ServerManager>();
            var sso = new SerializedObject(server);
            sso.FindProperty("_startOnHeadless").boolValue = false;          // NetBootstrap decides
            sso.ApplyModifiedPropertiesWithoutUndo();
            nm.SpawnablePrefabs = AssetDatabase.LoadAssetAtPath<SinglePrefabObjects>($"{Prefabs}/SpawnablePrefabs.asset");
            var boot = go.AddComponent<NetBootstrap>();
            var bso = new SerializedObject(boot);
            bso.FindProperty("_matchServerPrefab").objectReferenceValue = match;
            bso.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, BuildScript.BootScene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BuildScript.BootScene, true) };
        }
    }
}
