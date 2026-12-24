using System.Collections.Generic;
using System.IO;
using System.Linq;
using EG.Client;
using EG.Client.Ui;
using EG.Core;
using EG.Net;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Page = EG.Client.MenuFlow.Page;
using Mode = EG.Client.MenuFlow.Mode;

namespace EG.Tests
{
    /// T39 (AC-U1): the menu pages built with the kit. Every control of every page is reached with the arrow keys from
    /// the one a page opens on; Esc steps back; a new game is asked for in the dialog; the player's name is one on both
    /// pages that start a game; the main menu shows the version; the camera drifts slowly over the arena behind it.
    public class MenuScreensTests
    {
        readonly List<string> _asked = new();
        string _dataRoot;
        Transform _root;
        MenuFlow _flow;
        System.Action<UiKit.Cue> _sound;

        [SetUp] public void SetUp()
        {
            _sound = UiKit.Sound;
            UiKit.Sound = _ => { };   // no audio in edit mode
            _asked.Clear();
            _dataRoot = Path.Combine(Path.GetTempPath(), "eg-menu-tests-" + System.Guid.NewGuid().ToString("N"));
            _root = UiKit.Root(null, "Menus", 0);
            _flow = new MenuFlow(solo => _asked.Add(solo ? "server solo" : "server host"), address => _asked.Add("connect " + address),
                () => _asked.Add("leave"), () => _asked.Add("stop"));
        }

        [TearDown] public void TearDown()
        {
            UiKit.Sound = _sound;
            Object.DestroyImmediate(_root.gameObject);
            if (Directory.Exists(_dataRoot)) Directory.Delete(_dataRoot, true);
        }

        MenuScreens Menus(params string[] recent) =>
            new(_root, _flow, new GameSettings { PlayerName = "Enes_01", Recent = recent }, new SaveStore(_dataRoot), null, 5, () => _asked.Add("settings"),
                () => _asked.Add("credits"));

        static Button Labeled(Component page, string key) =>
            page.GetComponentsInChildren<Button>().Single(b => b.GetComponent<Widget>().Label.text == Strings.Upper(Strings.T(key)));

        static HashSet<Selectable> Reachable(Selectable from)
        {
            var seen = new HashSet<Selectable> { from };
            var todo = new Queue<Selectable>(seen);
            while (todo.Count > 0)
            {
                var s = todo.Dequeue();
                foreach (var next in new[] { s.FindSelectableOnUp(), s.FindSelectableOnDown(), s.FindSelectableOnLeft(), s.FindSelectableOnRight() })
                    if (next != null && seen.Add(next)) todo.Enqueue(next);
            }
            return seen;
        }

        /// With a save the pages have their "new game" buttons too.
        [TestCase(false)] [TestCase(true)] public void EveryControlOfEveryPageIsReachedWithTheArrows(bool saved)
        {
            if (saved) new SaveStore(_dataRoot).Save("Enes_01", CharacterState.Fresh(TestContent.Build()), null);
            var menus = Menus("10.0.0.5:7770", "10.0.0.9:7771");
            menus.Update(false);   // reads the save
            var hostNew = menus.Pages[(int)Page.Multi].GetComponentsInChildren<Button>(true)
                .Single(b => b.GetComponent<Widget>().Label.text == Strings.Upper(Strings.T("menu.host_new")));
            Assert.AreEqual(saved, hostNew.gameObject.activeSelf, "a save shows the new game buttons");
            foreach (var page in new[] { Page.Main, Page.Solo, Page.Multi })
            {
                for (int i = 0; i < menus.Pages.Length; i++) menus.Pages[i].gameObject.SetActive(i == (int)page);
                var scope = menus.Pages[(int)page];
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)scope.transform.GetChild(0));   // the page's panel (the canvas has no layout of its own)
                var first = UiKit.FocusTarget(null, scope);
                Assert.IsNotNull(first, $"{page} opens on a control");
                var controls = scope.GetComponentsInChildren<Selectable>().Where(s => s.IsInteractable()).ToList();
                var reached = Reachable(first);
                CollectionAssert.IsSubsetOf(controls, reached, $"{page}: every control is reached from {first.name}");
                Assert.IsTrue(reached.All(s => s.transform.IsChildOf(scope.transform)), $"{page}: the arrows stay on the page");
            }
        }

        /// Joining with the keys: right from the host button is the connect button (the two start buttons share a row, so the
        /// arrows do not wander to Back), and the address is right above it.
        [Test] public void OnTheMultiplayerPageRightGoesToConnectAndUpToTheAddress()
        {
            var menus = Menus();
            var multi = menus.Pages[(int)Page.Multi];
            foreach (var p in menus.Pages) p.gameObject.SetActive(p == multi);
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)multi.transform.GetChild(0));
            var host = Labeled(multi, "menu.host");
            var connect = Labeled(multi, "menu.connect");
            var address = multi.GetComponentsInChildren<TMP_InputField>()[1];
            Assert.AreSame(connect, host.FindSelectableOnRight(), "the two start buttons side by side");
            Assert.AreSame(host, connect.FindSelectableOnLeft());
            Assert.AreSame(address, connect.FindSelectableOnUp(), "the address right above its button");
        }

        [Test] public void ThePagesThatStartAGameOpenOnTheirStartButton()
        {
            var menus = Menus();
            Assert.AreSame(Labeled(menus.Pages[(int)Page.Main], "menu.solo"), UiKit.FocusTarget(null, menus.Pages[(int)Page.Main]));
            Assert.AreSame(Labeled(menus.Pages[(int)Page.Solo], "menu.start"), UiKit.FocusTarget(null, menus.Pages[(int)Page.Solo]), "Enter starts at once");
            Assert.AreSame(Labeled(menus.Pages[(int)Page.Multi], "menu.host"), UiKit.FocusTarget(null, menus.Pages[(int)Page.Multi]));
        }

        [Test] public void EscOnAPageStepsBack()
        {
            var menus = Menus();
            _flow.Go(Page.Solo);
            menus.Update(false);
            Labeled(menus.Pages[(int)Page.Solo], "menu.back").GetComponent<Widget>().OnCancel(new BaseEventData(null));
            Assert.AreEqual(Page.Main, _flow.Current);
        }

        [Test] public void ANewGameIsAskedForInTheDialog()
        {
            var store = new SaveStore(_dataRoot);
            var ch = CharacterState.Fresh(TestContent.Build());
            ch.Level = 4;
            store.Save("Enes_01", ch, null);
            var menus = Menus();
            _flow.Go(Page.Solo);
            menus.Update(false);
            var solo = menus.Pages[(int)Page.Solo];
            Assert.AreEqual(Strings.Upper(Strings.T("menu.continue")), Labeled(solo, "menu.continue").GetComponent<Widget>().Label.text, "a save: continue it");

            Labeled(solo, "menu.new_game").onClick.Invoke();
            var dialog = _root.Find("Confirm").GetComponent<Scope>();
            Assert.IsTrue(dialog.gameObject.activeSelf, "asked first");
            dialog.First.GetComponent<Button>().onClick.Invoke();   // the safe answer
            Assert.IsNotNull(store.Summary("Enes_01"), "no: the save stays");
            CollectionAssert.IsEmpty(_asked);

            Labeled(solo, "menu.new_game").onClick.Invoke();
            dialog.GetComponentsInChildren<Button>().Single(b => b != dialog.First).onClick.Invoke();
            Assert.IsNull(store.Summary("Enes_01"), "yes: the save is set aside");
            Assert.IsTrue(File.Exists(store.PathFor("Enes_01") + ".bak"));
            Assert.AreEqual(Mode.Solo, _flow.Playing);
            CollectionAssert.AreEqual(new[] { "server solo" }, _asked);
        }

        [Test] public void ThePlayersNameIsOneOnBothPages()
        {
            var menus = Menus();
            var solo = menus.Pages[(int)Page.Solo].GetComponentInChildren<TMP_InputField>(true);
            var multi = menus.Pages[(int)Page.Multi].GetComponentsInChildren<TMP_InputField>(true)[0];
            Assert.AreEqual("Enes_01", solo.text);
            Assert.AreEqual("Enes_01", multi.text);
            solo.text = "Ayse_7";
            Assert.AreEqual("Ayse_7", multi.text);
            multi.text = "Kaya_3";
            Assert.AreEqual("Kaya_3", solo.text);
            Assert.AreEqual(0, menus.Pages[(int)Page.Main].GetComponentsInChildren<TMP_InputField>(true).Length, "the main menu is buttons only");
        }

        [Test] public void TheMainMenuOpensTheSettings()   // T41
        {
            var menus = Menus();
            Labeled(menus.Pages[(int)Page.Main], "menu.settings").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "settings" }, _asked);
        }

        /// T47 (SPEC-v3 §3.2): single player, multiplayer, settings, credits, quit.
        [Test] public void TheMainMenuOpensTheCredits()
        {
            var menus = Menus();
            var labels = menus.Pages[(int)Page.Main].GetComponentsInChildren<Button>().Select(b => b.GetComponent<Widget>().Label.text);
            CollectionAssert.AreEqual(new[] { "menu.solo", "menu.multi", "menu.settings", "menu.credits", "menu.quit" }.Select(k => Strings.Upper(Strings.T(k))), labels);
            Labeled(menus.Pages[(int)Page.Main], "menu.credits").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "credits" }, _asked);
        }

        [Test] public void TheMainMenuShowsTheVersion()
        {
            var menus = Menus();
            var texts = menus.Pages[(int)Page.Main].GetComponentsInChildren<TMP_Text>(true).Select(t => t.text);
            CollectionAssert.Contains(texts, Strings.T("menu.version", GameArgs.Version));
        }

        /// A box standing for a 1920x1080 screen, in canvas units.
        RectTransform Screen()
        {
            var screen = (RectTransform)new GameObject("Screen", typeof(RectTransform)).transform;
            screen.SetParent(_root, false);
            screen.sizeDelta = new Vector2(1920f, 1080f);
            return screen;
        }

        /// Every layout under `root` worked out, as the canvas does before a frame is drawn.
        static void Layout(RectTransform root)
        {
            for (int pass = 0; pass < 4; pass++)
                foreach (var rt in root.GetComponentsInChildren<RectTransform>().Where(r => r.GetComponent<ILayoutController>() != null).Reverse())
                    LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
        }

        /// Where `c` is on the 1920x1080 `screen`, from its lower left corner.
        static Rect On(RectTransform screen, Component c)
        {
            var corners = new Vector3[4];
            ((RectTransform)c.transform).GetWorldCorners(corners);
            Vector2 min = screen.InverseTransformPoint(corners[0]), max = screen.InverseTransformPoint(corners[2]);
            return Rect.MinMaxRect(min.x + 960f, min.y + 540f, max.x + 960f, max.y + 540f);
        }

        /// T90 (SPEC-v4 §9.2), T107: the direction chosen (A, "carved stone"; AC-U14, 2026-12-11) is the main menu. Its title
        /// is a logo (the serif in gold, bigger than a heading, a soft shadow under it, the stone rune rule under it) over a
        /// list at the screen's left edge, top-down, in a stone panel, the live scene free beside it; the version stays small
        /// in the corner. The list holds the five buttons in their order, opens on the first and is walked with the arrows.
        [Test] public void TheMainMenuIsALogoOverAListAtTheEdge()
        {
            var screen = Screen();
            var menus = new MenuScreens(screen, _flow, new GameSettings(), new SaveStore(_dataRoot), null, 5);
            var main = menus.Pages[(int)Page.Main];
            foreach (var p in menus.Pages) p.gameObject.SetActive(p == main);
            Layout(screen);
            Rect On(Component c) => MenuScreensTests.On(screen, c);

            var buttons = main.GetComponentsInChildren<Button>().ToList();
            CollectionAssert.AreEqual(new[] { "menu.solo", "menu.multi", "menu.settings", "menu.credits", "menu.quit" }.Select(k => Strings.Upper(Strings.T(k))),
                buttons.Select(b => b.GetComponent<Widget>().Label.text));
            Assert.AreSame(buttons[0], UiKit.FocusTarget(null, main), "it opens on the first");
            CollectionAssert.IsSubsetOf(buttons, Reachable(buttons[0]), "the arrows walk the list");
            for (int i = 0; i < buttons.Count; i++)
            {
                Assert.Less(On(buttons[i]).xMax, 960f, $"{buttons[i].name} {i}: at the left edge, the scene free beside it");
                if (i > 0) Assert.Less(On(buttons[i]).y, On(buttons[i - 1]).y, "top-down");
            }

            var logo = main.GetComponentsInChildren<TMP_Text>().Where(t => t.fontSharedMaterial == UiKit.Art.Logo).ToList();
            CollectionAssert.AreEqual(Strings.Upper(Strings.T("menu.title")).Split('\n'), logo.Select(t => t.text), "the title, a logo");
            Assert.IsTrue(logo.All(t => t.font == UiKit.Art.Heading && t.enableVertexGradient && t.colorGradient.bottomLeft == UiKit.Gold), "the serif in gold");
            Assert.Greater(logo.Max(t => t.fontSize), 60f, "bigger than the heading it was");
            var rule = main.GetComponentsInChildren<Image>().Single(i => i.sprite == UiKit.Art.Part("rule_stone"));
            Assert.Less(On(rule).yMax, logo.Min(t => On(t).yMin) + 2f, "the rune rule under it");
            Assert.Greater(On(rule).yMin, On(buttons[0]).yMax, "over the list");
            Assert.IsTrue(main.GetComponentsInChildren<Image>().Any(i => i.sprite == UiKit.Art.Panel), "in a stone panel");

            var version = main.GetComponentsInChildren<TMP_Text>().Single(t => t.text == Strings.T("menu.version", GameArgs.Version));
            Assert.LessOrEqual(version.fontSize, UiKit.SmallSize);
            Assert.Greater(On(version).xMin, 1920f * 0.6f, "in the lower right corner");
            Assert.Less(On(version).yMax, 1080f * 0.15f);
        }

        /// T107 (SPEC-v4 §9.2): single player, multiplayer, the settings and the credits speak the main menu's language. Each
        /// stands where the main menu's list does, its panel's left side on the list's, the live scene free to its right; its
        /// title is written the way the logo is (the serif in gold, lit from above, a soft shadow under it) over the logo's
        /// stone rune rule, and every control of the page is under the rule.
        [Test] public void EveryMenuPageStandsAtTheEdgeUnderATitleWrittenLikeTheLogo()
        {
            var screen = Screen();
            var menus = new MenuScreens(screen, _flow, new GameSettings(), new SaveStore(_dataRoot), null, 5);
            var settings = new SettingsScreen(screen, new GameSettings(), () => { }, () => { }, () => { }, new[] { (1920, 1080) }, (1920, 1080));
            var credits = new CreditsScreen(screen, Credits.Load());
            settings.Open();
            credits.Open();
            Rect PanelOf(Scope page)
            {
                foreach (var s in screen.GetComponentsInChildren<Scope>(true)) s.gameObject.SetActive(s == page);
                Layout(screen);
                return On(screen, page.transform.Cast<Transform>().Select(t => t.GetComponent<Image>()).Single(i => i != null && i.sprite == UiKit.Art.Panel));
            }

            float edge = PanelOf(menus.Pages[(int)Page.Main]).xMin;
            Assert.That(edge, Is.InRange(40f, 200f), "the main menu's list at the left edge");
            foreach (var (key, page) in new[] { ("menu.solo", menus.Pages[(int)Page.Solo]), ("menu.multi", menus.Pages[(int)Page.Multi]),
                                                ("menu.settings", settings.Scope), ("menu.credits", credits.Scope) })
            {
                var panel = PanelOf(page);
                Assert.AreEqual(edge, panel.xMin, 0.5f, $"{key}: where the main menu's list stands");
                Assert.Less(panel.xMax, 1920f - 480f, $"{key}: the scene free to its right");
                var title = page.GetComponentsInChildren<TMP_Text>().Where(t => t.fontSharedMaterial == UiKit.Art.Logo).ToList();
                CollectionAssert.AreEqual(new[] { Strings.Upper(Strings.T(key)) }, title.Select(t => t.text), $"{key}: its title, written like the logo");
                Assert.IsTrue(title[0].font == UiKit.Art.Heading && title[0].enableVertexGradient && title[0].colorGradient.bottomLeft == UiKit.Gold, $"{key}: the serif in gold");
                var rule = page.GetComponentsInChildren<Image>().Single(i => i.sprite == UiKit.Art.Part("rule_stone"));
                Assert.Less(On(screen, rule).yMax, On(screen, title[0]).yMin + 2f, $"{key}: the rune rule under it");
                foreach (var control in page.GetComponentsInChildren<Selectable>())
                    Assert.Less(On(screen, control).yMax, On(screen, rule).yMin, $"{key}: {control.name} under the rule");
            }
        }

        /// T107 (AC-U14): the direction chosen is the only look. Nothing is left to choose another with: no directions in the
        /// kit, and T90's development flag is gone from the game's code and from the tools.
        [Test] public void TheLookIsNoLongerChosenWithAFlag()
        {
            Assert.IsNull(typeof(UiKit).GetNestedType("Direction"), "no directions to choose from");
            Assert.IsNull(typeof(UiKit).GetField("Dir"), "no switch");
            string flag = "-ui-" + "dir";   // not written whole: this file is scanned too
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var found = Directory.GetFiles(Path.Combine(Application.dataPath, "_Project"), "*.cs", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(Path.Combine(project, "Tools"), "*.py", SearchOption.AllDirectories))
                .Where(f => File.ReadAllText(f).Contains(flag)).Select(f => f.Substring(project.Length + 1)).ToList();
            CollectionAssert.IsEmpty(found, "the flag is gone");
        }

        /// The menu's camera drifts over the arena: slowly, and never so far that the arena leaves the view.
        [Test] public void TheMenuCameraDriftsSlowlyOverTheArena()
        {
            float most = 0f, fastest = 0f;
            for (float t = 0f; t < 120f; t += 0.1f)
            {
                most = Mathf.Max(most, CameraRig.Drift(t).magnitude);
                fastest = Mathf.Max(fastest, (CameraRig.Drift(t + 0.1f) - CameraRig.Drift(t)).magnitude / 0.1f);
            }
            Assert.Greater(most, 1f, "it moves");
            Assert.LessOrEqual(most, 3.5f, "the arena stays in view");
            Assert.LessOrEqual(fastest, 0.5f, "m/s: slow");
        }
    }
}
