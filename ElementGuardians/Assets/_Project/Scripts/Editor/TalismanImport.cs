using System.Linq;
using EG.Core;
using EG.Data;
using UnityEditor;
using UnityEngine;

namespace EG.EditorTools
{
    /// The biome talismans (T47, SPEC-v2 §13.4, Should): one sold at each biome's altar. An existing asset keeps its values.
    /// Batchmode: -executeMethod EG.EditorTools.TalismanImport.Build
    public static class TalismanImport
    {
        const string Dir = "Assets/_Project/Data/Talismans";

        // replaces: a biome shop sells 2-3 things of its own (AC-S3); the Highland's talisman takes the T2 sword's place,
        // which the Highland elite still drops.
        static readonly (string biome, TalismanDef def, int price, ushort replaces)[] Kits =
        {
            ("highland", new TalismanDef { Id = 981, Key = "talisman.wind", Name = "Rüzgâr Tılsımı", Speed = 0.05f }, 120, 705),
            ("forest", new TalismanDef { Id = 982, Key = "talisman.root", Name = "Kök Tılsımı", MaxHp = 20 }, 140, 0),
            ("desert", new TalismanDef { Id = 983, Key = "talisman.sun", Name = "Güneş Tılsımı", Spell = 0.1f }, 200, 0),
            ("tundra", new TalismanDef { Id = 984, Key = "talisman.frost", Name = "Kırağı Tılsımı", Resist = Element.Water, ResistCut = 0.1f }, 180, 0),
            ("volcano", new TalismanDef { Id = 985, Key = "talisman.ember", Name = "Kor Tılsımı", Resist = Element.Fire, ResistCut = 0.15f }, 200, 0),
        };

        public static void Build()
        {
            var registry = AssetDatabase.LoadAssetAtPath<ContentRegistry>("Assets/_Project/Resources/ContentRegistry.asset");
            System.IO.Directory.CreateDirectory(Dir);
            foreach (var (biome, def, price, replaces) in Kits)
            {
                string path = $"{Dir}/{def.Key}.asset";
                var asset = AssetDatabase.LoadAssetAtPath<TalismanAsset>(path);
                if (asset == null) { asset = ScriptableObject.CreateInstance<TalismanAsset>(); asset.Def = def; AssetDatabase.CreateAsset(asset, path); }
                if (!registry.Talismans.Contains(asset)) registry.Talismans.Add(asset);
                var shop = AssetDatabase.LoadAssetAtPath<ShopAsset>($"Assets/_Project/Data/Shops/shop.{biome}.asset");
                var entries = shop.Def.Entries.Where(e => e.Id != replaces).ToList();
                if (!entries.Exists(e => e.Id == def.Id)) entries.Add(new ShopEntry { Id = def.Id, Price = price });
                shop.Def.Entries = entries.ToArray();
                EditorUtility.SetDirty(shop);
            }
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssets();
        }
    }
}
