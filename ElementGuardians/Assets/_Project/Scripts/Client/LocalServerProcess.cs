using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using EG.Client.Ui;
using EG.Net;

namespace EG.Client
{
    /// The dedicated server the game starts for itself (SPEC-v3 §3.1): its own exe once more, headless, as a child
    /// process. Single player and "host a game" both play through it, so the rules run in one place either way.
    public sealed class LocalServerProcess
    {
        public enum State { Off, Starting, Ready, Stopping }

        public const int PortCount = 10;
        /// A server not listening after ReadySeconds has failed. One still running GraceSeconds after its game ended is killed.
        public const float ReadySeconds = 15f, GraceSeconds = 2f;

        public State Current { get; private set; }
        public int Port { get; private set; }
        /// Why the last start failed, in the player's words; null when it did not.
        public string Error { get; private set; }
        public event Action Changed;

        Process _process;
        string _dataRoot;
        readonly Stopwatch _clock = new();   // since the start; while stopping, since the stop
        long _nextLook;

        /// Starts a server on the first free port and returns at once: Current turns Ready later, or Off with an Error.
        /// `solo`: one person and the AI ally, reachable from this computer only. Only from Off: a server that is still
        /// stopping has to be gone first (Changed tells).
        public void Start(bool solo)
        {
            if (Current != State.Off) return;
            Error = null;
            var address = solo ? IPAddress.Loopback : IPAddress.Any;
            Port = PickPort(port => IsFree(port, address), solo);
            if (Port < 0) { Fail(Strings.T("server.no_port", FirstPort(solo), FirstPort(solo) + PortCount - 1)); return; }
            string exe = ExePath;
            if (!File.Exists(exe)) { Fail(Strings.T("server.no_exe", exe)); return; }
            try
            {
                _dataRoot = Path.GetFullPath(ServerOptions.Current.DataRoot);
                Directory.CreateDirectory(Path.Combine(_dataRoot, "logs"));
                File.Delete(EventLogPath(_dataRoot, Port));   // an earlier server's "started" line must not pass for this one's
                using var self = Process.GetCurrentProcess();
                _process = Process.Start(new ProcessStartInfo(exe, Arguments(Port, self.Id, _dataRoot, solo, GameArgs.Get("-culture"))) { UseShellExecute = false, CreateNoWindow = true });
            }
            catch (Exception e) { Fail(Strings.T("server.start_failed", e.Message, exe)); return; }   // no exe, no rights, a log somebody holds
            _clock.Restart(); _nextLook = 0;
            EventLog.Begin("local_server", 0).Add("state", "starting").Add("port", Port).Add("pid", _process.Id).Add("solo", solo).End();
            Set(State.Starting);
        }

        /// Call every frame.
        public void Update()
        {
            if (Current == State.Starting && _clock.ElapsedMilliseconds >= _nextLook)
            {
                _nextLook = _clock.ElapsedMilliseconds + 100;
                bool exited = _process.HasExited;
                if (!exited && Says(EventLogPath(_dataRoot, Port), "server_started"))
                {
                    EventLog.Begin("local_server", 0).Add("state", "ready").Add("port", Port).Add("ms", _clock.ElapsedMilliseconds).End();
                    Set(State.Ready);
                }
                else if (StartupError(exited, (float)_clock.Elapsed.TotalSeconds, LogPath(_dataRoot, Port)) is string error) Fail(error);
            }
            // Once it is ready nobody watches the process: a server that dies is a lost connection, like any other server.
            else if (Current == State.Stopping && (_process.HasExited || _clock.Elapsed.TotalSeconds >= GraceSeconds)) End();
        }

        /// Ends the server. A healthy one is ending by itself already: its host's connection is gone (-hosted) and it
        /// saves on its way out. Whatever is still running GraceSeconds later is killed. `wait`: do not return before
        /// the server is gone (the game itself is ending).
        public void Stop(bool wait = false)
        {
            if (Current == State.Off) return;
            if (Current == State.Starting) { End(); return; }   // it has nothing to save yet
            bool wasReady = Current == State.Ready;
            if (wasReady) { _clock.Restart(); Current = State.Stopping; }
            if (wait)
            {
                _process.WaitForExit(Math.Max(0, (int)(GraceSeconds * 1000) - (int)_clock.ElapsedMilliseconds));
                End();
            }
            else if (wasReady) Changed?.Invoke();
        }

        /// The server is over; one that is still running is killed. Off means gone: its port is free again.
        void End()
        {
            bool killed = false;
            try { if (!_process.HasExited) { _process.Kill(); killed = true; _process.WaitForExit(1000); } }
            catch (InvalidOperationException) { }   // it ended between the look and the kill
            catch (Win32Exception) { }              // it is ending right now
            EventLog.Begin("local_server", 0).Add("state", "stopped").Add("port", Port).Add("killed", killed).Add("ms", _clock.ElapsedMilliseconds).End();
            _process.Dispose(); _process = null;
            Set(State.Off);
        }

        void Fail(string error)
        {
            Error = error;
            EventLog.Begin("local_server", 0).Add("state", "failed").Add("port", Port).Add("error", error).End();
            if (_process != null) End(); else Set(State.Off);
        }

        void Set(State state) { Current = state; Changed?.Invoke(); }

        /// The first of a server's PortCount ports (T132, R13). Hosting a game starts at 7770, where a tunnel points (playit
        /// forwards to 127.0.0.1:7770); single player at 7780, so that its server is never reached through one.
        public static int FirstPort(bool solo) => solo ? 7780 : 7770;

        /// The first of the PortCount ports from FirstPort(solo) that `free` accepts; -1 when none is.
        public static int PickPort(Func<int, bool> free, bool solo = false)
        {
            for (int port = FirstPort(solo); port < FirstPort(solo) + PortCount; port++) if (free(port)) return port;
            return -1;
        }

        /// Whether a server could listen on `port` at `address` right now: the bind its transport is going to make
        /// (LiteNetLib binds exclusively), tried and let go. IPv4 decides: the transport carries on without an IPv6 socket.
        public static bool IsFree(int port, IPAddress address)
        {
            try
            {
                using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ExclusiveAddressUse = true };
                probe.Bind(new IPEndPoint(address, port));
                return true;
            }
            catch (SocketException) { return false; }
        }

        /// The server's command line (SPEC-v3 §3.1). It shares the game's data root: one place for saves and logs.
        /// Single player listens on loopback only: nobody else can reach it, and Windows Firewall has nothing to ask.
        public static string Arguments(int port, int parentPid, string dataRoot, bool solo, string culture = null) =>
            $"-server -batchmode -nographics -port {port} -parent-pid {parentPid} -hosted -data-root {Quote(dataRoot)}" +
            $" -eventlog {Quote(EventLogPath(dataRoot, port))} -logFile {Quote(LogPath(dataRoot, port))}" +
            (solo ? " -solo -bind 127.0.0.1" : "") + (culture != null ? " -culture " + culture : "");   // T83: the game's -culture

        /// Where a server writes its Unity log: the file to read when it does not come up.
        public static string LogPath(string dataRoot, int port) => Path.Combine(dataRoot, "logs", $"server-{port}.log");

        /// Its event log. The port in the name keeps two servers of one user apart: a port has one server at a time.
        static string EventLogPath(string dataRoot, int port) => Path.Combine(dataRoot, "logs", $"server-{port}.jsonl");

        /// A path as one argument of a Windows command line: in quotes, with the backslashes before the closing quote
        /// doubled (alone they would make that quote a part of the argument). A path holds no quote of its own.
        static string Quote(string path) => "\"" + path + new string('\\', path.Length - path.TrimEnd('\\').Length) + "\"";

        /// What a starting server's state means: null while it may still come up, otherwise the error for the player.
        public static string StartupError(bool exited, float seconds, string log) =>
            exited ? Strings.T("server.closed", log) :
            seconds > ReadySeconds ? Strings.T("server.not_ready", ReadySeconds, log) : null;

        /// Whether the server's event log holds a line of this type yet.
        static bool Says(string eventLog, string type)
        {
            try
            {
                // The server holds the file open for writing: read it without asking to be the only one.
                using var stream = new FileStream(eventLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd().Contains($"\"type\":\"{type}\"");
            }
            catch (IOException) { return false; }   // not there yet
        }

        /// The exe a server runs from: the game's own. The editor is not one, so there it borrows the development build.
        public static string ExePath
        {
            get
            {
#if UNITY_EDITOR
                return Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "../../Build/ClientDev/ElementGuardians.exe"));
#else
                using var self = Process.GetCurrentProcess();
                return self.MainModule.FileName;
#endif
            }
        }
    }
}
