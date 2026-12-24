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
    /// T45: the results screen (victory or defeat, time, damage and healing, the XP and gold the level earned, the level it
    /// opened) and the stat screen, both with the kit. The stat screen works as before: StatDraft is unchanged and its own
    /// tests (StatScreenTests) are untouched; here only that its buttons drive it. T110 (SPEC-v4 §9.2): the results in A's
    /// language: the title written the way the logo is, every number by its icon (time, damage, healing, XP, gold, the
    /// level opened), each player by their element's icon.
    public class ResultsScreenTests
    {
        static readonly string[] Levels = { "Rüzgârlı Yayla", "Kadim Orman", "Kum Çölü" };
        Transform _root;
        readonly List<string> _sent = new();
        System.Action<UiKit.Cue> _sound;
        ResultsScreen _results;
        StatsScreen _stats;
        Content _c;

        [SetUp] public void SetUp()
        {
            _sound = UiKit.Sound;
            UiKit.Sound = _ => { };
            _c = EG.Data.ContentRegistry.Load().Build();
            _root = UiKit.Root(null, "Results", 0);
            _sent.Clear();
            _results = new ResultsScreen(_root, Levels, EG.Data.ContentRegistry.Load().ColorOf, () => _sent.Add("rematch"), () => _sent.Add("leave"));
            _stats = new StatsScreen(_root, (stat, n) => _sent.Add($"{stat} {n}"));
        }

        [TearDown] public void TearDown()
        {
            UiKit.Sound = _sound;
            Object.DestroyImmediate(_root.gameObject);
        }

        static ResultInfo Won() => new()
        {
            Outcome = (byte)Outcome.Victory, Ticks = (uint)(65 * SimConstants.TickRate), Match = 3,
            Damage = new[] { 640f, 210f }, Healing = new[] { 0f, 180f }, Xp = new[] { 120, 115 }, Gold = new[] { 45, 40 }, Opened = new byte[] { 2, 2 },
        };

        static LobbyInfo Lobby(bool mine = false, bool mate = false) => new()
        {
            Elements = new[] { (byte)Element.Fire, (byte)Element.Water }, IsConnected = new[] { true, true }, IsReady = new bool[2], WantsRematch = new[] { mine, mate },
        };

        List<string> Texts(Component c) => c.GetComponentsInChildren<TMP_Text>().Select(t => t.text).ToList();

        List<string> Logo() => _results.Scope.GetComponentsInChildren<TMP_Text>(true).Where(t => t.fontSharedMaterial == UiKit.Art.Logo).Select(t => t.text).ToList();

        /// The text beside the icon at `path` (Icon and Text), the icon `icon`; null when the part is hidden.
        string At(string path, string icon)
        {
            var part = _results.Scope.GetComponentsInChildren<Transform>(true).SingleOrDefault(t => Path(t) == path);
            Assert.IsNotNull(part, path);
            for (var t = part; t != _results.Scope.transform; t = t.parent) if (!t.gameObject.activeSelf) return null;   // hidden
            Assert.AreEqual(UiKit.Art.Icon(icon), part.Find("Icon").GetComponent<Image>().sprite, path + ": its icon");
            return part.Find("Text").GetComponent<TMP_Text>().text;
        }

        /// The path of `t` from its nearest named part: "You/Damage" for the damage on this player's row.
        static string Path(Transform t) => t.parent != null && t.parent.name is "Time" or "You" or "Mate" or "Earned" or "Opened" ? t.parent.name + "/" + t.name : t.name;

        [Test] public void AVictorySaysWhatTheLevelEarnedAndOpened()
        {
            _results.Show(Won(), Lobby(), 0, true);
            CollectionAssert.AreEqual(new[] { Strings.Upper(Strings.T("res.victory")) }, Logo(), "the title, written like the logo");
            Assert.AreEqual("1:05", At("Time", "ui_cooldown"));
            Assert.AreEqual("640", At("You/Damage", "weapon_sword"));
            Assert.AreEqual("0", At("You/Healing", "stat_vitality"));
            Assert.AreEqual("210", At("Mate/Damage", "weapon_sword"));
            Assert.AreEqual("180", At("Mate/Healing", "stat_vitality"));
            Assert.AreEqual("+120", At("Earned/Xp", "ui_star"), "this player's own");
            Assert.AreEqual("+45", At("Earned/Gold", "ui_gold"));
            Assert.AreEqual("Kadim Orman", At("Opened", "ui_unlocked"), "biome 2");
        }

        [Test] public void ADefeatOpensNothingAndTheArenaPlaysAgain()
        {
            var r = Won();
            r.Outcome = (byte)Outcome.Defeat; r.Opened = new byte[2]; r.Xp = new int[2]; r.Gold = new int[2];
            _results.Show(r, Lobby(), 1, false);
            CollectionAssert.AreEqual(new[] { Strings.Upper(Strings.T("res.defeat")) }, Logo());
            Assert.IsNull(At("Opened", "ui_unlocked"), "nothing opened");
            Assert.IsNull(At("Earned/Xp", "ui_star"), "nothing earned");
            Assert.AreEqual("210", At("You/Damage", "weapon_sword"), "slot 1 is this player");
            Assert.AreEqual("180", At("You/Healing", "stat_vitality"));
            CollectionAssert.Contains(Texts(_results.Scope), Strings.Upper(Strings.T("res.again")), "the arena: play again");
        }

        /// T110: each row is a player: this one "Sen" by their element's icon, the teammate by element and role (SPEC-v4 §9.1).
        [Test] public void EachPlayerIsShownByTheirElement()
        {
            _results.Show(Won(), Lobby(), 1, true);
            System.Func<Element, Color> colorOf = EG.Data.ContentRegistry.Load().ColorOf;
            Image Icon(string row) => _results.Scope.GetComponentsInChildren<Transform>(true).Single(t => t.name == row).Find("Element").GetComponent<Image>();
            TMP_Text Name(string row) => _results.Scope.GetComponentsInChildren<Transform>(true).Single(t => t.name == row).Find("Name").GetComponent<TMP_Text>();
            Assert.AreEqual(UiKit.Art.Icon("element_water"), Icon("You").sprite, "slot 1 chose Water");
            Assert.AreEqual(colorOf(Element.Water), Icon("You").color);
            Assert.AreEqual(Strings.T("lobby.you"), Name("You").text);
            Assert.AreEqual(UiKit.Art.Icon("element_fire"), Icon("Mate").sprite);
            Assert.AreEqual(Strings.Member(Element.Fire), Name("Mate").text);
        }

        [Test] public void RematchWaitsForTheTeammateAndLeaveLeaves()
        {
            _results.Scope.gameObject.SetActive(true);   // GameUi opens it on the result
            _results.Show(Won(), Lobby(mate: true), 0, true);
            CollectionAssert.Contains(Texts(_results.Scope), Strings.T("res.mate_again"));
            var go = _results.Scope.GetComponentsInChildren<Button>().First(b => b.GetComponent<Widget>().Label.text == Strings.Upper(Strings.T("res.continue")));
            go.onClick.Invoke();
            _results.Show(Won(), Lobby(mine: true, mate: true), 0, true);
            Assert.AreEqual(Strings.Upper(Strings.T("res.waiting")), go.GetComponent<Widget>().Label.text);
            _results.Scope.GetComponentsInChildren<Button>().First(b => b.GetComponent<Widget>().Label.text == Strings.Upper(Strings.T("lobby.leave"))).onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "rematch", "leave" }, _sent);
            Assert.AreSame(go, UiKit.FocusTarget(null, _results.Scope), "the screen opens on going on");
        }

        [Test] public void TheStatScreensButtonsDriveTheDraftAndConfirmSendsIt()
        {
            var v = new CharacterView { Level = 3, StatPoints = 2, Strength = 1 };
            var role = _c.ElementOf(Element.Fire);
            Button B(string name) => _stats.Panel.GetComponentsInChildren<Button>().Single(b => b.name == name);
            _stats.Panel.SetActive(true);   // opened (Tab, or a level gained)
            _stats.Show(v, role, null, _c.Progression, "Tab");
            CollectionAssert.Contains(Texts(_stats.Panel.transform), Strings.Upper(Strings.T("stats.title", 3)));
            B("Plus0").onClick.Invoke(); B("Plus0").onClick.Invoke(); B("Plus0").onClick.Invoke();
            Assert.AreEqual(2, _stats.Draft.Spent, "no more than the points");
            B("Minus0").onClick.Invoke(); B("Plus3").onClick.Invoke();
            _stats.Show(v, role, null, _c.Progression, "Tab");
            CollectionAssert.Contains(Texts(_stats.Panel.transform), Strings.T("stats.points", 0) + "  " + Strings.T("stats.picked", 2));
            B("Confirm").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "Strength 1", "Agility 1" }, _sent);
            Assert.AreEqual(0, _stats.Draft.Spent, "sent: the draft is clear");
        }
    }
}
