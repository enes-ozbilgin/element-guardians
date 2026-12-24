using System;
using System.Collections.Generic;
using System.Linq;
using EG.Client.Ui;
using EG.Core;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// The inventory (T53, SPEC-v3 §8.3): I opens it anywhere in a level; the game goes on and the character stands still
    /// (GameUi.MenuOpen). On the left what the character has on: three weapon slots, the E and R spells, the talisman, the
    /// potions, the Phoenix Rune, the gold. On the right, in two tabs, the weapons it owns and the spells of its element
    /// (PlayerAvatar.Owned), each with a button for every slot it can go in, the one it is in lit; the focused row is
    /// described under the list. A button sends CmdEquipWeapon / CmdEquipSpell and the server checks it; an item already
    /// in another slot changes places with the one it replaces (Moves), so nothing is held twice. T110: titled the way the
    /// logo is; every icon in a carved slot, a weapon's tier the slot's rim.
    public sealed class InventoryScreen
    {
        public enum Tab { Weapons, Spells }

        public sealed class Row
        {
            public ushort Id; public Tab Tab; public Button[] Slots;
            internal RectTransform Box; internal TextMeshProUGUI Name, Effect; internal UiKit.ItemSlot Item;
        }

        public readonly Scope Scope;
        public readonly List<Row> Rows = new();
        /// The focused item: its name and description.
        public readonly TextMeshProUGUI Detail;
        /// The left column: what the character has on.
        public readonly RectTransform Worn;
        public bool IsOpen => Scope.gameObject.activeSelf;
        /// The frame it last closed: an Esc that closed it is not the game menu's too.
        public int ClosedAt { get; private set; } = -1;

        const float WornWidth = 460f, ListWidth = 860f, BodyHeight = 680f, RowHeight = 56f;   // nine rows to a tab
        readonly Content _c;
        readonly Action<int, ushort> _equipWeapon, _equipSpell;
        readonly Button[] _tabs;
        readonly RectTransform[] _pages;
        readonly Button _close;
        readonly TextMeshProUGUI _hint, _empty;
        readonly Line[] _weapons = new Line[3], _spells = new Line[2];
        readonly Line _talisman, _health, _mana, _phoenix, _gold;
        ushort[] _listed = Array.Empty<ushort>();   // the ids the rows stand for
        ushort _selected;
        CharacterView _v;

        sealed class Line { public TextMeshProUGUI Key, Name, Effect; public UiKit.ItemSlot Item; }

        public InventoryScreen(Transform root, Content c, Action<int, ushort> equipWeapon, Action<int, ushort> equipSpell)
        {
            (_c, _equipWeapon, _equipSpell) = (c, equipWeapon, equipSpell);
            Scope = UiKit.Page(root, "Inventory", Close);
            Scope.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);   // the game goes on behind it, dimmed
            var panel = UiKit.PanelColumn(Scope.transform, 1440f);
            UiKit.Title(panel, Strings.T("inv.title"));
            var body = UiKit.KeepWidths(panel, BodyHeight, TextAnchor.UpperCenter);
            body.GetComponent<HorizontalLayoutGroup>().spacing = 40f;

            Worn = UiKit.Column(ShopScreen.Box(body, "Worn", WornWidth, BodyHeight), 8f);
            UiKit.Heading(Worn, Strings.T("inv.worn"), 28f);
            for (int i = 0; i < _weapons.Length; i++) _weapons[i] = NewLine(Worn, 56f, true);
            for (int i = 0; i < _spells.Length; i++) _spells[i] = NewLine(Worn, 56f, true);
            _talisman = NewLine(Worn, 44f, false);
            (_health, _mana, _phoenix, _gold) = (NewLine(Worn, 40f, false), NewLine(Worn, 40f, false), NewLine(Worn, 40f, false), NewLine(Worn, 40f, false));

            var list = UiKit.Column(ShopScreen.Box(body, "Owned", ListWidth, BodyHeight), 8f);
            var tabsBox = ShopScreen.Box(list, "Tabs", ListWidth, 608f);
            (_tabs, _pages) = UiKit.Tabs(tabsBox, new[] { Strings.T("shop.tab.weapons"), Strings.T("shop.tab.spells") });
            for (int i = 0; i < _tabs.Length; i++)
            {
                int shown = i;
                UiKit.Column(_pages[i], 4f);
                _tabs[i].onClick.AddListener(() => Wire(shown));   // after the kit's own listener has shown the page
            }
            _empty = ShopScreen.Centred(UiKit.Text(tabsBox, Strings.T("inv.none"), UiKit.SmallSize, UiKit.Muted));
            UiKit.Place(_empty.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(ListWidth, 40f));
            Detail = UiKit.Text(list, "", UiKit.SmallSize, UiKit.Ink);
            Detail.gameObject.AddComponent<LayoutElement>().preferredHeight = 64f;
            Detail.enableAutoSizing = true;   // a long description shrinks rather than spill out
            (Detail.fontSizeMin, Detail.fontSizeMax) = (16f, UiKit.SmallSize);

            var bottom = UiKit.KeepWidths(panel, UiKit.Line, TextAnchor.MiddleCenter);
            bottom.GetComponent<HorizontalLayoutGroup>().spacing = 40f;
            _hint = UiKit.Text(bottom, "", UiKit.SmallSize, UiKit.Muted);
            _hint.alignment = TextAlignmentOptions.MidlineRight;
            _hint.gameObject.AddComponent<LayoutElement>().preferredWidth = 860f;
            _close = UiKit.Button(bottom, Strings.T("set.close"), Close);
            Scope.gameObject.SetActive(false);
        }

        // ---------- what GameUi calls ----------

        /// Whether it is open from now on: I opens and closes it in a level; leaving the level closes it.
        public static bool NextOpen(bool open, bool toggle, bool inLevel) => inLevel && open != toggle;

        /// The equip intents that put `id` into `slot`: when it is already in another slot, the item it replaces goes there.
        public static List<(int slot, ushort id)> Moves(ushort[] slots, int slot, ushort id)
        {
            var moves = new List<(int, ushort)>();
            if (slots[slot] == id) return moves;
            moves.Add((slot, id));
            int from = Array.IndexOf(slots, id);
            if (from >= 0) moves.Add((from, slots[slot]));
            return moves;
        }

        /// Opens on the weapons, the first row focused, over everything else.
        public void Open(CharacterView v, ushort[] owned, Element element, Controls keys)
        {
            Scope.Last = null;
            Scope.transform.SetAsLastSibling();
            Scope.gameObject.SetActive(true);
            _selected = 0;
            Show(v, owned, element, keys);
            ShowTab(Tab.Weapons);
            var first = Rows.FirstOrDefault(r => r.Tab == Tab.Weapons);
            Scope.First = first != null ? first.Slots[0] : _close;
        }

        public void ShowTab(Tab tab) => _tabs[(int)tab].onClick.Invoke();

        /// Every frame while open: the rows (built again when what is owned changes), what is on, the focused row in detail.
        public void Show(CharacterView v, ushort[] owned, Element element, Controls keys)
        {
            _v = v;
            var listed = (owned ?? Array.Empty<ushort>()).Where(id => _c.Weapon(id) != null || _c.Spell(id)?.Element == element).ToArray();   // a spell of another element cannot be put on
            if (!listed.SequenceEqual(_listed)) Build(listed);
            var focused = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            foreach (var row in Rows)
            {
                var slots = Slots(row.Tab);
                for (int i = 0; i < row.Slots.Length; i++)
                {
                    bool on = slots[i] == row.Id;
                    row.Slots[i].image.sprite = on ? UiKit.Art.TabOn : UiKit.Art.Tab;
                    row.Slots[i].GetComponent<Widget>().Rest = on ? UiKit.Bright : UiKit.Muted;
                    UiKit.Relabel(row.Slots[i], Controls.Name(keys[row.Tab == Tab.Weapons ? Controls.Act.Weapon1 + i : Controls.Act.SpellE + i]));
                    if (row.Slots[i].gameObject == focused) _selected = row.Id;
                }
            }
            for (int i = 0; i < _weapons.Length; i++) Fill(_weapons[i], Controls.Name(keys[Controls.Act.Weapon1 + i]), v.Loadout(i));
            Fill(_spells[0], Controls.Name(keys[Controls.Act.SpellE]), v.SpellE);
            Fill(_spells[1], Controls.Name(keys[Controls.Act.SpellR]), v.SpellR);
            var worn = _c.Talisman(v.Talisman);
            Fill(_talisman, "", v.Talisman, worn != null ? Strings.T("inv.with", ShopScreen.Name(_c, worn.Id), ShopHints.TalismanBonus(worn)) : Strings.T("shop.compare.no_talisman"));
            Count(_health, Controls.Name(keys[Controls.Act.HealthPotion]), ItemKind.HealthPotion, v.HealthPotions);
            Count(_mana, Controls.Name(keys[Controls.Act.ManaPotion]), ItemKind.ManaPotion, v.ManaPotions);
            Count(_phoenix, "", ItemKind.Phoenix, v.Phoenix);
            _gold.Key.text = "";
            _gold.Item.Show("ui_gold", 0);
            _gold.Name.text = Strings.T("hud.gold", v.Gold);
            _hint.text = Strings.T("inv.hint", Controls.Name(keys[Controls.Act.Inventory]));
            Describe();
        }

        public void Close()
        {
            if (!IsOpen) return;
            Scope.gameObject.SetActive(false);
            ClosedAt = Time.frameCount;
        }

        // ---------- the rows ----------

        void Build(ushort[] listed)
        {
            foreach (var row in Rows) UnityEngine.Object.DestroyImmediate(row.Box.gameObject);
            Rows.Clear();
            _listed = listed;
            foreach (var id in listed)
            {
                var row = new Row { Id = id, Tab = _c.Weapon(id) != null ? Tab.Weapons : Tab.Spells };
                var box = row.Box = ShopScreen.Box(_pages[(int)row.Tab].GetChild(0), "Row " + id, ListWidth, RowHeight);
                var back = box.gameObject.AddComponent<Image>();
                (back.sprite, back.color) = (UiKit.Art.Track, new Color(1f, 1f, 1f, 0.6f));
                row.Item = UiKit.Item(box, 52f);
                UiKit.Place(row.Item.Root, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(52f, 52f));
                row.Item.Show(ShopScreen.Icon(_c, id), ShopScreen.Tier(_c, id));
                row.Name = ShopScreen.Part(box, "Name", 22f, UiKit.Ink, UiKit.Art.Bold, new Vector2(0f, 1f), new Vector2(68f, -1f), new Vector2(540f, 32f));   // room for ş, y, g
                row.Effect = ShopScreen.Part(box, "Effect", 17f, UiKit.Bright, null, new Vector2(0f, 0f), new Vector2(68f, 1f), new Vector2(540f, 22f));
                row.Name.text = ShopScreen.Name(_c, id);
                row.Effect.text = ShopScreen.Effect(_c, id);
                row.Slots = new Button[row.Tab == Tab.Weapons ? 3 : 2];
                for (int i = 0; i < row.Slots.Length; i++)
                {
                    int slot = i;
                    row.Slots[i] = UiKit.Button(box, "", () => Equip(row, slot), 64f, 40f);
                    UiKit.Place((RectTransform)row.Slots[i].transform, new Vector2(1f, 0.5f), new Vector2(-16f - (row.Slots.Length - 1 - i) * 72f, 0f), new Vector2(64f, 40f));
                }
                Rows.Add(row);
            }
            if (IsOpen) Wire(_pages[0].gameObject.activeSelf ? 0 : 1);
        }

        /// A slot's button: the item goes there (and the one it replaces to where the item was).
        void Equip(Row row, int slot)
        {
            _selected = row.Id;
            var send = row.Tab == Tab.Weapons ? _equipWeapon : _equipSpell;
            foreach (var (to, id) in Moves(Slots(row.Tab), slot, row.Id)) send(to, id);
        }

        ushort[] Slots(Tab tab) => tab == Tab.Weapons ? new[] { _v.Weapon0, _v.Weapon1, _v.Weapon2 } : new[] { _v.SpellE, _v.SpellR };

        void Describe()
        {
            _empty.gameObject.SetActive(!_pages.Any(p => p.gameObject.activeSelf && p.GetChild(0).childCount > 0));
            Detail.text = Rows.Any(r => r.Id == _selected) ? Strings.T("inv.detail", ShopScreen.Name(_c, _selected), ShopScreen.Description(_c, _selected)) : "";
        }

        /// The arrows, set by hand for the tab shown: along the tabs and along a row's slots; down from a tab through the rows
        /// (the same slot, or the last there is) to Close, and back.
        void Wire(int tab)
        {
            var rows = Rows.Where(r => (int)r.Tab == tab).ToList();
            Selectable first = rows.Count > 0 ? rows[0].Slots[0] : _close;
            for (int i = 0; i < _tabs.Length; i++)
                UiKit.Link(_tabs[i], null, first, i > 0 ? _tabs[i - 1] : null, i < _tabs.Length - 1 ? _tabs[i + 1] : null);
            for (int r = 0; r < rows.Count; r++)
                for (int i = 0; i < rows[r].Slots.Length; i++)
                    UiKit.Link(rows[r].Slots[i], r > 0 ? rows[r - 1].Slots[Math.Min(i, rows[r - 1].Slots.Length - 1)] : _tabs[tab],
                        r < rows.Count - 1 ? rows[r + 1].Slots[Math.Min(i, rows[r + 1].Slots.Length - 1)] : _close,
                        i > 0 ? rows[r].Slots[i - 1] : null, i < rows[r].Slots.Length - 1 ? rows[r].Slots[i + 1] : null);
            UiKit.Link(_close, rows.Count > 0 ? rows[^1].Slots[0] : _tabs[tab], null, null, null);
            if (!rows.Any(r => r.Id == _selected)) _selected = rows.FirstOrDefault()?.Id ?? 0;   // the tab's own first row
            Describe();
        }

        // ---------- the left column ----------

        Line NewLine(Transform parent, float height, bool withEffect)
        {
            var box = ShopScreen.Box(parent, "Line", WornWidth, height);
            var l = new Line { Key = ShopScreen.Part(box, "Key", UiKit.BodySize, UiKit.Gold, UiKit.Art.Bold, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(44f, height)) };
            l.Key.alignment = TextAlignmentOptions.Center;
            float size = Mathf.Min(height, 50f);
            l.Item = UiKit.Item(box, size);
            UiKit.Place(l.Item.Root, new Vector2(0f, 0.5f), new Vector2(48f, 0f), new Vector2(size, size));
            if (!withEffect) { l.Name = ShopScreen.Part(box, "Name", 24f, UiKit.Ink, null, new Vector2(0f, 0.5f), new Vector2(104f, 0f), new Vector2(WornWidth - 104f, height)); return l; }
            l.Name = ShopScreen.Part(box, "Name", 26f, UiKit.Ink, UiKit.Art.Bold, new Vector2(0f, 1f), new Vector2(104f, 0f), new Vector2(WornWidth - 104f, 32f));
            // T87: centred on the font's line, not on its letters: a 26-point line has one unit to spare in this box, and
            // "Meşe Asa" or "empty" centred on their letters (a hook below, no capital above) push the line out of it.
            l.Name.alignment = TextAlignmentOptions.Left;
            l.Effect = ShopScreen.Part(box, "Effect", 18f, UiKit.Bright, null, new Vector2(0f, 0f), new Vector2(104f, 0f), new Vector2(WornWidth - 104f, 22f));
            return l;
        }

        /// A slot's line: its key, the item's icon, name and effect; an empty slot says so.
        void Fill(Line l, string key, ushort id, string name = null)
        {
            l.Key.text = key;
            l.Item.Show(id != 0 ? ShopScreen.Icon(_c, id) : null, ShopScreen.Tier(_c, id));   // empty: the slot alone
            l.Name.text = name ?? (id != 0 ? ShopScreen.Name(_c, id) : Strings.T("shop.compare.empty"));
            l.Name.color = id != 0 ? UiKit.Ink : UiKit.Muted;
            if (l.Effect == null) return;
            l.Effect.text = id != 0 ? ShopScreen.Effect(_c, id) : "";
            UiKit.Place(l.Name.rectTransform, new Vector2(0f, id != 0 ? 1f : 0.5f), new Vector2(104f, 0f), l.Name.rectTransform.sizeDelta);   // alone: in the middle, by its key
        }

        void Count(Line l, string key, ItemKind kind, int count)
        {
            var item = _c.ItemOf(kind);
            l.Key.text = key;
            l.Item.Show(item != null ? ShopScreen.Icon(_c, item.Id) : "ui_question", 0);
            l.Name.text = Strings.T("inv.count", item != null ? ShopScreen.Name(_c, item.Id) : "?", count);
        }
    }

}

namespace EG.Client
{
    /// The inventory in the game (T53): I opens and closes it in a level; equipping goes to the server.
    public sealed partial class GameUi
    {
        InventoryScreen _inventory;
        bool _inventoryAsked;

        /// The inventory, for a development bot that presses its slot buttons (T54's shop-ui).
        internal InventoryScreen InventoryWindow => _inventory;

        /// A development bot opens or closes the inventory as a player would with I (T54's shop-ui).
        public void AskInventory() => _inventoryAsked = true;

        void BuildInventory() => _inventory = new InventoryScreen(_canvas, _app.World.Content,
            (slot, id) => UiIntent("equip_weapon", slot, id, own => own.CmdEquipWeapon((byte)slot, id)),
            (slot, id) => UiIntent("equip_spell", slot, id, own => own.CmdEquipSpell((byte)slot, id)));

        void UpdateInventory(PlayerAvatar self, MatchServer match)
        {
            bool inLevel = self != null && match != null && match.MatchState == MatchState.InBattle;
            var keys = _app.Prefs.Controls;
            bool toggle = (_inventoryAsked || keys.Pressed(Controls.Act.Inventory)) && !_pause.IsOpen && !_settings.IsOpen && !_shopScreen.IsOpen;
            _inventoryAsked = false;
            bool open = InventoryScreen.NextOpen(_inventory.IsOpen, toggle, inLevel);
            if (!open) { _inventory.Close(); return; }
            if (!_inventory.IsOpen) _inventory.Open(self.Character.Value, self.Owned.Value, (Element)self.Element.Value, keys);
            else _inventory.Show(self.Character.Value, self.Owned.Value, (Element)self.Element.Value, keys);
        }
    }
}
