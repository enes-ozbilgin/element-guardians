using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EG.Client.Ui;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace EG.EditorTools
{
    /// T37 (SPEC-v3 §7.1): brings the UI's fonts, frames and icons in. Every font file under Art/Fonts gets a TMP SDF font
    /// asset beside it (dynamic, with every character of the text table added up front, so nothing is missing at run
    /// time); the frames in Art/Ui/Frames become 9-sliced sprites with the borders ArtSource/textures/gen_ui.py wrote; the
    /// icons in Art/Ui/Icons become sprites. T38: Resources/UiArt then points at all of it, for UiKit to load in a build; T90
    /// adds the logo's material; T109 the pictures in Art/Ui/Pictures (the level select's biomes).
    /// Menu EG/Import UI, or -executeMethod EG.EditorTools.UiImport.Run.
    public static class UiImport
    {
        public const string FontDir = "Assets/_Project/Art/Fonts", FrameDir = "Assets/_Project/Art/Ui/Frames", IconDir = "Assets/_Project/Art/Ui/Icons";
        public const string PictureDir = "Assets/_Project/Art/Ui/Pictures";
        public const string ArtAsset = "Assets/_Project/Resources/" + UiArt.Resource + ".asset";

        /// The game's fonts: headings in the serif, the rest in the sans.
        public const string Heading = FontDir + "/Cinzel/Cinzel-Variable SDF.asset";
        public const string Body = FontDir + "/FiraSans/FiraSans-Regular SDF.asset", BodyBold = FontDir + "/FiraSans/FiraSans-SemiBold SDF.asset";
        public static readonly string[] Fonts = { Heading, Body, BodyBold };

        [MenuItem("EG/Import UI (fonts, frames, icons)")]
        public static void Run()
        {
            AssetDatabase.Refresh();
            FontEngine.InitializeFontEngine();   // only making a font asset starts it: glyphs added to an existing one need it too
            foreach (var ttf in Directory.GetFiles(FontDir, "*.ttf", SearchOption.AllDirectories)) FontAsset(ttf.Replace('\\', '/'));
            var borders = Borders(Path.Combine(FrameDir, "borders.json"));
            foreach (var png in Directory.GetFiles(FrameDir, "*.png")) Sprite(png, borders.TryGetValue(Path.GetFileName(png), out var b) ? b : Vector4.zero);
            foreach (var png in Directory.GetFiles(IconDir, "*.png")) Sprite(png, Vector4.zero);
            foreach (var png in Directory.GetFiles(PictureDir, "*.png")) Sprite(png, Vector4.zero);
            Gather();
            AssetDatabase.SaveAssets();
            Debug.Log("EG_UI imported fonts, frames and icons");
        }

        /// Resources/UiArt: the fonts, frames and icons the game loads at run time (UiKit.Art).
        static void Gather()
        {
            var art = AssetDatabase.LoadAssetAtPath<UiArt>(ArtAsset);
            if (art == null) { art = ScriptableObject.CreateInstance<UiArt>(); AssetDatabase.CreateAsset(art, ArtAsset); }
            art.Heading = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Heading);
            art.Body = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Body);
            art.Bold = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(BodyBold);
            Sprite Frame(string name) => AssetDatabase.LoadAssetAtPath<Sprite>($"{FrameDir}/{name}.png");
            (art.Panel, art.Button, art.Tab, art.TabOn) = (Frame("panel"), Frame("button"), Frame("tab"), Frame("tab_selected"));
            (art.Track, art.Fill, art.Handle, art.Focus) = (Frame("slider_track"), Frame("slider_fill"), Frame("slider_handle"), Frame("focus"));
            art.Icons = Sprites(IconDir);
            art.Parts = Sprites(FrameDir);   // T90: every frame by its name, the main menu's and the HUD's parts among them
            art.Pictures = Sprites(PictureDir);
            art.Logo = LogoMaterial(art.Heading);
            EditorUtility.SetDirty(art);
        }

        static Sprite[] Sprites(string dir) => Directory.GetFiles(dir, "*.png").OrderBy(p => p, System.StringComparer.Ordinal)
            .Select(p => AssetDatabase.LoadAssetAtPath<Sprite>(p.Replace('\\', '/'))).ToArray();

        /// T90: the logo's material, beside the heading font: the font's own (its atlas) with a soft shadow under the letters.
        /// An asset UiArt points at, so a build keeps the shadow's shader variant.
        static Material LogoMaterial(TMP_FontAsset font)
        {
            string path = Heading.Substring(0, Heading.Length - ".asset".Length) + " Logo.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(font.material); AssetDatabase.CreateAsset(mat, path); }
            else mat.CopyPropertiesFromMaterial(font.material);
            mat.EnableKeyword(ShaderUtilities.Keyword_Underlay);
            mat.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(0f, 0f, 0f, 0.8f));
            mat.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0.35f);
            mat.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.45f);
            mat.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0.25f);
            mat.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.55f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// Every character the text table shows, in either language, and the credits (T47) (and the whole Turkish alphabet).
        public static string TableCharacters() =>
            new string(EG.Client.Ui.Strings.All.SelectMany(e => e.tr + e.en).Concat(CreditsBuild.Build().Shown)
                .Concat(EG.Client.Ui.Strings.All.SelectMany(e => e.tr.ToUpper(new System.Globalization.CultureInfo("tr-TR")) + e.en.ToUpperInvariant()))   // headings and buttons (T52: Â)
                .Concat("ABCÇDEFGĞHIİJKLMNOÖPRSŞTUÜVYZabcçdefgğhıijklmnoöprsştuüvyz0123456789")
                .Where(c => !char.IsWhiteSpace(c)).Distinct().ToArray());

        static void FontAsset(string ttf)
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>(ttf);
            string path = ttf.Substring(0, ttf.Length - ".ttf".Length) + " SDF.asset";
            var asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (asset == null)
            {
                asset = TMP_FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
                asset.name = Path.GetFileNameWithoutExtension(path);
                AssetDatabase.CreateAsset(asset, path);
                asset.atlasTextures[0].name = asset.name + " Atlas";
                AssetDatabase.AddObjectToAsset(asset.atlasTextures[0], asset);
                asset.material.name = asset.name + " Material";
                AssetDatabase.AddObjectToAsset(asset.material, asset);
            }
            // Kept in the asset, builds included: TMP would otherwise empty a dynamic atlas before every build, and the glyphs
            // are drawn on the GPU (an editor run with -nographics cannot add them back).
            var so = new SerializedObject(asset);
            so.FindProperty("m_ClearDynamicDataOnBuild").boolValue = false;
            so.ApplyModifiedPropertiesWithoutUndo();
            bool all = asset.TryAddCharacters(TableCharacters(), out string missing);
            if (!all) Debug.LogError($"EG_UI {path}: could not add {missing} (run without -nographics: the glyphs are drawn on the GPU)");
            EditorUtility.SetDirty(asset);
            foreach (var atlas in asset.atlasTextures)   // a dynamic atlas that grew a second page keeps it too
                if (atlas != null && !AssetDatabase.Contains(atlas)) { atlas.name = asset.name + " Atlas"; AssetDatabase.AddObjectToAsset(atlas, asset); }
        }

        static void Sprite(string png, Vector4 border)
        {
            var imp = (TextureImporter)AssetImporter.GetAtPath(png.Replace('\\', '/'));
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.mipmapEnabled = false;
            imp.alphaIsTransparency = true;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.filterMode = FilterMode.Bilinear;
            imp.textureCompression = TextureImporterCompression.Uncompressed;   // small UI art: exact gold edges
            imp.spriteBorder = border;
            imp.SaveAndReimport();
        }

        /// gen_ui.py's borders.json: { "panel.png": [left, bottom, right, top], ... }.
        static Dictionary<string, Vector4> Borders(string path)
        {
            var result = new Dictionary<string, Vector4>();
            foreach (Match m in Regex.Matches(File.ReadAllText(path), "\"([^\"]+)\"\\s*:\\s*\\[\\s*(\\d+)\\s*,\\s*(\\d+)\\s*,\\s*(\\d+)\\s*,\\s*(\\d+)\\s*\\]"))
                result[m.Groups[1].Value] = new Vector4(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value));
            return result;
        }
    }
}
