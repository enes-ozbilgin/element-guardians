using System;
using System.Collections.Generic;
using EG.Core;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// The lobby (T43, SPEC-v3 §7.2): a card per element from the data (role, health, both spells) that picks it, who chose
    /// which, both players' state, Ready and Leave; for the game this computer hosts, where the friend joins. It shows
    /// what the server says (Show) and sends what is pressed; nothing here decides. T109 (SPEC-v4 §9.2): four big cards,
    /// icon first, under a title written the way the logo is.
    public sealed class LobbyScreen
    {
        static readonly Element[] Elements = { Element.Fire, Element.Water, Element.Earth, Element.Air };
        static readonly Color Friend = new(0.62f, 0.78f, 1f);

        public readonly Scope Scope;
        readonly Dictionary<Element, Button> _cards = new();
        readonly Dictionary<Element, (TextMeshProUGUI who, Image chosen)> _marks = new();
        readonly Button _ready, _leave, _copy;
        readonly TextMeshProUGUI _self, _other, _hint, _host;
        readonly GameObject _hostRow;
        Element _mine = Element.Arcane;   // the element last shown as mine (Arcane: nothing shown yet)
        bool _readyShown;

        public LobbyScreen(Transform root, Content c, Func<Element, Color> colorOf, Action<Element> pick, Action<bool> ready, Action leave, Action copy)
        {
            Scope = UiKit.Page(root, "Lobby", null);
            var panel = UiKit.PanelColumn(Scope.transform, 1640f);
            UiKit.Title(panel, Strings.T("lobby.title"));
            var cards = UiKit.Row(panel, 440f, 24f);
            foreach (var e in Elements) _cards[e] = Card(cards, c, e, colorOf(e), pick);
            var states = UiKit.Row(panel, 36f, 40f);
            _self = Centred(UiKit.Text(states, ""));
            _other = Centred(UiKit.Text(states, ""));
            var buttons = UiKit.KeepWidths(panel, UiKit.Line, TextAnchor.MiddleCenter);
            _ready = UiKit.Button(buttons, Strings.T("lobby.ready"), () => ready(!_readyShown));
            _leave = UiKit.Button(buttons, Strings.T("lobby.leave"), leave, 300f);
            _hint = Centred(UiKit.Text(panel, "", UiKit.SmallSize, UiKit.Muted));
            var host = UiKit.KeepWidths(panel, 48f, TextAnchor.MiddleCenter);
            _hostRow = host.gameObject;
            _host = UiKit.Text(host, "", UiKit.BodySize, UiKit.Gold);
            _copy = UiKit.Button(host, Strings.T("menu.copy"), copy, 220f, 48f);
            _hostRow.SetActive(false);
            Scope.First = _cards[Element.Fire];
            Wire(Element.None);
        }

        /// The card of `element`.
        public Button Card(Element element) => _cards[element];

        /// What the server says now: the lobby, this player's slot, the match's state; `campaign`: Ready leads to the level
        /// select (else to the arena's countdown); `solo`: the teammate is the AI ally; `hostLine`: where a friend joins
        /// the game this computer hosts (null: it does not host one).
        public void Show(LobbyInfo lobby, int slot, MatchState state, bool campaign, bool solo, string hostLine)
        {
            int mate = 1 - slot;   // note: two players, as the HUD has; widen with four (Could)
            var mine = (Element)lobby.Element(slot);
            var theirs = lobby.Connected(mate) ? (Element)lobby.Element(mate) : Element.None;
            foreach (var e in Elements)
            {
                var (who, chosen) = _marks[e];
                var names = new List<string>();
                if (e == mine) names.Add(Strings.T("lobby.you"));
                if (e == theirs) names.Add(Strings.T(solo ? "lobby.ally" : "lobby.mate"));
                who.text = Strings.Upper(string.Join(" · ", names));
                who.color = e == mine ? UiKit.Gold : Friend;
                chosen.gameObject.SetActive(e == mine);
            }

            bool ready = lobby.Ready(slot);
            (_self.text, _self.color) = (Strings.T("lobby.self", Strings.Member(mine), State(ready)), ready ? UiKit.Good : UiKit.Ink);
            if (!lobby.Connected(mate)) (_other.text, _other.color) = (Strings.T("lobby.waiting"), UiKit.Gold);
            else (_other.text, _other.color) = (Strings.T(solo ? "lobby.ally_line" : "lobby.other", Strings.Member(theirs), State(lobby.Ready(mate))),
                lobby.Ready(mate) ? UiKit.Good : UiKit.Ink);
            _ready.interactable = mine != Element.None;
            if (ready != _readyShown || mine != _mine) UiKit.Relabel(_ready, Strings.T(ready ? "lobby.unready" : "lobby.ready"));
            _readyShown = ready;
            _hint.text = Strings.T(state == MatchState.WaitingForPlayers ? "lobby.hint_waiting" : !campaign ? "lobby.hint_arena" : solo ? "lobby.hint_solo" : "lobby.hint_levels");
            _hostRow.SetActive(hostLine != null);
            _host.text = hostLine ?? "";
            if (mine != _mine) Wire(mine);
            _mine = mine;
        }

        static string State(bool ready) => Strings.T(ready ? "lobby.is_ready" : "lobby.not_ready");

        /// The arrows: along the cards, down from any to Ready; up from the buttons to the element chosen (else the first).
        void Wire(Element mine)
        {
            for (int i = 0; i < Elements.Length; i++)
                UiKit.Link(_cards[Elements[i]], null, _ready, i > 0 ? _cards[Elements[i - 1]] : null, i < Elements.Length - 1 ? _cards[Elements[i + 1]] : null);
            var up = _cards.TryGetValue(mine, out var card) ? card : _cards[Element.Fire];
            UiKit.Link(_ready, up, _copy, null, _leave);
            UiKit.Link(_leave, up, _copy, _ready, null);
            UiKit.Link(_copy, _ready, null, null, null);
        }

        /// An element's card (T109: big, icon first, no paragraph): its colour along the top, its icon on a medallion, its name
        /// and role, its health by an icon and a number, its two spells as the HUD shows them (the spell's kind in the
        /// element's colour, the mouse button on a badge in the corner) with their names; at the bottom who chose it, and a
        /// tick on the one chosen here.
        Button Card(Transform row, Content c, Element e, Color color, Action<Element> pick)
        {
            var d = c.ElementOf(e);
            string key = e.ToString().ToLowerInvariant();
            var top = new Vector2(0.5f, 1f);
            var card = UiKit.Button(row, Strings.Element(e), () => pick(e), 372f, 440f);
            UiKit.Place(Img(card.transform, "Band", null, color).rectTransform, top, new Vector2(0f, -16f), new Vector2(320f, 6f));
            var medallion = Img(card.transform, "Medallion", UiKit.Art.Part("medallion"), Color.white);
            UiKit.Place(medallion.rectTransform, top, new Vector2(0f, -30f), new Vector2(116f, 116f));
            var icon = UiKit.Icon(medallion.transform, "element_" + key, 62f, color);
            icon.name = "Element";
            UiKit.Place(icon.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(62f, 62f));
            var name = card.GetComponent<Widget>().Label;
            name.fontSizeMax = name.fontSize = 36f;
            UiKit.Place(name.rectTransform, top, new Vector2(0f, -150f), new Vector2(330f, 46f));
            Line(card, Strings.T("role." + key), -196f, UiKit.BodySize, UiKit.Gold);
            var health = (RectTransform)new GameObject("Health", typeof(RectTransform)).transform;
            health.SetParent(card.transform, false);
            UiKit.Place(health, top, new Vector2(0f, -232f), new Vector2(160f, 32f));
            var heart = UiKit.Icon(health, "stat_vitality", 28f, new Color(0.9f, 0.27f, 0.3f));
            heart.name = "Icon";
            UiKit.Place(heart.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-28f, 0f), new Vector2(28f, 28f));
            var hp = UiKit.Text(health, d.MaxHp.ToString(), UiKit.BodySize, UiKit.Ink, UiKit.Art.Bold);
            hp.alignment = TextAlignmentOptions.MidlineLeft;
            UiKit.Place(hp.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-8f, 0f), new Vector2(90f, 32f));
            hp.rectTransform.pivot = new Vector2(0f, 0.5f);
            Spell(card, 0, c.Spell(d.PrimarySpell), color);
            Spell(card, 1, c.Spell(d.SecondarySpell), color);
            var who = Line(card, "", -402f, UiKit.SmallSize, UiKit.Gold);
            who.name = "Who";
            who.fontStyle = FontStyles.Bold;
            var chosen = UiKit.Icon(card.transform, "ui_confirm", 36f, UiKit.Gold);
            UiKit.Place(chosen.rectTransform, Vector2.one, new Vector2(-20f, -20f), new Vector2(36f, 36f));
            chosen.gameObject.SetActive(false);
            _marks[e] = (who, chosen);
            return card;
        }

        /// A spell on its card, as the HUD's slot shows it (T108): a stone slot, the spell's kind in the element's colour, its
        /// mouse button on a badge in the corner; its name under it.
        static void Spell(Component card, int slot, SpellDef spell, Color color)
        {
            var root = (RectTransform)new GameObject("Spell" + slot, typeof(RectTransform)).transform;
            root.SetParent(card.transform, false);
            UiKit.Place(root, new Vector2(0.5f, 1f), new Vector2(slot == 0 ? -86f : 86f, -276f), new Vector2(88f, 88f));
            UiKit.Stretch(Img(root, "Frame", UiKit.Art.Part("slot"), Color.white).rectTransform);
            var icon = UiKit.Icon(root, UiKit.SpellIcon(spell.Family), 48f, color);
            icon.name = "Icon";
            UiKit.Place(icon.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(48f, 48f));
            var badge = UiKit.MouseBadge(root, slot == 1, 28f);
            UiKit.Place(badge, new Vector2(0f, 1f), new Vector2(-6f, 6f), badge.sizeDelta);
            var name = Centred(UiKit.Text(root, Strings.Name(spell.Key), 20f, UiKit.Muted));
            name.name = "Name";
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.enableAutoSizing = true;   // a long name in another language shrinks to the width
            (name.fontSizeMin, name.fontSizeMax) = (14f, 20f);
            UiKit.Place(name.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, -6f), new Vector2(168f, 28f));
            name.rectTransform.pivot = new Vector2(0.5f, 1f);
        }

        static Image Img(Transform parent, string name, Sprite sprite, Color color)
        {
            var img = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            img.transform.SetParent(parent, false);
            img.sprite = sprite;
            img.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        static TextMeshProUGUI Line(Component card, string text, float y, float size, Color color)
        {
            var t = Centred(UiKit.Text(card.transform, text, size, color));
            UiKit.Place(t.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(330f, 32f));
            return t;
        }

        static TextMeshProUGUI Centred(TextMeshProUGUI t)
        {
            t.alignment = TextAlignmentOptions.Center;
            return t;
        }
    }
}
