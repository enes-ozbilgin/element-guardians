using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EG.AI;
using EG.AI.BehaviorTree;
using EG.Core;
using UnityEditor;
using UnityEngine;

namespace EG.EditorTools
{
    /// Every behaviour tree as a Mermaid diagram in docs/bt/ (SPEC-v3 §4.2, plan §3.4), drawn from its Describe() text,
    /// for the report. BehaviorTreeTests fails when a page is out of date; then run (or EG > Export BT Diagrams)
    ///     Unity -batchmode -nographics -quit -projectPath . -executeMethod EG.EditorTools.BtDocs.Export
    /// and commit docs/bt/.
    public static class BtDocs
    {
        public static string Folder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "docs", "bt"));

        const string Footer = "Kutu: Selector ve Sequence (bellekli: süren çocuk bir sonraki tick'te kaldığı yerden devam eder) ile ReactiveSelector "
            + "(her tick ilk çocuktan yeniden bakar); altıgen: dekoratör; hap: koşul; yuvarlak köşe: eylem ve bekleme (30 tick = 1 sn). "
            + "Bu sayfayı `BtDocs.Export` ağacın kodundan üretir; elle düzenlenmez.";

        [MenuItem("EG/Export BT Diagrams")]
        public static void Export()
        {
            Directory.CreateDirectory(Folder);
            foreach (var old in Directory.GetFiles(Folder, "*.md")) File.Delete(old);   // a tree that is gone takes its page with it
            foreach (var (file, text) in Pages(EG.Data.ContentRegistry.Load().Build())) File.WriteAllText(Path.Combine(Folder, file), text);
            Debug.Log("EG_BT_DOCS " + Folder);
        }

        /// (file name, Markdown) for every tree: the three NPC archetypes, the AI player, bosses 1–4.
        public static IEnumerable<(string file, string text)> Pages(Content c)
        {
            foreach (Archetype a in Enum.GetValues(typeof(Archetype)))
            {
                var def = c.Enemies.Values.Where(e => e.Archetype == a).OrderBy(e => e.Id).First();
                string name = a.ToString().ToLowerInvariant();
                yield return ($"npc-{name}.md", Page($"NPC ağacı: {name}",
                    $"`NpcTrees.Build` kurar. Bekleme süreleri NPC'nin verisinden gelir; örnek veri: `{def.Key}`. `Tag` dalı sürerken NPC'nin durumunu (`NpcState`) yazar.",
                    NpcTrees.Build(def)));
            }
            yield return ("player.md", Page("AI oyuncu ağacı",
                "`AllyTrees.Build` kurar. Müttefik kipinde arkadaşını izler; lider kipinde (`-autoplay`, `CampaignSim`) level'ı kendisi yürür. İki kip aynı ağaçtır.",
                AllyTrees.Build()));
            var boss = c.Bosses.Values.Where(b => b.Policy == BossPolicy.Bt).OrderBy(b => b.Id).First();
            yield return ("boss.md", Page("Boss 1–4 ağacı",
                "`BtChooser` kurar; boss her saldırı seçiminde bir kez işletir. Eşikler her boss'un verisindendir: `MeleeCue`, `FarCue`, `ProjectileCue`, `BeamCue`.",
                new BtChooser(c, boss, Array.Empty<ushort>(), Array.Empty<bool>(), 0).Tree));
        }

        static string Page<T>(string title, string about, Node<T> tree) where T : IBlackboard =>
            $"# {title}\n\n{about}\n\n```mermaid\n{Mermaid(tree.Describe())}```\n\n{Footer}\n";

        /// Describe()'s indented lines as a top-down flowchart, each node under the line it is indented below.
        public static string Mermaid(string describe)
        {
            var sb = new StringBuilder("flowchart TD\n");
            var open = new List<string>();   // the last node seen at each depth: the parent of the next one deeper
            int n = 0;
            foreach (var line in describe.Split('\n'))
            {
                if (line.Length == 0) continue;
                string text = line.TrimStart(' ');
                int depth = (line.Length - text.Length) / 2;
                string id = "n" + n++, label = '"' + text.Replace("\"", "#quot;") + '"';
                string node = text.Substring(0, text.IndexOf(' ')) switch
                {
                    "Selector" or "Sequence" or "ReactiveSelector" => $"{id}[{label}]",
                    "Condition" => $"{id}([{label}])",
                    "Action" or "Wait" => $"{id}({label})",
                    _ => $"{id}{{{{{label}}}}}",   // a decorator
                };
                sb.Append("  ").Append(depth == 0 ? node : open[depth - 1] + " --> " + node).Append('\n');
                if (depth < open.Count) open[depth] = id; else open.Add(id);
            }
            return sb.ToString();
        }
    }
}
