using System;
using System.Collections.Generic;
using System.Linq;
using EG.Core;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using EG.Client.Ui;

namespace EG.Client
{
    /// All screens, built in code on a 1920x1080 reference canvas. Reads SyncVars only; buttons send intents.
    public sealed partial class GameUi : MonoBehaviour
    {
        ClientApp _app;
        RectTransform _canvas;
        PauseMenu _pause;
        bool _wasInGame;
        float _menuMemoryAt = -1f;   // when to log the mono heap after a game is left (menu-loop, AC-U4)
        ResultsScreen _results;
        Hud _hud;
        readonly Hints _hints = new();
        LobbyScreen _lobbyScreen;
        LevelSelectScreen _levelScreen;
        TextMeshProUGUI _net;
        Image _netBack;
        readonly NetOverlay _overlay = new();   // T77: the F3 layer's once-a-second clock
        Canvas _canvasComp;
        MenuScreens _menus;
        SettingsScreen _settings;
        CreditsScreen _credits;
        List<string> _own = new();   // this computer's addresses, looked up again every two seconds while a hosted lobby is up
        float _ownAt;
        string _hostLogged;          // the host line as it was last written to the event log
        public bool MenuOpen => (_pause != null && _pause.IsOpen) || (_settings != null && _settings.IsOpen) || (_shopScreen != null && _shopScreen.IsOpen)
                                || (_inventory != null && _inventory.IsOpen);

        static readonly Color Panel = new(0.05f, 0.055f, 0.075f, 0.9f), Accent = new(0.95f, 0.8f, 0.5f), Muted = new(0.72f, 0.74f, 0.8f), Danger = new(1f, 0.4f, 0.45f);

        public void Init(ClientApp app)
        {
            _app = app;
            _canvas = UiKit.Root(transform, "Canvas", 10);   // the kit's canvas: a 1920x1080 layout fits every 16:9 and 16:10 window
            _canvasComp = _canvas.GetComponent<Canvas>();
            if (FindAnyObjectByType<EventSystem>() == null)
                new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule)).transform.SetParent(transform, false);

            // T43: the lobby and the level select, under everything else on the canvas.
            var content = app.World.Content;
            _lobbyScreen = new LobbyScreen(_canvas, content, app.Registry.ColorOf, e => InputSender.Own()?.CmdSelectElement((byte)e),
                ready => InputSender.Own()?.CmdSetReady(ready), () => app.Session.Leave(),
                () => { if (_own.Count > 0) GUIUtility.systemCopyBuffer = $"{_own[0]}:{app.Flow.Port}"; });
            _levelScreen = new LevelSelectScreen(_canvas, content, app.Registry.ColorOf, i => InputSender.Own()?.CmdSelectLevel((byte)i),
                () => InputSender.Own()?.CmdSetReady(false), () => app.Session.Leave());   // not ready: the server takes the party back to the lobby
            _hud = new Hud(_canvas, content, app.Registry.ColorOf);   // T44
            _results = new ResultsScreen(_canvas, Array.ConvertAll(new Campaign(content).Levels, l => Strings.Name(l.Key)), app.Registry.ColorOf,   // T45
                () => InputSender.Own()?.CmdRematch(), () => app.Session.Leave());
            BuildStats(); BuildShop(); BuildInventory();
            _pause = new PauseMenu(_canvas, paused => InputSender.Own()?.CmdPause(paused), () => _settings.Open(),   // T46
                () => app.Session.Leave(), ClientApp.Quit);
            _menus = new MenuScreens(_canvas, app.Flow, app.Prefs, new SaveStore(ServerOptions.Current.SavesRoot), app.Session,
                new Campaign(app.World.Content).Levels.Length, () => _settings.Open(), () => _credits.Open());
            _settings = new SettingsScreen(_canvas, app.Prefs, () => app.Prefs.Apply(app.Camera, false),
                () => { if (!Application.isEditor) app.Prefs.ApplyWindow(); }, Rebuild,
                Screen.resolutions.Select(r => (r.width, r.height)), (Display.main.systemWidth, Display.main.systemHeight));
            _credits = new CreditsScreen(_canvas, Credits.Load());   // T47
            _netBack = new GameObject("NetBack", typeof(Image)).GetComponent<Image>();   // T64: the overlay on a dark backing, readable over bright sand
            _netBack.transform.SetParent(_canvas, false); _netBack.color = new Color(0.05f, 0.055f, 0.075f, 0.6f); _netBack.raycastTarget = false;
            Place(_netBack.rectTransform, new Vector2(1, 1), new Vector2(-12, -12), Vector2.zero);
            _net = Text(_canvas, "", 22, TextAlignmentOptions.TopRight, Muted);
            Place(_net.rectTransform, new Vector2(1, 1), new Vector2(-24, -18), new Vector2(620, 60));
        }

        // ---------- screens ----------

        /// Where a friend joins the game this computer hosts, for the lobby (null: it hosts none). What the host reads goes to
        /// the log, once per text: the port-busy scenario looks for the port in it (AC-A4).
        string HostLine()
        {
            if (_app.Flow.Playing != MenuFlow.Mode.Host) return null;
            if (Time.unscaledTime >= _ownAt) { _ownAt = Time.unscaledTime + 2f; _own = MenuFlow.OwnAddresses(); }
            string line = MenuFlow.HostLine(_own, _app.Flow.Port);
            if (line != _hostLogged) EventLog.Begin("ui_host_line", 0).Add("text", _hostLogged = line).End();
            return line;
        }

        /// Where the off-screen marker for screen point `p` goes: on the frame `margin` inside the screen, on the line from
        /// the screen's centre towards `p`. False when `p` is inside that frame (no marker needed).
        public static bool EdgeMarker(Vector2 p, Vector2 size, float margin, out Vector2 at)
        {
            at = p;
            if (p.x >= margin && p.x <= size.x - margin && p.y >= margin && p.y <= size.y - margin) return false;
            Vector2 c = size * 0.5f, d = p - c;
            float sx = d.x != 0f ? (c.x - margin) / Mathf.Abs(d.x) : float.MaxValue, sy = d.y != 0f ? (c.y - margin) / Mathf.Abs(d.y) : float.MaxValue;
            at = c + d * Mathf.Min(sx, sy);
            return true;
        }

        /// Back on the menu after a game: the mono heap, once the game's objects are gone and collected (AC-U4: the menu-loop
        /// scenario compares the first return with the last).
        void LogMenuReturn(bool inGame)
        {
            if (_wasInGame && !inGame) _menuMemoryAt = Time.unscaledTime + 1.5f;
            _wasInGame = inGame;
            if (inGame || _menuMemoryAt < 0f || Time.unscaledTime < _menuMemoryAt) return;
            _menuMemoryAt = -1f;
            System.GC.Collect();
            EventLog.Begin("menu_return", 0).Add("monoMB", UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / 1048576f).End();
        }

        /// A new language (T41): every screen is built again in it; the settings stay open, on their Game tab.
        void Rebuild()
        {
            bool menu = _pause.IsOpen, held = MatchServer.Instance != null && MatchServer.Instance.Paused.Value;
            Destroy(_canvas.gameObject);
            Init(_app);
            if (menu) _pause.Open(held);   // a held battle stays held
            _settings.Open(3);
        }

        // ---------- refresh ----------

        void Update()
        {
            _settings.Update(Time.unscaledTime);

            var session = _app.Session;
            var match = MatchServer.Instance;
            var self = InputSender.Own();
            bool inGame = session.Current == ClientSession.Phase.InGame && match != null && self != null;
            var state = inGame ? match.MatchState : MatchState.WaitingForPlayers;

            // The pause key: the pause menu in a game (T46). Before it, a page's own Esc (its Scope.Back) is the step back; over
            // the settings, Esc is theirs; the Esc that just closed a menu does not open it again.
            LogMenuReturn(inGame);
            if (!inGame) _pause.Close();
            else if (_app.Prefs.Controls.Pressed(Controls.Act.Pause) && !_settings.IsOpen && _settings.ClosedAt != Time.frameCount && _pause.ClosedAt != Time.frameCount
                     && !_shopScreen.IsOpen && _shopScreen.ClosedAt != Time.frameCount   // the market's Esc is its own (T52), the inventory's too (T53)
                     && !_inventory.IsOpen && _inventory.ClosedAt != Time.frameCount)
            {
                if (_pause.IsOpen) _pause.Close();
                else _pause.Open(_app.Flow.Playing == MenuFlow.Mode.Solo && state == MatchState.InBattle);   // only a solo battle is held
            }

            bool inLobby = inGame && (state == MatchState.WaitingForPlayers || state == MatchState.Lobby);
            _lobbyScreen.Scope.gameObject.SetActive(inLobby);
            _levelScreen.Scope.gameObject.SetActive(inGame && state == MatchState.LevelSelect);
            if (!inLobby) _hostLogged = null;
            _menus.Update(inGame);
            _app.World.Backdrop.Update(!inGame, _app.Flow.Playing == MenuFlow.Mode.None);   // T70: the Highland behind the menu
            var rig = _app.Camera != null ? _app.Camera.GetComponent<CameraRig>() : null;
            if (rig != null)
            {
                rig.Map = inGame && match.Level.Value >= 0 && (state == MatchState.Countdown || state == MatchState.InBattle) ? _app.World.Content.Map(LevelId(match.Level.Value)) : null;
                rig.InArena = inGame && match.ArenaSealed.Value;
                rig.Menu = !inGame;
                rig.Backdrop = _app.World.Backdrop.Up ? MenuBackdrop.Spot : null;
            }
            if (_app.Music != null)   // T71: the music for the state of the game
            {
                var level = inGame && match.Level.Value >= 0 ? _app.Registry.Maps.Find(m => m.Id == LevelId(match.Level.Value)) : null;
                _app.Music.Want(Audio.MusicFor(inGame, state, level?.Biome?.name, inGame && match.ArenaSealed.Value, inGame ? (Outcome)match.Result.Value.Outcome : Outcome.None));
            }
            _hud.Root.gameObject.SetActive(inGame && (state == MatchState.Countdown || state == MatchState.InBattle || state == MatchState.Results));
            _results.Scope.gameObject.SetActive(inGame && state == MatchState.Results);
            UpdateStats(inGame ? self : null, match);
            UpdateShop(inGame ? self : null, match);
            UpdateInventory(inGame ? self : null, match);

            var tm = NetBootstrap.Manager.TimeManager;
            if (inGame && Keyboard.current?.f3Key.wasPressedThisFrame == true) { _app.Prefs.NetOverlay = !_app.Prefs.NetOverlay; _app.Prefs.Save(); }   // T77
            if (!inGame || !_app.Prefs.NetOverlay) { _overlay.Reset(); if (_net.text.Length > 0) _net.text = ""; }
            else if (_overlay.Frame(Time.unscaledTime))   // once a second: no string built in between (AC-R8)
            {
                _net.text = session.StatusText + "\n" + NetOverlay.Line(tm.RoundTripTime, session.DownKBps, match.TickMs.Value, _overlay.Fps);
                _netBack.rectTransform.sizeDelta = new Vector2(_net.preferredWidth + 24f, _net.preferredHeight + 12f);
            }
            _netBack.gameObject.SetActive(_net.text.Length > 0);
            if (!inGame) return;

            int slot = self.Slot.Value;
            var lobby = match.Lobby.Value;
            if (inLobby) _lobbyScreen.Show(lobby, slot, state, match.OpenLevels.Value > 0, _app.Flow.Playing == MenuFlow.Mode.Solo, HostLine());
            if (state == MatchState.LevelSelect) _levelScreen.Show(lobby, match.OpenLevels.Value);
            if (_hud.Root.gameObject.activeSelf) _hud.Show(ReadHud(match, self, state, tm.Tick));
            if (state == MatchState.Results) _results.Show(match.Result.Value, lobby, slot, match.OpenLevels.Value > 0);
        }

        ushort LevelId(int index) { var l = new Campaign(_app.World.Content).Levels; return index < l.Length ? l[index].Id : (ushort)0; }

        /// What the HUD shows now, read off the SyncVars (T44).
        HudState ReadHud(MatchServer match, PlayerAvatar self, MatchState state, uint tick)
        {
            var c = match.Content;
            float Left(uint end) => end > tick ? (end - tick) * SimConstants.Dt : 0f;   // the countdown's: on the network tick
            uint now = match.SimTick.Value;   // cooldowns are the battle's: they stop in a pause (T46)
            float Cool(uint end) => end > now ? (end - now) * SimConstants.Dt : 0f;
            var v = self.Character.Value;
            var s = new HudState
            {
                BossShown = match.Level.Value < 0 || match.ArenaSealed.Value,   // in a level the boss bar waits for the arena
                BossWaking = match.BossTransitioning.Value, BossId = match.BossId.Value, BossHp = match.BossHp.Value,
                BossMaxHp = match.BossMaxHp.Value, Phase = match.BossPhase.Value,
                Hp = self.Hp.Value, MaxHp = self.MaxHp.Value, Mana = self.Mana.Value, MaxMana = self.MaxMana.Value, Alive = self.Alive.Value,
                Element = (Element)self.Element.Value, DashLeft = Cool(self.DashCooldownEnd.Value), DashTotal = c.Player.DashCooldown,
                Weapons = new[] { v.Weapon0, v.Weapon1, v.Weapon2 }, Held = self.Weapon.Value, Statuses = self.StatusMask.Value, Character = v,
                Screen = new Vector2(Screen.width, Screen.height), Keys = _app.Prefs.Controls,
                Countdown = state == MatchState.Countdown ? Mathf.CeilToInt(Left(match.CountdownEnd.Value)) : 0,
                ChestNear = state == MatchState.InBattle && self.Alive.Value && _app.World.Props.NearestClosed(self.transform.position, CombatSim.ChestReach) != null,
                MarketNear = _atMarket && !_shopScreen.IsOpen, EnemiesNear = _enemiesAtMarket,   // T52: the market's prompt
            };
            // Mouse spells follow the weapon the server says is in hand; E and R are the character's.
            var (left, right) = c.MouseSpells(self.Weapon.Value, s.Element);
            ushort[] ids = { left, right, v.SpellE, v.SpellR };
            uint[] ends = { self.Cooldown0End.Value, self.Cooldown1End.Value, self.Cooldown2End.Value, self.Cooldown3End.Value };
            s.Spells = new SpellSlot[4];
            for (int i = 0; i < 4; i++)
            {
                var spell = c.Spell(ids[i]);
                if (spell == null) continue;
                bool beam = spell.Family == SpellFamily.Beam;
                s.Spells[i] = new SpellSlot
                {
                    Id = spell.Id, Left = Cool(ends[i]), Total = spell.Cooldown, Cost = beam ? spell.ManaPerSecond : spell.ManaCost, PerSecond = beam,
                    NoMana = self.Mana.Value < (beam ? spell.ManaPerSecond * 0.25f : spell.ManaCost),   // a beam starts with a quarter second's mana
                };
            }
            PlayerAvatar mate = null;
            foreach (var a in PlayerAvatar.All) if (a != self) mate = a;
            if (mate != null)
            {
                (s.Mate, s.MateAlive, s.MateHp, s.MateMaxHp, s.MateElement) =
                    (true, mate.Alive.Value, mate.Hp.Value, mate.MaxHp.Value, (Element)mate.Element.Value);
                if (_app.Camera != null) s.MateOnScreen = _app.Camera.WorldToScreenPoint(mate.transform.position + Vector3.up);
                s.MateDistance = Vector3.Distance(self.transform.position, mate.transform.position);
            }
            if (match.Level.Value == 0 && state == MatchState.InBattle)   // the first level: its hints (Should)
                s.Hint = _hints.Next(s, new Vector2(self.transform.position.x, self.transform.position.z));
            // T48: the hint ran under the stat screen, T107: under a menu (the settings stand at the screen's edge and its box
            // showed beside them). T108: the HUD's line waits until they close, the one saying you are down too
            s.Covered = _stats.Panel.activeSelf || MenuOpen;
            return s;
        }

        // ---------- tiny UI kit ----------

        GameObject PanelGo(string name, Vector2 anchor, Vector2 pos, Vector2 size, Transform parent = null)
        {
            var go = new GameObject(name, typeof(Image), typeof(Outline));
            go.transform.SetParent(parent ?? _canvas, false);
            go.GetComponent<Image>().color = Panel;
            var o = go.GetComponent<Outline>(); o.effectColor = new Color(0.95f, 0.8f, 0.5f, 0.35f); o.effectDistance = new Vector2(2, -2);
            Place((RectTransform)go.transform, anchor, pos, size);
            return go;
        }

        // TMP's own outlined material: its OUTLINE_ON variant ships with it (Resources), so the outline survives the build's
        // shader stripping; setting outlineWidth on the default material would not.
        static Material _outline;
        static Material OutlineMaterial => _outline ??= Outlined(Resources.Load<Material>("Fonts & Materials/LiberationSans SDF - Outline"));

        static Material Outlined(Material m)
        {
            m = new Material(m);
            m.SetFloat("_OutlineWidth", 0.28f); m.SetColor("_OutlineColor", new Color(0f, 0f, 0f, 0.9f)); m.SetFloat("_FaceDilate", 0.15f);
            return m;
        }

        static TextMeshProUGUI Text(Transform parent, string text, float size, TextAlignmentOptions align, Color color)
        {
            var go = new GameObject("Text", typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.text = text; t.fontSize = size; t.alignment = align; t.color = color; t.raycastTarget = false;
            t.fontSharedMaterial = OutlineMaterial;   // a dark rim keeps every label readable over bright ground (the desert sand)
            return t;
        }

        static GameObject Button(Transform parent, string label, UnityEngine.Events.UnityAction onClick, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var go = new GameObject("Button", typeof(Image), typeof(Button), typeof(Outline));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(0.14f, 0.15f, 0.2f, 1f);
            var o = go.GetComponent<Outline>(); o.effectColor = new Color(0.95f, 0.8f, 0.5f, 0.5f); o.effectDistance = new Vector2(2, -2);
            var b = go.GetComponent<Button>();
            var colors = b.colors; colors.highlightedColor = new Color(1.3f, 1.25f, 1.1f); colors.pressedColor = new Color(0.8f, 0.8f, 0.8f); b.colors = colors;
            b.onClick.AddListener(onClick);
            Place((RectTransform)go.transform, anchor, pos, size);
            var t = Text(go.transform, label, 28, TextAlignmentOptions.Center, Color.white);
            Stretch(t.rectTransform);
            return go;
        }

        static void Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = anchor; rt.pivot = new Vector2(anchor.x == 0.5f ? 0.5f : anchor.x, anchor.y); rt.anchoredPosition = pos; rt.sizeDelta = size;
        }

        static void Stretch(RectTransform rt) { rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero; }
    }
}
