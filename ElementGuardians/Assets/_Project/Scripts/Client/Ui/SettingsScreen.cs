using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Act = EG.Client.Controls.Act;

namespace EG.Client.Ui
{
    /// The settings (T41, SPEC-v3 §7.3): four tabs on a page of their own, over the main menu or the game's Esc menu. A
    /// change is applied at once (`apply`; the window through `applyWindow`) and saved when the screen closes. A new window
    /// size or mode is undone after ten seconds unless the player keeps it (DisplayTrial). "Back to defaults" resets every
    /// setting but who the player is (name, recent addresses). A new language asks for every screen to be built again
    /// (`languageChanged`). The screen never touches the engine itself: what applies the settings is given to it.
    public sealed class SettingsScreen
    {
        public readonly Scope Scope;
        public bool IsOpen => Scope.gameObject.activeSelf;
        /// The frame it last closed: the Esc that closed it is not the game menu's Esc as well.
        public int ClosedAt { get; private set; } = -1;

        readonly Transform _root;
        readonly GameSettings _s;
        readonly Action _apply, _applyWindow, _languageChanged;
        readonly List<(int w, int h)> _sizes;
        readonly (int w, int h) _desktop;
        readonly Button[] _tabs, _bottom;
        readonly RectTransform[] _pages;
        TMP_Dropdown _size, _mode, _fps, _quality, _lang;
        Toggle _vsync, _mute, _shake, _numbers, _net;
        Slider _master, _music, _effects;
        bool _showing;          // the controls are being set from the settings: no change comes back from them
        DisplayTrial _trial;    // a new window waiting for the player's yes
        readonly Dictionary<Act, Button> _keys = new();
        TextMeshProUGUI _conflicts;
        Act? _waiting;          // the action whose key is being asked for
        int _navigateFrom = -1; // the frame the arrows work again after a key was asked for
        int _askedAt;           // the frame a key was asked for: the Enter or click that asked is not the answer
        Scope _ask;

        public SettingsScreen(Transform root, GameSettings prefs, Action apply, Action applyWindow, Action languageChanged,
            IEnumerable<(int, int)> sizes, (int, int) desktop)
        {
            (_root, _s, _apply, _applyWindow, _languageChanged, _desktop) = (root, prefs, apply, applyWindow, languageChanged, desktop);
            _sizes = Sizes(sizes, desktop, (prefs.Width, prefs.Height));
            Scope = UiKit.Page(root, "Settings", Close);
            Scope.gameObject.AddComponent<Image>().color = UiKit.Shade;   // the page behind it shows dimmed and takes no clicks
            var panel = UiKit.EdgeColumn(Scope.transform, 1240f);   // T107: where the main menu's list stands
            UiKit.Title(panel, T("menu.settings"));
            var area = new GameObject("Tab area", typeof(RectTransform), typeof(LayoutElement));
            area.transform.SetParent(panel, false);
            area.GetComponent<LayoutElement>().preferredHeight = 540f;
            var (tabs, pages) = UiKit.Tabs(area.transform, new[] { T("set.display"), T("set.sound"), T("set.controls"), T("set.game") });
            (_tabs, _pages) = (tabs, pages);
            Display(UiKit.Column(pages[0]));
            Sound(UiKit.Column(pages[1]));
            Controls(UiKit.Column(pages[2], 8f));
            Game(UiKit.Column(pages[3]));
            var bottom = UiKit.Row(panel);
            _bottom = new[] { UiKit.Button(bottom, T("set.defaults"), Defaults), UiKit.Button(bottom, T("set.close"), Close) };
            for (int i = 0; i < tabs.Length; i++)
            {
                int shown = i;
                tabs[i].onClick.AddListener(() => Wire(shown));   // after the kit's own listener has shown the page
            }
            Scope.gameObject.SetActive(false);
        }

        static string T(string key, params object[] args) => args.Length > 0 ? Strings.T(key, args) : Strings.T(key);

        /// Opens on the tab `tab` (0 display, 1 sound, 2 controls, 3 game), over everything else on the canvas.
        public void Open(int tab = 0)
        {
            Show();
            (Scope.First, Scope.Last) = (_tabs[tab], null);   // the focus starts on the tab that is shown
            Scope.transform.SetAsLastSibling();
            Scope.gameObject.SetActive(true);
            _tabs[tab].onClick.Invoke();
        }

        void Close()
        {
            if (_waiting != null)   // a key still asked for: given up, and the arrows work again
            {
                _waiting = null;
                _navigateFrom = Time.frameCount + 1;
                ShowKeys();
            }
            _s.Save();
            Scope.gameObject.SetActive(false);
            ClosedAt = Time.frameCount;
        }

        /// Counts the asked-about window down; at zero it is undone, as if "undo" had been pressed. Hands a key pressed
        /// while one is asked for to Press.
        public void Update(float now)
        {
            if (_navigateFrom >= 0 && Time.frameCount >= _navigateFrom && EventSystem.current != null)
            {
                EventSystem.current.sendNavigationEvents = true;
                _navigateFrom = -1;
            }
            if (_waiting != null && Time.frameCount > _askedAt && Keyboard.current != null)
                foreach (var k in Keyboard.current.allKeys)
                    if (k.wasPressedThisFrame) { Press(k.keyCode); break; }
            if (_trial == null || _ask == null) return;
            var dialog = _ask.GetComponent<Dialog>();
            if (_trial.Expired(now)) dialog.No.onClick.Invoke();
            else dialog.Text.text = T("set.keep_text", _trial.Left(now));
        }

        // ---------- the tabs ----------

        void Display(Transform c)
        {
            _size = UiKit.Dropdown(Line(c, "set.size"), _sizes.Select(SizeName).ToList(), 0, i => Window(() => (_s.Width, _s.Height) = _sizes[i]));
            _mode = UiKit.Dropdown(Line(c, "set.mode"), new[] { T("set.fullscreen"), T("set.windowed") }, 0, i => Window(() => _s.Windowed = i == 1));
            _vsync = UiKit.Check(c, T("set.vsync"), false, v => Change(() => _s.VSync = v));
            _fps = UiKit.Dropdown(Line(c, "set.fps"), GameSettings.FpsCaps.Select(f => f > 0 ? f.ToString() : T("set.fps_free")).ToList(), 0,
                i => Change(() => _s.FpsCap = GameSettings.FpsCaps[i]));
            _quality = UiKit.Dropdown(Line(c, "set.quality"), new[] { T("set.low"), T("set.medium"), T("set.high") }, 0, i => Change(() => _s.Quality = (GameSettings.Level)i));
        }

        void Sound(Transform c)
        {
            _master = Volume(c, "set.master", v => _s.Master = v);
            _music = Volume(c, "set.music", v => _s.Music = v);
            _effects = Volume(c, "set.effects", v => _s.Effects = v);
            _mute = UiKit.Check(c, T("set.mute"), false, v => Change(() => _s.MuteUnfocused = v));
        }

        /// The keys of the actions (T42), in two columns: a press on one waits for the key to put it on. Below them what
        /// stays fixed, and in red any two actions on one key.
        void Controls(Transform c)
        {
            var columns = UiKit.Row(c, 0f, 48f);
            columns.GetComponent<LayoutElement>().flexibleHeight = 0f;
            var acts = (Act[])Enum.GetValues(typeof(Act));
            var halves = new[] { UiKit.Column(columns, 6f), UiKit.Column(columns, 6f) };
            for (int i = 0; i < acts.Length; i++)
            {
                var act = acts[i];
                var b = _keys[act] = UiKit.Button(Line(halves[i < (acts.Length + 1) / 2 ? 0 : 1], "act." + act.ToString().ToLowerInvariant(), 40f), "", () => Ask(act), 200f, 40f);
                b.name = "Key " + act;
            }
            var rows = (acts.Length + 1) / 2;
            columns.GetComponent<LayoutElement>().preferredHeight = columns.GetComponent<LayoutElement>().minHeight = rows * 46f;
            UiKit.Text(c, T("ctl.fixed"), UiKit.SmallSize, UiKit.Muted);
            _conflicts = UiKit.Text(c, "", UiKit.SmallSize, UiKit.Bad);
            _conflicts.name = "Conflicts";
        }

        /// Waits for the key to put `act` on. The arrows, Enter and Esc stop working the screen until it comes (Update).
        void Ask(Act act)
        {
            ShowKeys();
            (_waiting, _askedAt) = (act, Time.frameCount);
            UiKit.Relabel(_keys[act], T("set.press_key"));
            if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = false;
        }

        /// A key pressed while one is asked for: it is put on the action (Esc gives up, unless the action is the menu's).
        public void Press(Key key)
        {
            if (_waiting is not Act act) return;
            _waiting = null;
            _navigateFrom = Time.frameCount + 1;   // not this frame: the same key would move or press in the screen too
            if (key != Key.Escape || act == Act.Pause) Change(() => _s.Bind(act, key));
            ShowKeys();
        }

        void ShowKeys()
        {
            var keys = _s.Controls;
            foreach (var (act, b) in _keys) UiKit.Relabel(b, global::EG.Client.Controls.Name(keys[act]));
            _conflicts.text = string.Join("\n", keys.Conflicts().Select(p => T("ctl.conflict", global::EG.Client.Controls.Name(keys[p.Item1]),
                T("act." + p.Item1.ToString().ToLowerInvariant()), T("act." + p.Item2.ToString().ToLowerInvariant()))));
        }

        void Game(Transform c)
        {
            _lang = UiKit.Dropdown(Line(c, "set.lang"), new[] { T("set.tr"), T("set.en") }, 0, i =>
            {
                Change(() => _s.Lang = i == 1 ? "en" : "tr");
                _languageChanged();
            });
            _shake = UiKit.Check(c, T("set.shake"), false, v => Change(() => _s.ScreenShake = v));
            _numbers = UiKit.Check(c, T("set.numbers"), false, v => Change(() => _s.DamageNumbers = v));
            _net = UiKit.Check(c, T("set.net"), false, v => Change(() => _s.NetOverlay = v));
        }

        /// Every setting back to its default but the player's name and recent addresses.
        void Defaults()
        {
            string lang = _s.Lang;
            var defaults = new GameSettings { PlayerName = _s.PlayerName, Recent = _s.Recent };
            Window(() => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(defaults), _s));
            Show();
            if (_s.Lang != lang) _languageChanged();
        }

        /// The arrows, set by hand for the tab shown: along the tabs; down from any tab through that tab's controls in order,
        /// then to the buttons below, and back up. The automatic ones measure against everything on screen, so they skipped
        /// the controls on the right and in a game took the lobby's cards behind the screen. Left and right stay empty on a
        /// control: on a slider they are its own.
        void Wire(int tab)
        {
            var controls = _pages[tab].GetComponentsInChildren<Selectable>();
            Selectable first = controls.Length > 0 ? controls[0] : _bottom[0], last = controls.Length > 0 ? controls[^1] : _tabs[tab];
            for (int i = 0; i < _tabs.Length; i++)
                UiKit.Link(_tabs[i], null, first, i > 0 ? _tabs[i - 1] : null, i < _tabs.Length - 1 ? _tabs[i + 1] : null);
            for (int i = 0; i < controls.Length; i++)
                UiKit.Link(controls[i], i > 0 ? controls[i - 1] : _tabs[tab], i < controls.Length - 1 ? controls[i + 1] : _bottom[0], null, null);
            UiKit.Link(_bottom[0], last, null, null, _bottom[1]);
            UiKit.Link(_bottom[1], last, null, _bottom[0], null);
        }

        // ---------- changes ----------

        void Change(Action set)
        {
            if (_showing) return;
            set();
            _apply();
        }

        /// A change that may move the window: applied at once, then asked about (DisplayTrial) when the window did change.
        void Window(Action set)
        {
            if (_showing) return;
            var before = (_s.Width, _s.Height, _s.Windowed);
            set();
            _apply();
            if ((_s.Width, _s.Height, _s.Windowed) == before) return;
            _applyWindow();
            var trial = _trial = new DisplayTrial(before, Time.unscaledTime);
            _ask = UiKit.Confirm(_root, T("set.keep_title"), T("set.keep_text", (int)DisplayTrial.Seconds), T("set.keep"), T("set.undo"), keep =>
            {
                _trial = null;
                if (keep) return;
                trial.Undo(_s);
                _applyWindow();
                Show();
            });
        }

        /// Sets every control from the settings.
        void Show()
        {
            _showing = true;
            _size.SetValueWithoutNotify(Mathf.Max(0, _sizes.IndexOf((_s.Width, _s.Height))));
            _mode.SetValueWithoutNotify(_s.Windowed ? 1 : 0);
            _vsync.SetIsOnWithoutNotify(_s.VSync);
            _fps.SetValueWithoutNotify(Mathf.Max(0, Array.IndexOf(GameSettings.FpsCaps, _s.FpsCap)));
            _quality.SetValueWithoutNotify((int)_s.Quality);
            (_master.value, _music.value, _effects.value) = (_s.Master, _s.Music, _s.Effects);   // .value: the number beside it follows
            _mute.SetIsOnWithoutNotify(_s.MuteUnfocused);
            _lang.SetValueWithoutNotify(_s.Lang == "en" ? 1 : 0);
            _shake.SetIsOnWithoutNotify(_s.ScreenShake);
            _numbers.SetIsOnWithoutNotify(_s.DamageNumbers);
            _net.SetIsOnWithoutNotify(_s.NetOverlay);
            ShowKeys();
            _showing = false;
        }

        // ---------- parts ----------

        /// A line of a tab: its label on the left, room for one control on the right.
        static Transform Line(Transform column, string label, float height = UiKit.Line)
        {
            var row = UiKit.Row(column, height);
            row.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = false;
            row.GetComponent<LayoutElement>().flexibleHeight = 0f;   // a kit row expands its children's height, which would make it grow down the tab
            var t = UiKit.Text(row, T(label));
            t.alignment = TextAlignmentOptions.MidlineLeft;
            t.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            return row;
        }

        Slider Volume(Transform column, string label, Action<float> set) =>
            UiKit.Slider(Line(column, label), 0f, 1f, 1f, v => Change(() => set(v)), v => T("ui.percent", v * 100f));

        string SizeName((int w, int h) size) => size == (0, 0) ? T("set.desktop", _desktop.w, _desktop.h) : T("set.size_value", size.w, size.h);

        /// The window sizes offered: the desktop's own first (0, 0: it follows the desktop), then the screen's other sizes from
        /// 1024 x 720 up to the desktop's, largest first, each once; the size chosen now is among them.
        public static List<(int, int)> Sizes(IEnumerable<(int, int)> screen, (int, int) desktop, (int, int) chosen) =>
            new[] { (0, 0) }.Concat(screen.Append(chosen)
                .Where(s => s.Item1 >= 1024 && s.Item2 >= 720 && s.Item1 <= desktop.Item1 && s.Item2 <= desktop.Item2 && s != desktop)
                .Distinct().OrderByDescending(s => s.Item1).ThenByDescending(s => s.Item2)).ToList();
    }

    /// A new window waiting for the player's yes (T41, SPEC-v3 §7.3): undone unless kept within Seconds.
    public sealed class DisplayTrial
    {
        public const float Seconds = 10f;
        readonly (int w, int h, bool windowed) _before;
        readonly float _until;

        public DisplayTrial((int w, int h, bool windowed) before, float now) => (_before, _until) = (before, now + Seconds);

        /// Whole seconds left, rounded up (what the dialog counts down).
        public int Left(float now) => Mathf.Max(0, Mathf.CeilToInt(_until - now));
        public bool Expired(float now) => now >= _until;
        public void Undo(GameSettings s) => (s.Width, s.Height, s.Windowed) = _before;
    }
}
