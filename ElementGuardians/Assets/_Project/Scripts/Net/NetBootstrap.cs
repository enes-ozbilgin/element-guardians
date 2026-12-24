using System;
using System.Globalization;
using FishNet.Managing;
using FishNet.Transporting;
using FishNet.Transporting.Tugboat;
using UnityEngine;

namespace EG.Net
{
    /// Lives on the NetworkManager in the Boot scene. Starts the dedicated server when running as one;
    /// clients are started by EG.Client (menu or bot).
    [RequireComponent(typeof(NetworkManager))]
    public sealed class NetBootstrap : MonoBehaviour
    {
        [SerializeField] MatchServer _matchServerPrefab;

        public static NetworkManager Manager { get; private set; }

        /// T83 (AC-P5): before any scene loads, -culture puts the whole process in that culture.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void ApplyCulture()
        {
            var culture = GameArgs.Culture(Environment.GetCommandLineArgs());
            if (culture == null) return;
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        }

        void Awake()
        {
            Manager = GetComponent<NetworkManager>();
            Manager.TimeManager.SetTickRate(EG.Core.SimConstants.TickRate);   // one source of truth for tick timing
            EventLog.Open(GameArgs.EventLogPath);
            Application.logMessageReceived += EventLog.OnUnityLog;   // T79: errors and exceptions in the event log
            EventLog.Begin("culture", 0).Add("name", CultureInfo.CurrentCulture.Name)
                .Add("decimal", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator).End();   // T83: the culture scenario
            ApplyNetSim(Manager, GameArgs.NetSim);
            var tugboat = GetComponent<Tugboat>();
            tugboat.SetPort(GameArgs.Port);
            var options = ServerOptions.Current;
            if (options.BindRejected != null) EventLog.Begin("bad_arg", 0).Add("arg", "-bind").Add("value", options.BindRejected).End();
            if (options.BindV4 != null) tugboat.SetServerBindAddress(options.BindV4, IPAddressType.IPv4);
            if (options.BindV6 != null) tugboat.SetServerBindAddress(options.BindV6, IPAddressType.IPv6);
            // Tugboat defaults to a 1800 s timeout; a crashed peer must be noticed quickly (AC-N7: < 5 s).
            tugboat.SetTimeout(GameArgs.GetFloat("-server-timeout", 4f), true);
            tugboat.SetTimeout(GameArgs.GetFloat("-client-timeout", 8f), false);
        }

        void Start()
        {
            if (!GameArgs.IsServer) return;
            Application.targetFrameRate = 60;
            Manager.ServerManager.OnServerConnectionState += OnServerState;
            if (!Manager.ServerManager.StartConnection())
                EventLog.Begin("server_start_failed", 0).Add("port", GameArgs.Port).End();
            WatchParent(ServerOptions.Current.ParentPid);
        }

        System.Diagnostics.Process _parent;   // the game that started this server (-parent-pid)

        /// A server the game started must not outlive it (SPEC-v3 §3.1). A crashed game cannot say goodbye, so the
        /// server looks once a second whether its parent is still there.
        void WatchParent(int pid)
        {
            if (pid <= 0) return;
            try { _parent = System.Diagnostics.Process.GetProcessById(pid); }
            catch (ArgumentException) { }   // no such process: it is gone already
            InvokeRepeating(nameof(CheckParent), 1f, 1f);
        }

        void CheckParent() { if (_parent == null || _parent.HasExited) Stop("parent_gone"); }

        string _stopReason;

        /// Ends this server: everyone is saved, the connections are closed, the process quits. It happens after the
        /// frame's own work, so a tick may ask for it.
        public static void Stop(string reason)
        {
            var self = Manager.GetComponent<NetBootstrap>();
            if (self._stopReason != null) return;
            self._stopReason = reason;
            self.CancelInvoke();
            self.Invoke(nameof(Shutdown), 0f);
        }

        void Shutdown()
        {
            EventLog.Begin("server_stopping", Manager.TimeManager.Tick).Add("reason", _stopReason).End();
            MatchServer.Instance?.SaveAll();
            Manager.ServerManager.StopConnection(true);
            EventLog.Current?.Dispose();
            Application.Quit();
#if !UNITY_EDITOR
            // note: the process is ended here, not shut down. A release build in batch mode takes 2.1 s from
            // Application.Quit to the end of its process (a development build 0.1 s; measured, Unity 6000.3.25f1),
            // longer than the game waits for its server. Every save is on disk and every client has been told, so
            // nothing of ours is left in Unity's teardown. Drop this once such a build quits well inside those 2 s.
            TerminateProcess(System.Diagnostics.Process.GetCurrentProcess().Handle, 0);
#endif
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool TerminateProcess(IntPtr process, uint exitCode);

        void OnServerState(ServerConnectionStateArgs args)
        {
            EventLog.Begin("server_state", Manager.TimeManager.Tick).Add("state", args.ConnectionState.ToString()).Add("port", GameArgs.Port).End();
            if (args.ConnectionState != LocalConnectionState.Started) return;
            var match = Instantiate(_matchServerPrefab);
            Manager.ServerManager.Spawn(match.gameObject);
            Debug.Log($"EG server listening on {GameArgs.Port}, graphics={SystemInfo.graphicsDeviceType}");
            var options = ServerOptions.Current;
            EventLog.Begin("server_started", Manager.TimeManager.Tick).Add("port", GameArgs.Port)
                .Add("graphics", SystemInfo.graphicsDeviceType.ToString()).Add("netsim", GameArgs.NetSim)
                .Add("bind", options.BindV4 ?? "any").Add("dataRoot", options.DataRoot).Add("parentPid", options.ParentPid)
                .Add("hosted", options.Hosted).End();
            if (GameArgs.Has("-ml-selftest")) MlSelfTest();
        }

        /// -ml-selftest (T27, the precondition of AC-ML7): can this process run a trained model? The probe model answers
        /// 1000 times; the largest difference from PyTorch's answers and the time one answer takes go to the event log.
        /// In every build on purpose: the release exe is the one that ships, so it is the one to ask.
        static void MlSelfTest()
        {
            var line = EventLog.Begin("ml_selftest", Manager.TimeManager.Tick);
            try
            {
                var r = EG.ML.InferenceRewardModel.SelfTest(1000);
                line.Add("count", r.Count).Add("rows", r.Rows).Add("maxError", r.MaxError.ToString("0.###e+0", System.Globalization.CultureInfo.InvariantCulture))
                    .Add("p50Us", r.P50Ms * 1000f).Add("p95Us", r.P95Ms * 1000f);
            }
            catch (Exception e) { line.Add("error", e.ToString()); }   // a server that cannot run the model still runs
            line.End();
        }

        /// Plan 7.3: every process delays its own outgoing packets, so RTT ~= 2 x latency.
        public static void ApplyNetSim(NetworkManager manager, string profile)
        {
            // Calibrated so FishNet's measured RTT lands on the target (measured RTT ~= 2 x delay + ~45 ms tick alignment).
            long latency = GameArgs.GetInt("-netsim-latency", profile switch { "rtt100" => 27, "rtt200loss2" => 77, _ => 0 });
            double loss = GameArgs.GetFloat("-netsim-loss", profile == "rtt200loss2" ? 0.02f : 0f);
            var sim = manager.TransportManager.LatencySimulator;
            bool enabled = latency > 0 || loss > 0;
            sim.SetEnabled(enabled);
            sim.SetLatency(latency);
            sim.SetPacketLoss(loss);
            EventLog.Begin("netsim", 0).Add("profile", profile).Add("enabled", enabled).Add("latencyMsPerDirection", latency).Add("packetLoss", (float)loss).End();
        }
    }
}
