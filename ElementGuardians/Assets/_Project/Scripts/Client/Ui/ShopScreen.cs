using System;
using System.Collections.Generic;
using System.Linq;
using EG.Core;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// The market's window (T52, SPEC-v3 §8.2), in the middle of the screen. Only E at the counter opens it, never walking
    /// up to it (NextOpen; GameUi asks every frame). Four tabs sort the stock: weapons, spells, potions, and special (the
    /// phoenix rune, the talisman). A row shows the icon, the name, a short description and the effect, the price and what
    /// stands in the way. The row with the focus (the pointer's or the arrows') is the one described beside the list, with
    /// what the player holds against it. A click or Enter buys it: what cannot be bought says why and sends nothing; the
    /// server checks the rest (Shop.Buy) and its answer shows under the list. While it is open the character stands
    /// still (GameUi.MenuOpen); the game goes on. T110 (SPEC-v4 §9.2): titled the way the logo is; every icon in a carved
    /// slot, a weapon's tier the slot's rim (no tier code in a name, §9.1).
    public sealed class ShopScreen
    {
        public enum Tab { Weapons, Spells, Potions, Special }

        public sealed class Row
        {
            public ushort Id; public ShopEntry Entry; public Tab Tab; public Button Button;
            internal TextMeshProUGUI Name, Description, Effect, Price, Status; internal UiKit.ItemSlot Item;
        }

        public readonly Scope Scope;
        public readonly List<Row> Rows = new();
        /// The server's answer, or why a row cannot be bought.
        public readonly TextMeshProUGUI Message;
        /// The selected item's effect, and what the player holds against it.
        public readonly TextMeshProUGUI Detail, Compare;
        public bool IsOpen => Scope.gameObject.activeSelf;
        /// The frame it last closed: an Esc that closed it is not the game menu's too.
        public int ClosedAt { get; private set; } = -1;

        const float ListWidth = 860f, DetailWidth = 460f, RowHeight = 140f;   // three rows to a tab
        readonly Content _c;
        readonly Action<ushort> _buy;
        readonly Button[] _tabs;
        readonly RectTransform[] _pages;
        readonly Button _close;
        readonly TextMeshProUGUI _gold, _name, _description, _price, _empty;
        readonly UiKit.ItemSlot _item;
        int _shop = -1;
        ushort _selected;
        CharacterView _v;
        Element _element;

        public ShopScreen(Transform root, Content c, Action<ushort> buy)
        {
            (_c, _buy) = (c, buy);
            Scope = UiKit.Page(root, "Shop", Close);
            Scope.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);   // the game goes on behind it, dimmed
            var panel = UiKit.PanelColumn(Scope.transform, 1440f);
            UiKit.Title(panel, Strings.T("shop.title"));
            _gold = Centred(UiKit.Text(panel, "", UiKit.BodySize, UiKit.Gold, UiKit.Art.Bold));

            var body = UiKit.KeepWidths(panel, 560f, TextAnchor.UpperCenter);
            body.GetComponent<HorizontalLayoutGroup>().spacing = 32f;
            var list = Box(body, "List", ListWidth, 560f);
            (_tabs, _pages) = UiKit.Tabs(list, new[] { Strings.T("shop.tab.weapons"), Strings.T("shop.tab.spells"), Strings.T("shop.tab.potions"), Strings.T("shop.tab.special") });
            for (int i = 0; i < _tabs.Length; i++)
            {
                int shown = i;
                UiKit.Column(_pages[i], 12f);
                _tabs[i].onClick.AddListener(() => Wire(shown));   // after the kit's own listener has shown the page
            }
            _empty = Centred(UiKit.Text(list, Strings.T("shop.none"), UiKit.SmallSize, UiKit.Muted));
            UiKit.Place(_empty.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(ListWidth, 40f));

            var detail = UiKit.Column(Box(body, "Detail", DetailWidth, 560f), 14f, 8f);
            var iconRow = UiKit.KeepWidths(detail, 120f, TextAnchor.MiddleCenter);
            iconRow.GetComponent<HorizontalLayoutGroup>().childControlHeight = false;   // the slot keeps its square; the column stretches the row
            _item = UiKit.Item(iconRow, 120f);
            _name = UiKit.Heading(detail, "", 32f);
            _description = Centred(UiKit.Text(detail, "", UiKit.BodySize, UiKit.Ink));
            Detail = Centred(UiKit.Text(detail, "", UiKit.BodySize, UiKit.Bright, UiKit.Art.Bold));
            Compare = Centred(UiKit.Text(detail, "", UiKit.SmallSize, UiKit.Muted));
            _price = Centred(UiKit.Text(detail, "", UiKit.BodySize, UiKit.Gold, UiKit.Art.Bold));

            Message = Centred(UiKit.Text(panel, "", UiKit.SmallSize, UiKit.Muted));
            Message.gameObject.AddComponent<LayoutElement>().minHeight = 30f;
            var bottom = UiKit.KeepWidths(panel, UiKit.Line, TextAnchor.MiddleCenter);
            bottom.GetComponent<HorizontalLayoutGroup>().spacing = 40f;
            var hint = UiKit.Text(bottom, Strings.T("shop.buy_hint"), UiKit.SmallSize, UiKit.Muted);
            hint.alignment = TextAlignmentOptions.MidlineRight;
            hint.gameObject.AddComponent<LayoutElement>().preferredWidth = 760f;
            _close = UiKit.Button(bottom, Strings.T("set.close"), Close);
            Scope.gameObject.SetActive(false);
        }

        // ---------- what GameUi calls ----------

        /// Whether the window is open from now on: E at the counter (within reach) opens it when no enemy is near; E,
        /// leaving the reach, falling or the battle's end close it. Walking up to the counter alone never opens it.
        public static bool NextOpen(bool open, bool interact, bool inReach, bool enemiesNear, bool canShop) =>
            canShop && inReach && (open ? !interact : interact && !enemiesNear);

        /// Opens on the stock of the market `shop` (rows built again when it is another market's), over everything else.
        public void Open(ushort shop, CharacterView v, Element element)
        {
            if (shop != _shop) Build(shop);
            Message.text = "";
            Scope.Last = null;
            Scope.transform.SetAsLastSibling();
            Scope.gameObject.SetActive(true);
            var first = Rows.OrderBy(r => (int)r.Tab).FirstOrDefault();   // the first tab that sells something, its first row
            _tabs[first != null ? (int)first.Tab : 0].onClick.Invoke();
            Scope.First = first != null ? first.Button : _close;
            if (first != null) _selected = first.Id;
            Show(v, element);
        }

        public void ShowTab(Tab tab) => _tabs[(int)tab].onClick.Invoke();

        /// Every frame while open: the gold, each row's state, the focused row in detail.
        public void Show(CharacterView v, Element element)
        {
            (_v, _element) = (v, element);
            _gold.text = Strings.T("hud.gold", v.Gold);
            var focused = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            foreach (var row in Rows)
            {
                if (row.Button.gameObject == focused) _selected = row.Id;
                ushort shown = Shown(_c, row.Id, element);
                row.Name.text = Name(_c, shown);
                row.Description.text = Description(_c, shown);
                row.Effect.text = Effect(_c, shown);
                row.Item.Show(Icon(_c, shown), Tier(_c, shown));
                row.Price.text = Strings.T("shop.price", row.Entry.Price);
                var hint = ShopHints.Hint(_c, v, element, row.Entry);
                (row.Status.text, row.Status.color) = Status(hint);
            }
            Describe();
        }

        public void Close()
        {
            if (!IsOpen) return;
            Scope.gameObject.SetActive(false);
            ClosedAt = Time.frameCount;
        }

        /// The server's answer to a purchase.
        public void Answer(Reject r)
        {
            Message.text = ShopHints.Message(r);
            Message.color = r == Reject.None ? UiKit.Good : UiKit.Bad;
        }

        /// Describes the row of `id` (the focus does it in the game).
        public void Select(ushort id)
        {
            _selected = id;
            Describe();
        }

        // ---------- the rows ----------

        void Build(ushort shop)
        {
            foreach (var row in Rows) UnityEngine.Object.DestroyImmediate(row.Button.gameObject);   // closed: nothing points at them
            Rows.Clear();
            _shop = shop;
            foreach (var entry in Shop.Stock(_c, shop))
            {
                var row = new Row { Id = entry.Id, Entry = entry, Tab = TabOf(_c, entry.Id) };
                row.Button = UiKit.Button(_pages[(int)row.Tab].GetChild(0), "", () => Buy(row), ListWidth, RowHeight);
                row.Button.name = "Row " + entry.Id;
                var t = row.Button.transform;
                row.Item = UiKit.Item(t, 88f);
                UiKit.Place(row.Item.Root, new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(88f, 88f));
                row.Name = Part(t, "Name", UiKit.BodySize, UiKit.Ink, UiKit.Art.Bold, new Vector2(0f, 1f), new Vector2(110f, -6f), new Vector2(520f, 42f));   // room for the dot of an İ
                row.Description = Part(t, "Description", UiKit.SmallSize - 2f, UiKit.Muted, null, new Vector2(0f, 1f), new Vector2(110f, -50f), new Vector2(520f, 54f));
                row.Description.textWrappingMode = TextWrappingModes.Normal;   // two lines; the detail beside the list has room for more
                row.Effect = Part(t, "Effect", UiKit.SmallSize - 2f, UiKit.Bright, null, new Vector2(0f, 1f), new Vector2(110f, -106f), new Vector2(520f, 28f));
                row.Price = Part(t, "Price", UiKit.BodySize, UiKit.Gold, UiKit.Art.Bold, new Vector2(1f, 1f), new Vector2(-24f, -14f), new Vector2(190f, 36f));
                row.Status = Part(t, "Status", UiKit.SmallSize - 2f, UiKit.Muted, null, new Vector2(1f, 0f), new Vector2(-24f, 14f), new Vector2(190f, 30f));
                row.Price.alignment = row.Status.alignment = TextAlignmentOptions.MidlineRight;
                Rows.Add(row);
            }
        }

        /// A click or Enter on a row: bought if it can be, else the reason and nothing sent.
        void Buy(Row row)
        {
            _selected = row.Id;
            var hint = ShopHints.Hint(_c, _v, _element, row.Entry);
            if (hint == Reject.None) { _buy(row.Entry.Id); Message.text = ""; }
            else { Message.text = ShopHints.Message(hint); Message.color = UiKit.Bad; }
            Describe();
        }

        static (string, Color) Status(Reject hint) => hint switch
        {
            Reject.None => (Strings.T("shop.status.buyable"), UiKit.Good),
            Reject.AlreadyOwned => (Strings.T("shop.status.equipped"), UiKit.Muted),   // what the client sees owned is in a slot
            Reject.NoGold => (Strings.T("shop.status.no_gold"), UiKit.Bad),
            Reject.StackFull => (Strings.T("shop.status.full"), UiKit.Muted),
            _ => (ShopHints.Message(hint), UiKit.Bad),
        };

        /// The selected item beside the list: its icon, name, description and effect, what the player holds against it,
        /// its price and state.
        void Describe()
        {
            var row = Rows.FirstOrDefault(r => r.Id == _selected);
            _empty.gameObject.SetActive(!_pages.Any(p => p.gameObject.activeSelf && p.GetChild(0).childCount > 0));
            if (row == null) { _name.text = _description.text = Detail.text = Compare.text = _price.text = ""; return; }
            ushort shown = Shown(_c, row.Id, _element);
            _item.Show(Icon(_c, shown), Tier(_c, shown));
            _name.text = Strings.Upper(Name(_c, shown));
            _description.text = Description(_c, shown);
            Detail.text = Effect(_c, shown);
            Compare.text = Held(shown);
            var (status, color) = Status(ShopHints.Hint(_c, _v, _element, row.Entry));
            _price.text = Strings.T("shop.price_status", Strings.T("shop.price", row.Entry.Price), $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{status}</color>");
        }

        /// What the player holds against the item: the weapon of its kind (and whether the new one takes its slot), the
        /// spells in E and R, the talisman worn, how many potions they carry.
        string Held(ushort id)
        {
            if (_c.Weapon(id) is { } w)
            {
                for (int slot = 0; slot < 3; slot++)
                    if (_c.Weapon(_v.Loadout(slot)) is { } held && held.Kind == w.Kind)
                        return Strings.T(held.Tier < w.Tier ? "shop.compare.weapon" : "shop.compare.weapon_kept", Name(_c, held.Id), Effect(_c, held.Id));
                return Strings.T("shop.compare.no_weapon");
            }
            if (_c.Spell(id) != null)
                return Strings.T("shop.compare.spells", Slot(_v.SpellE), Slot(_v.SpellR));
            if (_c.Talisman(id) != null)
                return _c.Talisman(_v.Talisman) is { } worn ? Strings.T("shop.compare.talisman", Name(_c, worn.Id)) : Strings.T("shop.compare.no_talisman");
            if (_c.Item(id) is { } item)
                return Strings.T("shop.compare.count", item.Kind switch { ItemKind.HealthPotion => _v.HealthPotions, ItemKind.ManaPotion => _v.ManaPotions, _ => _v.Phoenix }, item.StackLimit);
            return "";
        }

        string Slot(ushort spell) => _c.Spell(spell) is { } s ? Name(_c, s.Id) : Strings.T("shop.compare.empty");

        // ---------- the stock as words and pictures ----------

        /// The tab an item of the stock goes into.
        public static Tab TabOf(Content c, ushort id) => ShopHints.Category(c, id) switch
        {
            ShopHints.Kind.Weapon => Tab.Weapons, ShopHints.Kind.Spell => Tab.Spells, ShopHints.Kind.Potion => Tab.Potions, _ => Tab.Special,
        };

        /// What the buyer gets for an id of the stock: a spell set is their element's spell.
        public static ushort Shown(Content c, ushort id, Element element) => c.SpellSet(id) is { } set && set.SpellFor(c, element) is var s && s != 0 ? s : id;

        /// The icon (UiArt) of a weapon, spell, item or talisman.
        public static string Icon(Content c, ushort id) =>
            c.Weapon(id) is { } w ? "weapon_" + w.Kind.ToString().ToLowerInvariant()
            : c.Spell(id) is { } s ? "element_" + s.Element.ToString().ToLowerInvariant()
            : c.Item(id) is { } i ? i.Key.Replace('.', '_')
            : c.Talisman(id) != null ? "item_gem" : "ui_question";

        /// A weapon's tier (its icon's rim), 0 for anything else.
        public static int Tier(Content c, ushort id) => c.Weapon(id)?.Tier ?? 0;

        public static string Name(Content c, ushort id) =>
            Strings.Name(c.Weapon(id)?.Key ?? c.Spell(id)?.Key ?? c.Item(id)?.Key ?? c.Talisman(id)?.Key ?? "?");

        /// A short description from the text table: a weapon's is its kind's (`desc.book`), the rest their own (`desc.fire.meteor`).
        public static string Description(Content c, ushort id) =>
            c.Weapon(id) is { } w ? Strings.T("desc." + w.Key.Substring(0, w.Key.IndexOf('.')))
            : Strings.T("desc." + (c.Spell(id)?.Key ?? c.Item(id)?.Key ?? c.Talisman(id)?.Key ?? "?"));

        /// The effect, worked out from the data: a weapon's damage factor, a spell's damage and cost, what a potion restores,
        /// a talisman's bonus.
        public static string Effect(Content c, ushort id)
        {
            if (c.Weapon(id) is { } w) return Strings.T("fx.weapon", w.TierMultiplier * 100f);
            if (c.Spell(id) is { } s) return s.Family switch
            {
                SpellFamily.Beam => Strings.T("fx.beam", s.Power, s.ManaPerSecond),
                SpellFamily.Area => Strings.T("fx.area", s.Damage, s.Radius, s.ManaCost),
                _ => Strings.T("fx.projectile", s.Damage, s.ManaCost, s.Cooldown),
            };
            if (c.Item(id) is { } i) return i.Kind switch
            {
                ItemKind.HealthPotion => Strings.T("fx.health", i.Amount * 100f),
                ItemKind.ManaPotion => Strings.T("fx.mana", i.Amount * 100f),
                _ => Strings.T("fx.revive"),
            };
            return c.Talisman(id) is { } t ? ShopHints.TalismanBonus(t) : "";
        }

        // ---------- parts ----------

        /// The arrows, set by hand for the tab shown: along the tabs; down from a tab through its rows to Close, and back.
        void Wire(int tab)
        {
            var rows = Rows.Where(r => (int)r.Tab == tab).Select(r => (Selectable)r.Button).ToList();
            Selectable first = rows.Count > 0 ? rows[0] : _close, last = rows.Count > 0 ? rows[^1] : _tabs[tab];
            for (int i = 0; i < _tabs.Length; i++)
                UiKit.Link(_tabs[i], null, first, i > 0 ? _tabs[i - 1] : null, i < _tabs.Length - 1 ? _tabs[i + 1] : null);
            for (int i = 0; i < rows.Count; i++)
                UiKit.Link(rows[i], i > 0 ? rows[i - 1] : _tabs[tab], i < rows.Count - 1 ? rows[i + 1] : _close, null, null);
            UiKit.Link(_close, last, null, null, null);
            if (!Rows.Any(r => r.Id == _selected && (int)r.Tab == tab)) _selected = Rows.FirstOrDefault(r => (int)r.Tab == tab)?.Id ?? 0;   // the tab's own first row
            Describe();
        }

        internal static RectTransform Box(Transform parent, string name, float width, float height)
        {
            var rt = (RectTransform)new GameObject(name, typeof(RectTransform), typeof(LayoutElement)).transform;
            rt.SetParent(parent, false);
            var e = rt.GetComponent<LayoutElement>();
            (e.preferredWidth, e.preferredHeight) = (width, height);
            return rt;
        }

        internal static TextMeshProUGUI Part(Transform parent, string name, float size, Color color, TMP_FontAsset font, Vector2 anchor, Vector2 pos, Vector2 box)
        {
            var t = UiKit.Text(parent, "", size, color, font);
            t.name = name;
            t.alignment = TextAlignmentOptions.MidlineLeft;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.enableAutoSizing = true;   // a long name or line shrinks rather than spill out of the row
            (t.fontSizeMin, t.fontSizeMax) = (size * 0.7f, size);
            UiKit.Place(t.rectTransform, anchor, pos, box);
            return t;
        }

        internal static TextMeshProUGUI Centred(TextMeshProUGUI t)
        {
            t.alignment = TextAlignmentOptions.Center;
            return t;
        }
    }
}
