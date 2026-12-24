using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// T37 (SPEC-v3 §13: every third-party file is written into docs/ASSETS.md before it enters the repo): every file under
    /// Art/Fonts and Art/Ui has a row in the table with its source and licence (CC0, OFL, or made for the project), and
    /// the table names no file that is not there.
    public class AssetsTableTests
    {
        static readonly string[] Folders = { "Fonts", "Ui", "Textures/Ground" };   // T55, T61: the ground photos
        static readonly string[] Licences = { "CC0", "OFL", "Proje için üretildi" };

        [Test] public void EveryFontAndUiFileIsInTheTableAndNothingElse()
        {
            string art = Path.Combine(Application.dataPath, "_Project", "Art");
            var rows = File.ReadAllLines(Path.Combine(Application.dataPath, "..", "..", "docs", "ASSETS.md")).Where(l => l.StartsWith("|")).ToList();
            var files = Folders.SelectMany(f => Directory.GetFiles(Path.Combine(art, f), "*", SearchOption.AllDirectories))
                .Where(p => !p.EndsWith(".meta")).Select(p => p.Substring(art.Length + 1).Replace('\\', '/')).ToList();
            Assert.Greater(files.Count, 60, "fonts, frames and at least 40 icons");
            var unlisted = files.Where(f => !rows.Any(r => r.Contains("`" + f + "`") && Licences.Any(r.Contains))).ToList();
            CollectionAssert.IsEmpty(unlisted, "no row with a licence for: " + string.Join(", ", unlisted));
            var named = rows.SelectMany(r => Regex.Matches(r, "`((?:Fonts|Ui|Textures/Ground)/[^`]+)`").Cast<Match>().Select(m => m.Groups[1].Value)).ToList();
            CollectionAssert.IsEmpty(named.Where(n => !files.Contains(n)).ToList(), "rows for files that are not there");
        }

        /// T72 (AC-S4): every sound file of the game has its row, with its source and a CC0 licence (an attribution licence
        /// only with the team's approval: none so far), and no row names a sound that is not there. Paths are under
        /// Assets/_Project; the libraries' own files (FishNet's demo sounds among them) are the first table's rows.
        [Test] public void EverySoundFileIsInTheTableAndNothingElse()
        {
            string project = Path.Combine(Application.dataPath, "_Project");
            var rows = File.ReadAllLines(Path.Combine(Application.dataPath, "..", "..", "docs", "ASSETS.md")).Where(l => l.StartsWith("|")).ToList();
            var sounds = Directory.GetFiles(project, "*", SearchOption.AllDirectories)
                .Where(p => SoundTypes.Contains(Path.GetExtension(p).ToLowerInvariant()))
                .Select(p => p.Substring(project.Length + 1).Replace('\\', '/')).ToList();
            Assert.GreaterOrEqual(sounds.Count, 9, "the music");
            var unlisted = sounds.Where(f => !rows.Any(r => r.Contains("`" + f + "`") && r.Contains("CC0"))).ToList();
            CollectionAssert.IsEmpty(unlisted, "no row with a CC0 licence for: " + string.Join(", ", unlisted));
            var named = rows.SelectMany(r => Regex.Matches(r, "`(Resources/Audio/[^`]+)`").Cast<Match>().Select(m => m.Groups[1].Value)).ToList();
            CollectionAssert.IsEmpty(named.Where(n => !sounds.Contains(n)).ToList(), "rows for sounds that are not there");
        }

        static readonly string[] SoundTypes = { ".ogg", ".wav", ".mp3", ".aif", ".aiff", ".flac", ".mod", ".it", ".s3m", ".xm" };   // what Unity imports as audio

        /// SPEC-v3 §7.1: an icon set of 40 or more (elements, weapon kinds, items, stats, the interface).
        [Test] public void TheIconSetCoversTheGame()
        {
            string icons = Path.Combine(Application.dataPath, "_Project", "Art", "Ui", "Icons");
            var names = Directory.GetFiles(icons, "*.png").Select(Path.GetFileNameWithoutExtension).ToList();
            Assert.GreaterOrEqual(names.Count, 40);
            foreach (var e in new[] { "fire", "water", "earth", "air" }) CollectionAssert.Contains(names, "element_" + e);
            foreach (var w in new[] { "book", "sword", "staff" }) CollectionAssert.Contains(names, "weapon_" + w);
            foreach (var i in new[] { "health_potion", "mana_potion", "phoenix_rune" }) CollectionAssert.Contains(names, "item_" + i);
            foreach (var s in new[] { "strength", "magic", "vitality", "agility", "luck" }) CollectionAssert.Contains(names, "stat_" + s);
        }
    }
}
