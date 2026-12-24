using EG.Core;
using EG.Data;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// Client entry point (never compiled into the dedicated server). Builds camera, world view and UI at runtime.
    /// Args: -connect host:port | -bot | -auto solo|host|join [host:port], -screenshot path [-screenshot-delay s] [-silhouette], -autoquit s, -eventlog path
    public sealed class ClientApp : MonoBehaviour
    {
        public static ClientApp Instance { get; private set; }

        public ClientSession Session { get; private set; }
        public LocalServerProcess LocalServer { get; } = new();
        public MenuFlow Flow { get; private set; }
        public LocalInput Local { get; private set; }
        public ContentRegistry Registry { get; private set; }
        public Camera Camera { get; private set; }
        public WorldView World { get; private set; }
        public GameUi Ui { get; private set; }
        public GameSettings Prefs { get; private set; }
        /// The music (T71).
        public MusicPlayer Music { get; private set; }

        BotDriver _bot;
        InputSender _sender;
        float _nextSample, _quitAt = -1f, _nextFrameReport;
        readonly System.Collections.Generic.List<float> _frameMs = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (GameArgs.IsServer || NetBootstrap.Manager == null || Instance != null) return;
            new GameObject("ClientApp").AddComponent<ClientApp>();
        }

        void Awake()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
            // The player's settings (T40), applied once the camera is there: before any screen is built (its language).
            Prefs = GameSettings.Load(System.IO.Path.Combine(ServerOptions.Current.DataRoot, "settings.json"), GameSettings.OldPlayerPrefs);
            Registry = ContentRegistry.Load();
            var nm = NetBootstrap.Manager;
            Session = new ClientSession(nm, Registry.Build().ComputeHash());
            // The menu's way into a game and out of it. The game's own server is joined as soon as it listens, and is
            // over when the session it was started for is: MenuFlow holds those rules.
            Flow = new MenuFlow(LocalServer.Start, Session.Connect, Session.Leave, () => LocalServer.Stop());
            LocalServer.Changed += () =>
            {
                if (LocalServer.Error != null) Session.Fail(LocalServer.Error, "local_server");   // logged like every reason there is no game
                Flow.Server(LocalServer.Current, LocalServer.Port, LocalServer.Error);
            };
            Session.Changed += () => Flow.Session(Session.Current, Session.Error);

            Camera = CameraRig.Create();
            Prefs.Apply(Camera, false);   // the window on the first frame (Start)
            World = new GameObject("World").AddComponent<WorldView>();
            World.Init(this);
            Local = new LocalInput(Camera, Prefs);
            Ui = new GameObject("UI").AddComponent<GameUi>();
            Ui.Init(this);

#if DEVELOPMENT_BUILD || UNITY_EDITOR
            Cheats.InitFromArgs();
            if (GameArgs.Has("-ui-kit")) gameObject.AddComponent<Ui.UiKitPreview>();   // T38: the UI kit on one screen
            if (GameArgs.Has("-keys")) gameObject.AddComponent<KeyScript>();           // T39: keys pressed as a player would
#endif
            if (GameArgs.Has("-bot")) _bot = new BotDriver(GameArgs.GetInt("-slot-hint", Random.Range(0, 4)));
            _sender = new InputSender(nm, _bot != null ? _bot : Local, World.Prediction);

            if (GameArgs.Has("-autoquit")) _quitAt = Time.unscaledTime + GameArgs.GetFloat("-autoquit", 60f);
            // Bots on one machine share PlayerPrefs: give each process its own name unless -name says otherwise.
            Session.Name = GameArgs.Get("-name") ?? (_bot != null ? "bot" + System.Diagnostics.Process.GetCurrentProcess().Id : Prefs.PlayerName);
            // -auto solo | host | join, -connect, -bot: the menu walked by the command line. Nothing asked: the main menu.
            var (auto, address) = MenuFlow.FromArgs(System.Environment.GetCommandLineArgs());
            Flow.Play(auto, address);
            gameObject.AddComponent<ScreenshotTool>();
            gameObject.AddComponent<FrameRecorder>();
            Music = gameObject.AddComponent<MusicPlayer>();
        }

        void Update()
        {
            LocalServer.Update();
            Session.Update();
            var self = InputSender.Own();
            var match = MatchServer.Instance;
            Local.Enabled = _bot == null && !Ui.MenuOpen;
            if (_bot == null) Local.Poll(self, match);
            else _bot.Update(self, match);
            _sender.Update(self);

            if (Time.unscaledTime >= _nextSample && match != null) { _nextSample = Time.unscaledTime + 0.5f; LogSample(self, match); }
            TrackFrames(match);
            if (_quitAt > 0f && Time.unscaledTime >= _quitAt) { EventLog.Begin("autoquit", 0).End(); Quit(); }
        }

        /// AC-P1 evidence: frame-time percentiles every 10 s, tagged with match state and boss phase.
        void TrackFrames(MatchServer match)
        {
            _frameMs.Add(Time.unscaledDeltaTime * 1000f);
            if (Time.unscaledTime < _nextFrameReport) return;
            _nextFrameReport = Time.unscaledTime + 10f;
            if (_frameMs.Count > 30)
            {
                _frameMs.Sort();
                EventLog.Begin("frames", NetBootstrap.Manager.TimeManager.Tick).Add("n", _frameMs.Count)
                    .Add("p50Ms", _frameMs[_frameMs.Count / 2]).Add("p95Ms", _frameMs[(int)(_frameMs.Count * 0.95f)]).Add("maxMs", _frameMs[_frameMs.Count - 1])
                    .Add("w", Screen.width).Add("h", Screen.height).Add("state", match != null ? match.MatchState.ToString() : "none")
                    .Add("phase", match != null ? match.BossPhase.Value : 0).Add("fpsCap", Application.targetFrameRate).End();
            }
            _frameMs.Clear();
        }

        void OnApplicationQuit()   // the window was closed
        {
            Prefs?.Save();   // a setting changed on an open settings screen is kept too
            EndLocalServer();
        }

        /// The window the settings ask for (on the first frame), then what the game runs with, once the window has changed.
        System.Collections.IEnumerator Start()
        {
            if (WindowIsOurs) Prefs.ApplyWindow();
            yield return null;
            yield return null;
            GameSettings.LogState(Camera, "start");
        }

        void OnApplicationFocus(bool focused)
        {
            if (Prefs != null) AudioListener.volume = Prefs.Listener(focused);
        }

        /// The settings place the window, unless the command line did (test runs) or this is the editor.
        public static bool WindowIsOurs => !Application.isEditor && !Application.isBatchMode && !GameArgs.Has("-screen-width")
            && !GameArgs.Has("-screen-height") && !GameArgs.Has("-screen-fullscreen") && !GameArgs.Has("-popupwindow");

        /// The game is ending: its own server has to be gone before it is (SPEC-v3 §3.1).
        void EndLocalServer()
        {
            if (LocalServer.Current == LocalServerProcess.State.Off) return;
            Session.Leave();   // the server saves and ends as its host's connection goes
            LocalServer.Stop(wait: true);
        }

        public static void Quit()
        {
            if (Instance != null) Instance.EndLocalServer();
            EventLog.Current?.Dispose();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// Client view of authoritative values, tagged with the newest server tick received (for tick-matched comparison).
        void LogSample(PlayerAvatar self, MatchServer match)
        {
            var tm = NetBootstrap.Manager.TimeManager;
            var line = EventLog.Begin("cstate", tm.LastPacketTick.LastRemoteTick).Add("state", match.MatchState.ToString())
                .Add("bossHp", match.BossHp.Value).Add("rttMs", tm.RoundTripTime);
            foreach (var a in PlayerAvatar.All)
            {
                int s = a.Slot.Value;
                if (s < 0) continue;
                line.Add($"hp{s}", a.Hp.Value).Add($"mana{s}", a.Mana.Value).Add($"x{s}", a.transform.position.x).Add($"z{s}", a.transform.position.z);
            }
            if (self != null) line.Add("self", self.Slot.Value).Add("pend", World.Prediction.Pending);   // T76: moves the server has not taken yet
            line.End();
        }
    }
}
