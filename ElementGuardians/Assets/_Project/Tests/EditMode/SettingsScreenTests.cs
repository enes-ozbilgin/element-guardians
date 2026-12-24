using System.Collections.Generic;
using System.IO;
using System.Linq;
using EG.Client;
using EG.Client.Ui;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EG.Tests
{
    /// T41: the settings screen. Every control of every tab is reached with the arrows; a display change undoes itself unless
    /// it is kept within ten seconds (DisplayTrial); Esc closes the screen and saves; "back to defaults" keeps who the player
    /// is; a language change asks for the screens to be built again. The engine is never touched here: the screen is given
    /// what applies the settings.
    public class SettingsScreenTests
    {
        string _dir;
        Transform _root;
        GameSettings _prefs;
        SettingsScreen _screen;
        int _applied, _windows, _languages;
        System.Action<UiKit.Cue> _sound;

        [SetUp] public void SetUp()
        {
            _sound = UiKit.Sound;
            UiKit.Sound = _ => { };   // no audio in edit mode
            _dir = Path.Combine(Path.GetTempPath(), "eg-settings-screen-" + System.Guid.NewGuid().ToString("N"));
            _prefs = GameSettings.Load(Path.Combine(_dir, "settings.json"), null);
            _prefs.PlayerName = "Enes_01";
            _prefs.Recent = new[] { "10.0.0.5:7770" };
            _root = UiKit.Root(null, "Settings", 0);
            _applied = _windows = _languages = 0;
            _screen = new SettingsScreen(_root, _prefs, () => _applied++, () => _windows++, () => _languages++,
                new[] { (1920, 1080), (1600, 900), (1280, 720) }, (1920, 1080));
            _screen.Open();
        }

        [TearDown] public void TearDown()
        {
            UiKit.Sound = _sound;
            Object.DestroyImmediate(_root.gameObject);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        Button Labeled(string key) => _screen.Scope.GetComponentsInChildren<Button>()
            .Single(b => b.GetComponent<Widget>().Label != null && b.GetComponent<Widget>().Label.text == Strings.Upper(Strings.T(key)));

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

        [Test] public void EveryControlOfEveryTabIsReachedWithTheArrows()
        {
            foreach (var tab in new[] { "set.display", "set.sound", "set.controls", "set.game" })
            {
                Labeled(tab).onClick.Invoke();
                // Every layout group, parents first: a forced rebuild stops at a box with no layout of its own (the tab area).
                foreach (var g in _screen.Scope.GetComponentsInChildren<LayoutGroup>())
                    LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)g.transform);
                var first = UiKit.FocusTarget(null, _screen.Scope);
                var controls = _screen.Scope.GetComponentsInChildren<Selectable>().Where(s => s.IsInteractable()).ToList();
                var reached = Reachable(first);
                CollectionAssert.IsSubsetOf(controls, reached, $"{tab}: every control is reached from {first.name}");
                Assert.IsTrue(reached.All(s => s.transform.IsChildOf(_screen.Scope.transform)), $"{tab}: the arrows stay on the screen");
            }
        }

        /// Down from a tab goes through its controls in order, then to the buttons below, whatever is behind the screen (the
        /// automatic arrows took the lobby's cards behind it in a game, and skipped the dropdowns on the right). Left and
        /// right on a slider move the slider.
        [Test] public void DownFromATabGoesThroughItsControlsInOrder()
        {
            var behind = UiKit.Button(_root, "behind", null);   // something of the page under the settings, right below the tabs
            behind.transform.SetAsFirstSibling();
            Labeled("set.sound").onClick.Invoke();
            var tab = Labeled("set.sound");
            var sliders = _screen.Scope.GetComponentsInChildren<Slider>();
            var mute = _screen.Scope.GetComponentsInChildren<Toggle>().Single(t => t.gameObject.activeInHierarchy);
            Assert.AreSame(sliders[0], tab.FindSelectableOnDown());
            Assert.AreSame(sliders[1], sliders[0].FindSelectableOnDown());
            Assert.AreSame(sliders[0], sliders[1].FindSelectableOnUp());
            Assert.AreSame(tab, sliders[0].FindSelectableOnUp());
            Assert.AreSame(mute, sliders[2].FindSelectableOnDown());
            Assert.AreSame(Labeled("set.defaults"), mute.FindSelectableOnDown());
            Assert.AreSame(mute, Labeled("set.close").FindSelectableOnUp(), "back up into the tab shown");
            Assert.IsNull(sliders[0].FindSelectableOnLeft(), "left and right are the slider's own");
            Assert.AreSame(Labeled("set.controls"), tab.FindSelectableOnRight());
            Labeled("set.controls").onClick.Invoke();
            Assert.AreEqual("Key Up", Labeled("set.controls").FindSelectableOnDown().name, "T42: the Controls tab's first key");
        }

        [Test] public void ADisplayChangeIsUndoneUnlessKeptWithinTenSeconds()
        {
            var trial = new DisplayTrial((0, 0, false), 100f);
            Assert.AreEqual(10, trial.Left(100f));
            Assert.AreEqual(2, trial.Left(108.5f), "whole seconds, rounded up");
            Assert.AreEqual(1, trial.Left(109.5f));
            Assert.IsFalse(trial.Expired(109.9f));
            Assert.IsTrue(trial.Expired(110f));

            var s = new GameSettings { Width = 1280, Height = 720, Windowed = true };
            trial.Undo(s);
            Assert.AreEqual((0, 0, false), (s.Width, s.Height, s.Windowed), "back to what it was");
        }

        [Test] public void TheWindowModeAsksAndGoesBackOnItsOwn()
        {
            Labeled("set.display").onClick.Invoke();
            var mode = _screen.Scope.GetComponentsInChildren<TMP_Dropdown>()[1];
            mode.value = 1;   // windowed
            Assert.IsTrue(_prefs.Windowed);
            Assert.AreEqual(1, _windows, "applied at once");
            var dialog = _root.Find("Confirm");
            Assert.IsTrue(dialog.gameObject.activeSelf, "and asked about");
            _screen.Update(Time.unscaledTime + 5f);
            Assert.IsTrue(_prefs.Windowed, "still waiting");
            _screen.Update(Time.unscaledTime + 10.5f);
            Assert.IsFalse(_prefs.Windowed, "nobody said yes: undone");
            Assert.AreEqual(2, _windows);
            Assert.IsFalse(dialog.gameObject.activeSelf);
            Assert.AreEqual(0, mode.value, "the list shows it too");

            mode.value = 1;
            dialog.GetComponent<Scope>().GetComponentsInChildren<Button>().Single(b => b != dialog.GetComponent<Scope>().First).onClick.Invoke();   // yes
            _screen.Update(Time.unscaledTime + 30f);
            Assert.IsTrue(_prefs.Windowed, "kept");
        }

        [Test] public void TheSizesOfferedAreTheDesktopsFirstAndNoneTooBigOrTooSmall()
        {
            var sizes = SettingsScreen.Sizes(new[] { (2560, 1440), (1920, 1080), (1920, 1080), (1280, 720), (1024, 768), (800, 600) }, (1920, 1080), (0, 0));
            CollectionAssert.AreEqual(new[] { (0, 0), (1280, 720), (1024, 768) }, sizes, "the desktop (0: its own size), then the smaller ones down to 1024 x 720, once each");
            CollectionAssert.Contains(SettingsScreen.Sizes(new[] { (1920, 1080) }, (1920, 1080), (1600, 900)), (1600, 900), "the one chosen is always there");
        }

        [Test] public void AChangeAppliesAtOnceAndEscClosesAndSaves()
        {
            Labeled("set.sound").onClick.Invoke();
            _screen.Scope.GetComponentsInChildren<Slider>()[0].value = 0.3f;
            Assert.AreEqual(0.3f, _prefs.Master, 1e-4f);
            Assert.Greater(_applied, 0);
            Labeled("set.close").GetComponent<Widget>().OnCancel(new BaseEventData(null));
            Assert.IsFalse(_screen.IsOpen);
            Assert.AreEqual(0.3f, GameSettings.Load(_prefs.SavedAt, null).Master, 1e-4f, "saved as it closed");
        }

        [Test] public void BackToDefaultsKeepsWhoThePlayerIs()
        {
            _prefs.Quality = GameSettings.Level.Low;
            _prefs.ScreenShake = false;
            _prefs.Master = 0.1f;
            Labeled("set.defaults").onClick.Invoke();
            var d = new GameSettings();
            Assert.AreEqual((d.Quality, d.ScreenShake, d.Master), (_prefs.Quality, _prefs.ScreenShake, _prefs.Master));
            Assert.AreEqual("Enes_01", _prefs.PlayerName);
            CollectionAssert.AreEqual(new[] { "10.0.0.5:7770" }, _prefs.Recent);
            Assert.Greater(_applied, 0);
        }

        [Test] public void TheLanguageAsksForTheScreensAgain()
        {
            Labeled("set.game").onClick.Invoke();
            _screen.Scope.GetComponentsInChildren<TMP_Dropdown>()[0].value = 1;
            Assert.AreEqual("en", _prefs.Lang);
            Assert.AreEqual(1, _languages);
        }

        /// After a language change the screen is built again and opens on its Game tab: the focus is there, not on Display.
        [Test] public void ItOpensWithTheFocusOnTheTabShown()
        {
            _screen.Open(3);
            Assert.AreSame(Labeled("set.game"), UiKit.FocusTarget(null, _screen.Scope));
        }

        /// T42: every action on the Controls tab with the key it is on; a press on it waits for a key and binds that one;
        /// Esc gives up the wait; two actions on one key are said in red.
        [Test] public void AKeyIsBoundOnTheControlsTab()
        {
            Labeled("set.controls").onClick.Invoke();
            var texts = _screen.Scope.GetComponentsInChildren<TMP_Text>().Select(t => t.text).ToList();
            foreach (Controls.Act act in System.Enum.GetValues(typeof(Controls.Act)))
                CollectionAssert.Contains(texts, Strings.T("act." + act.ToString().ToLowerInvariant()));
            Button Key(string name) => _screen.Scope.GetComponentsInChildren<Button>().Single(b => b.name == "Key " + name);
            Assert.AreEqual(Strings.Upper(Strings.T("key.space")), Key("Dash").GetComponent<Widget>().Label.text);

            Key("Dash").onClick.Invoke();
            Assert.AreEqual(Strings.Upper(Strings.T("set.press_key")), Key("Dash").GetComponent<Widget>().Label.text, "waiting");
            _screen.Press(UnityEngine.InputSystem.Key.Q);
            Assert.AreEqual(UnityEngine.InputSystem.Key.Q, _prefs.Controls[Controls.Act.Dash]);
            Assert.AreEqual("Q", Key("Dash").GetComponent<Widget>().Label.text);
            var warning = _screen.Scope.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Conflicts");
            Assert.AreEqual("", warning.text);

            Key("Dash").onClick.Invoke();
            _screen.Press(UnityEngine.InputSystem.Key.Escape);
            Assert.AreEqual(UnityEngine.InputSystem.Key.Q, _prefs.Controls[Controls.Act.Dash], "Esc: no change");
            Assert.AreEqual("Q", Key("Dash").GetComponent<Widget>().Label.text);

            Key("Dash").onClick.Invoke();
            _screen.Press(UnityEngine.InputSystem.Key.R);
            StringAssert.Contains(Strings.T("act.dash"), warning.text);
            StringAssert.Contains(Strings.T("act.spellr"), warning.text);

            Labeled("set.defaults").onClick.Invoke();
            Assert.AreEqual(UnityEngine.InputSystem.Key.Space, _prefs.Controls[Controls.Act.Dash], "back to defaults: the keys too");
            Assert.AreEqual("", warning.text);
        }
    }
}
