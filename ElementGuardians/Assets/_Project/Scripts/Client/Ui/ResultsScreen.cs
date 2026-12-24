using System;
using EG.Core;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// The end of a level or an arena match (T45, SPEC-v3 §7.2): victory or defeat, the time, both players' damage and
    /// healing, the XP and gold this player earned in it and the level it opened; Continue (Play again in the arena) and
    /// Leave. It shows what the server sent (ResultInfo) and sends what is pressed. T110 (SPEC-v4 §9.2): in A's language:
    /// the title written the way the logo is, every number by its icon, each player by their element's icon (§9.1: the
    /// teammate by element and role).
    public sealed class ResultsScreen
    {
        public readonly Scope Scope;
        readonly string[] _levels;   // the campaign levels' names, for "opened"
        readonly Func<Element, Color> _colorOf;
        readonly TextMeshProUGUI _title, _time, _earnedXp, _earnedGold, _opened, _again;
        readonly Player _you, _mate;
        readonly GameObject _earned, _openedRow;
        readonly Button _rematch;
        string _rematchLabel;

        /// A player's row: their element's icon, who they are, their damage and healing.
        sealed class Player { public Image Element; public TextMeshProUGUI Name, Damage, Healing; }

        public ResultsScreen(Transform root, string[] levelNames, Func<Element, Color> colorOf, Action rematch, Action leave)
        {
            (_levels, _colorOf) = (levelNames, colorOf);
            Scope = UiKit.Page(root, "Results", null);
            Scope.gameObject.AddComponent<Image>().color = UiKit.Shade;   // the battle behind it, dimmed; it takes no clicks meanwhile
            var panel = UiKit.PanelColumn(Scope.transform, 900f);
            _title = UiKit.Title(panel, "").GetComponentInChildren<TextMeshProUGUI>();
            _time = Figure(Row(panel, "TimeRow", 44f), "Time", "ui_cooldown", UiKit.Muted, UiKit.BodySize);
            _you = NewPlayer(panel, "You");
            _mate = NewPlayer(panel, "Mate");
            var earned = Row(panel, "Earned", 56f);
            _earned = earned.gameObject;
            earned.GetComponent<HorizontalLayoutGroup>().spacing = 48f;
            _earnedXp = Figure(earned, "Xp", "ui_star", UiKit.Good, UiKit.HeadingSize);
            _earnedGold = Figure(earned, "Gold", "ui_gold", UiKit.Gold, UiKit.HeadingSize);
            _opened = Figure(Row(panel, "OpenedRow", 44f), "Opened", "ui_unlocked", UiKit.Gold, UiKit.BodySize);
            _openedRow = _opened.transform.parent.parent.gameObject;
            _again = Centred(UiKit.Text(panel, Strings.T("res.mate_again"), UiKit.SmallSize, UiKit.Good));
            var buttons = UiKit.KeepWidths(panel, UiKit.Line, TextAnchor.MiddleCenter);
            _rematch = UiKit.Button(buttons, Strings.T("res.continue"), rematch);
            var leaveButton = UiKit.Button(buttons, Strings.T("lobby.leave"), leave, 300f);
            UiKit.Link(_rematch, null, null, null, leaveButton);
            UiKit.Link(leaveButton, null, null, _rematch, null);
            Scope.First = _rematch;
            Scope.gameObject.SetActive(false);
        }

        /// The result `r` for this player's `slot`; `campaign`: Continue leads to the level select (else Play again).
        public void Show(ResultInfo r, LobbyInfo lobby, int slot, bool campaign)
        {
            int mate = 1 - slot;   // note: two players, as the lobby and the HUD have
            bool win = (Outcome)r.Outcome == Outcome.Victory;
            _title.text = Strings.Upper(Strings.T(win ? "res.victory" : "res.defeat"));
            _title.colorGradient = win ? new VertexGradient(UiKit.Bright, UiKit.Bright, UiKit.Gold, UiKit.Gold) : new VertexGradient(UiKit.Bright, UiKit.Bright, UiKit.Bad, UiKit.Bad);
            int seconds = (int)(r.Ticks * SimConstants.Dt);
            _time.text = $"{seconds / 60}:{seconds % 60:00}";
            ShowPlayer(_you, (Element)lobby.Element(slot), Strings.T("lobby.you"), r.DamageOf(slot), r.HealingOf(slot));
            var theirs = (Element)lobby.Element(mate);
            ShowPlayer(_mate, theirs, Strings.Member(theirs), r.DamageOf(mate), r.HealingOf(mate));
            _earned.SetActive(r.XpOf(slot) > 0 || r.GoldOf(slot) > 0);
            (_earnedXp.text, _earnedGold.text) = ($"+{r.XpOf(slot)}", $"+{r.GoldOf(slot)}");
            int opened = r.OpenedBy(slot);
            _openedRow.SetActive(opened > 0 && opened <= _levels.Length);
            if (opened > 0 && opened <= _levels.Length) _opened.text = _levels[opened - 1];
            _again.gameObject.SetActive(lobby.Rematch(mate) && !lobby.Rematch(slot));
            string label = lobby.Rematch(slot) ? "res.waiting" : campaign ? "res.continue" : "res.again";
            if (label != _rematchLabel) UiKit.Relabel(_rematch, Strings.T(_rematchLabel = label));
        }

        void ShowPlayer(Player p, Element e, string name, float damage, float healing)
        {
            bool known = e is Element.Fire or Element.Water or Element.Earth or Element.Air;
            p.Element.enabled = known;
            if (known) (p.Element.sprite, p.Element.color) = (UiKit.Art.Icon("element_" + e.ToString().ToLowerInvariant()), _colorOf(e));
            p.Name.text = name;
            p.Damage.text = damage.ToString("0");
            p.Healing.text = healing.ToString("0");
        }

        /// A player's row: the element's icon, the name, then damage and healing, each by its icon.
        Player NewPlayer(Transform panel, string name)
        {
            var row = Row(panel, name, 52f);
            var p = new Player { Element = UiKit.Icon(row, "element_fire", 44f, Color.white) };
            p.Element.name = "Element";
            p.Name = UiKit.Text(row, "", UiKit.BodySize, UiKit.Ink, UiKit.Art.Bold);
            p.Name.name = "Name";
            p.Name.textWrappingMode = TextWrappingModes.NoWrap;
            p.Name.gameObject.AddComponent<LayoutElement>().preferredWidth = 280f;
            p.Damage = Figure(row, "Damage", "weapon_sword", UiKit.Ink, UiKit.BodySize, 130f);
            p.Healing = Figure(row, "Healing", "stat_vitality", UiKit.Good, UiKit.BodySize, 130f);
            return p;
        }

        /// A centred row of the panel, named `name`.
        static RectTransform Row(Transform panel, string name, float height)
        {
            var row = UiKit.KeepWidths(panel, height, TextAnchor.MiddleCenter);
            row.name = name;
            var g = row.GetComponent<HorizontalLayoutGroup>();
            (g.spacing, g.childForceExpandHeight) = (16f, false);
            return row;
        }

        /// A number by its icon (`name`/Icon and `name`/Text); `width` above 0 keeps the text that wide.
        static TextMeshProUGUI Figure(Transform row, string name, string icon, Color color, float size, float width = 0f)
        {
            var part = UiKit.KeepWidths(row, size + 12f, TextAnchor.MiddleLeft);
            part.name = name;
            part.GetComponent<LayoutElement>().flexibleWidth = 0f;   // as wide as its icon and number: the row centres them
            var g = part.GetComponent<HorizontalLayoutGroup>();
            (g.spacing, g.childForceExpandHeight) = (10f, false);
            var i = UiKit.Icon(part, icon, size + 4f, Color.white);
            i.name = "Icon";
            var t = UiKit.Text(part, "", size, color, UiKit.Art.Bold);
            t.name = "Text";
            t.textWrappingMode = TextWrappingModes.NoWrap;
            if (width > 0f) t.gameObject.AddComponent<LayoutElement>().preferredWidth = width;
            return t;
        }

        static TextMeshProUGUI Centred(TextMeshProUGUI t)
        {
            t.alignment = TextAlignmentOptions.Center;
            return t;
        }
    }

    /// The stat screen (SPEC-v2 §5.3, T45 in the kit; works as before): the level, the points to spend, each stat with its
    /// value, − and +, and what it does now and after the points picked; Confirm sends one allocation per stat (the server
    /// checks each, AC-P2), Close. It never pauses the game and takes no arrows: it is played next to.
    public sealed class StatsScreen
    {
        static readonly string[] Keys = { "stat.strength", "stat.magic", "stat.vitality", "stat.agility", "stat.luck" };

        public readonly GameObject Panel;
        public readonly StatDraft Draft = new();
        readonly TextMeshProUGUI _title, _points;
        readonly TextMeshProUGUI[] _values = new TextMeshProUGUI[5], _effects = new TextMeshProUGUI[5];
        readonly Button _close;
        int _available;
        string _closeKey;

        public StatsScreen(Transform root, Action<Stat, int> allocate)
        {
            var panel = UiKit.Panel(root, new Vector2(780f, 700f));
            UiKit.Place(panel, new Vector2(1f, 0.5f), new Vector2(-40f, 40f), new Vector2(780f, 700f));
            Panel = panel.gameObject;
            Panel.name = "Stats";
            _title = UiKit.Heading(panel, "", 48f);
            UiKit.Place(_title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -26f), new Vector2(700f, 70f));   // T48: room for İ's dot
            _points = UiKit.Text(panel, "", UiKit.BodySize, UiKit.Ink);
            _points.alignment = TextAlignmentOptions.Center;
            UiKit.Place(_points.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -100f), new Vector2(700f, 36f));
            for (int i = 0; i < 5; i++)
            {
                var stat = (Stat)i;
                float y = -152f - i * 88f;
                var name = UiKit.Text(panel, Strings.T(Keys[i]), UiKit.BodySize, UiKit.Gold, UiKit.Art.Bold);
                name.alignment = TextAlignmentOptions.MidlineLeft;
                UiKit.Place(name.rectTransform, new Vector2(0f, 1f), new Vector2(48f, y), new Vector2(260f, 40f));
                _values[i] = UiKit.Text(panel, "", UiKit.BodySize, UiKit.Ink, UiKit.Art.Bold);
                _values[i].alignment = TextAlignmentOptions.MidlineRight;
                UiKit.Place(_values[i].rectTransform, new Vector2(0f, 1f), new Vector2(310f, y), new Vector2(150f, 40f));
                Small(panel, "Minus" + i, "-", () => Draft.Remove(stat), new Vector2(490f, y));
                Small(panel, "Plus" + i, "+", () => Draft.Add(stat, _available), new Vector2(560f, y));
                _effects[i] = UiKit.Text(panel, "", UiKit.SmallSize, UiKit.Muted);
                _effects[i].alignment = TextAlignmentOptions.MidlineLeft;
                UiKit.Place(_effects[i].rectTransform, new Vector2(0f, 1f), new Vector2(48f, y - 40f), new Vector2(690f, 30f));
            }
            var confirm = UiKit.Button(panel, Strings.T("stats.confirm"), () =>
            {
                for (int i = 0; i < 5; i++) if (Draft[(Stat)i] > 0) allocate((Stat)i, Draft[(Stat)i]);
                Draft.Clear();
            }, 300f);
            confirm.name = "Confirm";
            UiKit.Place((RectTransform)confirm.transform, new Vector2(0.5f, 0f), new Vector2(-170f, 32f), new Vector2(300f, UiKit.Line));
            _close = UiKit.Button(panel, Strings.T("stats.close", "Tab"), () => Panel.SetActive(false), 300f);
            UiKit.Place((RectTransform)_close.transform, new Vector2(0.5f, 0f), new Vector2(170f, 32f), new Vector2(300f, UiKit.Line));
            foreach (var b in Panel.GetComponentsInChildren<Button>()) b.navigation = new Navigation { mode = Navigation.Mode.None };   // WASD walks, it does not step here
            Panel.SetActive(false);
        }

        void Small(Transform panel, string name, string label, Action click, Vector2 at)
        {
            var b = UiKit.Button(panel, label, click, 56f, 48f);
            b.name = name;
            UiKit.Place((RectTransform)b.transform, new Vector2(0f, 1f), at, new Vector2(56f, 48f));
        }

        /// The character as the server has it (`v`), with the draft's points shown and their effect next to the current one.
        public void Show(CharacterView v, ElementDef role, TalismanDef talisman, ProgressionDef d, string closeKey)
        {
            _available = v.StatPoints;
            _title.text = Strings.Upper(Strings.T("stats.title", v.Level));
            _points.text = Strings.T("stats.points", v.StatPoints - Draft.Spent) + (Draft.Spent > 0 ? "  " + Strings.T("stats.picked", Draft.Spent) : "");
            var before = DerivedStats.Of(role, Draft.Preview(v, false), d, talisman);
            var after = DerivedStats.Of(role, Draft.Preview(v, true), d, talisman);
            for (int i = 0; i < 5; i++)
            {
                int pending = Draft[(Stat)i];
                _values[i].text = v.Stat((Stat)i) + (pending > 0 ? $"  +{pending}" : "");
                _values[i].color = pending > 0 ? UiKit.Good : UiKit.Ink;
                _effects[i].text = (Stat)i switch
                {
                    Stat.Strength => Change("stats.melee", $"x{before.Melee:0.00}", $"x{after.Melee:0.00}"),
                    Stat.Magic => Change("stats.spell", $"x{before.Spell:0.00}", $"x{after.Spell:0.00}"),
                    Stat.Vitality => Change("stats.hp", $"{before.MaxHp}", $"{after.MaxHp}"),
                    Stat.Agility => Change("stats.speed", $"-%{(1f - before.Cooldown) * 100:0} / +%{(before.Speed - 1f) * 100:0.#}",
                        $"-%{(1f - after.Cooldown) * 100:0} / +%{(after.Speed - 1f) * 100:0.#}"),
                    _ => Change("stats.luck", $"%{before.Crit * 100:0} / +%{(before.Gold - 1f) * 100:0}", $"%{after.Crit * 100:0} / +%{(after.Gold - 1f) * 100:0}"),
                };
            }
            if (closeKey != _closeKey) UiKit.Relabel(_close, Strings.T("stats.close", _closeKey = closeKey));
        }

        static string Change(string what, string from, string to) =>
            from == to ? $"{Strings.T(what)}: {from}" : $"{Strings.T(what)}: {from} → <color=#{ColorUtility.ToHtmlStringRGB(UiKit.Good)}>{to}</color>";
    }
}
