using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace EG.Client
{
    /// Whether Windows Firewall lets a friend reach a game hosted here (SPEC-v3 §3.2, AC-A7), and the one-click way to
    /// allow it. Asked through PowerShell: netsh answers in the language of the Windows it runs on, so the scripts
    /// print words of their own. Asking needs no rights. Adding the permission does: Windows asks the person (UAC),
    /// and whatever they answer the game goes on.
    public static class Firewall
    {
        public enum Status { Unknown, Allowed, NoRule, Blocked }

        /// The name of the rule the game adds, so that adding it twice leaves one. One name whatever the language (T48: the
        /// product's English name; a rule an earlier build added as "Element Muhafızları" still allows the same exe).
        const string RuleName = "Element Guardians";
        const int QueryMs = 60_000, FixMs = 300_000;   // the fix waits for a person to answer Windows

        /// What a query's output says: the last line that is one of the script's three words. No such line (no
        /// PowerShell, an error, a module that is not there): unknown.
        public static Status Parse(string output)
        {
            var status = Status.Unknown;
            foreach (string line in (output ?? "").Split('\n'))
                switch (line.Trim())
                {
                    case "ALLOW": status = Status.Allowed; break;
                    case "BLOCK": status = Status.Blocked; break;
                    case "NONE": status = Status.NoRule; break;
                }
            return status;
        }

        /// `text` as a PowerShell single-quoted literal: nothing inside one is expanded, and each character PowerShell
        /// takes for a single quote (the plain one and four curly ones) is doubled, so a path cannot end it.
        public static string Quote(string text)
        {
            var quoted = new StringBuilder("'");
            foreach (char c in text)
            {
                quoted.Append(c);
                if (c == '\'' || (c >= '‘' && c <= '‛')) quoted.Append(c);
            }
            return quoted.Append('\'').ToString();
        }

        /// Prints ALLOW, BLOCK or NONE for inbound UDP to `exe` on the networks this computer is on now; ERROR when it
        /// cannot tell. A block wins over an allow, as it does in Windows. The path is compared here and not by
        /// -Program: Windows stores the paths of its own rules in lower case and that filter minds the case.
        // note: with two networks of different kinds (home and public) one covered kind counts for both;
        // check each kind separately if that shows up in the field.
        public static string QueryScript(string exe) =>
            "$ErrorActionPreference = 'Stop'\n" +
            "try {\n" +
            $"  $exe = {Quote(exe)}\n" +
            "  $kinds = @()\n" +
            "  try { $kinds = @(Get-NetConnectionProfile | ForEach-Object { if ($_.NetworkCategory -eq 'DomainAuthenticated') { 'Domain' } else { [string]$_.NetworkCategory } }) } catch { }\n" +
            "  $state = 'NONE'\n" +
            "  foreach ($filter in @(Get-NetFirewallApplicationFilter | Where-Object { $_.Program -ieq $exe })) {\n" +
            "    $rule = $filter | Get-NetFirewallRule\n" +
            "    if ([string]$rule.Direction -ne 'Inbound' -or [string]$rule.Enabled -ne 'True') { continue }\n" +
            "    $scope = [string]$rule.Profile\n" +
            "    if ($scope -ne 'Any' -and $kinds.Count -gt 0 -and -not ($kinds | Where-Object { $scope -match $_ })) { continue }\n" +
            "    $protocol = [string]($rule | Get-NetFirewallPortFilter).Protocol\n" +
            "    if ($protocol -ne 'UDP' -and $protocol -ne 'Any') { continue }\n" +
            "    if ([string]$rule.Action -eq 'Block') { $state = 'BLOCK'; break }\n" +
            "    $state = 'ALLOW'\n" +
            "  }\n" +
            "  Write-Output $state\n" +
            "} catch { Write-Output 'ERROR' }\n";

        /// What runs with administrator rights, and all that does: the inbound rules that block `exe` go (Windows adds
        /// them when its own question is refused), the game's earlier rule goes, and one rule allows inbound UDP to it.
        public static string ElevatedScript(string exe) =>
            "$ErrorActionPreference = 'Stop'\n" +
            $"$exe = {Quote(exe)}\n" +
            $"$name = {Quote(RuleName)}\n" +
            "foreach ($filter in @(Get-NetFirewallApplicationFilter | Where-Object { $_.Program -ieq $exe })) {\n" +
            "  $rule = $filter | Get-NetFirewallRule\n" +
            "  if ([string]$rule.Direction -eq 'Inbound' -and ([string]$rule.Action -eq 'Block' -or $rule.DisplayName -eq $name)) { $rule | Remove-NetFirewallRule }\n" +
            "}\n" +
            "New-NetFirewallRule -DisplayName $name -Direction Inbound -Program $exe -Protocol UDP -Action Allow -Profile Any | Out-Null\n";

        /// Starts the elevated script (Windows asks for consent; a refusal is an error that is let go) and then asks
        /// again: the status shown afterwards is the one that is true.
        public static string FixScript(string exe) =>
            $"try {{ Start-Process -FilePath {Quote(PowerShellPath)} -Verb RunAs -WindowStyle Hidden -Wait -ArgumentList {Quote(Arguments(ElevatedScript(exe)))} }} catch {{ }}\n" +
            QueryScript(exe);

        /// A script as PowerShell's -EncodedCommand takes it: no quoting on the way, and any letter survives.
        public static string Encode(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

        public static string Arguments(string script) => "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Encode(script);

        /// Windows PowerShell by its full path: the one in the system folder, never one found next to the game.
        static string PowerShellPath => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

        /// Runs a script without a window and returns what it printed; "" when it could not run or did not finish.
        public static string RunScript(string script, int timeoutMs)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(PowerShellPath, Arguments(script)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                var output = process.StandardOutput.ReadToEndAsync();
                if (process.WaitForExit(timeoutMs)) return output.Result;
                process.Kill();
                return "";
            }
            catch (Exception) { return ""; }   // no PowerShell, no right to start it, it ended under our hands: the game goes on without the answer
        }

        /// Both run in the background (the query takes seconds, the fix as long as the person takes) and never fail.
        public static Task<Status> Query(string exe) => Task.Run(() => Parse(RunScript(QueryScript(exe), QueryMs)));
        public static Task<Status> Fix(string exe) => Task.Run(() => Parse(RunScript(FixScript(exe), FixMs)));
    }
}
