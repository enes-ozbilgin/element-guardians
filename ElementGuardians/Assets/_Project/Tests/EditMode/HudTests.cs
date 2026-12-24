using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EG.Client;
using EG.Client.Ui;
using EG.Core;
using EG.Net;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Tests
{
    /// T44: the HUD, built with the kit and drawn from a plain HudState (what GameUi reads off the SyncVars), on the game's
    /// own content. T108: it is the HUD of the direction chosen (A, "carved stone"; SPEC-v4 §9.2, AC-U12): icons, keys on
    /// badges and numbers where v2 wrote words. The first test is the comparison list: everything the v2 HUD showed is on
    /// the new one.
    public class HudTests
    {
        Content _c;
        System.Func<Element, Color> _colorOf;
        Transform _root;
        Hud _hud;
        Controls _keys;

        [SetUp] public void SetUp()
        {
            var registry = EG.Data.ContentRegistry.Load();
            _c = registry.Build();
            _colorOf = registry.ColorOf;
            _root = UiKit.Root(null, "Hud", 0);
            _hud = new Hud(_root, _c, _colorOf);
            _keys = new GameSettings().Controls;   // the default keys
        }

        [TearDown] public void TearDown() => Object.DestroyImmediate(_root.gameObject);

        ushort LevelBoss => new Campaign(_c).Levels[0].Boss;

        /// A moment of a level's boss fight: Fire with a spell on E and none on R, the sword in hand, burning and hasted,
        /// level 3, a teammate in Water.
        HudState Moment() => new()
        {
            BossShown = true, BossId = LevelBoss, BossHp = 1200, BossMaxHp = 1800, Phase = 2,
            Hp = 55, MaxHp = 70, Mana = 80, MaxMana = 100, Alive = true, Element = Element.Fire,
            Spells = new[]
            {
                new SpellSlot { Id = 101, Total = 0.5f, Cost = 8 }, new SpellSlot { Id = 102, Total = 1f, Cost = 12, PerSecond = true },
                new SpellSlot { Id = 125, Total = 10f, Cost = 34 }, new SpellSlot(),
            },
            DashTotal = 3f, Weapons = new ushort[] { 701, 704, 707 }, Held = 704, Statuses = 0b1001,
            Character = new CharacterView { Level = 3, Xp = 120, XpToNext = 300, Gold = 45, HealthPotions = 2, ManaPotions = 1, Phoenix = 1, Talisman = 985, StatPoints = 2 },
            Mate = true, MateAlive = true, MateHp = 60, MateMaxHp = 100, MateElement = Element.Water,
            Screen = new Vector2(1920, 1080), ChestNear = true, Keys = _keys,
        };

        List<string> Texts() => _hud.Root.GetComponentsInChildren<TMP_Text>().Select(t => t.text).ToList();

        Transform Part(string path) => _hud.Root.Find(path);

        Image Img(string path) => Part(path).GetComponent<Image>();

        /// The text a part shows (a badge's: its key).
        string Said(string path) => Part(path).GetComponentInChildren<TMP_Text>().text;

        List<Sprite> Drawn(string path) => Part(path).GetComponentsInChildren<Image>().Select(i => i.sprite).ToList();

        string Key(Controls.Act act) => Controls.Name(_keys[act]);

        static Sprite ElementIcon(Element e) => UiKit.Art.Icon("element_" + e.ToString().ToLowerInvariant());

        /// The prompt over the world: its key's badge (null: none shown) and its words.
        (string key, string words) Prompt()
        {
            var badge = Part("Interact/Row/Badge");
            Assert.IsNotNull(badge, "the prompt's key on a badge");
            return (badge.gameObject.activeSelf ? badge.GetComponentInChildren<TMP_Text>().text : null, Part("Interact/Row/Text").GetComponent<TMP_Text>().text);
        }

        /// A part as the canvas lays it out before a frame is drawn (a layout group inside another a pass later).
        static RectTransform Laid(Transform part)
        {
            for (int pass = 0; pass < 4; pass++)
                foreach (var rt in part.GetComponentsInChildren<RectTransform>().Where(r => r.GetComponent<ILayoutController>() != null).Reverse())
                    LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
            return (RectTransform)part;
        }

        /// Everything the v2 HUD showed (T44's comparison list) is still there, as an icon, a key's badge or a number (T108):
        /// the boss's name and health, its phase by the phase's element; own health and mana, level and XP; the spells by
        /// their kind with their keys and their mana, the dodge; the weapons by their kind with their keys; the statuses;
        /// gold, the potions with their keys, the rune, the talisman, stat points with their key; the teammate's element,
        /// role and health; the chest's prompt with its key.
        [Test] public void EverythingTheV2HudShowedIsThere()
        {
            var s = Moment();
            _hud.Show(s);
            var boss = _c.BossOf(LevelBoss);
            Assert.AreEqual(Strings.Upper(Strings.Boss(boss.Key)), Said("Boss/Name"), "boss: name");
            Assert.AreSame(ElementIcon(boss.Phases[1].Element), Img("Boss/Element").sprite, "boss: the phase, by its element");
            Assert.AreEqual(Strings.T("hud.pair", 1200, 1800), Said("Boss/Number"), "boss: health");
            Assert.AreEqual(Strings.T("hud.pair", 55, 70), Said("Self/Hp/Number"), "own health");
            Assert.AreEqual(Strings.T("hud.pair", 80, 100), Said("Self/Mana/Number"), "own mana");
            Assert.AreEqual("3", Said("Self/Level"), "level");
            Assert.AreEqual(0.4f, ((RectTransform)Part("Self/Xp/Fill")).anchorMax.x, 1e-4f, "XP: 120/300");
            foreach (var (slot, icon, cost) in new[] { (0, "spell_bolt", "8"), (1, "spell_beam", "12"), (2, "spell_burst", "34") })
            {
                Assert.AreSame(UiKit.Art.Icon(icon), Img($"Spells/Slot{slot}/Icon").sprite, $"spell {slot}: its kind");
                Assert.AreEqual(cost, Said($"Spells/Slot{slot}/Cost"), $"spell {slot}: its mana");
            }
            CollectionAssert.Contains(Drawn("Spells/Slot0/Badge"), UiKit.Art.Icon("mouse_left"), "left click");
            CollectionAssert.Contains(Drawn("Spells/Slot1/Badge"), UiKit.Art.Icon("mouse_right"), "right click");
            Assert.AreEqual(Key(Controls.Act.SpellE), Said("Spells/Slot2/Badge"), "E's key");
            Assert.AreEqual(Key(Controls.Act.SpellR), Said("Spells/Slot3/Badge"), "R's key");
            Assert.AreSame(UiKit.Art.Icon("stat_agility"), Img("Spells/Slot4/Icon").sprite, "the dodge");
            Assert.AreEqual(Key(Controls.Act.Dash), Said("Spells/Slot4/Badge"), "the dodge's key");
            for (int i = 0; i < 3; i++)
            {
                var w = _c.Weapon(s.Weapons[i]);
                Assert.AreSame(UiKit.Art.Icon("weapon_" + w.Kind.ToString().ToLowerInvariant()), Img($"Weapons/Weapon{i}/Icon").sprite, $"weapon {w.Id}: its kind");
                Assert.AreEqual(Key(Controls.Act.Weapon1 + i), Said($"Weapons/Weapon{i}/Badge"), $"weapon {w.Id}: its key");
            }
            CollectionAssert.AreEquivalent(new[] { "Status1", "Status4" }, Part("Statuses").Cast<Transform>().Where(t => t.gameObject.activeSelf).Select(t => t.name), "burning and hasted");
            Assert.AreEqual("45", Said("Stock/Gold/Number"), "gold");
            Assert.AreEqual(("2", Key(Controls.Act.HealthPotion)), (Said("Stock/HealthPotion/Number"), Said("Stock/HealthPotion/Badge")), "health potions and their key");
            Assert.AreEqual(("1", Key(Controls.Act.ManaPotion)), (Said("Stock/ManaPotion/Number"), Said("Stock/ManaPotion/Badge")), "mana potions and their key");
            Assert.IsTrue(Part("Stock/Rune").gameObject.activeSelf, "the phoenix rune");
            Assert.IsTrue(Part("Stock/Talisman").gameObject.activeSelf, "the talisman worn");
            Assert.AreEqual(("2", Key(Controls.Act.Stats)), (Said("Stock/Points/Number"), Said("Stock/Points/Badge")), "stat points and their key");
            Assert.AreEqual(Strings.Element(Element.Water) + " · " + Strings.T("role.water"), Said("Mate/Name"), "teammate: element and role (T88; it was P2 · Su)");
            Assert.AreSame(ElementIcon(Element.Water), Img("Mate/Element").sprite, "teammate: the element's icon");
            Assert.AreEqual(Strings.T("hud.pair", 60, 100), Said("Mate/Hp/Number"), "teammate's health");
            Assert.AreEqual((Key(Controls.Act.Interact), Strings.T("hud.open_chest")), Prompt(), "the chest's prompt");
        }

        /// T90, T108 (SPEC-v4 §9.2): the HUD of the direction chosen (A, "carved stone"; AC-U14). A slot shows its spell's
        /// kind (a bolt, a beam, a burst) in the element's colour, its key on a badge in its corner (the mouse's buttons on a
        /// mouse); the cooldown is a dial over the icon with the seconds on it, a spell short of mana a blue dial of the share
        /// missing. The health and mana bars carry their numbers small and no word; XP is a thin strip. Gold and potions:
        /// icon, number, the potion's key on a badge. The teammate: name, element icon, health. The boss: name, the phase's
        /// element icon, a notch where each later phase starts.
        [Test] public void TheChosenDirectionDrawsTheHudOfTheSpec()
        {
            var s = Moment();
            s.Spells[2].Left = 2.5f;
            s.Spells[0].NoMana = true; s.Mana = 2;   // the bolt takes 8
            _hud.Show(s);

            foreach (var (slot, icon) in new[] { (0, "spell_bolt"), (1, "spell_beam"), (2, "spell_burst") })
            {
                Assert.AreSame(UiKit.Art.Icon(icon), Img($"Spells/Slot{slot}/Icon").sprite, $"slot {slot}: the spell's kind");
                Assert.AreEqual(_colorOf(Element.Fire), Img($"Spells/Slot{slot}/Icon").color, "in the element's colour");
            }
            Assert.IsFalse(Part("Spells/Slot3/Icon").gameObject.activeSelf, "R holds no spell");
            CollectionAssert.Contains(Drawn("Spells/Slot0/Badge"), UiKit.Art.Icon("mouse_left"));
            CollectionAssert.Contains(Drawn("Spells/Slot1/Badge"), UiKit.Art.Icon("mouse_right"));
            Assert.AreEqual(Key(Controls.Act.SpellE), Said("Spells/Slot2/Badge"));
            Assert.AreEqual(Key(Controls.Act.Dash), Said("Spells/Slot4/Badge"), "the dodge");

            var cooling = Img("Spells/Slot2/Cooldown");
            Assert.AreEqual((Image.Type.Filled, Image.FillMethod.Radial360), (cooling.type, cooling.fillMethod), "a dial");
            Assert.AreEqual(0.25f, cooling.fillAmount, 1e-4f, "2.5 of 10 s left");
            Assert.AreEqual(Strings.T("hud.seconds", 2.5f), Said("Spells/Slot2/Seconds"));
            Assert.IsTrue(Part("Spells/Slot0/Mana").gameObject.activeSelf, "short of mana");
            Assert.AreEqual(0.75f, Img("Spells/Slot0/Mana").fillAmount, 1e-4f, "2 of the 8 it takes: three quarters missing");
            Assert.IsFalse(Part("Spells/Slot2/Mana").gameObject.activeSelf);

            Assert.AreEqual(Strings.T("hud.pair", 55, 70), Said("Self/Hp/Number"), "health: the numbers, no word");
            Assert.AreEqual(Strings.T("hud.pair", 2, 100), Said("Self/Mana/Number"));
            Assert.IsTrue(Part("Self").GetComponentsInChildren<TMP_Text>().All(t => t.fontSize <= UiKit.SmallSize), "small");
            Assert.AreEqual(0.4f, ((RectTransform)Part("Self/Xp/Fill")).anchorMax.x, 1e-4f, "XP: 120/300");
            Assert.LessOrEqual(((RectTransform)Part("Self/Xp")).sizeDelta.y, 8f, "a thin strip");

            Assert.AreEqual("45", Said("Stock/Gold/Number"));
            Assert.AreEqual("2", Said("Stock/HealthPotion/Number"));
            Assert.AreEqual(Key(Controls.Act.HealthPotion), Said("Stock/HealthPotion/Badge"));
            Assert.AreEqual(Key(Controls.Act.ManaPotion), Said("Stock/ManaPotion/Badge"));

            Assert.AreEqual(Strings.Member(Element.Water), Said("Mate/Name"));
            Assert.AreSame(ElementIcon(Element.Water), Img("Mate/Element").sprite);
            Assert.AreEqual(Strings.T("hud.pair", 60, 100), Said("Mate/Hp/Number"));

            var boss = _c.BossOf(LevelBoss);
            Assert.AreEqual(Strings.Upper(Strings.Boss(boss.Key)), Said("Boss/Name"));
            Assert.AreSame(ElementIcon(boss.Phases[1].Element), Img("Boss/Element").sprite, "phase 2's");
            var notches = Part("Boss/Bar").Cast<Transform>().Where(t => t.name == "Notch" && t.gameObject.activeSelf).Select(t => ((RectTransform)t).anchorMin.x);
            CollectionAssert.AreEqual(boss.Phases.Skip(1).Select(p => p.AtFraction), notches, "a notch where each later phase starts");
            Assert.AreEqual(1200f / 1800f, ((RectTransform)Part("Boss/Bar/Fill")).anchorMax.x, 1e-4f);
        }

        /// T108 (AC-U12, SPEC-v4 §9.2): a scan of the HUD as it is built. Every slot of the action bar (the four spells, the
        /// dodge, the three weapons) shows an icon and its key on a badge, and none holds more than three words: at its
        /// busiest, every slot filled, every spell cooling down and one short of mana, in both languages.
        [Test] public void EverySlotShowsAnIconAndItsKeyAndAtMostThreeWords([Values] Strings.Lang lang)
        {
            Strings.Current = lang;
            try
            {
                var s = Moment();
                s.Spells[3] = new SpellSlot { Id = 302, Total = 12f, Cost = 30 };
                for (int i = 0; i < 4; i++) s.Spells[i].Left = s.Spells[i].Total * 0.95f;
                s.Spells[1].NoMana = true; s.Mana = 2;
                s.DashLeft = 2.95f;
                _hud.Show(s);
                var icons = new HashSet<Sprite>(UiKit.Art.Icons);
                var slots = Enumerable.Range(0, 5).Select(i => $"Spells/Slot{i}").Concat(Enumerable.Range(0, 3).Select(i => $"Weapons/Weapon{i}"));
                foreach (var path in slots)
                {
                    var slot = Part(path);
                    Assert.IsNotNull(slot, path);
                    var badge = slot.Find("Badge");
                    Assert.IsTrue(badge != null && badge.gameObject.activeInHierarchy, $"{path}: its key on a badge");
                    Assert.IsTrue(slot.GetComponentsInChildren<Image>().Any(i => !i.transform.IsChildOf(badge) && icons.Contains(i.sprite)), $"{path}: an icon");
                    var words = slot.GetComponentsInChildren<TMP_Text>().SelectMany(t => t.text.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries)).ToList();
                    Assert.LessOrEqual(words.Count, 3, $"{path}: {string.Join(" ", words)}");
                }
            }
            finally { Strings.Current = Strings.Lang.Tr; }
        }

        /// T52 (AC-K2): at the market's counter the prompt is the market's, before a chest's; with an enemy near it says the
        /// market is shut. T108 (SPEC-v4 §9.1): the key on its badge, never in brackets. Each fits its box in both languages.
        [Test] public void TheMarketsPromptComesFirstAndSaysWhenEnemiesAreNear([Values] Strings.Lang lang)
        {
            Strings.Current = lang;
            try
            {
                string key = Key(Controls.Act.Interact);
                var s = Moment();   // by a chest
                s.MarketNear = true;
                _hud.Show(s);
                Assert.AreEqual((key, Strings.T("shop.hint")), Prompt(), "E goes to the market first");
                CollectionAssert.IsEmpty(UiAudit.Check(Laid(Part("Interact"))));
                s.EnemiesNear = true;
                _hud.Show(s);
                Assert.AreEqual(((string)null, Strings.T("shop.hint_enemies")), Prompt(), "shut: nothing to press");
                CollectionAssert.IsEmpty(UiAudit.Check(Laid(Part("Interact"))));
                CollectionAssert.IsEmpty(Texts().Where(t => t.Contains("[")).ToList(), "no key in brackets");
                s.MarketNear = s.EnemiesNear = s.ChestNear = false;
                _hud.Show(s);
                Assert.IsFalse(Part("Interact").gameObject.activeSelf, "nothing to use: no prompt");
            }
            finally { Strings.Current = Strings.Lang.Tr; }
        }

        /// One line over the world at a time (AC-U11): a first-level hint waits while a prompt (a chest, the market) shows,
        /// and while a screen covers the HUD (T48: the stat screen; T107: a menu). T108: so does the line saying you are down,
        /// which stands where the hint would.
        [Test] public void TheHintWaitsWhileAPromptOrAScreenIsUp()
        {
            var s = Moment();   // by a chest
            s.Hint = "hint.cast";
            _hud.Show(s);
            Assert.IsFalse(Part("Hint").gameObject.activeSelf, "a chest's prompt: the hint waits");
            s.ChestNear = false;
            _hud.Show(s);
            Assert.AreEqual(Strings.T("hint.cast"), Said("Hint"), "then it comes");
            s.Covered = true;
            _hud.Show(s);
            Assert.IsFalse(Part("Hint").gameObject.activeSelf, "a screen over the HUD: it waits");
            s.Alive = false;
            _hud.Show(s);
            Assert.IsFalse(Part("Hint").gameObject.activeSelf, "being down waits too");
            s.Covered = false;
            _hud.Show(s);
            Assert.AreEqual(Strings.T("hud.dead"), Said("Hint"));
        }

        [Test] public void TheBossBarWaitsForTheArenaAndSaysWhenItWakes()
        {
            var s = Moment();
            s.BossShown = false;
            _hud.Show(s);
            Assert.IsFalse(Part("Boss").gameObject.activeSelf, "a level: not before the arena");
            s.BossShown = true; s.BossWaking = true;
            _hud.Show(s);
            Assert.IsTrue(Part("Boss").gameObject.activeSelf);
            CollectionAssert.Contains(Texts(), Strings.T("hud.waking"));
            Assert.AreEqual(1200f / 1800f, Part("Boss/Bar/Fill").GetComponent<RectTransform>().anchorMax.x, 1e-4f);
        }

        /// T108: the cooldown is a dial over the icon, the share still cooling down, with the seconds on it, counted up to the
        /// tenth (a slot still cooling never reads 0.0: T108's first arena image showed it on the bolt); ready, both go.
        [Test] public void ASpellCoolingDownFillsDownAndCountsTheSeconds()
        {
            var s = Moment();
            s.Spells[2].Left = 2.5f;
            _hud.Show(s);
            Assert.AreEqual(0.25f, Img("Spells/Slot2/Cooldown").fillAmount, 1e-4f, "2.5 of 10 s left");
            Assert.AreEqual(Strings.T("hud.seconds", 2.5f), Said("Spells/Slot2/Seconds"));
            s.Spells[2].Left = 0.04f;
            _hud.Show(s);
            Assert.AreEqual(Strings.T("hud.seconds", 0.1f), Said("Spells/Slot2/Seconds"), "still cooling: not 0.0");
            s.Spells[2].Left = 0f;
            _hud.Show(s);
            Assert.IsFalse(Part("Spells/Slot2/Cooldown").gameObject.activeSelf, "ready: no dial");
            Assert.IsFalse(Part("Spells/Slot2/Seconds").gameObject.activeSelf, "nor seconds");
        }

        /// T108: a spell short of mana says so with a blue dial of the share missing; an empty slot is bare, its seat and its
        /// key and nothing else.
        [Test] public void ASpellWithoutManaSaysSoAndAnEmptySlotIsDim()
        {
            var s = Moment();
            s.Spells[0].NoMana = true; s.Mana = 6;   // the bolt takes 8
            _hud.Show(s);
            Assert.IsTrue(Part("Spells/Slot0/Mana").gameObject.activeSelf, "short of mana");
            Assert.AreEqual(0.25f, Img("Spells/Slot0/Mana").fillAmount, 1e-4f, "6 of the 8 it takes: a quarter missing");
            Assert.IsFalse(Part("Spells/Slot3/Icon").gameObject.activeSelf, "R holds no spell: no icon");
            Assert.AreEqual("", Said("Spells/Slot3/Cost"), "nor mana");
            Assert.AreEqual(Key(Controls.Act.SpellR), Said("Spells/Slot3/Badge"), "its key still");
        }

        /// T108: the weapon in hand stands out, its seat lit, its icon bright and its tier's pips gold; the others are dim. An
        /// empty slot keeps its key's badge and shows nothing else.
        [Test] public void TheWeaponInHandStandsOut()
        {
            _hud.Show(Moment());   // the sword (704) in hand
            Assert.AreEqual(Color.white, Img("Weapons/Weapon1/Frame").color, "the sword's seat lit");
            Assert.AreNotEqual(Color.white, Img("Weapons/Weapon0/Frame").color, "the book's dim");
            Assert.AreEqual((UiKit.Bright, UiKit.Muted), (Img("Weapons/Weapon1/Icon").color, Img("Weapons/Weapon0/Icon").color));
            var pips = Part("Weapons/Weapon1").Cast<Transform>().Where(t => t.name == "Pip" && t.gameObject.activeSelf).ToList();
            Assert.AreEqual(_c.Weapon(704).Tier, pips.Count, "the sword's tier");
            Assert.IsTrue(pips.All(p => p.GetComponent<Image>().color == UiKit.Gold), "gold");
            var s = Moment();
            s.Weapons = new ushort[] { 701, 0, 0 };
            s.Held = 701;
            _hud.Show(s);
            Assert.IsFalse(Part("Weapons/Weapon2/Icon").gameObject.activeSelf, "an empty slot: no icon");
            Assert.AreEqual(0, Part("Weapons/Weapon2").Cast<Transform>().Count(t => t.name == "Pip" && t.gameObject.activeSelf), "no tier");
            Assert.AreEqual(Key(Controls.Act.Weapon3), Said("Weapons/Weapon2/Badge"), "its key still");
        }

        [Test] public void OnlyActiveStatusesHaveIcons()
        {
            _hud.Show(Moment());
            var shown = Part("Statuses").Cast<Transform>().Where(x => x.gameObject.activeSelf).ToList();
            Assert.AreEqual(2, shown.Count, "burning (1) and hasted (4)");
            var s = Moment();
            s.Statuses = 0;
            _hud.Show(s);
            Assert.AreEqual(0, Part("Statuses").Cast<Transform>().Count(x => x.gameObject.activeSelf));
        }

        /// T108: being down says so where a hint would be (the bars carry no word), the teammate's frame says they are; at the
        /// top level the level's badge stays and the XP strip is full.
        [Test] public void DeathAndTheTopLevelSaySo()
        {
            var s = Moment();
            s.Alive = false; s.MateAlive = false;
            s.Character.XpToNext = 0; s.Character.Level = 10;
            _hud.Show(s);
            Assert.AreEqual(Strings.T("hud.dead"), Said("Hint"));
            Assert.AreEqual(Strings.T("hud.mate_dead"), Said("Mate/Hp/Number"));
            Assert.AreEqual("10", Said("Self/Level"));
            Assert.AreEqual(1f, ((RectTransform)Part("Self/Xp/Fill")).anchorMax.x, 1e-4f, "the top level: the strip full");
        }

        [Test] public void TheCountdownShowsWholeSecondsAndGoes()
        {
            var s = Moment();
            s.Countdown = 3;
            _hud.Show(s);
            Assert.IsTrue(Part("Countdown").gameObject.activeSelf);
            Assert.AreEqual("3", Said("Countdown"));
            s.Countdown = 0;
            _hud.Show(s);
            Assert.IsFalse(Part("Countdown").gameObject.activeSelf);
        }

        [Test] public void AMateOffScreenGetsAMarkerWithTheDistance()
        {
            var s = Moment();
            s.MateOnScreen = new Vector2(4000f, 540f); s.MateDistance = 25.4f;
            _hud.Show(s);
            Assert.IsTrue(Part("Marker").gameObject.activeSelf);
            CollectionAssert.Contains(Texts(), Strings.T("hud.marker", Strings.Element(Element.Water), 25.4f), "T88: the element, not P2");
            s.MateOnScreen = new Vector2(900f, 500f);
            _hud.Show(s);
            Assert.IsFalse(Part("Marker").gameObject.activeSelf, "on screen: no marker");
        }

        /// T88 (SPEC-v4 §9.1): the teammate goes by element and role ("Su · Şifacı"), never by slot; the frame and the
        /// marker towards them hold every element's in both languages, the marker at three digits of distance.
        [Test] public void TheTeammateGoesByElementAndRole([Values] Strings.Lang lang)
        {
            Strings.Current = lang;
            try
            {
                var s = Moment();
                s.MateOnScreen = new Vector2(4000f, 540f); s.MateDistance = 999f;
                foreach (var e in new[] { Element.Fire, Element.Water, Element.Earth, Element.Air })
                {
                    s.MateElement = e;
                    _hud.Show(s);
                    CollectionAssert.Contains(Texts(), Strings.Element(e) + " · " + Strings.T("role." + e.ToString().ToLowerInvariant()), $"{e}");
                    CollectionAssert.IsEmpty(UiAudit.Check((RectTransform)Part("Mate")), $"{e}: the frame");
                    CollectionAssert.IsEmpty(UiAudit.Check((RectTransform)Part("Marker/Text")), $"{e}: the marker");
                    CollectionAssert.IsEmpty(Texts().Where(t => Regex.IsMatch(t, @"\bP[12]\b")).ToList(), $"{e}: no slot");
                }
                if (lang == Strings.Lang.Tr)
                {
                    s.MateElement = Element.Water;
                    _hud.Show(s);
                    CollectionAssert.Contains(Texts(), "Su · Şifacı", "SPEC-v4 §9.1's own example");
                }
            }
            finally { Strings.Current = Strings.Lang.Tr; }
        }

        /// T88 (B15, SPEC-v4 §9.1): in the countdown the server has sent no health or mana yet (0 of 0): the bars stay empty
        /// and write no number, own and the teammate's ("Can 0/0", "0 / 0"), until the values come.
        [Test] public void ANumberNotYetSentIsNotShown()
        {
            var s = Moment();
            s.Countdown = 3;
            s.Hp = s.MaxHp = s.Mana = s.MaxMana = s.MateHp = s.MateMaxHp = 0;
            _hud.Show(s);
            CollectionAssert.IsEmpty(Texts().Where(t => t.Contains("0/0") || t.Contains("0 / 0")).ToList());
            foreach (var bar in new[] { "Self/Hp", "Self/Mana", "Mate/Hp" })
            {
                Assert.AreEqual(0f, Part(bar + "/Fill").GetComponent<RectTransform>().anchorMax.x, bar + ": empty");
                Assert.AreEqual("", Part(bar).GetComponentInChildren<TMP_Text>().text, bar + ": no number");
            }
            s.Hp = s.MaxHp = 70; s.Mana = s.MaxMana = 100; s.MateHp = s.MateMaxHp = 90;   // the values come
            _hud.Show(s);
            Assert.AreEqual(Strings.T("hud.pair", 70, 70), Said("Self/Hp/Number"));
            Assert.AreEqual(Strings.T("hud.pair", 100, 100), Said("Self/Mana/Number"));
            Assert.AreEqual(Strings.T("hud.pair", 90, 90), Said("Mate/Hp/Number"));
        }

        /// First level (Should): the hints come one at a time, each until the player has done it.
        [Test] public void TheFirstLevelsHintsComeOneAtATimeUntilDone()
        {
            var hints = new Hints();
            var s = Moment();
            s.Spells[0].Left = s.Spells[1].Left = 0f; s.DashLeft = 0f; s.Character.StatPoints = 0; s.Hp = s.MaxHp;
            Assert.AreEqual("hint.move", hints.Next(s, Vector2.zero));
            Assert.AreEqual("hint.move", hints.Next(s, new Vector2(1f, 0f)), "a step is not yet walking");
            Assert.AreEqual("hint.cast", hints.Next(s, new Vector2(3f, 0f)));
            s.Mana -= 8;   // a spell was cast
            Assert.AreEqual("hint.dash", hints.Next(s, new Vector2(3f, 0f)));
            s.DashLeft = 2f;
            Assert.IsNull(hints.Next(s, new Vector2(3f, 0f)), "nothing more to say");
            s.Hp = 20;
            Assert.AreEqual("hint.potion", hints.Next(s, new Vector2(3f, 0f)), "low on health with a potion");
            s.Character.HealthPotions = 1;
            Assert.IsNull(hints.Next(s, new Vector2(3f, 0f)), "drank one");
            s.Character.StatPoints = 1;
            Assert.AreEqual("hint.stats", hints.Next(s, new Vector2(3f, 0f)));
        }
    }
}
