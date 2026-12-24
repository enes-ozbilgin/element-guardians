using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace EG.Net
{
    /// Command-line switches shared by server and client builds.
    public static class GameArgs
    {
        static readonly string[] Args = Environment.GetCommandLineArgs();

        public static bool Has(string name) => Array.IndexOf(Args, name) >= 0;

        public static string Get(string name, string fallback = null) => Get(Args, name, fallback);

        /// The argument after `name` in `args`; `fallback` when the flag is absent or comes last.
        public static string Get(string[] args, string name, string fallback = null)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        public static int GetInt(string name, int fallback) =>
            int.TryParse(Get(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

        public static float GetFloat(string name, float fallback) =>
            float.TryParse(Get(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

        /// T83 (AC-P5): -culture tr-TR | en-US: the culture the process runs in, in place of Windows' own (a Turkish and an
        /// English Windows on one machine). Null without the flag, or for a name no culture has.
        public static CultureInfo Culture(string[] args)
        {
            string name = Get(args, "-culture");
            if (name == null) return null;
            try { return CultureInfo.GetCultureInfo(name); }
            catch (CultureNotFoundException) { return null; }
        }

#if UNITY_SERVER
        public static bool IsServer => true;
#else
        public static bool IsServer => Has("-server");
#endif

        /// The version this process says it is. Development builds can lie with -fake-version (the version scenario).
        public static string Version =>
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            Get("-fake-version") ??
#endif
            UnityEngine.Application.version;

        public static ushort Port => (ushort)GetInt("-port", 7770);
        public static string EventLogPath => Get("-eventlog");
        public static string NetSim => Get("-netsim", "local");
    }

    /// What the game tells the server it starts for itself (SPEC-v3 §3.1): where to listen, whose child it is and
    /// where its data lives. Parsed from an argument list, so the rules are tested without a process.
    public sealed class ServerOptions
    {
        /// Addresses to listen on; null: every interface. A -bind in one family leaves the other on loopback.
        public string BindV4, BindV6;
        /// The -bind text that was not an address (the server then stays on loopback); null when there was none.
        public string BindRejected;
        /// The process that started this server: when it is gone the server saves and ends. 0: nobody.
        public int ParentPid;
        /// Saves, settings and logs live under DataRoot. SavesRoot is where saves/ goes (-saves moves only that, for tests).
        public string DataRoot, SavesRoot;
        /// The game started this server for one game (-hosted): when its host leaves, it saves and ends.
        public bool Hosted;

        static ServerOptions _current;
        /// This process's own options (first read on the main thread: the default root is Unity's per-user data folder).
        public static ServerOptions Current => _current ??= Parse(Environment.GetCommandLineArgs(), UnityEngine.Application.persistentDataPath);

        public static ServerOptions Parse(string[] args, string defaultDataRoot)
        {
            var o = new ServerOptions { DataRoot = PathOf(args, "-data-root", defaultDataRoot), Hosted = Array.IndexOf(args, "-hosted") >= 0 };
            o.SavesRoot = PathOf(args, "-saves", o.DataRoot);
            // Digits only: a sign, a fraction or an overflow is not a process id.
            if (int.TryParse(GameArgs.Get(args, "-parent-pid"), NumberStyles.None, CultureInfo.InvariantCulture, out int pid)) o.ParentPid = pid;
            if (Array.IndexOf(args, "-bind") < 0) return o;

            string text = GameArgs.Get(args, "-bind", "");
            if (!IPAddress.TryParse(text, out var address)) o.BindRejected = text;   // a typo must not open the server up: loopback
            bool v6 = address != null && address.AddressFamily == AddressFamily.InterNetworkV6;
            o.BindV4 = address != null && !v6 ? address.ToString() : "127.0.0.1";
            o.BindV6 = v6 ? address.ToString() : "::1";
            return o;
        }

        /// Whether a connection's address is this computer itself. The game joins the server it started over loopback,
        /// so a -hosted server takes its first player from here for its host.
        public static bool IsLocal(string address) => IPAddress.TryParse(address, out var ip) && IPAddress.IsLoopback(ip);

        /// A path flag's value; blank counts as absent (a blank root would be the working directory).
        static string PathOf(string[] args, string name, string fallback)
        {
            string value = GameArgs.Get(args, name);
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }
    }
}
