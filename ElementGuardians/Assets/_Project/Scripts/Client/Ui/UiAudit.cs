using System.Collections.Generic;
using System.Linq;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// T48 (AC-U2): what is wrong with the UI showing now. Every graphic that shows is inside the screen, and every text
    /// inside its own box (a text past its box is cut off, or runs over what is next to it). What a mask clips is the
    /// mask's business: a list scrolled past its window is no fault, the window off the screen is. Development builds
    /// check every screenshot (ScreenshotTool) and log it (ui_audit); capture.py --ui-sweep reads that.
    public static class UiAudit
    {
        const float Slack = 2f;   // canvas units: rounding, a font's ascender a hair above a tight label

        /// The faults on `root` (a canvas, or any box standing for the screen), one line each.
        public static List<string> Check(RectTransform root)
        {
            var found = new List<string>();
            var screen = root.rect;
            foreach (var g in root.GetComponentsInChildren<Graphic>())
            {
                if (!g.enabled || Hidden(g)) continue;
                var mask = g.GetComponentInParent<RectMask2D>();
                if (mask != null && mask.gameObject != g.gameObject) continue;
                var box = OnRoot(root, g.rectTransform);
                if (box.width <= 0f || box.height <= 0f) continue;
                if (!Within(screen, box)) found.Add($"{Name(g, root)}: off the screen ({Show(box)} on {Show(screen)})");
                if (g is not TMP_Text t || string.IsNullOrWhiteSpace(t.text)) continue;
                t.ForceMeshUpdate();
                if (t.textInfo.characterCount == 0) continue;
                var b = t.textBounds;
                var text = new Rect(b.min.x, b.min.y, b.size.x, b.size.y);
                if (t.isTextTruncated || !Within(t.rectTransform.rect, text))
                    found.Add($"{Name(g, root)}: the text does not fit its box ({Show(text)} in {Show(t.rectTransform.rect)})");
            }
            return found;
        }

        /// Checks every screen-space canvas and logs what it found (ui_audit), naming the image it goes with.
        public static List<string> Run(string shot)
        {
            var found = new List<string>();
            foreach (var c in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                if (c.isRootCanvas && c.isActiveAndEnabled && c.renderMode == RenderMode.ScreenSpaceOverlay) found.AddRange(Check((RectTransform)c.transform));
            EventLog.Begin("ui_audit", 0).Add("shot", shot).Add("w", Screen.width).Add("h", Screen.height).Add("faults", found.Count)
                .Add("found", string.Join(" | ", found)).End();
            foreach (var f in found) Debug.LogWarning("EG_UI_AUDIT " + f);
            return found;
        }

        /// Not drawn: see-through (an unfocused control's glow, a click catcher), or in a group faded out.
        static bool Hidden(Graphic g) => g.color.a < 0.01f || g.GetComponentsInParent<CanvasGroup>().Any(c => c.alpha < 0.01f);

        /// A box's place on the root, in the root's units.
        static Rect OnRoot(RectTransform root, RectTransform rt)
        {
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            Vector2 min = root.InverseTransformPoint(c[0]), max = min;
            for (int i = 1; i < 4; i++)
            {
                Vector2 p = root.InverseTransformPoint(c[i]);
                (min, max) = (Vector2.Min(min, p), Vector2.Max(max, p));
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        static bool Within(Rect outer, Rect inner) =>
            inner.xMin >= outer.xMin - Slack && inner.yMin >= outer.yMin - Slack && inner.xMax <= outer.xMax + Slack && inner.yMax <= outer.yMax + Slack;

        /// Where the graphic is (its path under the root) and, for a text, what it says.
        static string Name(Graphic g, RectTransform root)
        {
            var path = new List<string>();
            for (var t = g.transform; t != null && t != root; t = t.parent) path.Insert(0, t.name);
            string said = g is TMP_Text text ? " \"" + text.text.Replace("\n", " ") + "\"" : "";
            return string.Join("/", path) + (said.Length > 62 ? said.Substring(0, 60) + "…\"" : said);
        }

        static string Show(Rect r) => $"{r.xMin:0},{r.yMin:0} {r.width:0}x{r.height:0}";
    }
}
