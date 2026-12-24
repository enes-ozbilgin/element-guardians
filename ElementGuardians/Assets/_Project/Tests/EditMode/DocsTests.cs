using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// T85: the documents a person follows without the project's author. The two-computer checklist stays short and says
    /// what each step should show; the README runs only what a fresh clone ran (T84, AC-P3); the old launcher is gone.
    public class DocsTests
    {
        static string Repo(params string[] path) => Path.Combine(new[] { Application.dataPath, "..", ".." }.Concat(path).ToArray());

        [Test] public void TheTwoComputerChecklistHasAtMostFifteenStepsEachWithWhatItShouldShow()
        {
            var steps = File.ReadAllLines(Repo("docs", "PORTABILITY_CHECKLIST.md")).Where(l => Regex.IsMatch(l, @"^\d+\. ")).ToList();

            Assert.That(steps.Count, Is.InRange(5, 15), "steps");
            CollectionAssert.AreEqual(Enumerable.Range(1, steps.Count).Select(i => i + "."), steps.Select(s => s.Substring(0, s.IndexOf(' '))), "numbered 1, 2, 3 …");
            CollectionAssert.IsEmpty(steps.Where(s => !s.Contains("Beklenen:")).ToList(), "steps without their expected result");
        }

        /// Every command in the README's code blocks is one T84 ran in a fresh clone; the others are named in its text.
        [Test] public void TheReadmeRunsOnlyWhatAFreshCloneRan()
        {
            string[] ran = { "cd element-guardians/ElementGuardians", "Tools/run-tests.sh EditMode", "Tools/build.sh Release", "python Tools/package.py" };
            var commands = Regex.Matches(File.ReadAllText(Repo("README.md")).Replace("\r\n", "\n"), "```[a-z]*\n(.*?)```", RegexOptions.Singleline)
                .Cast<Match>().SelectMany(m => m.Groups[1].Value.Split('\n'))
                .Select(l => Regex.Replace(l, @"\s+#.*$", "").Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();

            CollectionAssert.IsSubsetOf(ran, commands, "the README builds, tests and packs");
            CollectionAssert.IsEmpty(commands.Where(c => !ran.Contains(c) && !c.StartsWith("git clone -c core.autocrlf=true ")).ToList(), "commands a fresh clone did not run");
        }

        /// T130 (AC-TN3): playing over the internet, in the zip's read-me: the playit.gg set-up in at most eight steps, each
        /// with what it should show, in Turkish and in English. A section ends at its first empty line.
        [TestCase("İNTERNETTEN OYNAMAK (playit.gg)", "Beklenen:")]
        [TestCase("PLAYING OVER THE INTERNET (playit.gg)", "Expected:")]
        public void TheReadMeSetsUpATunnelInAtMostEightStepsEachWithWhatItShouldShow(string heading, string expected)
        {
            var lines = File.ReadAllLines(Repo("docs", "OKU-BENI.txt")).ToList();
            int at = lines.IndexOf(heading);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), "the section " + heading);
            var steps = lines.Skip(at + 1).TakeWhile(l => l.Trim().Length > 0).Where(l => Regex.IsMatch(l, @"^\d+\. ")).ToList();

            Assert.That(steps.Count, Is.InRange(3, 8), "steps");
            CollectionAssert.AreEqual(Enumerable.Range(1, steps.Count).Select(i => i + "."), steps.Select(s => s.Substring(0, s.IndexOf(' '))), "numbered 1, 2, 3 …");
            CollectionAssert.IsEmpty(steps.Where(s => !s.Contains(expected)).ToList(), "steps without their expected result");
        }

        /// T130 (AC-TN3, AC-OJ5): two of the checklist's steps are played from two homes, through a playit.gg tunnel.
        [Test] public void TheTwoComputerChecklistHasTwoStepsOverTheInternet()
        {
            var steps = File.ReadAllLines(Repo("docs", "PORTABILITY_CHECKLIST.md")).Where(l => Regex.IsMatch(l, @"^\d+\. ")).ToList();
            Assert.AreEqual(2, steps.Count(s => s.Contains("playit")), "steps through the tunnel");
        }

        /// SPEC-v5 §0.0: a tunnel's real address lets anyone in while a game is hosted. The documents a person reads show
        /// example addresses only: one on a home network, a tunnel's name and its IP.
        [Test] public void TheDocumentsShowExampleAddressesOnly()
        {
            string[] examples = { "192.168.1.20:7770", "ornek-ad.ply.gg:12345", "203.0.113.7:12345" };
            var found = new[] { Repo("README.md"), Repo("docs", "OKU-BENI.txt"), Repo("docs", "PORTABILITY_CHECKLIST.md") }
                .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\b(\d{1,3}(\.\d{1,3}){3}|[\w-]+(\.[\w-]+)*\.ply\.gg)(:\d+)?").Cast<Match>())
                .Select(m => m.Value).Distinct().ToList();

            CollectionAssert.IsSubsetOf(found, examples);
        }

        [Test] public void TheOldLauncherIsGone()
        {
            Assert.IsFalse(File.Exists(Repo("Oyna.bat")), "the zip's exe is what a person opens");
            StringAssert.DoesNotContain("Oyna.bat", File.ReadAllText(Repo("README.md")));
        }
    }
}
