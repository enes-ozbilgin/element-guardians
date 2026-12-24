using System.IO;
using System.Linq;
using EG.Client.Ui;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EG.Tests
{
    /// T47 (SPEC-v3 §7.2): the credits screen shows the team, the advisor, the third-party content and every licence text
    /// in full, as written; its headings are in the language chosen. The arrow keys scroll it to its end; Esc closes it.
    public class CreditsScreenTests
    {
        Transform _root;
        System.Action<UiKit.Cue> _sound;

        [SetUp] public void SetUp()
        {
            _sound = UiKit.Sound;
            UiKit.Sound = _ => { };
            _root = UiKit.Root(null, "Credits", 0);
        }

        [TearDown] public void TearDown()
        {
            UiKit.Sound = _sound;
            Strings.Current = Strings.Lang.Tr;
            Object.DestroyImmediate(_root.gameObject);
        }

        static TMP_Text[] Texts(CreditsScreen screen) => screen.Scope.GetComponentsInChildren<TMP_Text>();

        [Test] public void ItShowsEveryLineAndEveryLicenceTextAsWritten()
        {
            var credits = Credits.Load();
            var screen = new CreditsScreen(_root, credits);
            screen.Open();
            var texts = Texts(screen);
            foreach (var s in credits.Sections)
                CollectionAssert.Contains(texts.Select(t => t.text).ToList(), string.Join("\n", s.Lines), s.Key);
            foreach (var f in Directory.GetFiles("Assets", "*OFL*.txt", SearchOption.AllDirectories).Append("Assets/_Project/Art/Ui/Icons/Kenney-License.txt"))
            {
                var shown = texts.SingleOrDefault(t => t.text == File.ReadAllText(f).Replace("\r\n", "\n").TrimEnd());
                Assert.IsNotNull(shown, f);
                Assert.IsFalse(shown.richText, "as written: no tags read in it");
            }
        }

        [TestCase(Strings.Lang.Tr, "EKİP", "LİSANS METİNLERİ")]
        [TestCase(Strings.Lang.En, "TEAM", "LICENCE TEXTS")]
        public void ItsHeadingsAreInTheLanguageChosen(Strings.Lang lang, string team, string licences)
        {
            Strings.Current = lang;   // a new language builds every screen again (GameUi.Rebuild)
            var screen = new CreditsScreen(_root, Credits.Load());
            var texts = Texts(screen).Select(t => t.text).ToList();
            CollectionAssert.Contains(texts, team);
            CollectionAssert.Contains(texts, licences);
            CollectionAssert.Contains(texts, Strings.Upper(Strings.T("menu.credits")));
        }

        [Test] public void TheArrowsScrollItToItsEndAndEscClosesIt()
        {
            var screen = new CreditsScreen(_root, Credits.Load());
            screen.Open();
            var back = UiKit.FocusTarget(null, screen.Scope);
            Assert.AreEqual(Strings.Upper(Strings.T("menu.back")), back.GetComponent<Widget>().Label.text, "it opens on Back, its one control");
            var view = screen.Scope.GetComponentInChildren<ScrollRect>();
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)screen.Scope.transform.GetChild(0));   // the panel
            LayoutRebuilder.ForceRebuildLayoutImmediate(view.content);   // a layout root of its own, under the mask
            float end = view.content.rect.height - view.viewport.rect.height;
            Assert.Greater(end, 2000f, "the licence texts run far below the view");

            var keys = back.GetComponent<ScrollKeys>();   // uGUI sends the arrows to the focused control
            void Press(MoveDirection d) => keys.OnMove(new AxisEventData(null) { moveDir = d });
            Press(MoveDirection.Down);
            Assert.AreEqual(ScrollKeys.Step, view.content.anchoredPosition.y, 0.01f);
            for (int i = 0; i < 1000; i++) Press(MoveDirection.Down);
            Assert.AreEqual(end, view.content.anchoredPosition.y, 0.01f, "down to the end, and no further");
            Press(MoveDirection.Up);
            Assert.AreEqual(end - ScrollKeys.Step, view.content.anchoredPosition.y, 0.01f);

            back.GetComponent<Widget>().OnCancel(new BaseEventData(null));   // Esc
            Assert.IsFalse(screen.IsOpen);
            screen.Open();
            Assert.AreEqual(0f, view.content.anchoredPosition.y, "it opens at the top again");
        }
    }
}
