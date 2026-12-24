using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// What the credits screen shows (T47): docs/ASSETS.md's credits table and the licence files it names, as EG/Build
    /// credits (CreditsBuild) wrote them into Resources/credits.json. A section's Key is its heading in the text table.
    [Serializable]
    public sealed class Credits
    {
        public const string Resource = "credits";
        public Section[] Sections = new Section[0];
        public Licence[] Licences = new Licence[0];

        [Serializable] public sealed class Section { public string Key; public string[] Lines; }
        [Serializable] public sealed class Licence { public string Title, Text; }

        public static Credits Load() => JsonUtility.FromJson<Credits>(Resources.Load<TextAsset>(Resource).text);

        /// Every character it shows but its headings (those are the text table's).
        public string Shown => string.Concat(Sections.SelectMany(s => s.Lines).Concat(Licences.SelectMany(l => new[] { l.Title, l.Text })));
    }

    /// The credits (T47, SPEC-v3 §7.2): the team, the advisor, the third-party content and every licence text in full, on
    /// a page of their own over the main menu. Its one control is Back; the arrow keys (ScrollKeys) and the mouse wheel
    /// scroll the text; Esc closes it.
    public sealed class CreditsScreen
    {
        public readonly Scope Scope;
        public bool IsOpen => Scope.gameObject.activeSelf;
        readonly ScrollRect _view;

        public CreditsScreen(Transform root, Credits credits)
        {
            Scope = UiKit.Page(root, "Credits", Close);
            Scope.gameObject.AddComponent<Image>().color = UiKit.Shade;   // the menu behind shows dimmed and takes no clicks
            var panel = UiKit.EdgeColumn(Scope.transform, 1240f);   // T107: where the main menu's list stands
            UiKit.Title(panel, Strings.T("menu.credits"));
            _view = View(panel, 600f);
            var c = _view.content;
            foreach (var s in credits.Sections)
            {
                UiKit.Heading(c, Strings.T(s.Key), 30f);
                UiKit.Text(c, string.Join("\n", s.Lines)).alignment = TextAlignmentOptions.Center;
            }
            UiKit.Heading(c, Strings.T("credits.licences"), 30f);
            foreach (var l in credits.Licences)
            {
                UiKit.Text(c, l.Title, UiKit.BodySize, UiKit.Bright, UiKit.Art.Bold);
                UiKit.Text(c, l.Text, UiKit.SmallSize).richText = false;   // as written: nothing in it is read as a tag
            }
            UiKit.Text(panel, Strings.T("credits.hint"), UiKit.SmallSize, UiKit.Muted).alignment = TextAlignmentOptions.Center;
            var back = UiKit.Button(UiKit.KeepWidths(panel, UiKit.Line, TextAnchor.MiddleCenter), Strings.T("menu.back"), Close);
            UiKit.Link(back, null, null, null, null);   // the arrows have nowhere to go: they are the text's
            back.gameObject.AddComponent<ScrollKeys>().View = _view;
            Scope.First = back;
            Scope.gameObject.SetActive(false);
        }

        /// Opens at the top, over everything else on the canvas.
        public void Open()
        {
            _view.StopMovement();
            _view.content.anchoredPosition = Vector2.zero;
            Scope.Last = null;
            Scope.transform.SetAsLastSibling();
            Scope.gameObject.SetActive(true);
        }

        void Close() => Scope.gameObject.SetActive(false);

        /// A box `height` tall in a column that shows its content through a mask; the content grows down from the top.
        static ScrollRect View(Transform parent, float height)
        {
            var box = new GameObject("View", typeof(RectTransform), typeof(LayoutElement), typeof(ScrollRect));
            box.transform.SetParent(parent, false);
            box.GetComponent<LayoutElement>().preferredHeight = height;
            var viewport = (RectTransform)new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image)).transform;
            viewport.SetParent(box.transform, false);
            UiKit.Stretch(viewport);
            viewport.GetComponent<Image>().color = Color.clear;   // catches the wheel and the drag over the text
            var content = UiKit.Column(viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var view = box.GetComponent<ScrollRect>();
            view.viewport = viewport;
            view.content = content;
            view.horizontal = false;
            view.movementType = ScrollRect.MovementType.Clamped;
            view.scrollSensitivity = 15f;   // the Input System's UI module sends 6 a wheel notch: 90 units, about three lines
            return view;
        }
    }

    /// The arrow keys on the credits' Back (uGUI sends them to the focused control): up and down scroll the text a step,
    /// between its top and its end.
    public sealed class ScrollKeys : MonoBehaviour, IMoveHandler
    {
        public const float Step = 72f;
        public ScrollRect View;

        public void OnMove(AxisEventData e)
        {
            float dir = e.moveDir == MoveDirection.Down ? 1f : e.moveDir == MoveDirection.Up ? -1f : 0f;
            if (dir == 0f) return;
            View.StopMovement();
            var c = View.content;
            float end = Mathf.Max(0f, c.rect.height - View.viewport.rect.height);
            c.anchoredPosition = new Vector2(c.anchoredPosition.x, Mathf.Clamp(c.anchoredPosition.y + dir * Step, 0f, end));
        }
    }
}
