using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using EG.Client;
using EG.Net;
using NUnit.Framework;

namespace EG.Tests
{
    /// T4 (SPEC-v3 §3.1): the server the game starts for itself. Its port, its command line, a start that fails,
    /// and a host who leaves.
    public class LocalServerTests
    {
        // ---------- port ----------

        [Test] public void TheDefaultPortIsTakenWhenItIsFree() => Assert.AreEqual(7770, LocalServerProcess.PickPort(_ => true));

        /// AC-A4: somebody else has 7770, so the game opens on 7771.
        [Test] public void ABusyPortIsSkipped() => Assert.AreEqual(7771, LocalServerProcess.PickPort(port => port != 7770));

        [Test] public void TenPortsAreTriedAndThenItGivesUp()
        {
            var tried = new List<int>();
            Assert.AreEqual(-1, LocalServerProcess.PickPort(port => { tried.Add(port); return false; }));
            CollectionAssert.AreEqual(new[] { 7770, 7771, 7772, 7773, 7774, 7775, 7776, 7777, 7778, 7779 }, tried);
        }

        /// T132 (AC-A2, R13): playit forwards a tunnel to 127.0.0.1:7770, where a single-player server would be reached
        /// through it. Single player takes its port from 7780-7789; hosting a game stays where the tunnel points.
        [Test] public void ASoloGameStaysOffTheTunnelsPort()
        {
            Assert.AreEqual(7780, LocalServerProcess.PickPort(_ => true, solo: true), "single player");
            Assert.AreEqual(7770, LocalServerProcess.PickPort(_ => true, solo: false), "hosting a game");
            var tried = new List<int>();
            Assert.AreEqual(-1, LocalServerProcess.PickPort(port => { tried.Add(port); return false; }, solo: true));
            CollectionAssert.AreEqual(new[] { 7780, 7781, 7782, 7783, 7784, 7785, 7786, 7787, 7788, 7789 }, tried, "single player never tries a hosted game's ports");
        }

        /// The probe against a real socket, bound the way a server's is (its transport binds exclusively).
        [TestCase("0.0.0.0")]     // a hosted game: every interface
        [TestCase("127.0.0.1")]   // a single-player game: this computer only
        public void APortAServerListensOnIsNotFree(string bound)
        {
            using var server = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ExclusiveAddressUse = true };
            server.Bind(new IPEndPoint(IPAddress.Parse(bound), 0));
            int port = ((IPEndPoint)server.LocalEndPoint).Port;

            Assert.IsFalse(LocalServerProcess.IsFree(port, IPAddress.Any), "for a hosted game");
            Assert.IsFalse(LocalServerProcess.IsFree(port, IPAddress.Loopback), "for a single-player game");
            server.Close();
            Assert.IsTrue(LocalServerProcess.IsFree(port, IPAddress.Any), "once the server is gone");
            Assert.IsTrue(LocalServerProcess.IsFree(port, IPAddress.Loopback), "once the server is gone");
        }

        // ---------- command line ----------

        const string Root = @"C:\Users\Öğrenci Işık\Masaüstü Deneme\Öğrenci Oyun";   // spaces and Turkish letters (AC-A9)

        [Test] public void TheServerReadsBackWhatTheGameMeant()
        {
            var args = Split(LocalServerProcess.Arguments(7771, 4242, Root, solo: false));
            var options = ServerOptions.Parse(args, "default");

            Assert.AreEqual(Root, options.DataRoot);
            Assert.AreEqual(4242, options.ParentPid);
            Assert.IsTrue(options.Hosted);
            Assert.IsNull(options.BindV4, "a hosted game listens on every interface");
            Assert.AreEqual("7771", GameArgs.Get(args, "-port"));
            CollectionAssert.IsSubsetOf(new[] { "-server", "-batchmode", "-nographics" }, args);
            CollectionAssert.DoesNotContain(args, "-solo");
        }

        [Test] public void ASinglePlayerServerListensOnThisComputerOnly()
        {
            var args = Split(LocalServerProcess.Arguments(7770, 4242, Root, solo: true));
            var options = ServerOptions.Parse(args, "default");

            CollectionAssert.Contains(args, "-solo");
            Assert.AreEqual("127.0.0.1", options.BindV4);
            Assert.AreEqual("::1", options.BindV6);
        }

        /// Two servers of one user never share a log: a port has one server at a time.
        [Test] public void ItsLogsLieUnderTheDataRootNamedByItsPort()
        {
            var args = Split(LocalServerProcess.Arguments(7771, 4242, Root, solo: false));

            Assert.AreEqual(Root + @"\logs\server-7771.jsonl", GameArgs.Get(args, "-eventlog"));
            Assert.AreEqual(Root + @"\logs\server-7771.log", GameArgs.Get(args, "-logFile"));
            Assert.AreEqual(Root + @"\logs\server-7771.log", LocalServerProcess.LogPath(Root, 7771));
        }

        /// AC-P5 (T83): a game started in another culture (-culture) starts its server in the same one; with none given
        /// the server keeps Windows' own, as the game does.
        [Test] public void TheServerIsStartedInTheGamesCulture()
        {
            Assert.AreEqual("tr-TR", GameArgs.Get(Split(LocalServerProcess.Arguments(7771, 4242, Root, solo: false, culture: "tr-TR")), "-culture"));
            CollectionAssert.DoesNotContain(Split(LocalServerProcess.Arguments(7771, 4242, Root, solo: false)), "-culture");
        }

        /// -culture names the culture the process runs in: Turkish writes a decimal comma, English a point.
        [TestCase("tr-TR", "1,5")]
        [TestCase("en-US", "1.5")]
        public void ACultureArgumentIsThatCulture(string name, string written)
        {
            var culture = GameArgs.Culture(new[] { "game.exe", "-culture", name });

            Assert.AreEqual(name, culture?.Name);
            Assert.AreEqual(written, 1.5f.ToString(culture));
        }

        [Test] public void NoCultureArgumentLeavesWindowsOwn() => Assert.IsNull(GameArgs.Culture(new[] { "game.exe" }));

        /// "D:\Oyun Verisi\" in quotes ends in \" and Windows reads that as a quote inside the argument, not as its end.
        [TestCase(@"D:\Oyun Verisi\")]
        [TestCase(@"D:\")]
        [TestCase(@"\\sunucu\paylaşım\oyun\\")]
        public void ARootEndingInABackslashStaysOneArgument(string root)
        {
            var args = Split(LocalServerProcess.Arguments(7770, 4242, root, solo: true));

            Assert.AreEqual(root, ServerOptions.Parse(args, "default").DataRoot);
            CollectionAssert.Contains(args, "-solo", "what follows the path is still there");
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

        /// The arguments as Windows itself splits them for the process it starts ([0] is the program).
        static string[] Split(string arguments)
        {
            IntPtr argv = CommandLineToArgvW("game.exe " + arguments, out int count);
            Assert.AreNotEqual(IntPtr.Zero, argv, "CommandLineToArgvW failed");
            try
            {
                var args = new string[count];
                for (int i = 0; i < count; i++) args[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                return args;
            }
            finally { Marshal.FreeHGlobal(argv); }
        }

        // ---------- a start that fails ----------

        const string Log = @"C:\Veri\logs\server-7770.log";

        [Test] public void AServerStillComingUpIsWaitedFor() => Assert.IsNull(LocalServerProcess.StartupError(exited: false, seconds: 14.9f, Log));

        [Test] public void AServerThatEndedEarlyIsAnErrorNamingItsLog() =>
            StringAssert.Contains(Log, LocalServerProcess.StartupError(exited: true, seconds: 0.5f, Log));

        [Test] public void AServerNotReadyInTimeIsAnErrorNamingItsLog()
        {
            string error = LocalServerProcess.StartupError(exited: false, seconds: 15.1f, Log);
            StringAssert.Contains(Log, error);
            StringAssert.Contains("15 sn", error);
        }

        // ---------- the host leaves ----------

        [Test] public void OnlyAHostedServerEndsWithItsHost()
        {
            Assert.IsTrue(ServerOptions.Parse(new[] { "game.exe", "-server", "-hosted" }, "default").Hosted);
            Assert.IsFalse(ServerOptions.Parse(new[] { "game.exe", "-server" }, "default").Hosted);
        }

        /// The host is the player on the server's own computer: the game always joins its own server over loopback.
        [TestCase("127.0.0.1", true)]
        [TestCase("127.0.0.53", true)]
        [TestCase("::1", true)]
        [TestCase("192.168.1.20", false)]
        [TestCase("fe80::1c2a:3b4c:5d6e:7f80", false)]
        [TestCase("localhost", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void TheHostPlaysOnTheServersOwnComputer(string address, bool local) => Assert.AreEqual(local, ServerOptions.IsLocal(address));

        [Test] public void TheOtherPlayerIsToldThatTheHostLeft()
        {
            var (text, code) = ClientSession.RejectText(Handshake.Wire(RejectReason.host_left), "1.0.0");
            Assert.AreEqual("host_left", code);
            StringAssert.Contains("Oyunu kuran oyuncu ayrıldı", text);
        }

        // ---------- the one exe (T8) ----------

        /// The server is a second process of the game's own exe: Windows must let two of them run.
        [Test] public void TwoProcessesOfTheGameMayRun() => Assert.IsFalse(UnityEditor.PlayerSettings.forceSingleInstance);

        /// What the release scenarios and the captures run is the exe the release build makes.
        [TestCase("Tools/smoke.py")]
        [TestCase("Tools/capture.py")]   // T85: was ../Oyna.bat, removed
        public void TheReleaseExeIsNamedTheSameEverywhere(string file)
        {
            StringAssert.EndsWith("Build/Release/ElementGuardians/ElementGuardians.exe", EG.EditorTools.BuildScript.ReleaseExe);
            string text = System.IO.File.ReadAllText(file).Replace('\\', '/').Replace("\", \"", "/");   // a .bat path, a Python os.path.join
            StringAssert.Contains("Release/ElementGuardians/ElementGuardians.exe", text);
        }
    }
}
