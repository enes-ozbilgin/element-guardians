using System;
using System.Text;
using EG.Client;
using NUnit.Framework;
using Status = EG.Client.Firewall.Status;

namespace EG.Tests
{
    /// T7 (SPEC-v3 §3.2, AC-A7): what Windows Firewall holds for the game's exe, read through PowerShell, and the
    /// scripts that ask and that add the permission. The elevated step itself is tried by hand (it needs a person).
    public class FirewallTests
    {
        const string Exe = @"C:\Users\Öğrenci Işık\Masaüstü Deneme\Öğrenci Oyun\ElementGuardians.exe";
        /// A path that tries everything a PowerShell string can be broken with: the plain quote, the curly ones
        /// PowerShell also takes for quotes, a variable, a subexpression and a backtick.
        const string Nasty = "C:\\Oyun'lar\\O\u2018Brien\u2019s \u201Agame\u201B\\$env:TEMP $(calc) `n\\ElementGuardians.exe";

        // ---------- reading the answer ----------

        [TestCase("ALLOW", Status.Allowed)]
        [TestCase("BLOCK", Status.Blocked)]
        [TestCase("NONE", Status.NoRule)]
        [TestCase("ALLOW\r\n", Status.Allowed)]
        [TestCase("  BLOCK  \n", Status.Blocked)]
        [TestCase("WARNING: something PowerShell had to say first\r\nNONE\r\n", Status.NoRule)]
        public void TheScriptsOwnWordsAreRead(string output, Status expected) => Assert.AreEqual(expected, Firewall.Parse(output));

        [TestCase(null)]
        [TestCase("")]
        [TestCase("\r\n")]
        [TestCase("ERROR")]                                     // the script's own word for "could not ask"
        [TestCase("allow")]                                     // not what the script writes
        [TestCase("ALLOWED")]
        [TestCase("Get-NetFirewallRule : Access is denied. ALLOW")]   // the word inside something else
        [TestCase("İzin ver")]                                  // a localised answer from some other tool
        public void AnythingElseIsUnknown(string output) => Assert.AreEqual(Status.Unknown, Firewall.Parse(output));

        // ---------- a path inside a script ----------

        [Test] public void APathBecomesOneLiteral()
        {
            Assert.AreEqual("'" + Exe + "'", Firewall.Quote(Exe), "Turkish letters and spaces need nothing");
            Assert.AreEqual("'C:\\O''Brien\\x.exe'", Firewall.Quote("C:\\O'Brien\\x.exe"));
        }

        /// PowerShell ends a single-quoted string at U+2018, U+2019, U+201A and U+201B as well.
        [Test] public void EveryCharacterPowerShellTakesForAQuoteIsDoubled()
        {
            string inner = Firewall.Quote(Nasty);
            inner = inner.Substring(1, inner.Length - 2);
            foreach (char quote in "'\u2018\u2019\u201A\u201B")
            {
                var runs = System.Text.RegularExpressions.Regex.Matches(inner, quote + "+");
                Assert.Greater(runs.Count, 0, $"U+{(int)quote:X4} is in the test path");
                foreach (System.Text.RegularExpressions.Match run in runs) Assert.AreEqual(0, run.Length % 2, $"U+{(int)quote:X4}: no single one may be left");
            }
        }

        // ---------- the scripts ----------

        [Test] public void AskingChangesNothing()
        {
            string script = Firewall.QueryScript(Exe);
            StringAssert.Contains(Firewall.Quote(Exe), script);
            foreach (var word in new[] { "ALLOW", "BLOCK", "NONE" }) StringAssert.Contains(word, script);
            foreach (var verb in new[] { "New-", "Remove-", "Set-", "Disable-", "Enable-", "RunAs" })
                StringAssert.DoesNotContain(verb, script, "the query must run without administrator rights and leave the rules alone");
        }

        [Test] public void TheElevatedScriptLiftsTheBlockAndAllowsInboundUdpForThisExeOnly()
        {
            string script = Firewall.ElevatedScript(Exe);
            StringAssert.Contains(Firewall.Quote(Exe), script);
            StringAssert.Contains("Remove-NetFirewallRule", script);
            StringAssert.Contains("'Block'", script, "only what blocks the game is removed");
            StringAssert.Contains("New-NetFirewallRule", script);
            foreach (var part in new[] { "-Direction Inbound", "-Protocol UDP", "-Action Allow", "-Program $exe" }) StringAssert.Contains(part, script);
        }

        [Test] public void TheFixAsksWindowsForConsentAndThenAsksAgain()
        {
            string script = Firewall.FixScript(Exe);
            StringAssert.Contains("-Verb RunAs", script);
            StringAssert.Contains(Firewall.Encode(Firewall.ElevatedScript(Exe)), script, "the elevated part travels encoded: no quoting to get wrong");
            StringAssert.EndsWith(Firewall.QueryScript(Exe), script, "whatever the person answered, the status shown is the one read afterwards");
            Assert.Less(Firewall.Arguments(script).Length, 30000, "a Windows command line holds 32 767 characters");
        }

        [Test] public void AScriptTravelsAsUtf16Base64()
        {
            string script = Firewall.QueryScript(Exe);
            Assert.AreEqual(script, Encoding.Unicode.GetString(Convert.FromBase64String(Firewall.Encode(script))));
            StringAssert.EndsWith("-EncodedCommand " + Firewall.Encode(script), Firewall.Arguments(script));
            StringAssert.Contains("-NonInteractive", Firewall.Arguments(script));
        }

        // ---------- against the real PowerShell of this computer ----------

        /// The three scripts are PowerShell that parses, with the worst path there is. Parsed only, never run.
        [Test] public void TheScriptsAreValidPowerShellEvenWithANastyPath()
        {
            foreach (var script in new[] { Firewall.QueryScript(Nasty), Firewall.ElevatedScript(Nasty), Firewall.FixScript(Nasty) })
            {
                string check = "$e = $null; $t = $null; $src = [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('" + Firewall.Encode(script) + "'));" +
                               " [void][System.Management.Automation.Language.Parser]::ParseInput($src, [ref]$t, [ref]$e);" +
                               " $lit = @($t | Where-Object { $_.Kind -eq 'StringLiteral' -and $_.Value -like '*ElementGuardians.exe' });" +
                               " Write-Output \"errors=$($e.Count) literal=$($lit.Count -ge 1 -and $lit[0].Value -ceq [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('" + Firewall.Encode(Nasty) + "')))\"";
                StringAssert.Contains("errors=0 literal=True", Firewall.RunScript(check, 60000), "the path must arrive as the one literal it is");
            }
        }

        /// The real query, start to end, for an exe no rule can exist for.
        [Test] public void AnExeWindowsHasNeverSeenHasNoRule() =>
            Assert.AreEqual(Status.NoRule, Firewall.Query(@"C:\eg-test-no-such-folder\" + Guid.NewGuid().ToString("N") + ".exe").Result);

        [Test] public void AScriptThatCannotRunIsAnEmptyAnswerNotAnException()
        {
            Assert.AreEqual("", Firewall.RunScript("Start-Sleep -Seconds 30", 500), "one that does not finish in time is ended");
            Assert.AreEqual(Status.Unknown, Firewall.Parse(Firewall.RunScript("throw 'no'", 60000)));
        }
    }
}
