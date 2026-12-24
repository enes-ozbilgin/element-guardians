#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System.Collections;
using EG.Core;
using EG.Data;
using EG.Net;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// The kit on one screen (T38, `-ui-kit`, development builds): every control, a button in each state, the fonts and the
    /// icon set, for the look to be judged at any resolution. `-ui-kit dialog` opens the confirm dialog over it, `-ui-kit list`
    /// a dropdown's list. Esc closes it.
    public sealed class UiKitPreview : MonoBehaviour
    {
        IEnumerator Start()
        {
            var root = UiKit.Root(transform, "UiKitPreview", 100);
            var page = UiKit.Page(root, "Kit", () => Destroy(root.gameObject));
            page.gameObject.AddComponent<Image>().color = new Color(0.045f, 0.05f, 0.065f);   // over the game behind it
            var title = UiKit.Heading(page.transform, Strings.T("kit.title"), UiKit.TitleSize);
            UiKit.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -40f), new Vector2(1600f, 80f));
            var fonts = UiKit.Text(page.transform, Strings.T("kit.fonts", "Cinzel", "Fira Sans"), UiKit.SmallSize, UiKit.Muted);
            fonts.alignment = TMPro.TextAlignmentOptions.Center;
            UiKit.Place(fonts.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -120f), new Vector2(1600f, 36f));

            var buttons = Section(page.transform, -690f, "kit.buttons");
            foreach (var (key, pin) in new (string, UiKit.State?)[] { ("kit.normal", UiKit.State.Normal), ("kit.hover", UiKit.State.Hover),
                         ("kit.pressed", UiKit.State.Pressed), ("kit.disabled", null), ("kit.focus", UiKit.State.Focus) })
            {
                var b = UiKit.Button(buttons, Strings.T(key), null);
                if (pin == null) { b.interactable = false; continue; }
                b.GetComponent<Widget>().Pin = pin;
                b.enabled = false;   // shown, not used: the arrows pass over it
            }

            var choices = Section(page.transform, -230f, "kit.choices");
            UiKit.Check(choices, Strings.T("kit.vsync"), true, null);
            UiKit.Check(choices, Strings.T("kit.shake"), false, null);
            Caption(choices, "kit.music");
            UiKit.Slider(choices, 0f, 1f, 0.6f, null, v => Strings.T("ui.percent", v * 100f));
            Caption(choices, "kit.quality");
            var quality = UiKit.Dropdown(choices, new[] { Strings.T("kit.low"), Strings.T("kit.medium"), Strings.T("kit.high") }, 1, null);

            var text = Section(page.transform, 230f, "kit.text");
            Caption(text, "kit.name");
            UiKit.Input(text, "Kaya_07", "");
            Caption(text, "kit.address");
            UiKit.Input(text, "", Strings.T("kit.address_hint"));
            var room = new GameObject("Room for the tooltip", typeof(RectTransform), typeof(LayoutElement));   // it shows above the button
            room.transform.SetParent(text, false);
            room.GetComponent<LayoutElement>().preferredHeight = 76f;
            var tip = UiKit.Button(text, Strings.T("kit.tip"), null);
            UiKit.Tip(tip, Strings.T("kit.tip_text"));

            var dialog = Section(page.transform, 690f, "kit.dialog");
            UiKit.Text(dialog, Strings.T("kit.dialog_text"), UiKit.BodySize, UiKit.Ink);
            UiKit.Button(dialog, Strings.T("kit.open"), () => Confirm(root));
            UiKit.Text(dialog, Strings.T("kit.ready"), UiKit.BodySize, UiKit.Good);
            UiKit.Text(dialog, Strings.T("kit.failed"), UiKit.BodySize, UiKit.Bad);

            var bottom = UiKit.Panel(page.transform, Vector2.zero);
            UiKit.Place(bottom, new Vector2(0.5f, 1f), new Vector2(0f, -760f), new Vector2(1840f, 290f));
            var area = (RectTransform)new GameObject("Area", typeof(RectTransform)).transform;
            area.SetParent(bottom, false);
            UiKit.Stretch(area, 32f, 28f);
            var (_, pages) = UiKit.Tabs(area, new[] { Strings.T("kit.icons"), Strings.T("kit.sound"), Strings.T("kit.game") });
            Icons(pages[0]);
            var sound = UiKit.Row(pages[1], 48f, UiKit.Pad);
            UiKit.Place(sound, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(1200f, 48f));
            UiKit.Slider(sound, 0f, 1f, 0.8f, null, v => Strings.T("ui.percent", v * 100f));
            UiKit.Slider(sound, 0f, 1f, 0.7f, null, v => Strings.T("ui.percent", v * 100f));
            var game = UiKit.Row(pages[2], 48f, UiKit.Pad);
            UiKit.Place(game, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(1200f, 48f));
            UiKit.Check(game, Strings.T("kit.shake"), true, null);
            UiKit.Check(game, Strings.T("kit.vsync"), false, null);

            yield return null;   // laid out: the pinned tooltip and the dropdown's list are placed from the controls
            Canvas.ForceUpdateCanvases();
            UiKit.ShowTip((RectTransform)tip.transform, Strings.T("kit.tip_text"));
            string show = GameArgs.Get("-ui-kit");
            if (show == "dialog") Confirm(root);
            if (show == "list") quality.Show();
        }

        static void Confirm(Transform root) =>
            UiKit.Confirm(root, Strings.T("kit.new_game"), Strings.T("kit.new_game_text"), Strings.T("ui.yes"), Strings.T("ui.cancel"), null);

        /// A panel of the top row, 420 wide, its heading and a column for its controls.
        static RectTransform Section(Transform page, float x, string heading)
        {
            var panel = UiKit.Panel(page, Vector2.zero);
            UiKit.Place(panel, new Vector2(0.5f, 1f), new Vector2(x, -180f), new Vector2(420f, 560f));
            var column = UiKit.Column(panel, UiKit.Gap, UiKit.Pad);
            UiKit.Heading(column, Strings.T(heading));
            return column;
        }

        static void Caption(Transform column, string key) => UiKit.Text(column, Strings.T(key), UiKit.SmallSize, UiKit.Muted);

        /// The whole icon set: the elements in their colours, the rest in ink.
        static void Icons(RectTransform page)
        {
            var grid = page.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(44f, 44f);
            grid.spacing = new Vector2(13f, 16f);
            grid.childAlignment = TextAnchor.UpperCenter;
            var registry = ContentRegistry.Load();
            foreach (var sprite in UiKit.Art.Icons)
            {
                var color = UiKit.Ink;
                foreach (var e in new[] { Element.Fire, Element.Water, Element.Earth, Element.Air })
                    if (sprite.name == "element_" + e.ToString().ToLowerInvariant()) color = registry.ColorOf(e);
                UiKit.Icon(page, sprite.name, 44f, color);
            }
        }
    }
}
#endif
