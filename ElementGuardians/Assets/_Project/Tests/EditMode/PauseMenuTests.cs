using System.Collections.Generic;
using System.Linq;
using EG.Client.Ui;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EG.Tests
{
    /// T46 (AC-U4): the pause menu in the kit: Resume, Settings, Main menu, Quit. In a solo game it stops the battle while
    /// it is open; in a game of two it says the game goes on and asks for no pause.
    public class PauseMenuTests
    {
        Transform _root;
        readonly List<string> _sent = new();
        System.Action<UiKit.Cue> _sound;
        PauseMenu _menu;

        [SetUp] public void SetUp()
        {
            _sound = UiKit.Sound;
            UiKit.Sound = _ => { };
            _root = UiKit.Root(null, "Pause", 0);
            _sent.Clear();
            _menu = new PauseMenu(_root, p => _sent.Add("pause " + p), () => _sent.Add("settings"), () => _sent.Add("leave"), () => _sent.Add("quit"));
        }

        [TearDown] public void TearDown()
        {
            UiKit.Sound = _sound;
            Object.DestroyImmediate(_root.gameObject);
        }

        Button Labeled(string key) => _menu.Scope.GetComponentsInChildren<Button>(true).Single(b => b.GetComponent<Widget>().Label.text == Strings.Upper(Strings.T(key)));

        List<string> Texts() => _menu.Scope.GetComponentsInChildren<TMP_Text>().Select(t => t.text).ToList();

        [Test] public void InASoloGameItHoldsTheBattleWhileOpen()
        {
            _menu.Open(true);
            Assert.IsTrue(_menu.IsOpen);
            CollectionAssert.AreEqual(new[] { "pause True" }, _sent);
            CollectionAssert.Contains(Texts(), Strings.Upper(Strings.T("pause.title_solo")));
            CollectionAssert.Contains(Texts(), Strings.T("pause.note_solo"));
            Assert.AreSame(Labeled("pause.resume"), UiKit.FocusTarget(null, _menu.Scope), "it opens on Resume");
            Labeled("pause.resume").GetComponent<Widget>().OnCancel(new BaseEventData(null));   // Esc
            Assert.IsFalse(_menu.IsOpen);
            CollectionAssert.AreEqual(new[] { "pause True", "pause False" }, _sent);
        }

        [Test] public void InAGameOfTwoItSaysTheGameGoesOn()
        {
            _menu.Open(false);
            CollectionAssert.IsEmpty(_sent, "no pause asked for");
            CollectionAssert.Contains(Texts(), Strings.Upper(Strings.T("pause.title")));
            CollectionAssert.Contains(Texts(), Strings.T("pause.note_multi"));
            Labeled("pause.resume").onClick.Invoke();
            Assert.IsFalse(_menu.IsOpen);
            CollectionAssert.IsEmpty(_sent);
        }

        /// T110 (SPEC-v4 §9.2): the title is written the way the logo is, the solo game's and the game of two's.
        [Test] public void ItIsTitledLikeTheLogo()
        {
            List<string> Logo() => _menu.Scope.GetComponentsInChildren<TMP_Text>(true).Where(t => t.fontSharedMaterial == UiKit.Art.Logo).Select(t => t.text).ToList();
            _menu.Open(true);
            CollectionAssert.AreEqual(new[] { Strings.Upper(Strings.T("pause.title_solo")) }, Logo());
            _menu.Close();
            _menu.Open(false);
            CollectionAssert.AreEqual(new[] { Strings.Upper(Strings.T("pause.title")) }, Logo());
        }

        [Test] public void SettingsMainMenuAndQuit()
        {
            _menu.Open(true);
            Labeled("menu.settings").onClick.Invoke();
            Assert.IsTrue(_menu.IsOpen, "the settings open over it");
            Labeled("pause.main").onClick.Invoke();
            Assert.IsFalse(_menu.IsOpen);
            Labeled("pause.quit").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "pause True", "settings", "pause False", "leave", "quit" }, _sent);
        }
    }
}
