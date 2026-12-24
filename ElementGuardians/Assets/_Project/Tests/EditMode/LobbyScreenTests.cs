using System.Collections.Generic;
using System.Linq;
using EG.Client.Ui;
using EG.Core;
using EG.Net;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Tests
{
    /// T43: the lobby and the level select, built with the kit on the game's own data. The lobby: an element card each
    /// (role, health, both spells), who chose which, both players' state, Ready. The level select: a card per level (name,
    /// element, boss, locked or open) with the party's strong and weak elements against it; "change element" goes back.
    /// T109 (SPEC-v4 §9.2): in the direction chosen, icon first: four big element cards (icon, colour, both spells' icons,
    /// no paragraph); biome cards (a picture of the level, its name, its boss, its element's icon; a locked one darkened
    /// under a lock; strong and weak by icons).
    public class LobbyScreenTests
    {
        static readonly Element[] Four = { Element.Fire, Element.Water, Element.Earth, Element.Air };
        Content _c;
        System.Func<Element, Color> _colorOf;
        Transform _root;
        readonly List<string> _sent = new();
        System.Action<UiKit.Cue> _sound;
        LobbyScreen _lobby;
        LevelSelectScreen _levels;

        [SetUp] public void SetUp()
        {
            _sound = UiKit.Sound;
            UiKit.Sound = _ => { };   // no audio in edit mode
            var registry = EG.Data.ContentRegistry.Load();
            _c = registry.Build();
            _colorOf = registry.ColorOf;
            _root = UiKit.Root(null, "Lobby", 0);
            _sent.Clear();
            _lobby = new LobbyScreen(_root, _c, registry.ColorOf, e => _sent.Add("element " + e), r => _sent.Add("ready " + r),
                () => _sent.Add("leave"), () => _sent.Add("copy"));
            _levels = new LevelSelectScreen(_root, _c, registry.ColorOf, i => _sent.Add("level " + i), () => _sent.Add("change"), () => _sent.Add("leave"));
        }

        [TearDown] public void TearDown()
        {
            UiKit.Sound = _sound;
            Strings.Current = Strings.Lang.Tr;
            Object.DestroyImmediate(_root.gameObject);
        }

        static LobbyInfo Info(Element mine, bool mineReady, Element mate, bool mateReady, bool mateThere = true) => new()
        {
            Elements = new[] { (byte)mine, (byte)mate }, IsConnected = new[] { true, mateThere },
            IsReady = new[] { mineReady, mateReady }, WantsRematch = new bool[2],
        };

        static List<string> Texts(Component c) => c.GetComponentsInChildren<TMP_Text>().Select(t => t.text).ToList();

        static Sprite Icon(string name) => UiKit.Art.Icon(name);

        static Sprite ElementIcon(Element e) => Icon("element_" + e.ToString().ToLowerInvariant());

        static Image Img(Component card, string path) => card.transform.Find(path)?.GetComponent<Image>();

        /// The icons drawn under `path` of `card`, in order (a row of them).
        static List<Sprite> Drawn(Component card, string path) =>
            card.transform.Find(path).GetComponentsInChildren<Image>().Where(i => i.gameObject.activeSelf).Select(i => i.sprite).ToList();

        static int Words(string text) => text.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries).Length;

        static Button Labeled(Component page, string key) =>   // hidden ones too (the host's Copy)
            page.GetComponentsInChildren<Button>(true).Single(b => b.GetComponent<Widget>().Label.text == Strings.Upper(Strings.T(key)));

        // ---------- the lobby ----------

        /// T109: a big card each: the element's icon on a medallion in its colour, its name and role, health by an icon and a
        /// number, and both spells as the HUD shows them: the spell's kind in the element's colour, the mouse button on a
        /// badge in the corner, its name under it. No paragraph: no line on a card is longer than three words, in both
        /// languages.
        [Test] public void EachCardHasTheElementsRoleHealthAndSpells([Values] Strings.Lang lang)
        {
            Strings.Current = lang;
            var lobby = new LobbyScreen(_root, _c, _colorOf, _ => { }, _ => { }, () => { }, () => { });
            foreach (var e in Four)
            {
                var d = _c.ElementOf(e);
                var card = lobby.Card(e);
                var size = ((RectTransform)card.transform).sizeDelta;
                Assert.GreaterOrEqual(size.x, 360f, $"{e}: a big card");
                Assert.GreaterOrEqual(size.y, 400f, $"{e}: a big card");
                Assert.AreSame(UiKit.Art.Part("medallion"), Img(card, "Medallion").sprite, $"{e}: on a medallion");
                Assert.AreSame(ElementIcon(e), Img(card, "Medallion/Element").sprite, $"{e}: its icon");
                Assert.AreEqual(_colorOf(e), Img(card, "Medallion/Element").color, $"{e}: in its colour");
                var texts = Texts(card);
                CollectionAssert.Contains(texts, Strings.Upper(Strings.Element(e)));
                CollectionAssert.Contains(texts, Strings.T("role." + e.ToString().ToLowerInvariant()));
                Assert.AreSame(Icon("stat_vitality"), Img(card, "Health/Icon").sprite, $"{e}: health by its icon");
                Assert.AreEqual(d.MaxHp.ToString(), card.transform.Find("Health/Text").GetComponent<TMP_Text>().text, $"{e}: and a number");
                var spells = new[] { (0, d.PrimarySpell, "mouse_left"), (1, d.SecondarySpell, "mouse_right") };
                foreach (var (slot, id, mouse) in spells)
                {
                    var spell = _c.Spell(id);
                    Assert.AreSame(Icon(UiKit.SpellIcon(spell.Family)), Img(card, $"Spell{slot}/Icon").sprite, $"{e}: spell {slot}'s kind");
                    Assert.AreEqual(_colorOf(e), Img(card, $"Spell{slot}/Icon").color, $"{e}: in the element's colour");
                    CollectionAssert.Contains(Drawn(card, $"Spell{slot}/Badge"), Icon(mouse), $"{e}: spell {slot}'s button");
                    Assert.AreEqual(Strings.Name(spell.Key), card.transform.Find($"Spell{slot}/Name").GetComponent<TMP_Text>().text, $"{e}: spell {slot}'s name");
                }
                CollectionAssert.IsEmpty(texts.Where(t => Words(t) > 3).ToList(), $"{e}: no paragraph");
            }
            Assert.AreEqual("160", _lobby.Card(Element.Earth).transform.Find("Health/Text").GetComponent<TMP_Text>().text, "from the data: Earth is the tank");
        }

        [Test] public void ACardSendsItsElementAndSaysWhoChoseIt()
        {
            _lobby.Show(Info(Element.Fire, false, Element.Water, true), 0, MatchState.Lobby, true, false, null);
            _lobby.Card(Element.Earth).onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "element Earth" }, _sent);
            string Tag(Element e) => _lobby.Card(e).GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Who").text;
            Assert.AreEqual(Strings.Upper(Strings.T("lobby.you")), Tag(Element.Fire));
            Assert.AreEqual(Strings.Upper(Strings.T("lobby.mate")), Tag(Element.Water));
            Assert.AreEqual("", Tag(Element.Earth));
            _lobby.Show(Info(Element.Fire, false, Element.Fire, true), 0, MatchState.Lobby, true, false, null);
            Assert.AreEqual(Strings.Upper(Strings.T("lobby.you") + " · " + Strings.T("lobby.mate")), Tag(Element.Fire), "the same element for both is allowed");
            _lobby.Show(Info(Element.Fire, false, Element.Water, true), 0, MatchState.Lobby, true, true, null);
            Assert.AreEqual(Strings.Upper(Strings.T("lobby.ally")), Tag(Element.Water), "solo: the AI ally");
        }

        [Test] public void ReadyNeedsAnElementAndTurnsIntoNotReady()
        {
            var ready = Labeled(_lobby.Scope, "lobby.ready");
            _lobby.Show(Info(Element.None, false, Element.Water, false), 0, MatchState.Lobby, true, false, null);
            Assert.IsFalse(ready.interactable, "no element yet");
            _lobby.Show(Info(Element.Fire, false, Element.Water, false), 0, MatchState.Lobby, true, false, null);
            Assert.IsTrue(ready.interactable);
            ready.onClick.Invoke();
            _lobby.Show(Info(Element.Fire, true, Element.Water, false), 0, MatchState.Lobby, true, false, null);
            Assert.AreEqual(Strings.Upper(Strings.T("lobby.unready")), ready.GetComponent<Widget>().Label.text);
            ready.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "ready True", "ready False" }, _sent);
            Labeled(_lobby.Scope, "lobby.leave").onClick.Invoke();
            Assert.AreEqual("leave", _sent.Last());
        }

        /// T88 (SPEC-v4 §9.1): each player by element and role, never by slot (it said "Sen (P1): Ateş · hazır").
        [Test] public void BothPlayersStateIsShown()
        {
            _lobby.Show(Info(Element.Fire, true, Element.Water, false), 0, MatchState.Lobby, true, false, null);
            var texts = Texts(_lobby.Scope);
            CollectionAssert.Contains(texts, "Sen: Ateş · Saldırı (hazır)");
            CollectionAssert.Contains(texts, "Takım arkadaşı: Su · Şifacı (hazır değil)");
            var alone = new LobbyInfo { Elements = new byte[2], IsConnected = new[] { false, true }, IsReady = new bool[2], WantsRematch = new bool[2] };
            _lobby.Show(alone, 1, MatchState.WaitingForPlayers, true, false, null);   // this player in slot 1, nobody in slot 0 yet
            texts = Texts(_lobby.Scope);
            CollectionAssert.Contains(texts, "Sen: seçilmedi (hazır değil)", "no element yet: no role either; slot 1 says no P2");
            CollectionAssert.Contains(texts, Strings.T("lobby.waiting"));
            _lobby.Show(Info(Element.Fire, false, Element.Water, true), 0, MatchState.Lobby, true, true, null);
            CollectionAssert.Contains(Texts(_lobby.Scope), "Müttefik: Su · Şifacı (hazır)", "solo: the AI ally");
            Strings.Current = Strings.Lang.En;
            _lobby.Show(Info(Element.Earth, false, Element.Air, true), 0, MatchState.Lobby, true, false, null);
            texts = Texts(_lobby.Scope);
            CollectionAssert.Contains(texts, "You: Earth · Defence (not ready)");
            CollectionAssert.Contains(texts, "Teammate: Air · Support (ready)");
        }

        [Test] public void TheHintSaysWhatComesNext()
        {
            void Hint(MatchState state, bool campaign, bool solo, string key)
            {
                _lobby.Show(Info(Element.Fire, false, Element.Water, false), 0, state, campaign, solo, null);
                CollectionAssert.Contains(Texts(_lobby.Scope), Strings.T(key), key);
            }
            Hint(MatchState.WaitingForPlayers, true, false, "lobby.hint_waiting");
            Hint(MatchState.Lobby, true, false, "lobby.hint_levels");
            Hint(MatchState.Lobby, true, true, "lobby.hint_solo");
            Hint(MatchState.Lobby, false, false, "lobby.hint_arena");
        }

        [Test] public void OnlyTheHostSeesWhereToJoinAndCanCopyIt()
        {
            var copy = Labeled(_lobby.Scope, "menu.copy");
            _lobby.Show(Info(Element.Fire, false, Element.Water, false), 0, MatchState.Lobby, true, false, "Adres: 10.0.0.5:7771");
            Assert.IsTrue(copy.gameObject.activeInHierarchy);
            CollectionAssert.Contains(Texts(_lobby.Scope), "Adres: 10.0.0.5:7771");
            copy.onClick.Invoke();
            Assert.AreEqual("copy", _sent.Last());
            _lobby.Show(Info(Element.Fire, false, Element.Water, false), 0, MatchState.Lobby, true, false, null);
            Assert.IsFalse(copy.gameObject.activeInHierarchy);
        }

        [Test] public void TheArrowsGoAlongTheCardsAndDownToReady()
        {
            _lobby.Show(Info(Element.Earth, false, Element.Water, false), 0, MatchState.Lobby, true, false, "x");
            var ready = Labeled(_lobby.Scope, "lobby.ready");
            var leave = Labeled(_lobby.Scope, "lobby.leave");
            Assert.AreSame(_lobby.Card(Element.Water), _lobby.Card(Element.Fire).FindSelectableOnRight());
            Assert.AreSame(_lobby.Card(Element.Fire), _lobby.Card(Element.Water).FindSelectableOnLeft());
            Assert.IsNull(_lobby.Card(Element.Air).FindSelectableOnRight());
            foreach (var e in Four) Assert.AreSame(ready, _lobby.Card(e).FindSelectableOnDown(), $"{e}: down is Ready");
            Assert.AreSame(_lobby.Card(Element.Earth), ready.FindSelectableOnUp(), "up from Ready: the element chosen");
            Assert.AreSame(leave, ready.FindSelectableOnRight());
            Assert.AreSame(Labeled(_lobby.Scope, "menu.copy"), ready.FindSelectableOnDown());
            Assert.AreSame(_lobby.Card(Element.Fire), UiKit.FocusTarget(null, _lobby.Scope), "the page opens on the first card");
        }

        /// T109: both pages are titled the way the menu pages are (T107): the logo's letters over the rune rule.
        [Test] public void BothPagesAreTitledLikeTheLogo()
        {
            foreach (var (page, key) in new[] { (_lobby.Scope, "lobby.title"), (_levels.Scope, "levels.title") })
            {
                var title = page.GetComponentsInChildren<TMP_Text>().Where(t => t.fontSharedMaterial == UiKit.Art.Logo).Select(t => t.text).ToList();
                CollectionAssert.AreEqual(new[] { Strings.Upper(Strings.T(key)) }, title, key);
            }
        }

        // ---------- the level select ----------

        /// T109: a biome card: a picture of the level (its biome's, from the UI's art, where a build finds it), its number and
        /// name, its element's icon and name, its boss by an icon and its name.
        [Test] public void ACardPerLevelWithItsNameElementAndBoss()
        {
            _levels.Show(Info(Element.Fire, true, Element.Water, true), 2);
            var maps = new Campaign(_c).Levels;
            Assert.AreEqual(5, maps.Length);
            var pictures = new HashSet<Sprite>();
            for (int i = 0; i < maps.Length; i++)
            {
                var card = _levels.Card(i);
                var element = Campaign.ElementOf(_c, maps[i]);
                var picture = Img(card, "Picture")?.sprite;
                Assert.IsNotNull(picture, $"level {i + 1}: a picture");
                Assert.AreEqual("biome_" + maps[i].Key.Substring("map.".Length), picture.name, $"level {i + 1}: its biome's");
                CollectionAssert.Contains(UiKit.Art.Pictures, picture, "where a build finds it");
                pictures.Add(picture);
                var texts = Texts(card);
                CollectionAssert.Contains(texts, Strings.Upper($"{i + 1}. {Strings.Name(maps[i].Key)}"));
                Assert.AreSame(ElementIcon(element), Img(card, "Element/Icon").sprite, $"level {i + 1}: its element's icon");
                CollectionAssert.Contains(texts, Strings.Element(element));
                Assert.AreSame(Icon("ui_boss"), Img(card, "Boss/Icon").sprite, $"level {i + 1}: the boss by its icon");
                Assert.AreEqual(Strings.Boss(_c.BossOf(maps[i].Boss).Key), card.transform.Find("Boss/Text").GetComponent<TMP_Text>().text);
            }
            Assert.AreEqual(5, pictures.Count, "a picture each");
        }

        /// T109: a locked card is darkened under a lock and cannot be picked; an open one is clear.
        [Test] public void ALockedLevelCannotBePickedAndSaysSo()
        {
            _levels.Show(Info(Element.Fire, true, Element.Water, true), 2);
            for (int i = 0; i < 5; i++)
            {
                var card = _levels.Card(i);
                Assert.AreEqual(i < 2, card.interactable, $"level {i + 1}");
                Assert.AreEqual(i >= 2, card.transform.Find("Shade").gameObject.activeSelf, $"level {i + 1}: darkened");
                Assert.AreEqual(i >= 2, card.transform.Find("Lock").gameObject.activeSelf, $"level {i + 1}: under a lock");
                Assert.AreSame(Icon("ui_locked"), Img(card, "Lock").sprite);
            }
            _levels.Card(1).onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "level 1" }, _sent);
            Assert.AreSame(_levels.Card(1), UiKit.FocusTarget(null, _levels.Scope), "the page opens on the furthest open level");
        }

        /// T109: strong and weak by icons: an arrow up (strong) or down (weak), then the party's elements that are, or a dash.
        [Test] public void EachLevelSaysWhichOfThePartyIsStrongOrWeakThere()
        {
            _levels.Show(Info(Element.Fire, true, Element.Water, true), 5);
            var maps = new Campaign(_c).Levels;
            for (int i = 0; i < maps.Length; i++)
            {
                var level = Campaign.ElementOf(_c, maps[i]);
                var card = _levels.Card(i);
                foreach (var (row, arrow, test) in new (string, string, System.Func<float, bool>)[] { ("Strong", "ui_arrow_up", m => m > 1f), ("Weak", "ui_arrow_down", m => m < 1f) })
                {
                    var want = new[] { Element.Fire, Element.Water }.Where(p => test(_c.Affinity.Of(p, level))).Select(ElementIcon).Prepend(Icon(arrow)).ToList();
                    CollectionAssert.AreEqual(want, Drawn(card, row), $"level {i + 1}: {row} by icons");
                    var dash = card.transform.Find(row + "/Text").GetComponent<TMP_Text>();
                    Assert.AreEqual(want.Count == 1, dash.gameObject.activeSelf && dash.text == "—", $"level {i + 1}: {row}: a dash for nobody");
                }
            }
        }

        [Test] public void ChangeElementAndLeaveAreThere()
        {
            _levels.Show(Info(Element.Fire, true, Element.Water, true), 1);
            Labeled(_levels.Scope, "levels.change").onClick.Invoke();
            Labeled(_levels.Scope, "lobby.leave").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "change", "leave" }, _sent);
        }

        [Test] public void TheArrowsGoAlongTheOpenLevelsAndDownToTheButtons()
        {
            _levels.Show(Info(Element.Fire, true, Element.Water, true), 3);
            var change = Labeled(_levels.Scope, "levels.change");
            Assert.AreSame(_levels.Card(1), _levels.Card(0).FindSelectableOnRight());
            Assert.IsNull(_levels.Card(2).FindSelectableOnRight(), "the locked ones are not stepped on");
            Assert.AreSame(change, _levels.Card(0).FindSelectableOnDown());
            Assert.AreSame(Labeled(_levels.Scope, "lobby.leave"), change.FindSelectableOnRight());
            Assert.AreSame(_levels.Card(2), change.FindSelectableOnUp(), "up: the furthest open level");
        }
    }
}
