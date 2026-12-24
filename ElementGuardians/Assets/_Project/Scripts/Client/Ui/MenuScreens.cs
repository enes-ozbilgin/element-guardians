using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// The pages before a game (T5; T39 builds them with UiKit): main menu, single player, multiplayer (host | join). They
    /// show what MenuFlow says and tell it what was pressed; nothing here decides. The player's name, which a game is saved
    /// under, is on the two pages that start one: two fields, one name. T107: in the look chosen for the main menu (T90's
    /// direction A, "carved stone"; AC-U14) every page stands at the screen's left edge, the live scene free beside it, its
    /// title written the way the logo is.
    public sealed class MenuScreens
    {
        /// The three pages, by MenuFlow.Page.
        public readonly Scope[] Pages = new Scope[3];
        readonly Transform _root;
        readonly MenuFlow _flow;
        readonly GameSettings _prefs;
        readonly SaveStore _saves;
        readonly ClientSession _session;   // null in a test
        readonly int _biomes;
        readonly TextMeshProUGUI[] _line = new TextMeshProUGUI[3];   // a page's last line: what went wrong, else what is going on
        readonly TMP_InputField[] _names = new TMP_InputField[2];   // single player, multiplayer
        readonly TextMeshProUGUI[] _saveLine = new TextMeshProUGUI[2];
        readonly Button[] _start = new Button[2], _newGame = new Button[2];   // single player, host
        readonly Button[] _recent = new Button[3];
        readonly TMP_InputField _address;
        readonly Button _join, _fireFix;
        readonly TextMeshProUGUI _own, _fireLine;
        readonly GameObject _recentCaption;
        float _ownAt, _saveAt;   // the next look at this computer's addresses (every 2 s) and at the save (every 1 s)
        bool _typedJoin;         // the join under way was typed in: its address is remembered once it is in
        // Windows Firewall and a hosted game (T7): asked in the background each time the multiplayer page opens.
        Firewall.Status _fire;
        Task<Firewall.Status> _fireTask;   // a query or a fix under way; never faults
        bool _fireFixing, _multiWasOpen;
        string _fireLabel;

        public MenuScreens(Transform root, MenuFlow flow, GameSettings prefs, SaveStore saves, ClientSession session, int biomes,
            Action settings = null, Action credits = null)
        {
            (_root, _flow, _prefs, _saves, _session, _biomes) = (root, flow, prefs, saves, session, biomes);
            string name = GameArgs.Get("-name") ?? prefs.PlayerName;   // a save on the server is kept under it

            // The main menu (T90, SPEC-v4 §9.2): the game's name as a logo over the list.
            var main = Page(MenuFlow.Page.Main, null, 620f);
            UiKit.Logo(main, Strings.T("menu.title"), 72f);
            UiKit.Button(main, Strings.T("menu.solo"), () => _flow.Go(MenuFlow.Page.Solo));
            UiKit.Button(main, Strings.T("menu.multi"), () => _flow.Go(MenuFlow.Page.Multi));
            UiKit.Button(main, Strings.T("menu.settings"), () => settings?.Invoke());
            UiKit.Button(main, Strings.T("menu.credits"), () => credits?.Invoke());
            UiKit.Button(main, Strings.T("menu.quit"), ClientApp.Quit);
            LastLine(main, MenuFlow.Page.Main);
            var version = UiKit.Text(Pages[0].transform, Strings.T("menu.version", GameArgs.Version), UiKit.SmallSize, UiKit.Muted);
            version.alignment = TextAlignmentOptions.BottomRight;
            UiKit.Place(version.rectTransform, Vector2.right, new Vector2(-28f, 20f), new Vector2(600f, 40f));

            var solo = Page(MenuFlow.Page.Solo, _flow.Back, 640f);
            UiKit.Title(solo, Strings.T("menu.solo"));
            Centred(UiKit.Text(solo, Strings.T("menu.solo_text"), UiKit.SmallSize, UiKit.Muted));
            _names[0] = NameRow(solo, name);
            _saveLine[0] = Centred(UiKit.Text(solo, ""));
            _start[0] = UiKit.Button(solo, Strings.T("menu.start"), () => Play(MenuFlow.Mode.Solo));
            _newGame[0] = UiKit.Button(solo, Strings.T("menu.new_game"), () => AskNewGame(MenuFlow.Mode.Solo));
            UiKit.Button(solo, Strings.T("menu.back"), _flow.Back);
            LastLine(solo, MenuFlow.Page.Solo);
            Pages[1].First = _start[0];   // Enter plays at once

            var multi = Page(MenuFlow.Page.Multi, _flow.Back, 1200f);
            UiKit.Title(multi, Strings.T("menu.multi"));
            _names[1] = NameRow(multi, name);
            var columns = UiKit.Row(multi, 0f, 48f);
            var host = UiKit.Column(columns);
            UiKit.Heading(host, Strings.T("menu.host"), 30f);
            _own = Centred(UiKit.Text(host, ""));
            _fireLine = Centred(UiKit.Text(host, "", UiKit.SmallSize, UiKit.Muted));
            _fireFix = UiKit.Button(host, Strings.T("fw.fix"), FixFirewall, 400f, 48f);
            _saveLine[1] = Centred(UiKit.Text(host, ""));
            Room(host);
            _start[1] = UiKit.Button(host, Strings.T("menu.host"), () => Play(MenuFlow.Mode.Host));
            _newGame[1] = UiKit.Button(host, Strings.T("menu.host_new"), () => AskNewGame(MenuFlow.Mode.Host));
            var join = UiKit.Column(columns);
            UiKit.Heading(join, Strings.T("menu.join"), 30f);
            Room(join);   // the start buttons share the bottom row: right goes from one to the other, not to Back
            _recentCaption = UiKit.Text(join, Strings.T("menu.recent"), UiKit.SmallSize, UiKit.Muted).gameObject;
            for (int i = 0; i < _recent.Length; i++)
            {
                int index = i;
                _recent[i] = UiKit.Button(join, "", () => _address.text = _prefs.Recent[index], 400f, 48f);
                var label = _recent[i].GetComponent<Widget>().Label;   // an address, not a word: the body font, as typed
                label.font = UiKit.Art.Body;
                label.fontStyle = FontStyles.Normal;
            }
            UiKit.Text(join, Strings.T("menu.address"), UiKit.SmallSize, UiKit.Muted);
            _address = UiKit.Input(join, prefs.Recent?.FirstOrDefault() ?? "", Strings.T("menu.address_hint"));
            _join = UiKit.Button(join, Strings.T("menu.connect"), () => { _typedJoin = true; Play(MenuFlow.Mode.Join, _address.text); });
            ShowRecent();
            foreach (var half in new[] { host, join })   // two equal halves, however long their lines are
            {
                var e = half.gameObject.AddComponent<LayoutElement>();
                e.preferredWidth = 0f;
                e.flexibleWidth = 1f;
            }
            // Back sits under the host column: centred, it would be nearer the host button's right than the connect button is.
            UiKit.Button(UiKit.KeepWidths(multi, UiKit.Line, TextAnchor.MiddleLeft), Strings.T("menu.back"), _flow.Back);
            LastLine(multi, MenuFlow.Page.Multi);
            Pages[2].First = _start[1];
            _fireFix.gameObject.SetActive(false);
            foreach (var b in _newGame) b.gameObject.SetActive(false);   // until a save is found
        }

        string Name => _names[0].text.Trim();

        /// Shows the page the flow is on (none in a game) and what is going on.
        public void Update(bool inGame)
        {
            if (_typedJoin && _flow.InGame)
            {
                _typedJoin = false;
                _prefs.Recent = MenuFlow.Remember(_prefs.Recent, _session?.Address);
                _prefs.Save();
                ShowRecent();
            }
            else if (_flow.Playing != MenuFlow.Mode.Join) _typedJoin = false;

            for (int i = 0; i < Pages.Length; i++) Pages[i].gameObject.SetActive(!inGame && (int)_flow.Current == i);
            if (inGame) return;   // nothing of the menu is on screen: a battle pays nothing for it

            var line = _line[(int)_flow.Current];
            bool failed = !string.IsNullOrEmpty(_flow.Error);
            line.color = failed ? UiKit.Bad : UiKit.Muted;
            line.text = failed ? _flow.Error : _flow.Now switch
            {
                MenuFlow.Step.ServerClosing => Strings.T("menu.closing"),
                MenuFlow.Step.ServerStarting => Strings.T("menu.starting"),
                MenuFlow.Step.Menu => "",
                _ => _session?.StatusText ?? "",
            };
            bool free = _flow.Now == MenuFlow.Step.Menu;
            foreach (var b in _start) b.interactable = free;
            foreach (var b in _newGame) b.interactable = free;
            _join.interactable = _flow.Playing == MenuFlow.Mode.None;
            if (Time.unscaledTime >= _saveAt) ShowSave();
            bool multi = _flow.Current == MenuFlow.Page.Multi;
            // Asked for somebody who is looking at the page, not for a join passing through it (a bot, -auto join).
            UpdateFirewall(multi && _flow.Playing == MenuFlow.Mode.None);
            if (multi && Time.unscaledTime >= _ownAt)
            {
                _ownAt = Time.unscaledTime + 2f;
                var own = MenuFlow.OwnAddresses();
                _own.text = own.Count > 0 ? $"{Strings.T("menu.own")}\n<b>{string.Join("\n", own)}</b>" : Strings.T("menu.own_none");
            }
        }

        /// The save a game would continue (T6), under the name on the page: the start buttons say continue or start, and
        /// "new game" is there only when there is something to set aside.
        void ShowSave()
        {
            _saveAt = Time.unscaledTime + 1f;
            var save = _saves.Summary(Name);
            string line = save is var (level, biomes) ? Strings.T("menu.save", level, biomes, _biomes) : Strings.T("menu.no_save");
            UiKit.Relabel(_start[0], Strings.T(save != null ? "menu.continue" : "menu.start"));
            UiKit.Relabel(_start[1], Strings.T(save != null ? "menu.host_continue" : "menu.host"));
            for (int i = 0; i < _saveLine.Length; i++)
            {
                _saveLine[i].text = line;
                _newGame[i].gameObject.SetActive(save != null);
            }
        }

        /// The firewall line of the host column. The rule is the server's, and the server is this exe.
        void UpdateFirewall(bool open)
        {
            if (open && !_multiWasOpen) _fireTask ??= Firewall.Query(LocalServerProcess.ExePath);
            _multiWasOpen = open;
            if (_fireTask != null && _fireTask.IsCompleted) { _fire = _fireTask.Result; _fireTask = null; _fireFixing = false; }

            (_fireLine.text, _fireLine.color) = _fire switch
            {
                Firewall.Status.Allowed => (Strings.T("fw.allowed"), UiKit.Good),
                Firewall.Status.NoRule => (Strings.T("fw.no_rule"), UiKit.Gold),
                Firewall.Status.Blocked => (Strings.T("fw.blocked"), UiKit.Bad),
                _ => (Strings.T(_fireTask != null ? "fw.checking" : "fw.unknown"), UiKit.Muted),
            };
            _fireFix.gameObject.SetActive(_fire == Firewall.Status.NoRule || _fire == Firewall.Status.Blocked);
            _fireFix.interactable = _fireTask == null;
            string label = _fireFixing ? "fw.fixing" : "fw.fix";
            if (label != _fireLabel) UiKit.Relabel(_fireFix, Strings.T(_fireLabel = label));
        }

        void FixFirewall()
        {
            if (_fireTask != null) return;
            _fireFixing = true;
            _fireTask = Firewall.Fix(LocalServerProcess.ExePath);
        }

        /// A start button: the name on the page is the one the game is played and saved under.
        void Play(MenuFlow.Mode mode, string address = null)
        {
            if (_session != null) _session.Name = Name;
            _flow.Play(mode, address);
        }

        /// "New game" asks first (the kit's dialog, the safe answer focused); yes sets the save aside and starts.
        void AskNewGame(MenuFlow.Mode mode) =>
            UiKit.Confirm(_root, Strings.T("menu.new_game"), Strings.T("menu.new_game_text", Name), Strings.T("ui.yes"), Strings.T("ui.cancel"),
                yes => { if (yes) NewGame(mode); });

        /// Sets the save aside (it stays next to it as .bak) and starts.
        void NewGame(MenuFlow.Mode mode)
        {
            try { _saves.Retire(Name); }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { return; }   // the save is held: it stays, and so does the menu
            _saveAt = 0f;
            Play(mode);
        }

        void ShowRecent()
        {
            var recent = _prefs.Recent ?? new string[0];
            for (int i = 0; i < _recent.Length; i++)
            {
                bool has = i < recent.Length;
                _recent[i].gameObject.SetActive(has);
                if (has) _recent[i].GetComponent<Widget>().Label.text = recent[i];
            }
            _recentCaption.SetActive(recent.Length > 0);
        }

        /// A page: the whole canvas, with a panel as tall as what it holds at its left edge (UiKit.EdgeColumn). `back` is
        /// its Esc.
        RectTransform Page(MenuFlow.Page page, Action back, float width)
        {
            var scope = Pages[(int)page] = UiKit.Page(_root, page.ToString(), back);
            return UiKit.EdgeColumn(scope.transform, width);
        }

        /// The name field and its caption, centred. Both pages' fields hold one name; it is kept once typed.
        TMP_InputField NameRow(Transform column, string name)
        {
            var row = UiKit.KeepWidths(column, 60f, TextAnchor.MiddleCenter);
            UiKit.Text(row, Strings.T("menu.name"), UiKit.BodySize, UiKit.Muted).alignment = TextAlignmentOptions.MidlineRight;
            var field = UiKit.Input(row, name, "", 340f);
            field.onValueChanged.AddListener(text => { foreach (var f in _names) if (f != null && f != field) f.SetTextWithoutNotify(text); });
            field.onEndEdit.AddListener(_ => { _prefs.PlayerName = Name; _prefs.Save(); });
            return field;
        }

        /// The line every page ends with: what went wrong, else what is going on. It keeps its room, so the page does not move
        /// when it fills.
        void LastLine(Transform column, MenuFlow.Page page)
        {
            var t = _line[(int)page] = Centred(UiKit.Text(column, "", UiKit.SmallSize, UiKit.Muted));
            t.gameObject.AddComponent<LayoutElement>().minHeight = 30f;
        }

        /// A gap that takes whatever height its column has to spare.
        static void Room(Transform column)
        {
            var room = new GameObject("Room", typeof(RectTransform), typeof(LayoutElement));
            room.transform.SetParent(column, false);
            room.GetComponent<LayoutElement>().flexibleHeight = 1f;
        }

        static TextMeshProUGUI Centred(TextMeshProUGUI t)
        {
            t.alignment = TextAlignmentOptions.Center;
            return t;
        }
    }
}
