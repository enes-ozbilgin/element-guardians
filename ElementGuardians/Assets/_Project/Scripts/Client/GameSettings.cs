using System;
using System.IO;
using System.Linq;
using EG.Client.Ui;
using EG.Net;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace EG.Client
{
    /// The player's settings (T40, SPEC-v3 §7.3), kept in `<data root>/settings.json` and applied at once (Apply). A first
    /// start takes over the PlayerPrefs of earlier versions (name, screen shake, recent addresses) and opens on the
    /// desktop's resolution in a full-screen window: what the registry remembers of the last window is not trusted.
    /// Command-line flags (-screen-*, -popupwindow, -fps, -lang, -quality) win for the run they are given to and are
    /// never saved, so test runs leave the player's settings alone.
    [Serializable]
    public sealed class GameSettings
    {
        public enum Level { Low, Medium, High }
        public static readonly int[] FpsCaps = { 60, 120, 144, 0 };   // 0: no cap

        // ---------- display ----------
        public int Width, Height;     // 0: the desktop's
        public bool Windowed;         // else a full-screen window
        public bool VSync;
        public int FpsCap = 120;
        public Level Quality = Level.High;
        // ---------- sound ----------
        public float Master = 1f, Music = 0.8f, Effects = 1f;
        public bool MuteUnfocused = true;
        // ---------- game ----------
        public string Lang = "tr";
        public bool ScreenShake = true, DamageNumbers = true;
        public bool NetOverlay;   // the F3 layer: off until the player turns it on (T87, SPEC-v4 B14)
        public string PlayerName = "";
        public string[] Recent = new string[0];   // the last addresses joined by hand, newest first (MenuFlow.Remember)
        // ---------- controls (T42) ----------
        public Binding[] Keys = Controls.Defaults();

        [Serializable] public struct Binding { public string Action, Key; }

        [NonSerialized] Controls _controls;
        [NonSerialized] Binding[] _controlsOf;   // a copy of what they were read from: changed bindings (loaded, reset in place) are read again

        /// The keys of the game's actions.
        public Controls Controls
        {
            get
            {
                if (_controls == null || _controlsOf == null || Keys == null || !_controlsOf.SequenceEqual(Keys))
                    (_controls, _controlsOf) = (Controls.From(Keys), (Binding[])Keys?.Clone());
                return _controls;
            }
        }

        public void Bind(Controls.Act act, UnityEngine.InputSystem.Key key) => Keys = Controls.With(act, key);

        [NonSerialized] public string SavedAt;   // the file Load read; null: Save writes nothing (a test's settings)

        /// The settings at `path`. No file: the old PlayerPrefs through `old` (key → value, null when there is none), saved
        /// at once so they are moved over only once. A file that cannot be read gives the defaults. Values out of range are
        /// pulled in.
        public static GameSettings Load(string path, Func<string, string> old)
        {
            var s = new GameSettings { SavedAt = path };
            if (File.Exists(path))
            {
                try { JsonUtility.FromJsonOverwrite(File.ReadAllText(path), s); }
                catch (Exception e) when (e is ArgumentException || e is IOException || e is UnauthorizedAccessException)
                {
                    s = new GameSettings { SavedAt = path };   // what is left of a broken file is not trusted either
                }
                s.Clamp();
                return s;
            }
            if (old?.Invoke("eg.name") is string name) s.PlayerName = name;
            if (old?.Invoke("eg.shake") is string shake) s.ScreenShake = shake != "0";
            if (old?.Invoke("eg.recent") is string recent) s.Recent = recent.Split(';');
            s.Clamp();
            s.Save();
            return s;
        }

        /// The PlayerPrefs of the versions before settings.json (T5's Settings), for Load.
        public static string OldPlayerPrefs(string key) =>
            !PlayerPrefs.HasKey(key) ? null : key == "eg.shake" ? PlayerPrefs.GetInt(key).ToString() : PlayerPrefs.GetString(key);

        /// Writes the file Load read (through a temporary file, so a crash never leaves half of one). A folder that may not
        /// be written to keeps the settings for this run only.
        public void Save()
        {
            if (SavedAt == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SavedAt));
                var tmp = SavedAt + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(this, true));
                if (File.Exists(SavedAt)) File.Replace(tmp, SavedAt, null); else File.Move(tmp, SavedAt);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning($"settings not saved ({SavedAt}): {e.Message}");
            }
        }

        /// Pulls every value into what the settings screen offers.
        void Clamp()
        {
            if (Width < 640) Width = 0;   // each half on its own: a size is chosen one half at a time
            if (Height < 360) Height = 0;
            if (!FpsCaps.Contains(FpsCap)) FpsCap = FpsCaps.Where(c => c > 0).OrderBy(c => Mathf.Abs(c - FpsCap)).First();
            Quality = (Level)Mathf.Clamp((int)Quality, (int)Level.Low, (int)Level.High);
            (Master, Music, Effects) = (Mathf.Clamp01(Master), Mathf.Clamp01(Music), Mathf.Clamp01(Effects));
            if (Lang != "en") Lang = "tr";
            PlayerName = PlayerName?.Trim() ?? "";
            if (PlayerName.Length == 0) PlayerName = "oyuncu" + UnityEngine.Random.Range(1000, 10000);   // two installs never share a save
            Recent = (Recent ?? new string[0]).Where(a => !string.IsNullOrWhiteSpace(a)).Take(3).ToArray();
            Keys = Controls.From(Keys).Bindings();   // every action once; an unreadable one on its default
        }

        /// A development step (`-keys set:Quality=0`, KeyScript): one setting by its name, pulled in like a loaded one.
        public void Set(string field, string value)
        {
            bool literal = value == "true" || value == "false" || double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
            JsonUtility.FromJsonOverwrite($"{{\"{field}\":{(literal ? value : "\"" + value + "\"")}}}", this);
            Clamp();
        }

        // ---------- what the settings come to ----------

        /// The window on a desktop this big: the desktop's own size until one is chosen (both halves); a size chosen on a
        /// bigger screen is scaled down, keeping its shape, until it fits.
        public (int width, int height, FullScreenMode mode) Window(int desktopWidth, int desktopHeight)
        {
            bool chosen = Width > 0 && Height > 0;
            int w = chosen ? Width : desktopWidth, h = chosen ? Height : desktopHeight;
            if (w > desktopWidth || h > desktopHeight)
            {
                float f = Mathf.Min((float)desktopWidth / w, (float)desktopHeight / h);
                (w, h) = (Mathf.FloorToInt(w * f), Mathf.FloorToInt(h * f));
            }
            return (w, h, Windowed ? FullScreenMode.Windowed : FullScreenMode.FullScreenWindow);
        }

        /// QualitySettings.vSyncCount and Application.targetFrameRate (-1: as fast as it goes; with VSync the screen paces).
        public (int vSyncCount, int target) FrameRate() => (VSync ? 1 : 0, !VSync && FpsCap > 0 ? FpsCap : -1);

        /// A quality preset. High is the PC render asset (one shadow cascade, T58) with SMAA; aa: 0 none, 1 FXAA, 2 SMAA; ao:
        /// ambient occlusion (SSAO). The shadows reach the farthest ground in view (SettingsTests.ShadowsReachTheWholeView).
        public static (float shadowDistance, int shadowResolution, float renderScale, bool post, int aa, bool ao) Preset(Level level) => level switch
        {
            Level.Low => (0f, 512, 0.8f, false, 0, false),
            Level.Medium => (60f, 1024, 1f, true, 1, false),
            _ => (60f, 2048, 1f, true, 2, true),
        };

        /// Places the window (it changes from the next frame).
        public void ApplyWindow()
        {
            var (w, h, mode) = Window(Display.main.systemWidth, Display.main.systemHeight);
            Screen.SetResolution(w, h, mode);
        }

        /// The listener's volume: the master level, nothing while the window is in the background if the player asked so.
        public float Listener(bool focused) => MuteUnfocused && !focused ? 0f : Master;

        // ---------- applying them ----------

        static Level _applied;   // the quality applied last (-quality wins over the setting): settings_state says it
        static UniversalRenderPipelineAsset _pipeline;   // a copy of the render asset: changing the asset itself would rewrite it in the editor

        /// Applies every setting now. `display`: the window too (not when the command line placed it, nor in the editor).
        /// The music and effects sliders to their groups (T71); the master is AudioListener.volume (Listener).
        public void ApplyAudio() => (Audio.MusicVolume, Audio.EffectsVolume) = (Music, Effects);

        public void Apply(Camera cam, bool display)
        {
            if (display) ApplyWindow();
            var (vsync, target) = FrameRate();
            int fps = GameArgs.GetInt("-fps", 0);
            if (fps > 0) (vsync, target) = (0, fps);
            QualitySettings.vSyncCount = vsync;
            Application.targetFrameRate = target;
            // FishNet raises the cap to 500 once the client starts; this gives it ours (0: it leaves the frame rate alone).
            NetBootstrap.Manager?.ClientManager.SetFrameRate((ushort)Mathf.Max(target, 0));

            var level = GameArgs.Get("-quality") is string q && Enum.TryParse(q, true, out Level forced) ? forced : Quality;
            var p = Preset(_applied = level);
            if (_pipeline == null && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset asset)
            {
                _pipeline = Object.Instantiate(asset);
                QualitySettings.renderPipeline = _pipeline;
            }
            if (_pipeline != null)
            {
                _pipeline.shadowDistance = p.shadowDistance;
                _pipeline.mainLightShadowmapResolution = p.shadowResolution;
                _pipeline.renderScale = p.renderScale;
            }
            if (cam != null && cam.TryGetComponent(out UniversalAdditionalCameraData data))
            {
                data.renderPostProcessing = p.post;
                data.antialiasing = p.aa == 2 ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : p.aa == 1 ? AntialiasingMode.FastApproximateAntialiasing : AntialiasingMode.None;
                data.SetRenderer(p.ao ? 0 : 1);   // PC_RPAsset's renderers: PC_Renderer, PC_Renderer_NoAO (the same less its SSAO)
            }

            AudioListener.volume = Listener(Application.isFocused);
            ApplyAudio();
            if (!GameArgs.Has("-lang")) Strings.Current = Lang == "en" ? Strings.Lang.En : Strings.Lang.Tr;
        }

        /// What the engine is running with now (not what was asked): the settings scenario compares it across a restart.
        public static void LogState(Camera cam, string why)
        {
            var data = cam != null ? cam.GetComponent<UniversalAdditionalCameraData>() : null;
            EventLog.Begin("settings_state", 0).Add("why", why)
                .Add("w", Screen.width).Add("h", Screen.height).Add("mode", Screen.fullScreenMode.ToString())
                .Add("desktopW", Display.main.systemWidth).Add("desktopH", Display.main.systemHeight)
                .Add("vsync", QualitySettings.vSyncCount).Add("fps", Application.targetFrameRate)
                .Add("shadows", _pipeline != null ? _pipeline.shadowDistance : -1f).Add("scale", _pipeline != null ? _pipeline.renderScale : -1f)
                .Add("post", data != null && data.renderPostProcessing).Add("aa", data != null ? data.antialiasing.ToString() : "")
                .Add("ao", data != null && _pipeline != null && data.scriptableRenderer == _pipeline.GetRenderer(0))
                .Add("volume", AudioListener.volume).Add("effects", Audio.EffectsVolume).Add("lang", Strings.Current.ToString()).Add("quality", _applied.ToString()).End();
        }
    }
}
