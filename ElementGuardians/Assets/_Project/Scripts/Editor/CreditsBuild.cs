using System;
using System.IO;
using System.Linq;
using System.Text;
using EG.Client.Ui;
using UnityEditor;
using UnityEngine;

namespace EG.EditorTools
{
    /// T47: the credits screen's text comes from docs/ASSETS.md alone: its credits table (heading key | name | licence
    /// file) and, in full, the licence files it names. EG/Build credits (or -executeMethod EG.EditorTools.CreditsBuild.Run)
    /// writes it to Resources/credits.json; StringsTests keeps that file in step with the table.
    public static class CreditsBuild
    {
        public const string OutPath = "Assets/_Project/Resources/" + Credits.Resource + ".json";
        const string Header = "| Bölüm | Ad | Lisans metni |";
        static readonly string Root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));   // the repo

        [MenuItem("EG/Build credits")]
        public static void Run()
        {
            File.WriteAllText(OutPath, Json(), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(OutPath);
            Debug.Log("EG_CREDITS wrote " + OutPath);
        }

        public static string Json() => JsonUtility.ToJson(Build(), true).Replace("\r\n", "\n") + "\n";

        /// The table's rows in order: a section for each heading key, a licence for each row that names a file.
        public static Credits Build()
        {
            var md = File.ReadAllLines(Path.Combine(Root, "docs", "ASSETS.md"));
            int at = Array.IndexOf(md, Header);
            if (at < 0) throw new InvalidDataException("docs/ASSETS.md has no credits table: " + Header);
            var rows = md.Skip(at + 2).TakeWhile(l => l.StartsWith("|"))
                .Select(l => l.Split('|').Skip(1).Take(3).Select(c => c.Trim().Trim('`')).ToArray()).ToList();
            return new Credits
            {
                Sections = rows.GroupBy(r => r[0]).Select(g => new Credits.Section { Key = g.Key, Lines = g.Select(r => r[1]).ToArray() }).ToArray(),
                Licences = rows.Where(r => r[2] != "").Select(r => new Credits.Licence { Title = r[1], Text = Read(r[2]) }).ToArray(),
            };
        }

        /// A licence file as written, whatever line ends the checkout gave it.
        static string Read(string path) => File.ReadAllText(Path.Combine(Root, path)).Replace("\r\n", "\n").TrimEnd();
    }
}
