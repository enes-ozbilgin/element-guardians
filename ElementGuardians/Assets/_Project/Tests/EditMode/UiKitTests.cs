using System;
using System.Collections.Generic;
using System.Linq;
using EG.Client.Ui;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EG.Tests
{
    /// T38 (SPEC-v3 §7.1): the UI kit's keyboard focus. It is never lost: a screen opens on its first usable control; when
    /// the focused control is disabled, hidden or clicked away from, the focus goes back to the control that had it, else to
    /// the first. A dialog takes it to its safe answer, keeps the arrows inside, and gives it back when Esc closes it. The
    /// arrows step over what cannot be used; hovering a control focuses it, except a text field (Enter starts typing there).
    public class UiKitTests
    {
        readonly List<GameObject> _made = new();
        readonly List<UiKit.Cue> _cues = new();
        Action<UiKit.Cue> _sound;

        [SetUp] public void CountCues() { _sound = UiKit.Sound; UiKit.Sound = _cues.Add; }   // no audio in edit mode: the hook is counted

        [TearDown] public void Clean()
        {
            UiKit.Sound = _sound;
            foreach (var go in _made) if (go != null) Object.DestroyImmediate(go);
            _made.Clear(); _cues.Clear();
        }

        Transform Root() { var r = UiKit.Root(null, "Test", 0); _made.Add(r.gameObject); return r; }

        [Test] public void AScreenOpensOnItsFirstUsableControl()
        {
            var page = UiKit.Page(Root(), "Page", null);
            var a = UiKit.Button(page.transform, "a", null);
            var b = UiKit.Button(page.transform, "b", null);
            Assert.AreSame(a, UiKit.FocusTarget(null, page));
            a.interactable = false;
            Assert.AreSame(b, UiKit.FocusTarget(null, page), "a disabled control is passed over");
            a.interactable = true; page.First = b;
            Assert.AreSame(b, UiKit.FocusTarget(null, page), "the control the screen names first");
        }

        [Test] public void LostFocusGoesBackToTheControlThatHadIt()
        {
            var page = UiKit.Page(Root(), "Page", null);
            var a = UiKit.Button(page.transform, "a", null);
            var b = UiKit.Button(page.transform, "b", null);
            Assert.IsNull(UiKit.FocusTarget(b.gameObject, page), "a usable control keeps the focus");
            Assert.AreSame(b, UiKit.FocusTarget(null, page), "a click on nothing: back to b");
            b.interactable = false;
            Assert.AreSame(a, UiKit.FocusTarget(null, page), "b disabled: the first usable control");
            b.interactable = true;
            UiKit.FocusTarget(b.gameObject, page);
            b.gameObject.SetActive(false);
            Assert.AreSame(a, UiKit.FocusTarget(b.gameObject, page), "b hidden: the first usable control");
        }

        [Test] public void ADialogHoldsTheFocusAndGivesItBack()
        {
            var root = Root();
            var page = UiKit.Page(root, "Page", null);
            UiKit.Button(page.transform, "a", null);
            var b = UiKit.Button(page.transform, "b", null);
            UiKit.FocusTarget(b.gameObject, page);
            bool? answer = null;
            var dialog = UiKit.Confirm(root, "title", "text", "yes", "no", r => answer = r);
            var no = dialog.First;
            Assert.AreEqual(Strings.Upper("no"), no.GetComponentInChildren<TMP_Text>().text, "the safe answer comes first");
            Assert.AreSame(no, UiKit.FocusTarget(b.gameObject, dialog), "the focus moves into the dialog");
            foreach (var s in dialog.GetComponentsInChildren<Selectable>())
                foreach (var next in new[] { s.FindSelectableOnUp(), s.FindSelectableOnDown(), s.FindSelectableOnLeft(), s.FindSelectableOnRight() })
                    Assert.IsTrue(next == null || next.transform.IsChildOf(dialog.transform), $"the arrows stay in the dialog ({s.name} -> {next})");

            no.GetComponent<Widget>().OnCancel(new BaseEventData(null));   // Esc
            Assert.AreEqual(false, answer);
            Assert.IsFalse(dialog.gameObject.activeSelf);
            Assert.AreSame(b, UiKit.FocusTarget(no.gameObject, page), "back on the page, where it was");
            CollectionAssert.Contains(_cues, UiKit.Cue.Back);

            var again = UiKit.Confirm(root, "title", "text", "yes", "no", r => answer = r);
            Assert.AreSame(dialog, again, "one dialog per canvas, used again");
            again.GetComponentsInChildren<Button>().Single(x => x != again.First).onClick.Invoke();
            Assert.AreEqual(true, answer);
            Assert.IsFalse(again.gameObject.activeSelf);
            CollectionAssert.Contains(_cues, UiKit.Cue.Press);
        }

        [Test] public void TheArrowsStepOverWhatCannotBeUsed()
        {
            var page = UiKit.Page(Root(), "Page", null);
            var column = UiKit.Column(page.transform);
            var a = UiKit.Button(column, "a", null);
            var b = UiKit.Button(column, "b", null);
            var c = UiKit.Button(column, "c", null);
            LayoutRebuilder.ForceRebuildLayoutImmediate(column);
            Assert.AreSame(b, a.FindSelectableOnDown());
            b.interactable = false;
            Assert.AreSame(c, a.FindSelectableOnDown(), "b disabled: down from a is c");
            Assert.AreSame(a, c.FindSelectableOnUp());
            c.gameObject.SetActive(false);
            Assert.IsNull(a.FindSelectableOnDown(), "nothing usable below a");
        }

        [Test] public void HoveringFocusesAControlButNotATextField()
        {
            var page = UiKit.Page(Root(), "Page", null);
            var b = UiKit.Button(page.transform, "b", null);
            var off = UiKit.Button(page.transform, "off", null);
            off.interactable = false;
            var field = UiKit.Input(page.transform, "", "hint");
            var es = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();
            _made.Add(es.gameObject);
            PointerEventData Moving() => new(es) { delta = Vector2.one };
            b.GetComponent<Widget>().OnPointerEnter(Moving());
            Assert.AreSame(b.gameObject, es.currentSelectedGameObject, "the pointer and the keys share one focus");
            off.GetComponent<Widget>().OnPointerEnter(Moving());
            field.GetComponent<Widget>().OnPointerEnter(Moving());
            Assert.AreSame(b.gameObject, es.currentSelectedGameObject, "neither a disabled control nor a text field takes it by hovering");
            Assert.IsFalse(field.shouldActivateOnSelect, "the arrows pass through a text field; Enter starts typing");
        }

        /// A dialog that opens under a resting pointer keeps the focus on its safe answer: only a pointer that moves onto a
        /// control focuses it (Enter must not say yes because the mouse happened to be there).
        [Test] public void AControlThatAppearsUnderAStillPointerDoesNotTakeTheFocus()
        {
            var root = Root();
            var dialog = UiKit.Confirm(root, "title", "text", "yes", "no", null);
            var yes = dialog.GetComponentsInChildren<Button>().Single(x => x != dialog.First);
            var es = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();
            _made.Add(es.gameObject);
            es.SetSelectedGameObject(dialog.First.gameObject);
            yes.GetComponent<Widget>().OnPointerEnter(new PointerEventData(es));   // delta zero: the dialog came to the pointer
            Assert.AreSame(dialog.First.gameObject, es.currentSelectedGameObject);
            // A new window's first pointer sample "moves" from the corner to where the mouse rests: no move either (T39 found
            // the main menu opening on Quit under a resting mouse, and Enter quit).
            var at = new Vector2(960f, 420f);
            yes.GetComponent<Widget>().OnPointerEnter(new PointerEventData(es) { position = at, delta = at });
            Assert.AreSame(dialog.First.gameObject, es.currentSelectedGameObject, "the window's first sample");
            yes.GetComponent<Widget>().OnPointerEnter(new PointerEventData(es) { delta = new Vector2(3f, 0f) });
            Assert.AreSame(yes.gameObject, es.currentSelectedGameObject, "the pointer moved onto it");
        }

        [Test] public void TheStatesComeInOrderAndLookDifferent()
        {
            Assert.AreEqual(UiKit.State.Disabled, UiKit.StateOf(false, true, true, true));
            Assert.AreEqual(UiKit.State.Pressed, UiKit.StateOf(true, true, true, true));
            Assert.AreEqual(UiKit.State.Focus, UiKit.StateOf(true, false, true, true));
            Assert.AreEqual(UiKit.State.Hover, UiKit.StateOf(true, false, false, true));
            Assert.AreEqual(UiKit.State.Normal, UiKit.StateOf(true, false, false, false));
            var looks = ((UiKit.State[])Enum.GetValues(typeof(UiKit.State))).Select(s => UiKit.Look(s, UiKit.Ink)).ToList();
            Assert.AreEqual(looks.Count, looks.Distinct().Count(), "each state has a look of its own");
        }

        [Test] public void ATabShowsItsPage()
        {
            var page = UiKit.Page(Root(), "Page", null);
            var (tabs, pages) = UiKit.Tabs(page.transform, new[] { "a", "b", "c" });
            Assert.AreEqual(3, tabs.Length);
            Assert.AreEqual(new[] { true, false, false }, pages.Select(p => p.gameObject.activeSelf).ToArray());
            tabs[2].onClick.Invoke();
            Assert.AreEqual(new[] { false, false, true }, pages.Select(p => p.gameObject.activeSelf).ToArray());
            Assert.AreSame(UiKit.Art.TabOn, tabs[2].image.sprite);
            Assert.AreSame(UiKit.Art.Tab, tabs[0].image.sprite);
        }

        [Test] public void ATooltipStaysOnScreen()
        {
            var screen = new Vector2(1920, 1080);
            var size = new Vector2(400, 80);
            Assert.AreEqual(new Vector2(760, 572), UiKit.TipPlace(new Rect(900, 500, 120, 60), size, screen, 12), "above the control, centred");
            Assert.AreEqual(1010f - 12 - 80, UiKit.TipPlace(new Rect(900, 1010, 120, 60), size, screen, 12).y, "no room above: below it");
            Assert.AreEqual(12f, UiKit.TipPlace(new Rect(0, 500, 60, 60), size, screen, 12).x, "at the left edge: slid onto the screen");
            Assert.AreEqual(1920f - 12 - 400, UiKit.TipPlace(new Rect(1900, 500, 20, 60), size, screen, 12).x, "at the right edge too");
        }

        [Test] public void TheKitsArtIsWhereABuildFindsIt()
        {
            var art = Resources.Load<UiArt>(UiArt.Resource);
            Assert.IsNotNull(art, "Resources/UiArt (EG/Import UI makes it)");
            CollectionAssert.AreEqual(EG.EditorTools.UiImport.Fonts, new[] { art.Heading, art.Body, art.Bold }.Select(UnityEditor.AssetDatabase.GetAssetPath));
            foreach (var s in new[] { art.Panel, art.Button, art.Tab, art.TabOn, art.Track, art.Fill, art.Focus })
                Assert.IsTrue(s != null && s.border != Vector4.zero, $"{s} is a 9-sliced frame");
            Assert.IsNotNull(art.Handle);
            Assert.GreaterOrEqual(art.Icons.Length, 40);
            Assert.IsNotNull(art.Icon("element_fire"));
        }

        /// T90 (SPEC-v4 §9.2), T107: the parts of the direction chosen for the main menu and the HUD (A, "carved stone";
        /// AC-U14), and the logo's material, are where a build finds them; the frames among the parts are 9-sliced; the kinds
        /// of spell and the mouse's buttons have icons of their own. The other direction's parts (B) went with it.
        [Test] public void TheChosenDirectionsPartsAreWhereABuildFindsIt()
        {
            var art = Resources.Load<UiArt>(UiArt.Resource);
            foreach (var name in new[] { "slot", "keycap" })
                Assert.IsTrue(art.Part(name) is { } s && s.border != Vector4.zero, $"{name}: a 9-sliced frame");
            foreach (var name in new[] { "medallion", "rule_stone", "well", "disc" })
                Assert.IsNotNull(art.Part(name), name);
            foreach (var name in new[] { "fade", "shade", "hairline", "ring", "pill", "rule_thin" })
                Assert.IsNull(art.Part(name), $"{name}: B's, gone with it");
            foreach (var name in new[] { "spell_bolt", "spell_beam", "spell_burst", "mouse_left", "mouse_right" })
                Assert.IsNotNull(art.Icon(name), name);
            Assert.IsNotNull(art.Logo, "the logo's material");
            Assert.AreSame(art.Heading.atlasTexture, art.Logo.GetTexture(ShaderUtilities.ID_MainTex), "it draws the heading font");
            Assert.IsTrue(art.Logo.IsKeywordEnabled(ShaderUtilities.Keyword_Underlay), "with a soft shadow under it");
        }

        /// T90: a key badge is as wide as its key's name and never narrower than it is tall: a letter on a square, a word on a
        /// longer badge, the name inside it, on a stone keycap. The mouse's badge holds the mouse, its button pressed.
        [Test] public void AKeyBadgeFitsItsKey()
        {
            var root = Root();
            var letter = (RectTransform)UiKit.Badge(root, "E").transform.parent;
            var word = (RectTransform)UiKit.Badge(root, "Boşluk").transform.parent;
            var mouse = UiKit.MouseBadge(root, true);
            foreach (var badge in new[] { letter, word, mouse }) LayoutRebuilder.ForceRebuildLayoutImmediate(badge);
            Assert.AreEqual(letter.rect.height, letter.rect.width, 0.5f, "a letter: a square");
            Assert.Greater(word.rect.width, word.rect.height + 20f, "a word: longer");
            foreach (var badge in new[] { letter, word })
            {
                Assert.AreSame(UiKit.Art.Part("keycap"), badge.GetComponentInChildren<Image>().sprite, "a keycap");
                CollectionAssert.IsEmpty(UiAudit.Check(badge), "the name inside it");
            }
            CollectionAssert.Contains(mouse.GetComponentsInChildren<Image>().Select(i => i.sprite).ToList(), UiKit.Art.Icon("mouse_right"));
        }
    }
}
