using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using EG.Net;

namespace EG.Client
{
    /// The way from the main menu into a game and back (SPEC-v3 §3.2): which page is up, what is being started and
    /// why it did not work. It asks for a server and a connection through the actions it is given and is told how
    /// they went (Server, Session), so its rules run in a test without a process or a network. The pages themselves
    /// are GameUi's (MenuScreens.cs): they show this and call it.
    public sealed class MenuFlow
    {
        public enum Page { Main, Solo, Multi }
        public enum Mode { None, Solo, Host, Join }
        public enum Step { Menu, ServerClosing, ServerStarting, Connecting, InGame }

        public Page Current { get; private set; }
        /// What was asked for and is not over yet. None: the menu is free.
        public Mode Playing { get; private set; }
        public bool InGame { get; private set; }
        /// Why there is no game, in the player's words; null when nothing went wrong.
        public string Error { get; private set; }
        /// The port of the server this game started: a hosted game shows it to the friend who joins.
        public int Port { get; private set; }

        readonly Action<bool> _startServer;   // true: single player
        readonly Action<string> _connect;
        readonly Action _leave, _stopServer;
        LocalServerProcess.State _server;
        bool _asked;   // a connection was asked for: from here on the session tells how the game goes

        public MenuFlow(Action<bool> startServer, Action<string> connect, Action leave, Action stopServer)
        {
            _startServer = startServer; _connect = connect; _leave = leave; _stopServer = stopServer;
        }

        public Step Now =>
            InGame ? Step.InGame :
            Playing == Mode.None ? _server == LocalServerProcess.State.Off ? Step.Menu : Step.ServerClosing :
            _asked ? Step.Connecting : Step.ServerStarting;

        public void Go(Page page)
        {
            if (Playing != Mode.None) return;
            Current = page; Error = null;
        }

        /// One step back: out of a start that is under way, otherwise to the main menu. A game has its own way out.
        public void Back()
        {
            if (InGame) return;
            if (Playing == Mode.None) { Go(Page.Main); return; }
            var was = Playing;
            Playing = Mode.None; _asked = false;   // first: what the two have to say about being dropped is nobody's failure
            _leave();
            if (was != Mode.Join) _stopServer();
        }

        /// Starts a game: its own server first (single player, host), or straight to somebody else's (join).
        public void Play(Mode mode, string address = null)
        {
            if (mode == Mode.None || Playing != Mode.None) return;
            // The last game's server is still saving and going: its port is not free yet (Now says ServerClosing).
            if (mode != Mode.Join && _server != LocalServerProcess.State.Off) return;
            Current = mode == Mode.Solo ? Page.Solo : Page.Multi;
            Error = null; Playing = mode;
            if (mode == Mode.Join) Connect(address); else _startServer(mode == Mode.Solo);
        }

        void Connect(string address) { _asked = true; _connect(address); }

        /// The game's own server changed state.
        public void Server(LocalServerProcess.State state, int port, string error)
        {
            _server = state;
            if (Playing == Mode.None || Playing == Mode.Join || _asked) return;
            if (state == LocalServerProcess.State.Ready) { Port = port; Connect($"127.0.0.1:{port}"); }
            else if (state == LocalServerProcess.State.Off) End(error);   // it did not come up
        }

        /// The connection changed state.
        public void Session(ClientSession.Phase phase, string error)
        {
            if (!_asked) return;
            if (phase == ClientSession.Phase.InGame) InGame = true;
            else if (phase == ClientSession.Phase.Idle) End(error);
        }

        void End(string error)
        {
            var was = Playing;
            if (InGame) Current = Page.Main;   // a game that never started leaves its page up, to try again
            Playing = Mode.None; InGame = false; _asked = false; Error = error;
            if (was != Mode.Join) _stopServer();
        }

        /// What the command line asks the menu to do by itself: -auto solo | host | join [address] (process tests), and
        /// v1's -connect address and -bot, which are a join. No address: this computer, the default port.
        public static (Mode mode, string address) FromArgs(string[] args)
        {
            int i = Array.IndexOf(args, "-auto");
            string what = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            if (what == "solo") return (Mode.Solo, null);
            if (what == "host") return (Mode.Host, null);
            if (what == "join") return (Mode.Join, i + 2 < args.Length ? args[i + 2] : null);
            if (what == "none") return (Mode.None, null);   // T70: the menu, whatever else asks to join (a capture of its backdrop)
            string connect = GameArgs.Get(args, "-connect");
            return connect != null || Array.IndexOf(args, "-bot") >= 0 ? (Mode.Join, connect) : (Mode.None, null);
        }

        /// The addresses a friend on the same network can type in: IPv4, without loopback and without the 169.254.x.x
        /// an adapter gives itself when nobody answered it.
        public static List<string> Shareable(IEnumerable<IPAddress> addresses) =>
            addresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Select(a => a.ToString()).Where(a => !a.StartsWith("169.254.")).Distinct().ToList();

        /// This computer's own, from the adapters that are up.
        public static List<string> OwnAddresses()
        {
            try
            {
                return Shareable(NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(u => u.Address));
            }
            catch (NetworkInformationException) { return new List<string>(); }   // the list is a help, not a condition
        }

        /// The lobby's line for the one who hosts: where a friend connects, with the port the server really took.
        public static string HostLine(IReadOnlyList<string> own, int port) => own.Count > 0
            ? Ui.Strings.T("lobby.host_line", string.Join("   ·   ", own.Select(a => $"{a}:{port}")))
            : Ui.Strings.T("lobby.host_none");

        /// The last addresses joined with `address` put first: three of them, each once.
        public static string[] Remember(string[] recent, string address)
        {
            recent ??= new string[0];
            if (string.IsNullOrWhiteSpace(address)) return recent;
            address = address.Trim().ToLowerInvariant();
            return recent.Where(a => !string.Equals(a, address, StringComparison.OrdinalIgnoreCase)).Prepend(address).Take(3).ToArray();
        }
    }
}
