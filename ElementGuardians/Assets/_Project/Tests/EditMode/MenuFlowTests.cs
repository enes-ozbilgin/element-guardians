using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using EG.Client;
using NUnit.Framework;
using Mode = EG.Client.MenuFlow.Mode;
using Page = EG.Client.MenuFlow.Page;
using Phase = EG.Client.ClientSession.Phase;
using ServerState = EG.Client.LocalServerProcess.State;
using Step = EG.Client.MenuFlow.Step;

namespace EG.Tests
{
    /// T5 (SPEC-v3 §3.2): the way from the main menu into a game and back. The flow is told what the server and the
    /// connection do; what it asks of them is written down in `_asked`.
    public class MenuFlowTests
    {
        readonly List<string> _asked = new();
        MenuFlow _flow;

        [SetUp] public void SetUp()
        {
            _asked.Clear();
            _flow = new MenuFlow(solo => _asked.Add(solo ? "server solo" : "server host"), address => _asked.Add("connect " + address),
                () => _asked.Add("leave"), () => _asked.Add("stop"));
        }

        void ServerComesUp(int port = 7770)
        {
            _flow.Server(ServerState.Starting, port, null);
            _flow.Server(ServerState.Ready, port, null);
        }

        void GameIsOn()
        {
            _flow.Session(Phase.Connecting, null);
            _flow.Session(Phase.AwaitingSlot, null);
            _flow.Session(Phase.InGame, null);
        }

        // ---------- pages ----------

        [Test] public void TheGameOpensOnTheMainMenu()
        {
            Assert.AreEqual(Page.Main, _flow.Current);
            Assert.AreEqual(Step.Menu, _flow.Now);
            Assert.AreEqual(Mode.None, _flow.Playing);
            Assert.IsNull(_flow.Error);
            CollectionAssert.IsEmpty(_asked, "opening the menu starts nothing");
        }

        [Test] public void PagesOpenAndBackReturnsToTheMainMenu()
        {
            _flow.Go(Page.Solo);
            Assert.AreEqual(Page.Solo, _flow.Current);
            _flow.Back();
            Assert.AreEqual(Page.Main, _flow.Current);
            _flow.Go(Page.Multi);
            Assert.AreEqual(Page.Multi, _flow.Current);
            _flow.Back();
            Assert.AreEqual(Page.Main, _flow.Current);
        }

        // ---------- into a game ----------

        [Test] public void SinglePlayerStartsALocalServerAndJoinsItWhenItListens()
        {
            _flow.Go(Page.Solo);
            _flow.Play(Mode.Solo);
            CollectionAssert.AreEqual(new[] { "server solo" }, _asked);
            Assert.AreEqual(Step.ServerStarting, _flow.Now);

            _flow.Server(ServerState.Starting, 7771, null);
            Assert.AreEqual(Step.ServerStarting, _flow.Now, "not listening yet");
            _flow.Server(ServerState.Ready, 7771, null);
            CollectionAssert.AreEqual(new[] { "server solo", "connect 127.0.0.1:7771" }, _asked);
            Assert.AreEqual(Step.Connecting, _flow.Now);

            GameIsOn();
            Assert.AreEqual(Step.InGame, _flow.Now);
            Assert.IsTrue(_flow.InGame);
            Assert.AreEqual(Mode.Solo, _flow.Playing);
        }

        [Test] public void HostingStartsAServerOthersCanReachAndKnowsItsPort()
        {
            _flow.Play(Mode.Host);
            ServerComesUp(7773);
            CollectionAssert.AreEqual(new[] { "server host", "connect 127.0.0.1:7773" }, _asked);
            Assert.AreEqual(7773, _flow.Port, "the address shown to the friend carries this port (AC-A4)");
            Assert.AreEqual(Page.Multi, _flow.Current);
        }

        [Test] public void JoiningConnectsToTheAddressAndStartsNoServer()
        {
            _flow.Go(Page.Multi);
            _flow.Play(Mode.Join, "192.168.1.5:7771");
            CollectionAssert.AreEqual(new[] { "connect 192.168.1.5:7771" }, _asked);
            Assert.AreEqual(Step.Connecting, _flow.Now);
            GameIsOn();
            Assert.AreEqual(Step.InGame, _flow.Now);
        }

        /// -auto and the buttons take the same way: started from the main menu, a game still belongs to its page.
        [TestCase(Mode.Solo, Page.Solo)]
        [TestCase(Mode.Host, Page.Multi)]
        [TestCase(Mode.Join, Page.Multi)]
        public void AGameStartedFromAnywhereBelongsToItsPage(Mode mode, Page page)
        {
            _flow.Play(mode, "10.0.0.2");
            Assert.AreEqual(page, _flow.Current);
            Assert.AreEqual(mode, _flow.Playing);
        }

        // ---------- when it does not work ----------

        [Test] public void AServerThatDoesNotComeUpLeavesThePageUpWithTheReason()
        {
            _flow.Go(Page.Solo);
            _flow.Play(Mode.Solo);
            _flow.Server(ServerState.Starting, 7770, null);
            _flow.Server(ServerState.Off, 7770, "Sunucu başlarken kapandı. Ayrıntı: C:\\veri\\logs\\server-7770.log");

            Assert.AreEqual("Sunucu başlarken kapandı. Ayrıntı: C:\\veri\\logs\\server-7770.log", _flow.Error);
            Assert.AreEqual(Page.Solo, _flow.Current, "to try again from where it was tried");
            Assert.AreEqual(Mode.None, _flow.Playing);
            Assert.AreEqual(Step.Menu, _flow.Now);
            Assert.IsFalse(_asked.Any(a => a.StartsWith("connect")), "there is nothing to connect to");
        }

        [Test] public void AfterAFailureTheSameButtonWorksAgainAndTheOldReasonIsGone()
        {
            _flow.Play(Mode.Solo);
            _flow.Server(ServerState.Off, 7770, "Sunucu başlarken kapandı.");
            _asked.Clear();

            _flow.Play(Mode.Solo);
            CollectionAssert.AreEqual(new[] { "server solo" }, _asked);
            Assert.IsNull(_flow.Error);
            ServerComesUp();
            GameIsOn();
            Assert.AreEqual(Step.InGame, _flow.Now);
        }

        [Test] public void AJoinThatFailsLeavesThePageUpWithTheReason()
        {
            _flow.Play(Mode.Join, "192.168.1.99");
            _flow.Session(Phase.Connecting, null);
            _flow.Session(Phase.Idle, "Sunucuya ulaşılamadı (10 sn zaman aşımı).");

            Assert.AreEqual("Sunucuya ulaşılamadı (10 sn zaman aşımı).", _flow.Error);
            Assert.AreEqual(Page.Multi, _flow.Current, "the address is still there to correct");
            Assert.AreEqual(Step.Menu, _flow.Now);
            CollectionAssert.DoesNotContain(_asked, "stop", "somebody else's server is not ours to stop");
        }

        /// A failed connection tells twice (the reason, then the socket closing): the second must not wipe the first.
        [Test] public void TheReasonSurvivesTheConnectionClosingAfterIt()
        {
            _flow.Play(Mode.Join, "192.168.1.99");
            _flow.Session(Phase.Idle, "Sunucu dolu: iki oyuncu zaten bağlı.");
            _flow.Session(Phase.Idle, null);
            Assert.AreEqual("Sunucu dolu: iki oyuncu zaten bağlı.", _flow.Error);
        }

        [Test] public void OurOwnServerIsStoppedWhenItsGameDoesNotStart()
        {
            _flow.Play(Mode.Host);
            ServerComesUp();
            _flow.Session(Phase.Idle, "Sürümler farklı: sende 1.0.0, sunucuda 1.0.1.");
            CollectionAssert.Contains(_asked, "stop");
            Assert.AreEqual(Page.Multi, _flow.Current);
            Assert.IsNotNull(_flow.Error);
        }

        [Test] public void OpeningAnotherPageClearsTheReason()
        {
            _flow.Play(Mode.Join, "192.168.1.99");
            _flow.Session(Phase.Idle, "Sunucuya bağlanılamadı.");
            _flow.Back();
            Assert.AreEqual(Page.Main, _flow.Current);
            Assert.IsNull(_flow.Error);
        }

        // ---------- out of a game ----------

        [Test] public void LeavingAGameReturnsToTheMainMenuAndEndsItsServer()
        {
            _flow.Play(Mode.Solo);
            ServerComesUp();
            GameIsOn();
            _asked.Clear();

            _flow.Session(Phase.Idle, null);   // "Ana Menüye Dön": the connection is gone
            Assert.AreEqual(Page.Main, _flow.Current);
            Assert.IsNull(_flow.Error);
            Assert.IsFalse(_flow.InGame);
            Assert.AreEqual(Mode.None, _flow.Playing);
            CollectionAssert.AreEqual(new[] { "stop" }, _asked);
        }

        /// SPEC-v3 §3.3: the host closed the game, the one who joined is back on the main menu and told why.
        [Test] public void AGameThatEndsByItselfReturnsToTheMainMenuWithTheReason()
        {
            _flow.Play(Mode.Join, "192.168.1.5");
            GameIsOn();
            _flow.Session(Phase.Idle, "Oyunu kuran oyuncu ayrıldı, oyun sona erdi. İlerlemen kaydedildi.");
            Assert.AreEqual(Page.Main, _flow.Current);
            Assert.AreEqual("Oyunu kuran oyuncu ayrıldı, oyun sona erdi. İlerlemen kaydedildi.", _flow.Error);
        }

        /// The last game's server takes about a second to save and go; its port is not free until then.
        [Test] public void ANewLocalGameWaitsForTheLastServerToBeGone()
        {
            _flow.Play(Mode.Host);
            ServerComesUp();
            GameIsOn();
            _flow.Session(Phase.Idle, null);
            _flow.Server(ServerState.Stopping, 7770, null);
            _asked.Clear();

            Assert.AreEqual(Step.ServerClosing, _flow.Now);
            _flow.Play(Mode.Solo);
            _flow.Play(Mode.Host);
            CollectionAssert.IsEmpty(_asked, "neither button starts a server yet");
            Assert.AreEqual(Mode.None, _flow.Playing);

            _flow.Server(ServerState.Off, 7770, null);
            Assert.AreEqual(Step.Menu, _flow.Now);
            Assert.IsNull(_flow.Error, "a server that ended as it should is no failure");
            _flow.Play(Mode.Solo);
            CollectionAssert.AreEqual(new[] { "server solo" }, _asked);
        }

        [Test] public void JoiningSomebodyElseDoesNotWaitForTheLastServer()
        {
            _flow.Play(Mode.Host);
            ServerComesUp();
            GameIsOn();
            _flow.Session(Phase.Idle, null);
            _flow.Server(ServerState.Stopping, 7770, null);
            _asked.Clear();

            _flow.Play(Mode.Join, "192.168.1.5");
            CollectionAssert.AreEqual(new[] { "connect 192.168.1.5" }, _asked);
        }

        // ---------- while something is being started ----------

        [Test] public void NothingElseStartsAndNoPageOpensWhileAGameIsBeingStarted()
        {
            _flow.Go(Page.Solo);
            _flow.Play(Mode.Solo);
            _asked.Clear();

            _flow.Play(Mode.Host);
            _flow.Play(Mode.Join, "192.168.1.5");
            _flow.Go(Page.Multi);
            CollectionAssert.IsEmpty(_asked);
            Assert.AreEqual(Page.Solo, _flow.Current);
            Assert.AreEqual(Mode.Solo, _flow.Playing);
        }

        [Test] public void BackGivesUpAStartAndStaysOnThePage()
        {
            _flow.Play(Mode.Host);
            _flow.Server(ServerState.Starting, 7770, null);
            _asked.Clear();

            _flow.Back();
            CollectionAssert.AreEquivalent(new[] { "leave", "stop" }, _asked);
            Assert.AreEqual(Mode.None, _flow.Playing);
            Assert.AreEqual(Page.Multi, _flow.Current);
            Assert.IsNull(_flow.Error, "giving up is not a failure");

            _flow.Session(Phase.Idle, "Sunucuya bağlanılamadı.");   // what the dropped attempt still has to say
            Assert.IsNull(_flow.Error);
            _flow.Back();
            Assert.AreEqual(Page.Main, _flow.Current);
        }

        [Test] public void BackGivesUpAJoinWithoutTouchingAnyServer()
        {
            _flow.Play(Mode.Join, "192.168.1.99");
            _asked.Clear();
            _flow.Back();
            CollectionAssert.AreEqual(new[] { "leave" }, _asked);
            Assert.AreEqual(Step.Menu, _flow.Now);
        }

        [Test] public void BackDoesNothingInAGame()
        {
            _flow.Play(Mode.Solo);
            ServerComesUp();
            GameIsOn();
            _asked.Clear();
            _flow.Back();
            CollectionAssert.IsEmpty(_asked);
            Assert.IsTrue(_flow.InGame);
        }

        [Test] public void WhatTheConnectionSaysBeforeAnythingWasAskedIsNotTheMenusBusiness()
        {
            _flow.Session(Phase.Idle, "Sunucu bağlantısı koptu.");
            _flow.Session(Phase.InGame, null);
            Assert.IsNull(_flow.Error);
            Assert.IsFalse(_flow.InGame);
            Assert.AreEqual(Step.Menu, _flow.Now);
        }

        // ---------- -auto, -connect, -bot ----------

        [TestCase("", Mode.None, null)]
        [TestCase("-auto solo", Mode.Solo, null)]
        [TestCase("-auto host -name ali", Mode.Host, null)]
        [TestCase("-auto join 192.168.1.5:7771", Mode.Join, "192.168.1.5:7771")]
        [TestCase("-name ali -auto join 127.0.0.1 -autoquit 30", Mode.Join, "127.0.0.1")]
        [TestCase("-auto join", Mode.Join, null)]             // no address: this computer, the default port
        [TestCase("-auto none", Mode.None, null)]             // stay on the menu
        [TestCase("-auto", Mode.None, null)]
        [TestCase("-connect 10.0.0.2:7772", Mode.Join, "10.0.0.2:7772")]   // v1: straight to a server
        [TestCase("-bot", Mode.Join, null)]
        [TestCase("-bot -connect 127.0.0.1:7775", Mode.Join, "127.0.0.1:7775")]
        [TestCase("-bot -auto host", Mode.Host, null)]        // a bot that hosts: -auto says how
        [TestCase("-bot -connect 127.0.0.1:7775 -auto none", Mode.None, null)]   // T70: the menu, whatever else asks to join (a capture of its backdrop)
        public void TheCommandLineWalksTheMenuItself(string line, Mode mode, string address)
        {
            var args = ("game.exe " + line).Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual((mode, address), MenuFlow.FromArgs(args));
        }

        // ---------- the addresses a friend can join at ----------

        [Test] public void OnlyAddressesAFriendCanReachAreShown()
        {
            var all = new[] { "127.0.0.1", "169.254.10.20", "192.168.1.5", "::1", "fe80::1c2b:3d4e:5f60:7182", "10.0.0.3", "192.168.1.5" }.Select(IPAddress.Parse);
            CollectionAssert.AreEqual(new[] { "192.168.1.5", "10.0.0.3" }, MenuFlow.Shareable(all));
        }

        [Test] public void AComputerWithNoNetworkHasNothingToShow() =>
            CollectionAssert.IsEmpty(MenuFlow.Shareable(new[] { IPAddress.Loopback, IPAddress.IPv6Loopback, IPAddress.Parse("169.254.0.7") }));

        /// The real adapters of the computer the tests run on, whatever they are.
        [Test] public void ThisComputersOwnAddressesKeepTheRule()
        {
            foreach (string text in MenuFlow.OwnAddresses())
            {
                var address = IPAddress.Parse(text);
                Assert.AreEqual(System.Net.Sockets.AddressFamily.InterNetwork, address.AddressFamily, text);
                Assert.IsFalse(IPAddress.IsLoopback(address), text);
                Assert.IsFalse(text.StartsWith("169.254."), text);
            }
        }

        /// What the lobby gives the host to pass on: each own address with the port the server really took (AC-A4).
        [Test] public void TheLobbyShowsTheHostsAddressesWithThePortTheServerTook()
        {
            string line = MenuFlow.HostLine(new[] { "192.168.1.5", "10.0.0.3" }, 7771);
            StringAssert.Contains("192.168.1.5:7771", line);
            StringAssert.Contains("10.0.0.3:7771", line);
        }

        [Test] public void TheLobbyShowsNoAddressWhenThereIsNoneToPassOn() =>
            StringAssert.DoesNotContain("7771", MenuFlow.HostLine(new string[0], 7771));

        // ---------- the last addresses joined ----------

        [Test] public void TheNewestAddressComesFirst() =>
            CollectionAssert.AreEqual(new[] { "10.0.0.2:7770", "192.168.1.5:7770" }, MenuFlow.Remember(new[] { "192.168.1.5:7770" }, "10.0.0.2:7770"));

        [Test] public void AnAddressJoinedAgainMovesToTheFrontOnce() =>
            CollectionAssert.AreEqual(new[] { "c:7770", "a:7770", "b:7770" }, MenuFlow.Remember(new[] { "a:7770", "b:7770", "c:7770" }, " C:7770 "));

        [Test] public void ThreeAddressesAreKept() =>
            CollectionAssert.AreEqual(new[] { "d:7770", "a:7770", "b:7770" }, MenuFlow.Remember(new[] { "a:7770", "b:7770", "c:7770" }, "d:7770"));

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void NoAddressChangesNothing(string address) =>
            CollectionAssert.AreEqual(new[] { "a:7770" }, MenuFlow.Remember(new[] { "a:7770" }, address));

        [Test] public void TheFirstAddressStartsTheList() =>
            CollectionAssert.AreEqual(new[] { "a:7770" }, MenuFlow.Remember(null, "a:7770"));

        // ---------- T128 (SPEC-v5 §0.0; AC-OJ2, AC-OJ3): an address that is a name ----------

        /// What the join field takes: a name or an IP, with its port or without (the game's own). An empty field is this
        /// computer; a port that is no port leaves the game's own, as in 1.1.
        [TestCase("oyun.example.com:24680", "oyun.example.com", 24680)]
        [TestCase("192.168.1.5:7771", "192.168.1.5", 7771)]
        [TestCase(" localhost ", "localhost", 7770)]
        [TestCase("", "127.0.0.1", 7770)]
        [TestCase(null, "127.0.0.1", 7770)]
        [TestCase("10.0.0.2:yedi", "10.0.0.2", 7770)]
        [TestCase("10.0.0.2:70000", "10.0.0.2", 7770)]
        public void AnAddressIsAHostAndAPort(string text, string host, int port)
        {
            var (h, p) = ClientSession.ParseAddress(text);
            Assert.AreEqual((host, port), (h, (int)p));
        }

        /// AC-OJ2 (R11): of a name's addresses the IPv4 one comes first, so a home whose IPv6 does not work still gets in;
        /// with no IPv4 one, the IPv6 one; with none at all, nothing.
        [Test] public void IPv4ComesFirst()
        {
            IPAddress v4 = IPAddress.Parse("203.0.113.7"), v6 = IPAddress.Parse("2001:db8::7");
            Assert.AreEqual(v4, ClientSession.PickAddress(new[] { v6, v4 }));
            Assert.AreEqual(v4, ClientSession.PickAddress(new[] { v4, v6 }));
            Assert.AreEqual(v6, ClientSession.PickAddress(new[] { v6 }));
            Assert.IsNull(ClientSession.PickAddress(new IPAddress[0]));
        }

        /// AC-OJ2: an IP is taken as typed, at once, as in 1.1; a name is looked up, localhost too.
        [Test] public void OnlyANameIsLookedUp()
        {
            var ip = ClientSession.LookUp("10.0.0.2");
            Assert.IsTrue(ip.IsCompleted, "an IP waits for nothing");
            CollectionAssert.AreEqual(new[] { IPAddress.Parse("10.0.0.2") }, ip.Result);
            var name = ClientSession.LookUp("localhost");
            Assert.IsTrue(name.Wait(3000), "localhost, within the 3 s a lookup gets");
            Assert.AreEqual(IPAddress.Loopback, ClientSession.PickAddress(name.Result));
        }

        /// AC-OJ3: a name that does not resolve says so, at the latest when the 3 s a lookup gets are over; one that does
        /// leads to its address. Nothing is said while it is still being looked up.
        [Test] public void ANameThatDoesNotResolveSaysSo()
        {
            const string host = "nosuchhost.invalid";   // .invalid never resolves (RFC 6761)
            (IPAddress, string) nowhere = (null, EG.Client.Ui.Strings.T("net.dns_failed", host)), running = (null, null);
            StringAssert.Contains(host, nowhere.Item2);
            var real = ClientSession.LookUp(host);
            ((System.IAsyncResult)real).AsyncWaitHandle.WaitOne(3000);
            Assert.AreEqual(nowhere, ClientSession.Looked(real, host, 3.1f), "the real lookup");
            Assert.AreEqual(nowhere, ClientSession.Looked(Task.FromException<IPAddress[]>(new SocketException()), host, 0.2f), "failed");
            Assert.AreEqual(nowhere, ClientSession.Looked(Task.FromResult(new IPAddress[0]), host, 0.2f), "found nothing");
            var pending = new TaskCompletionSource<IPAddress[]>().Task;
            Assert.AreEqual(running, ClientSession.Looked(pending, host, 2.9f), "still looking");
            Assert.AreEqual(nowhere, ClientSession.Looked(pending, host, 3.1f), "looked up too long");
            Assert.AreEqual((IPAddress.Loopback, (string)null), ClientSession.Looked(Task.FromResult(new[] { IPAddress.Loopback }), "localhost", 0.2f), "found");
        }
    }
}
