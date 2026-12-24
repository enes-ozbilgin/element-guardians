using System;
using System.Collections.Generic;
using EG.Core;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// A spell slot as the HUD shows it: the spell (0: none), the cooldown left and in all (s), its mana (a beam's: a second).
    public struct SpellSlot { public ushort Id; public float Left, Total, Cost; public bool PerSecond, NoMana; }

    /// What the HUD shows at one moment (T44), read off the SyncVars by GameUi every frame: a plain value, so a test makes one.
    public struct HudState
    {
        public bool BossShown, BossWaking;              // a level's boss bar waits for its arena; waking: between two phases
        public ushort BossId; public int BossHp, BossMaxHp, Phase;
        public int Hp, MaxHp, Mana, MaxMana; public bool Alive; public Element Element;
        public SpellSlot[] Spells;                      // left click, right click, E, R
        public float DashLeft, DashTotal;
        public ushort[] Weapons; public ushort Held;    // the three weapon slots (0: empty) and the weapon in hand
        public ushort Statuses;                         // StatusMask: bit id - 1
        public CharacterView Character;
        public bool Mate, MateAlive; public int MateHp, MateMaxHp; public Element MateElement;
        public Vector2? MateOnScreen; public Vector2 Screen; public float MateDistance;   // the teammate's screen point, in pixels
        public int Countdown;                           // whole seconds of a countdown; 0: none
        public bool ChestNear;
        public bool MarketNear, EnemiesNear;            // T52: at the market's counter; an enemy near it
        public string Hint;                             // a first-level hint (Hints): a Strings key; null: none
        public bool Covered;                            // T108: a screen is over the HUD (a menu, the stat screen): its line waits
        public Controls Keys;
    }

    /// The HUD (T44, SPEC-v3 §7.2). T108: in the direction chosen (T90's A, "carved stone"; SPEC-v4 §9.2, AC-U12, AC-U14),
    /// icons, keys on badges and numbers where v2 wrote words. Top: the boss (its name, the phase's element, its bar with a
    /// notch where each later phase starts, its numbers) and the teammate (element, role, health). Bottom left: own element
    /// and level, health and mana with their numbers small, a thin XP strip, the statuses over them. Bottom middle: the three
    /// weapons over the four spells and the dodge, each slot an icon (a spell's kind in the element's colour) with its key on
    /// a badge in its corner, its cooldown and a lack of mana as dials over the icon. Bottom right: gold, the potions with
    /// their keys, the rune, the talisman, stat points with their key. Over the world: the countdown in a medallion, a prompt
    /// with its key, one line (being down, or a first-level hint) and a marker on the screen's edge towards a teammate out of
    /// sight. In carved stone: panels, slots, keycaps, medallions. Nothing on it catches the pointer: a click over the HUD is
    /// still a spell.
    public sealed class Hud
    {
        public readonly RectTransform Root;
        readonly Content _c;
        readonly Func<Element, Color> _colorOf;
        Image _bossTint;
        readonly GameObject _boss, _mate, _countdownBox, _interactBox, _hintBox, _marker, _runeRow, _talismanRow, _pointsRow;
        readonly TextMeshProUGUI _bossName, _waking, _bossHp, _mateName, _mateHp, _hp, _mana, _level, _gold, _healthPotions, _manaPotions;
        readonly TextMeshProUGUI _healthKey, _manaKey, _points, _pointsKey, _countdown, _interactKey, _interact, _hint, _markerText;
        readonly RectTransform _bossBar, _bossFill, _bossLag, _mateFill, _hpFill, _manaFill, _xpFill, _pointer;
        readonly Image _bossElement, _mateElement, _selfElement, _pointerImage;
        readonly List<RectTransform> _notches = new();
        readonly Dictionary<ushort, GameObject> _statuses = new();
        readonly Slot[] _slots = new Slot[5];   // the four spells, then the dodge
        readonly WeaponSlot[] _weapons = new WeaponSlot[3];
        float _lag = 1f;
        ushort _lagBoss = ushort.MaxValue, _notchBoss = ushort.MaxValue;

        static readonly Color Health = new(0.9f, 0.27f, 0.3f), Mana = new(0.32f, 0.56f, 1f);

        sealed class Slot
        {
            public Image Icon, Mana, Cooldown;
            public TextMeshProUGUI Key, Seconds, Cost;   // Key: null on a mouse button's slot (its badge is the mouse)
        }

        sealed class WeaponSlot
        {
            public Image Frame, Icon;
            public Image[] Pips;   // the tier
            public TextMeshProUGUI Key;
        }

        public Hud(Transform canvas, Content c, Func<Element, Color> colorOf)
        {
            (_c, _colorOf) = (c, colorOf);
            Root = Box(canvas, "Hud");
            UiKit.Stretch(Root);
            var top = new Vector2(0.5f, 1f);

            // ---------- the boss, top centre: the phase's element, the name, the bar with its notches, the numbers ----------
            var boss = Group(Root, "Boss", top, new Vector2(0f, -12f), new Vector2(940f, 130f));
            _boss = boss.gameObject;
            float y = -16f;
            _bossName = Line(boss, "Name", top, new Vector2(0f, y), new Vector2(760f, 42f), 30f, Color.white, UiKit.Art.Heading);
            _bossName.fontSharedMaterial = UiKit.Art.Logo;
            _bossName.enableVertexGradient = true;
            _bossName.colorGradient = new VertexGradient(UiKit.Bright, UiKit.Bright, UiKit.Gold, UiKit.Gold);
            _bossElement = Icon(boss, "Element", "element_fire", 34f, Color.white, top, new Vector2(-300f, y - 4f));
            _bossElement.rectTransform.pivot = new Vector2(1f, 1f);
            _waking = Line(boss, "Waking", top, new Vector2(300f, y - 8f), new Vector2(220f, 28f), UiKit.SmallSize - 2f, new Color(1f, 0.55f, 0.75f), null);
            _waking.alignment = TextAlignmentOptions.MidlineLeft;
            _waking.rectTransform.pivot = new Vector2(0f, 1f);
            (_bossBar, _bossFill, _bossLag) = Bar(boss, "Bar", top, new Vector2(0f, -64f), new Vector2(870f, 26f), Hostile.Of(colorOf, Element.None), true);
            _bossHp = Line(boss, "Number", top, new Vector2(0f, -96f), new Vector2(870f, 22f), 16f, UiKit.Ink, UiKit.Art.Bold);
            _bossHp.alignment = TextAlignmentOptions.MidlineRight;

            // ---------- the teammate, top left: element, name, health ----------
            var corner = new Vector2(0f, 1f);
            var mate = Group(Root, "Mate", corner, new Vector2(16f, -16f), new Vector2(440f, 104f));
            _mate = mate.gameObject;
            var mateAt = new Vector2(12f, -12f);
            float mateSize = 80f;
            Medallion(mate, corner, mateAt, mateSize);
            _mateElement = Icon(mate, "Element", "element_water", mateSize * 0.58f, Color.white, corner, mateAt + new Vector2(mateSize * 0.21f, -mateSize * 0.21f));
            float x = 104f;
            _mateName = Line(mate, "Name", corner, new Vector2(x, -14f), new Vector2(316f, 32f), 22f, UiKit.Ink, null);
            _mateName.alignment = TextAlignmentOptions.MidlineLeft;
            RectTransform bar;
            (bar, _mateFill, _) = Bar(mate, "Hp", corner, new Vector2(x, -58f), new Vector2(316f, 22f), Health, false);
            _mateHp = Number(bar, 15f);

            // ---------- own element and level; health, mana, XP; the statuses over them; bottom left ----------
            var low = Vector2.zero;
            var self = Group(Root, "Self", low, new Vector2(16f, 16f), new Vector2(540f, 150f));
            var selfAt = new Vector2(10f, 13f);
            float selfSize = 124f;
            Medallion(self, low, selfAt, selfSize);
            _selfElement = Icon(self, "Element", "element_fire", selfSize * 0.52f, Color.white, low, selfAt + Vector2.one * (selfSize * 0.24f));
            _level = UiKit.Badge(self.transform, "", 30f);
            var levelBadge = (RectTransform)_level.transform.parent;
            levelBadge.name = "Level";
            UiKit.Place(levelBadge, low, selfAt + new Vector2(selfSize * 0.5f, 2f), levelBadge.sizeDelta);
            levelBadge.pivot = new Vector2(0.5f, 0.5f);
            x = 148f;
            float width = 368f;
            (bar, _hpFill, _) = Bar(self, "Hp", low, new Vector2(x, 92f), new Vector2(width, 28f), Health, false);
            _hp = Number(bar, 17f);
            (bar, _manaFill, _) = Bar(self, "Mana", low, new Vector2(x, 58f), new Vector2(width, 22f), Mana, false);
            _mana = Number(bar, 15f);
            var xp = Img(self.transform, "Xp", null, new Color(0f, 0f, 0f, 0.55f));
            UiKit.Place(xp.rectTransform, low, new Vector2(x, 36f), new Vector2(width, 6f));
            _xpFill = Img(xp.transform, "Fill", null, UiKit.Gold).rectTransform;
            UiKit.Stretch(_xpFill);
            var statuses = Box(Root, "Statuses");
            UiKit.Place(statuses, low, new Vector2(24f, 178f), new Vector2(540f, 44f));
            var row = statuses.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 8f;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            row.childAlignment = TextAnchor.LowerLeft;
            var defs = new List<StatusDef>(c.Statuses.Values);
            defs.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var d in defs) _statuses[d.Id] = Status(statuses, d);

            // ---------- the action bar, bottom centre: weapons over the spells and the dodge ----------
            var spells = Box(Root, "Spells");
            UiKit.Place(spells, new Vector2(0.5f, 0f), new Vector2(0f, 22f), new Vector2(560f, 100f));
            for (int i = 0; i < _slots.Length; i++) _slots[i] = SpellBox(spells, i);
            var weapons = Box(Root, "Weapons");
            UiKit.Place(weapons, new Vector2(0.5f, 0f), new Vector2(0f, 142f), new Vector2(240f, 68f));
            for (int i = 0; i < _weapons.Length; i++) _weapons[i] = WeaponBox(weapons, i);

            // ---------- gold, potions, rune, talisman, stat points; bottom right ----------
            var stock = Group(Root, "Stock", new Vector2(1f, 0f), new Vector2(-16f, 16f), Vector2.zero);
            var list = stock.gameObject.AddComponent<VerticalLayoutGroup>();
            list.padding = new RectOffset(22, 26, 16, 18);
            list.spacing = 2f;
            list.childControlWidth = list.childControlHeight = true;
            list.childForceExpandWidth = list.childForceExpandHeight = false;
            var fit = stock.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            (_, _gold, _) = Item(stock, "Gold", "ui_gold", UiKit.Gold, true, false);
            (_, _healthPotions, _healthKey) = Item(stock, "HealthPotion", "item_health_potion", new Color(1f, 0.45f, 0.45f), true, true);
            (_, _manaPotions, _manaKey) = Item(stock, "ManaPotion", "item_mana_potion", new Color(0.45f, 0.65f, 1f), true, true);
            (_runeRow, _, _) = Item(stock, "Rune", "item_phoenix_rune", new Color(1f, 0.62f, 0.35f), false, false);
            (_talismanRow, _, _) = Item(stock, "Talisman", "item_gem", new Color(0.6f, 0.8f, 1f), false, false);
            (_pointsRow, _points, _pointsKey) = Item(stock, "Points", "stat_strength", UiKit.Good, true, true);
            _points.color = UiKit.Good;

            // ---------- over the world ----------
            var middle = new Vector2(0.5f, 0.5f);
            var countdown = Img(Root, "Countdown", UiKit.Art.Part("medallion"), Color.white);
            UiKit.Place(countdown.rectTransform, middle, new Vector2(0f, 150f), new Vector2(200f, 200f));
            _countdownBox = countdown.gameObject;
            _countdown = UiKit.Text(countdown.transform, "", 108f, Color.white, UiKit.Art.Heading);
            _countdown.fontSharedMaterial = UiKit.Art.Logo;
            _countdown.enableVertexGradient = true;
            _countdown.colorGradient = new VertexGradient(UiKit.Bright, UiKit.Bright, UiKit.Gold, UiKit.Gold);
            _countdown.alignment = TextAlignmentOptions.Center;
            UiKit.Stretch(_countdown.rectTransform);
            var interact = Callout("Interact", 262f, new Vector2(560f, 50f));   // a prompt: the key's badge, then its words
            _interactBox = interact.gameObject;
            var promptRow = UiKit.KeepWidths(interact.transform, 50f, TextAnchor.MiddleCenter);
            UiKit.Stretch(promptRow);
            var promptLayout = promptRow.GetComponent<HorizontalLayoutGroup>();
            (promptLayout.spacing, promptLayout.childForceExpandHeight) = (12f, false);
            _interactKey = UiKit.Badge(promptRow, "", 32f);
            _interact = UiKit.Text(promptRow, "", UiKit.BodySize, UiKit.Gold);
            _interact.textWrappingMode = TextWrappingModes.NoWrap;
            var line = Callout("Hint", 330f, new Vector2(900f, 50f));   // one line: being down, or a first-level hint
            _hintBox = line.gameObject;
            _hint = UiKit.Text(line.transform, "", UiKit.BodySize, UiKit.Ink);
            _hint.alignment = TextAlignmentOptions.Center;
            UiKit.Stretch(_hint.rectTransform, 12f, 2f);
            var marker = Img(Root, "Marker", UiKit.Art.Track, new Color(1f, 1f, 1f, 0.85f));
            _marker = marker.gameObject;
            UiKit.Place(marker.rectTransform, middle, Vector2.zero, new Vector2(140f, 40f));
            _pointerImage = Img(marker.transform, "Pointer", null, Color.white);
            _pointer = _pointerImage.rectTransform;
            _pointer.sizeDelta = new Vector2(20f, 20f);
            _markerText = UiKit.Text(marker.transform, "", 19f, UiKit.Ink);
            _markerText.alignment = TextAlignmentOptions.Center;
            UiKit.Stretch(_markerText.rectTransform);
            foreach (var go in new[] { _marker, _countdownBox, _interactBox, _hintBox }) go.SetActive(false);
        }

        /// Draws the moment `s`.
        public void Show(in HudState s)
        {
            var keys = s.Keys ?? Defaults;
            var v = s.Character;

            // the boss: the phase's element beside its name (none while it wakes), a notch where each later phase starts
            _boss.SetActive(s.BossShown);
            if (s.BossShown)
            {
                var boss = _c.BossOf(s.BossId);
                _bossName.text = Strings.Upper(Strings.Boss(boss.Key));
                var e = s.Phase >= 1 && s.Phase <= boss.Phases.Length ? boss.Phases[s.Phase - 1].Element : Element.None;
                ShowElement(_bossElement, s.BossWaking ? Element.None : e);
                (_bossTint ??= _bossFill.GetComponent<Image>()).color = Hostile.Of(_colorOf, e);   // SPEC-v4 §4.1: the phase's colour
                _waking.gameObject.SetActive(s.BossWaking);
                _waking.text = Strings.T("hud.waking");
                float half = Mathf.Min(_bossName.GetPreferredValues(_bossName.text).x, _bossName.rectTransform.rect.width) * 0.5f;
                _bossElement.rectTransform.anchoredPosition = new Vector2(-half - 14f, _bossElement.rectTransform.anchoredPosition.y);
                _waking.rectTransform.anchoredPosition = new Vector2(half + 14f, _waking.rectTransform.anchoredPosition.y);
                if (s.BossId != _notchBoss) Notches(boss, s.BossId);
                float k = s.BossMaxHp > 0 ? s.BossHp / (float)s.BossMaxHp : 1f;
                if (s.BossId != _lagBoss) (_lag, _lagBoss) = (k, s.BossId);   // a new boss: no trail from the last one
                _lag = Mathf.MoveTowards(_lag, k, Time.unscaledDeltaTime * (_lag > k ? 0.35f : 5f));
                Share(_bossFill, k);
                Share(_bossLag, Mathf.Max(_lag, k));
                _bossHp.text = Strings.T("hud.pair", s.BossHp, s.BossMaxHp);
            }

            // own element and level, health, mana, XP; a value not sent yet (0 of 0) leaves its bar empty and unwritten (T88)
            ShowElement(_selfElement, s.Element);
            _level.text = v.Level.ToString();
            Share(_hpFill, s.MaxHp > 0 ? s.Hp / (float)s.MaxHp : 0f);
            _hp.text = s.Alive && s.MaxHp > 0 ? Strings.T("hud.pair", s.Hp, s.MaxHp) : "";
            Share(_manaFill, s.MaxMana > 0 ? s.Mana / (float)s.MaxMana : 0f);
            _mana.text = s.MaxMana > 0 ? Strings.T("hud.pair", s.Mana, s.MaxMana) : "";
            Share(_xpFill, v.XpToNext > 0 ? v.Xp / (float)v.XpToNext : 1f);
            foreach (var (id, go) in _statuses) go.SetActive((s.Statuses & (1 << (id - 1))) != 0);

            // spells, the dodge, weapons
            string[] spellKeys = { null, null, Controls.Name(keys[Controls.Act.SpellE]), Controls.Name(keys[Controls.Act.SpellR]) };
            for (int i = 0; i < 4; i++) ShowSpell(_slots[i], s.Spells != null && i < s.Spells.Length ? s.Spells[i] : default, spellKeys[i], s.Element, s.Mana);
            _slots[4].Key.text = Controls.Name(keys[Controls.Act.Dash]);
            Cooling(_slots[4], s.DashLeft, s.DashTotal);
            for (int i = 0; i < _weapons.Length; i++)
                ShowWeapon(_weapons[i], s.Weapons != null && i < s.Weapons.Length ? s.Weapons[i] : (ushort)0, s.Held, Controls.Name(keys[Controls.Act.Weapon1 + i]));

            // gold and the rest
            _gold.text = v.Gold.ToString();
            _healthPotions.text = v.HealthPotions.ToString();
            _healthKey.text = Controls.Name(keys[Controls.Act.HealthPotion]);
            _manaPotions.text = v.ManaPotions.ToString();
            _manaKey.text = Controls.Name(keys[Controls.Act.ManaPotion]);
            _runeRow.SetActive(v.Phoenix > 0);
            _talismanRow.SetActive(_c.Talisman(v.Talisman) != null);
            _pointsRow.SetActive(v.StatPoints > 0);
            _points.text = v.StatPoints.ToString();
            _pointsKey.text = Controls.Name(keys[Controls.Act.Stats]);

            // the teammate, and the marker towards them when they are out of sight
            _mate.SetActive(s.Mate);
            if (s.Mate)
            {
                ShowElement(_mateElement, s.MateElement);
                _mateName.text = Strings.Member(s.MateElement);
                Share(_mateFill, s.MateAlive && s.MateMaxHp > 0 ? s.MateHp / (float)s.MateMaxHp : 0f);
                (_mateHp.text, _mateHp.color) = !s.MateAlive ? (Strings.T("hud.mate_dead"), UiKit.Bad)
                    : (s.MateMaxHp > 0 ? Strings.T("hud.pair", s.MateHp, s.MateMaxHp) : "", UiKit.Ink);
            }
            ShowMarker(s);

            // the moment: the countdown; a prompt with its key, the market's first (E goes to it first, T52), nothing to press
            // while it is shut; one line, being down or a first-level hint, which waits while a screen is over the HUD (T48,
            // T107), the hint while a prompt shows too (AC-U11: one at a time)
            _countdownBox.SetActive(s.Countdown > 0);
            _countdown.text = s.Countdown.ToString();
            bool prompt = s.MarketNear || s.ChestNear, shut = s.MarketNear && s.EnemiesNear;
            _interactBox.SetActive(prompt);
            _interactKey.transform.parent.gameObject.SetActive(!shut);
            _interactKey.text = Controls.Name(keys[Controls.Act.Interact]);
            _interact.text = Strings.T(!s.MarketNear ? "hud.open_chest" : shut ? "shop.hint_enemies" : "shop.hint");
            string hint = s.Covered ? null : !s.Alive ? Strings.T("hud.dead") : prompt ? null : s.Hint switch
            {
                null => null,
                "hint.move" => Strings.T(s.Hint, Controls.Name(keys[Controls.Act.Up]) + Controls.Name(keys[Controls.Act.Left]) + Controls.Name(keys[Controls.Act.Down]) + Controls.Name(keys[Controls.Act.Right])),
                "hint.dash" => Strings.T(s.Hint, Controls.Name(keys[Controls.Act.Dash])),
                "hint.potion" => Strings.T(s.Hint, Controls.Name(keys[Controls.Act.HealthPotion])),
                "hint.stats" => Strings.T(s.Hint, Controls.Name(keys[Controls.Act.Stats])),
                _ => Strings.T(s.Hint),
            };
            _hintBox.SetActive(hint != null);
            if (hint != null) _hint.text = hint;
        }

        static Controls _defaults;
        static Controls Defaults => _defaults ??= new GameSettings().Controls;

        /// An element's icon in its colour; none for no element.
        void ShowElement(Image icon, Element e)
        {
            bool shown = e is not (Element.None or Element.Arcane);
            icon.gameObject.SetActive(shown);
            if (!shown) return;
            icon.sprite = UiKit.Art.Icon("element_" + e.ToString().ToLowerInvariant());
            icon.color = _colorOf(e);
        }

        void ShowSpell(Slot slot, SpellSlot spell, string key, Element element, int mana)
        {
            if (slot.Key != null) slot.Key.text = key;
            var def = spell.Id != 0 ? _c.Spell(spell.Id) : null;
            slot.Icon.gameObject.SetActive(def != null);
            slot.Cost.text = def != null ? spell.Cost.ToString("0") : "";
            bool lacking = def != null && spell.NoMana;
            slot.Mana.gameObject.SetActive(lacking);
            if (lacking) slot.Mana.fillAmount = spell.Cost > 0f ? Mathf.Clamp01(1f - mana / spell.Cost) : 1f;   // the share missing
            Cooling(slot, def != null ? spell.Left : 0f, spell.Total);
            if (def == null) return;
            slot.Icon.sprite = UiKit.Art.Icon(UiKit.SpellIcon(def.Family));
            slot.Icon.color = _colorOf(element);
        }

        /// The dial over the share still cooling down (it opens clockwise from the top), and the seconds left on it, counted up
        /// to the tenth: still cooling never reads 0.0.
        static void Cooling(Slot slot, float left, float total)
        {
            float k = left > 0f && total > 0f ? Mathf.Clamp01(left / total) : 0f;
            slot.Cooldown.fillAmount = k;
            slot.Cooldown.gameObject.SetActive(k > 0f);
            slot.Seconds.gameObject.SetActive(left > 0f);
            if (left > 0f) slot.Seconds.text = Strings.T("hud.seconds", Mathf.Ceil(left * 10f) / 10f);
        }

        void ShowWeapon(WeaponSlot slot, ushort id, ushort held, string key)
        {
            slot.Key.text = key;
            var w = id != 0 ? _c.Weapon(id) : null;
            bool inHand = w != null && w.Id == held;
            slot.Icon.gameObject.SetActive(w != null);
            slot.Frame.color = inHand ? Color.white : new Color(0.6f, 0.6f, 0.64f, 0.9f);
            int tier = w != null ? Mathf.Clamp(w.Tier, 1, slot.Pips.Length) : 0;
            for (int k = 0; k < slot.Pips.Length; k++)
            {
                var pip = slot.Pips[k];
                pip.gameObject.SetActive(k < tier);
                pip.color = inHand ? UiKit.Gold : UiKit.Muted;
                pip.rectTransform.anchoredPosition = new Vector2((k - (tier - 1) * 0.5f) * 10f, pip.rectTransform.anchoredPosition.y);
            }
            if (w == null) return;
            slot.Icon.sprite = UiKit.Art.Icon("weapon_" + w.Kind.ToString().ToLowerInvariant());
            slot.Icon.color = inHand ? UiKit.Bright : UiKit.Muted;
        }

        /// A notch on the boss bar where each phase after the first starts (its share of health).
        void Notches(BossDef boss, ushort id)
        {
            _notchBoss = id;
            for (int i = 1; i < boss.Phases.Length; i++)
            {
                if (_notches.Count < i) _notches.Add(Img(_bossBar, "Notch", null, UiKit.Bright).rectTransform);
                var rt = _notches[i - 1];
                rt.gameObject.SetActive(true);
                float at = boss.Phases[i].AtFraction;
                (rt.anchorMin, rt.anchorMax, rt.pivot) = (new Vector2(at, 0f), new Vector2(at, 1f), new Vector2(0.5f, 0.5f));
                (rt.anchoredPosition, rt.sizeDelta) = (Vector2.zero, new Vector2(4f, 14f));
            }
            for (int i = Mathf.Max(0, boss.Phases.Length - 1); i < _notches.Count; i++) _notches[i].gameObject.SetActive(false);
        }

        /// A teammate out of sight: a marker on the screen's edge (GameUi.EdgeMarker), its corner towards them, with the distance.
        void ShowMarker(in HudState s)
        {
            bool show = false;
            if (s.Mate && s.MateOnScreen is { } p)
            {
                float scale = Root.GetComponentInParent<Canvas>() is { } canvas && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
                if (GameUi.EdgeMarker(p, s.Screen, 80f * scale, out var at))   // the marker's half width and its pointer in from the edge
                {
                    show = true;
                    var dir = (p - at).normalized;
                    ((RectTransform)_marker.transform).anchoredPosition = (at - s.Screen * 0.5f) / scale;
                    _pointer.anchoredPosition = dir * 44f;
                    _pointer.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 45f);   // a square's corner sits at 45°
                    _pointerImage.color = _colorOf(s.MateElement);
                    _markerText.text = Strings.T("hud.marker", Strings.Element(s.MateElement), s.MateDistance);
                }
            }
            _marker.SetActive(show);
        }

        // ---------- parts ----------

        static void Share(RectTransform fill, float k) => fill.anchorMax = new Vector2(Mathf.Clamp01(k), 1f);

        static RectTransform Box(Transform parent, string name)
        {
            var rt = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// An image that never catches the pointer; 9-sliced when its sprite has borders.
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

        /// A group's ground, a stone panel `size` big at `pos` from `anchor`. A size of zero: as big as what it holds.
        static Image Group(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var g = Img(parent, name, UiKit.Art.Panel, Color.white);
            UiKit.Place(g.rectTransform, anchor, pos, size);
            return g;
        }

        /// A line of text in a box `size` big at `pos` from `anchor`, centred; a longer one shrinks to the box.
        static TextMeshProUGUI Line(Component parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, float fontSize, Color color, TMP_FontAsset font)
        {
            var t = UiKit.Text(parent.transform, "", fontSize, color, font);
            t.name = name;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.enableAutoSizing = true;
            (t.fontSizeMin, t.fontSizeMax) = (fontSize * 0.6f, fontSize);
            UiKit.Place(t.rectTransform, anchor, pos, size);
            return t;
        }

        static Image Icon(Component parent, string name, string icon, float size, Color color, Vector2 anchor, Vector2 pos)
        {
            var i = UiKit.Icon(parent.transform, icon, size, color);
            i.name = name;
            UiKit.Place(i.rectTransform, anchor, pos, new Vector2(size, size));
            return i;
        }

        /// The round seat of an element's icon: a stone medallion.
        static void Medallion(Component parent, Vector2 anchor, Vector2 pos, float size) =>
            UiKit.Place(Img(parent.transform, "Medallion", UiKit.Art.Part("medallion"), Color.white).rectTransform, anchor, pos, new Vector2(size, size));

        /// A bar at `pos` from `anchor`: its ground (a stone groove), a trail behind the fill if `lag`, and the fill (named
        /// Fill, as wide as its share).
        static (RectTransform bar, RectTransform fill, RectTransform lag) Bar(Component parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, Color color, bool lag)
        {
            var ground = Img(parent.transform, name, UiKit.Art.Track, Color.white);
            UiKit.Place(ground.rectTransform, anchor, pos, size);
            RectTransform trail = null;
            if (lag)
            {
                trail = Img(ground.transform, "Lag", UiKit.Art.Fill, new Color(1f, 0.88f, 0.85f, 0.75f)).rectTransform;
                UiKit.Stretch(trail);
            }
            var fill = Img(ground.transform, "Fill", UiKit.Art.Fill, color).rectTransform;
            UiKit.Stretch(fill);
            return (ground.rectTransform, fill, trail);
        }

        /// A bar's numbers, small, inside it at its right end.
        static TextMeshProUGUI Number(Transform bar, float size)
        {
            var t = UiKit.Text(bar, "", size, UiKit.Ink, UiKit.Art.Bold);
            t.name = "Number";
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.alignment = TextAlignmentOptions.MidlineRight;
            UiKit.Stretch(t.rectTransform, 10f, 0f);
            return t;
        }

        /// A status's icon on a chip; the icon and its colour follow what the status does (a new status needs no art).
        GameObject Status(Transform row, StatusDef d)
        {
            var (icon, color) = d.Kind switch
            {
                StatusKind.DamageOverTime => ("element_fire", UiKit.Bad),
                StatusKind.MoveSpeedMultiplier => d.Magnitude < 1f ? ("element_water", new Color(0.55f, 0.75f, 1f)) : ("stat_agility", UiKit.Good),
                StatusKind.Absorb => ("ui_shield", UiKit.Good),
                StatusKind.DamageTakenMultiplier => d.Magnitude > 1f ? ("ui_warning", UiKit.Bad) : ("ui_shield", UiKit.Good),
                _ => ("ui_star", d.Magnitude >= 1f ? UiKit.Good : UiKit.Bad),
            };
            var chip = Img(row, "Status" + d.Id, UiKit.Art.Part("keycap"), Color.white);
            var e = chip.gameObject.AddComponent<LayoutElement>();
            (e.preferredWidth, e.preferredHeight) = (44f, 44f);
            Icon(chip, "Icon", icon, 26f, color, new Vector2(0.5f, 0.5f), Vector2.zero);
            chip.gameObject.SetActive(false);
            return chip.gameObject;
        }

        /// The spell slot `i` (0–3; 4: the dodge): its seat, the icon, the dials over it (mana, then the cooldown), the
        /// seconds, the cost small in its lower right corner, and the key's badge in its upper left corner.
        Slot SpellBox(Transform bar, int i)
        {
            float size = 100f;
            var root = Box(bar, "Slot" + i);
            UiKit.Place(root, new Vector2(0.5f, 0f), new Vector2((i - 2) * 112f, 0f), new Vector2(size, size));
            UiKit.Stretch(Img(root, "Frame", UiKit.Art.Part("slot"), Color.white).rectTransform);
            var middle = new Vector2(0.5f, 0.5f);
            var slot = new Slot { Icon = Icon(root, "Icon", i == 4 ? "stat_agility" : "spell_bolt", size * 0.54f, i == 4 ? UiKit.Ink : Color.white, middle, Vector2.zero) };
            slot.Mana = Dial(root, "Mana", new Color(0.22f, 0.42f, 1f, 0.55f));
            slot.Mana.gameObject.SetActive(false);
            slot.Cooldown = Dial(root, "Cooldown", new Color(0.01f, 0.01f, 0.03f, 0.72f));
            slot.Seconds = UiKit.Text(root, "", 30f, UiKit.Bright, UiKit.Art.Bold);
            slot.Seconds.name = "Seconds";
            slot.Seconds.alignment = TextAlignmentOptions.Center;
            UiKit.Stretch(slot.Seconds.rectTransform);
            slot.Seconds.gameObject.SetActive(false);
            slot.Cost = UiKit.Text(root, "", 15f, new Color(0.6f, 0.75f, 1f), UiKit.Art.Bold);
            slot.Cost.name = "Cost";
            slot.Cost.alignment = TextAlignmentOptions.BottomRight;
            UiKit.Place(slot.Cost.rectTransform, new Vector2(1f, 0f), new Vector2(-14f, 10f), new Vector2(60f, 20f));
            RectTransform badge;
            if (i < 2) badge = UiKit.MouseBadge(root, i == 1, 30f);
            else
            {
                slot.Key = UiKit.Badge(root, "", 28f);
                badge = (RectTransform)slot.Key.transform.parent;
            }
            UiKit.Place(badge, new Vector2(0f, 1f), new Vector2(-8f, 8f), badge.sizeDelta);
            return slot;
        }

        /// A dial over a slot's icon: a radial fill of its well, opening clockwise from the top as its share falls.
        static Image Dial(Transform slot, string name, Color color)
        {
            var d = Img(slot, name, UiKit.Art.Part("well"), color);
            d.type = Image.Type.Filled;
            d.fillMethod = Image.FillMethod.Radial360;
            d.fillOrigin = (int)Image.Origin360.Top;
            d.fillClockwise = false;
            UiKit.Stretch(d.rectTransform);
            return d;
        }

        /// The weapon slot `i`: the weapon's icon in its seat, its tier in pips under it, the key's badge in its corner.
        WeaponSlot WeaponBox(Transform row, int i)
        {
            float size = 64f;
            var root = Box(row, "Weapon" + i);
            UiKit.Place(root, new Vector2(0.5f, 0f), new Vector2((i - 1) * 80f, 0f), new Vector2(size, size));
            var slot = new WeaponSlot();
            slot.Frame = Img(root, "Frame", UiKit.Art.Part("slot"), Color.white);
            slot.Frame.pixelsPerUnitMultiplier = 1.6f;   // the carved rim, thinner on a small slot
            UiKit.Stretch(slot.Frame.rectTransform);
            slot.Icon = Icon(root, "Icon", "weapon_book", size * 0.56f, UiKit.Muted, new Vector2(0.5f, 0.5f), new Vector2(0f, 3f));
            slot.Pips = new Image[3];
            for (int k = 0; k < slot.Pips.Length; k++)
            {
                slot.Pips[k] = Img(root, "Pip", UiKit.Art.Part("disc"), UiKit.Gold);
                UiKit.Place(slot.Pips[k].rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(7f, 7f));
            }
            slot.Key = UiKit.Badge(root, "", 24f);
            var badge = (RectTransform)slot.Key.transform.parent;
            UiKit.Place(badge, new Vector2(0f, 1f), new Vector2(-8f, 8f), badge.sizeDelta);
            return slot;
        }

        /// A line of the stock: its icon, its number if `number`, the key's badge if `key`.
        (GameObject row, TextMeshProUGUI number, TextMeshProUGUI key) Item(Component list, string name, string icon, Color color, bool number, bool key)
        {
            var row = UiKit.KeepWidths(list.transform, 38f, TextAnchor.MiddleLeft);
            row.name = name;
            var g = row.GetComponent<HorizontalLayoutGroup>();
            g.spacing = 10f;
            g.childForceExpandHeight = false;
            UiKit.Icon(row, icon, 30f, color).name = "Icon";
            TextMeshProUGUI n = null, k = null;
            if (number)
            {
                n = UiKit.Text(row, "", UiKit.SmallSize, UiKit.Ink, UiKit.Art.Bold);
                n.name = "Number";
                n.alignment = TextAlignmentOptions.MidlineLeft;
                n.textWrappingMode = TextWrappingModes.NoWrap;
            }
            if (key) k = UiKit.Badge(row, "", 28f);
            return (row.gameObject, n, k);
        }

        /// A box over the world, its middle `y` up from the screen's bottom middle, `size` big: a stone groove, so what it
        /// says reads over bright ground.
        Image Callout(string name, float y, Vector2 size)
        {
            var box = Img(Root, name, UiKit.Art.Track, new Color(1f, 1f, 1f, 0.9f));
            UiKit.Place(box.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, y), size);
            box.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            return box;
        }
    }

    /// The first level's hints (T44, Should): one at a time, each until the player has done it: walk, cast, dodge; later,
    /// a health potion when health is low and stat points to spend. Watches only what the HUD already shows.
    public sealed class Hints
    {
        Vector2? _start;
        bool _moved, _cast, _dodged, _drank;
        int _mana = -1, _potions = -1;

        /// The hint for now (a Strings key), or null; `at`: the player's position on the ground.
        public string Next(in HudState s, Vector2 at)
        {
            _start ??= at;
            _moved |= (at - _start.Value).magnitude > 2f;
            bool cooling = s.Spells != null && Array.Exists(s.Spells, x => x.Id != 0 && x.Left > 0f);
            _cast |= cooling || (_mana >= 0 && s.Mana < _mana);
            _mana = s.Mana;
            _dodged |= s.DashLeft > 0f;
            _drank |= _potions >= 0 && s.Character.HealthPotions < _potions;
            _potions = s.Character.HealthPotions;
            if (!_moved) return "hint.move";
            if (!_cast) return "hint.cast";
            if (!_dodged) return "hint.dash";
            if (!_drank && s.Hp * 2 < s.MaxHp && s.Character.HealthPotions > 0) return "hint.potion";
            if (s.Character.StatPoints > 0) return "hint.stats";
            return null;
        }
    }
}
