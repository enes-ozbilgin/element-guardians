using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using EG.Net;
using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;
using EG.Client.Ui;

namespace EG.Client
{
    /// Connection lifecycle with human-readable status and errors (SPEC M11).
    public sealed class ClientSession
    {
        public enum Phase { Idle, Connecting, AwaitingSlot, InGame }

        public Phase Current { get; private set; } = Phase.Idle;
        public string Error { get; private set; }
        public int Slot { get; private set; } = -1;
        public string Address { get; private set; }
        public event Action Changed;

        readonly NetworkManager _nm;
        readonly uint _contentHash;
        float _connectStarted;
        bool _rejected, _userLeft;
        Task<IPAddress[]> _lookup;   // T128: a name being looked up; null once there is an address or a reason there is none
        string _host; ushort _port;

        public const float TimeoutSeconds = 10f, LookupSeconds = 3f;   // T128 (AC-OJ3): a name is looked up for 3 s at most

        public ClientSession(NetworkManager nm, uint contentHash)
        {
            _nm = nm; _contentHash = contentHash;
            _nm.ClientManager.OnClientConnectionState += OnState;
            _nm.ClientManager.OnAuthenticated += OnAuthenticated;
            _nm.ClientManager.RegisterBroadcast<RejectMsg>(OnReject);
            _nm.ClientManager.RegisterBroadcast<WelcomeMsg>(OnWelcome);
            _nm.TransportManager.Transport.OnClientReceivedData += a => { _rxBytes += a.Data.Count; _rxPackets++; };   // T77: the release build too (F3)
        }

        long _rxBytes; int _rxPackets; float _rxWindowStart;

        /// The last full second's download (KB/s, FishNet payload); 0 out of a game. The F3 layer shows it (T77).
        public float DownKBps { get; private set; }

        /// Form2 / AC-M5 evidence: FishNet payload bytes received per second while in game (UDP/IP headers not included).
        void LogBandwidth()
        {
            float now = Time.unscaledTime;
            if (Current != Phase.InGame) { _rxBytes = 0; _rxPackets = 0; _rxWindowStart = now; DownKBps = 0f; return; }
            if (now - _rxWindowStart < 1f) return;
            float seconds = now - _rxWindowStart;
            DownKBps = _rxBytes / 1024f / seconds;
            EventLog.Begin("net_bandwidth", _nm.TimeManager.Tick).Add("downKBps", DownKBps).Add("pps", _rxPackets / seconds).End();
            _rxBytes = 0; _rxPackets = 0; _rxWindowStart = now;
        }

        public string StatusText => Current switch
        {
            Phase.Idle => Strings.T(Error == null ? "net.idle" : "net.lost"),
            Phase.Connecting => Strings.T("net.connecting", Address, Mathf.CeilToInt(TimeoutSeconds - (Time.realtimeSinceStartup - _connectStarted))),
            Phase.AwaitingSlot => Strings.T("net.awaiting_slot"),
            _ => Strings.T("net.connected", Address, Slot + 1),
        };

        /// The save name sent with the hello (letters, digits, _ and -, up to 16).
        public string Name = "oyuncu";

        public void Connect(string address)
        {
            if (Current != Phase.Idle) return;
            (_host, _port) = ParseAddress(address);
            Address = $"{_host}:{_port}";
            Error = null; _rejected = false; _userLeft = false;
            _connectStarted = Time.realtimeSinceStartup;   // T128: not unscaledTime, which stands still within a frame: the game's first lasts seconds
            Current = Phase.Connecting;
            EventLog.Begin("connect", 0).Add("address", Address).End();
            _lookup = LookUp(_host);
            Resolve();   // an IP goes at once, as in 1.1
            Changed?.Invoke();
        }

        /// T128: the host looked up (an IP at once) leads to the connection, or to the line that says it leads nowhere.
        void Resolve()
        {
            float seconds = Time.realtimeSinceStartup - _connectStarted;
            var (ip, error) = Looked(_lookup, _host, seconds);
            if (ip == null && error == null) return;   // still looking
            _lookup = null;
            if (!IPAddress.TryParse(_host, out _))
                EventLog.Begin("lookup", 0).Add("host", _host).Add("ip", ip?.ToString() ?? "").Add("ms", (long)(seconds * 1000)).End();
            if (error != null) Fail(error, "dns_failed");
            else if (!_nm.ClientManager.StartConnection(ip.ToString(), _port)) Fail(Strings.T("net.start_failed"), "start_failed");
        }

        public void Leave()
        {
            _userLeft = true;
            if (_lookup != null) { _lookup = null; Current = Phase.Idle; Changed?.Invoke(); return; }   // T128: nothing started yet
            _nm.ClientManager.StopConnection();
        }

        public void Update()
        {
            LogBandwidth();
            if (_lookup != null) Resolve();
            if (Current == Phase.Connecting && Time.realtimeSinceStartup - _connectStarted > TimeoutSeconds)
            {
                Fail(Strings.T("net.timeout", TimeoutSeconds), "timeout");
                _nm.ClientManager.StopConnection();
            }
        }

        void OnAuthenticated()
        {
            Current = Phase.AwaitingSlot;
            _nm.ClientManager.Broadcast(new HelloMsg { ContentHash = _contentHash, Build = GameArgs.Version, Name = Name });
            Changed?.Invoke();
        }

        void OnWelcome(WelcomeMsg msg, Channel channel)
        {
            Slot = msg.Slot; Current = Phase.InGame;
            EventLog.Begin("welcome", _nm.TimeManager.Tick).Add("slot", msg.Slot)
                .Add("hash", (long)_contentHash).Add("serverHash", (long)msg.ContentHash).End();   // T83 (AC-P5): the two content hashes
            Changed?.Invoke();
        }

        void OnReject(RejectMsg msg, Channel channel)
        {
            _rejected = true;
            var (text, code) = RejectText(msg.Reason, GameArgs.Version);
            Fail(text, code);
        }

        /// What to show for the server's refusal, and the reason's name for the log. `wire`: see Handshake.Wire.
        public static (string text, string code) RejectText(string wire, string ownVersion)
        {
            var (reason, detail) = Handshake.Read(wire);
            string text = reason switch
            {
                nameof(RejectReason.version_mismatch) => Strings.T("reject.version_mismatch", ownVersion, detail),
                nameof(RejectReason.server_full) or nameof(RejectReason.match_in_progress) or nameof(RejectReason.content_mismatch) or nameof(RejectReason.bad_name)
                    or nameof(RejectReason.name_in_use) or nameof(RejectReason.flood) or nameof(RejectReason.host_left) => Strings.T("reject." + reason),
                _ => Strings.T("reject.other", wire),
            };
            return (text, reason);
        }

        void OnState(ClientConnectionStateArgs args)
        {
            EventLog.Begin("client_state", _nm.TimeManager.Tick).Add("state", args.ConnectionState.ToString()).End();
            if (args.ConnectionState != LocalConnectionState.Stopped) return;
            var was = Current;
            Current = Phase.Idle; Slot = -1;
            if (!_userLeft && !_rejected && Error == null)
                Fail(Strings.T(was == Phase.Connecting ? "net.connect_failed" : "net.connection_lost"), was == Phase.Connecting ? "connect_failed" : "connection_lost");
            Changed?.Invoke();
        }

        /// A reason there is no game, shown and logged. Public for the one that comes before any connection: the
        /// game's own server did not start.
        public void Fail(string message, string code)
        {
            Error = message; _lookup = null;
            if (Current == Phase.Connecting) Current = Phase.Idle;
            EventLog.Begin("ui_error", _nm.TimeManager.Tick).Add("reason", code).Add("text", message).End();
            Changed?.Invoke();
        }

        /// What the join field holds: a host (a name or an IP) and a port. Empty is this computer; no port, or one that is
        /// no port, is the game's own.
        public static (string host, ushort port) ParseAddress(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return ("127.0.0.1", 7770);
            var parts = text.Trim().Split(':');
            return (parts[0], parts.Length > 1 && ushort.TryParse(parts[1], out var p) ? p : (ushort)7770);
        }

        /// T128 (AC-OJ2): what the transport is given for `host`: an IP as typed, at once; a name's addresses, looked up.
        public static Task<IPAddress[]> LookUp(string host)
        {
            if (IPAddress.TryParse(host, out var ip)) return Task.FromResult(new[] { ip });
            var lookup = Dns.GetHostAddressesAsync(host);
            lookup.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);   // one given up on may fail later: seen, not thrown
            return lookup;
        }

        /// T128 (AC-OJ2, R11): the address to connect to, an IPv4 one before an IPv6 one: a home whose IPv6 does not work
        /// still gets in. Null when there is none.
        public static IPAddress PickAddress(IPAddress[] found) =>
            found?.OrderBy(a => a.AddressFamily != AddressFamily.InterNetwork).FirstOrDefault();

        /// T128 (AC-OJ3): where a lookup stands `seconds` after it began: the address to connect to; or, once it failed,
        /// found none or ran past LookupSeconds, the line that says so. Neither while it is still running.
        public static (IPAddress ip, string error) Looked(Task<IPAddress[]> lookup, string host, float seconds)
        {
            if (!lookup.IsCompleted && seconds <= LookupSeconds) return (null, null);
            if (lookup.IsFaulted) _ = lookup.Exception;   // seen: it is said on screen
            var ip = lookup.Status == TaskStatus.RanToCompletion ? PickAddress(lookup.Result) : null;
            return (ip, ip == null ? Strings.T("net.dns_failed", host) : null);
        }
    }
}
