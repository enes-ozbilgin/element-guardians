using System;
using System.Collections.Generic;
using System.Linq;
using EG.Core;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// The level select (T43, SPEC-v3 §7.2): a card per campaign level (its name, element, boss, and whether it is locked)
    /// with the party's strong and weak elements against it (T25); a locked level cannot be picked. "Change element" takes
    /// the party back to the lobby (the server's rule: a player no longer ready). It shows what the server says (Show) and
    /// sends what is pressed. T109 (SPEC-v4 §9.2): biome cards, icon first, under a title written the way the logo is: a
    /// picture of the level, its name, its element's icon, its boss; a locked one darkened under a lock; strong and weak by
    /// icons.
    public sealed class LevelSelectScreen
    {
        public readonly Scope Scope;
        readonly Content _c;
        static readonly Element[] Four = { Element.Fire, Element.Water, Element.Earth, Element.Air };
        readonly Element[] _elements;   // each level's element
        readonly Button[] _cards;
        readonly Affinity[] _strong, _weak;
        readonly GameObject[] _shades, _locks;
        readonly Button _change, _leave;
        int _open = -1;
        string _party;

        public LevelSelectScreen(Transform root, Content c, Func<Element, Color> colorOf, Action<int> pick, Action change, Action leave)
        {
            _c = c;
            var maps = new Campaign(c).Levels;
            _elements = Array.ConvertAll(maps, m => Campaign.ElementOf(c, m));
            (_cards, _strong, _weak) = (new Button[maps.Length], new Affinity[maps.Length], new Affinity[maps.Length]);
            (_shades, _locks) = (new GameObject[maps.Length], new GameObject[maps.Length]);
            Scope = UiKit.Page(root, "LevelSelect", null);
            var panel = UiKit.PanelColumn(Scope.transform, 1700f);
            UiKit.Title(panel, Strings.T("levels.title"));
            var row = UiKit.Row(panel, 470f, 20f);
            for (int i = 0; i < maps.Length; i++) Card(row, i, maps[i], colorOf, pick);
            Centred(UiKit.Text(panel, Strings.T("levels.hint"), UiKit.SmallSize, UiKit.Muted));
            var buttons = UiKit.KeepWidths(panel, UiKit.Line, TextAnchor.MiddleCenter);
            _change = UiKit.Button(buttons, Strings.T("levels.change"), change);
            _leave = UiKit.Button(buttons, Strings.T("lobby.leave"), leave, 300f);
        }

        /// The card of level `index` (0: the first).
        public Button Card(int index) => _cards[index];

        /// What the server says now: the party (its elements) and how many levels it may enter.
        public void Show(LobbyInfo lobby, int open)
        {
            var party = new List<Element>();
            for (int s = 0; s < 2; s++)   // note: two players, as the lobby has
                if (lobby.Connected(s) && lobby.Element(s) != 0 && !party.Contains((Element)lobby.Element(s))) party.Add((Element)lobby.Element(s));
            string key = string.Join(",", party);
            if (key != _party)
            {
                _party = key;
                for (int i = 0; i < _cards.Length; i++)
                {
                    _strong[i].Show(party, e => _c.Affinity.Of(e, _elements[i]) > 1f);
                    _weak[i].Show(party, e => _c.Affinity.Of(e, _elements[i]) < 1f);
                }
            }
            open = Mathf.Clamp(open, 1, _cards.Length);
            if (open == _open) return;
            _open = open;
            for (int i = 0; i < _cards.Length; i++)
            {
                _cards[i].interactable = i < open;
                _shades[i].SetActive(i >= open);
                _locks[i].SetActive(i >= open);
            }
            Scope.First = _cards[open - 1];   // the page opens on the furthest level open: the next one to play
            Wire(open);
        }

        /// A card's strong or weak row (T109): its arrow, then an icon for each of the party's elements that is, or a dash.
        sealed class Affinity
        {
            public readonly Dictionary<Element, GameObject> Icons = new();
            public TextMeshProUGUI Dash;

            public void Show(List<Element> party, Func<Element, bool> test)
            {
                bool any = false;
                foreach (var (e, icon) in Icons)
                {
                    bool on = party.Contains(e) && test(e);
                    icon.SetActive(on);
                    any |= on;
                }
                Dash.gameObject.SetActive(!any);
            }
        }

        /// The arrows: along the open levels (a locked one is not stepped on), down to the buttons, back up to the furthest open.
        void Wire(int open)
        {
            for (int i = 0; i < _cards.Length; i++)
                UiKit.Link(_cards[i], null, _change, i > 0 && i - 1 < open ? _cards[i - 1] : null, i + 1 < open ? _cards[i + 1] : null);
            UiKit.Link(_change, _cards[open - 1], null, null, _leave);
            UiKit.Link(_leave, _cards[open - 1], null, _change, null);
        }

        /// A level's card (T109, a biome card): a picture of the level with its element's colour under it, its number and name,
        /// its element's icon and name, its boss by an icon and its name, the party's strong and weak elements there by
        /// icons; while nobody in the party has opened it, the picture darkened under a lock.
        void Card(Transform row, int i, MapDef map, Func<Element, Color> colorOf, Action<int> pick)
        {
            var top = new Vector2(0.5f, 1f);
            var color = colorOf(_elements[i]);
            var card = _cards[i] = UiKit.Button(row, $"{i + 1}. {Strings.Name(map.Key)}", () => pick(i), 300f, 470f);
            string biome = map.Key.Substring(map.Key.IndexOf('.') + 1);
            var picture = Img(card.transform, "Picture", UiKit.Art.Picture("biome_" + biome), Color.white);
            UiKit.Place(picture.rectTransform, top, new Vector2(0f, -14f), new Vector2(272f, 153f));
            UiKit.Place(Img(card.transform, "Band", null, color).rectTransform, top, new Vector2(0f, -167f), new Vector2(272f, 5f));
            var shade = Img(card.transform, "Shade", null, new Color(0.02f, 0.02f, 0.04f, 0.72f));
            UiKit.Place(shade.rectTransform, top, new Vector2(0f, -14f), new Vector2(272f, 158f));
            _shades[i] = shade.gameObject;
            var lockIcon = UiKit.Icon(card.transform, "ui_locked", 56f, UiKit.Bright);
            lockIcon.name = "Lock";
            UiKit.Place(lockIcon.rectTransform, top, new Vector2(0f, -64f), new Vector2(56f, 56f));
            _locks[i] = lockIcon.gameObject;
            var name = card.GetComponent<Widget>().Label;
            name.textWrappingMode = TextWrappingModes.Normal;   // a long name takes two lines
            UiKit.Place(name.rectTransform, top, new Vector2(0f, -180f), new Vector2(268f, 76f));
            if (_elements[i] != Element.None)
                IconRow(card, "Element", -262f, "element_" + _elements[i].ToString().ToLowerInvariant(), color, Strings.Element(_elements[i]), color, UiKit.BodySize);
            IconRow(card, "Boss", -304f, "ui_boss", UiKit.Muted, Strings.Boss(_c.BossOf(map.Boss).Key), UiKit.Ink, UiKit.SmallSize);
            _strong[i] = Affinities(card, "Strong", -350f, "ui_arrow_up", UiKit.Good, colorOf);
            _weak[i] = Affinities(card, "Weak", -394f, "ui_arrow_down", UiKit.Bad, colorOf);
        }

        /// A centred row on the card at `y`: an icon, then a text (named Text).
        static RectTransform IconRow(Component card, string name, float y, string icon, Color iconColor, string text, Color textColor, float size)
        {
            var row = Row(card, name, y);
            Sized(UiKit.Icon(row, icon, 30f, iconColor), 30f).name = "Icon";
            var t = UiKit.Text(row, text, size, textColor);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.enableAutoSizing = true;   // a long boss name shrinks to the card
            (t.fontSizeMin, t.fontSizeMax) = (size * 0.7f, size);
            return row;
        }

        /// A strong or weak row: its arrow, an icon for each element (shown when the party's and it is), or a dash.
        static Affinity Affinities(Component card, string name, float y, string arrow, Color color, Func<Element, Color> colorOf)
        {
            var row = Row(card, name, y);
            Sized(UiKit.Icon(row, arrow, 30f, color), 30f);
            var a = new Affinity();
            foreach (var e in Four)
            {
                var icon = Sized(UiKit.Icon(row, "element_" + e.ToString().ToLowerInvariant(), 34f, colorOf(e)), 34f);
                a.Icons[e] = icon.gameObject;
            }
            a.Dash = UiKit.Text(row, "—", UiKit.BodySize, color);
            return a;
        }

        static RectTransform Row(Component card, string name, float y)
        {
            var row = UiKit.KeepWidths(card.transform, 38f, TextAnchor.MiddleCenter);
            row.name = name;
            UiKit.Place(row, new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(268f, 38f));
            var g = row.GetComponent<HorizontalLayoutGroup>();
            (g.spacing, g.childForceExpandHeight) = (8f, false);
            return row;
        }

        static Image Sized(Image icon, float size)
        {
            var e = icon.gameObject.AddComponent<LayoutElement>();
            (e.preferredWidth, e.preferredHeight) = (size, size);
            return icon;
        }

        static Image Img(Transform parent, string name, Sprite sprite, Color color)
        {
            var img = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            img.transform.SetParent(parent, false);
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        static TextMeshProUGUI Centred(TextMeshProUGUI t)
        {
            t.alignment = TextAlignmentOptions.Center;
            return t;
        }
    }
}
