using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// The one UI kit (T38, SPEC-v3 §7.1): the theme (colours, spacing, type sizes, T37's fonts and stone frames) and the
    /// controls every screen is built from in code: panel, button, tabs, slider, dropdown, checkbox, text field, confirm
    /// dialog, tooltip. Keyboard: the arrows move the focus (uGUI's navigation, which steps over what is disabled or
    /// hidden), Enter presses, Esc is the screen's Back (Scope). The focus is never lost (FocusTarget), and the pointer
    /// shares it: moving onto a control focuses it (Widget).
    public static class UiKit
    {
        // ---------- theme ----------

        public static readonly Color Ink = new(0.94f, 0.92f, 0.87f), Gold = new(0.86f, 0.69f, 0.36f), Bright = new(1f, 0.86f, 0.55f),
            Muted = new(0.66f, 0.68f, 0.74f), Good = new(0.56f, 0.88f, 0.56f), Bad = new(0.96f, 0.45f, 0.42f), Shade = new(0.02f, 0.025f, 0.035f, 0.72f);
        public const float Gap = 16f, Pad = 40f, Line = 64f;   // spacing; a panel's inner margin; a control's height
        public const float TitleSize = 64f, HeadingSize = 36f, BodySize = 28f, SmallSize = 22f;
        public const float FadeTime = 0.08f, OpenTime = 0.16f, TipDelay = 0.4f;   // a state change; a screen opening; a tooltip's wait
        const float Glow = 14f;   // the focus glow's reach past a control (GLOW in gen_ui.py)

        static UiArt _art;
        public static UiArt Art => _art != null ? _art : _art = Resources.Load<UiArt>(UiArt.Resource)
            ?? throw new InvalidOperationException("Resources/UiArt is missing: run EG/Import UI");

        // ---------- sound ----------

        public enum Cue { Move, Press, Back, Open }
        /// The UI's sound hook: the controls call it; the audio module (T71) gives each cue its sound. Until then a press and
        /// a step back blip.
        public static Action<Cue> Sound = cue => { if (cue is Cue.Press or Cue.Back) Sfx.Ui(); };
        internal static bool Quiet;   // the kit moves the focus (a screen opened), not the player: no sound

        // ---------- states ----------

        public enum State { Normal, Hover, Focus, Pressed, Disabled }

        /// One state at a time, the strongest first: disabled, pressed, focused, under the pointer.
        public static State StateOf(bool usable, bool pressed, bool focused, bool hovered) =>
            !usable ? State.Disabled : pressed ? State.Pressed : focused ? State.Focus : hovered ? State.Hover : State.Normal;

        /// How a state looks: the frame's tint, the label's colour (`rest`: its colour at rest), the focus glow, the scale.
        public static (Color frame, Color label, float glow, float scale) Look(State s, Color rest) => s switch
        {
            State.Hover => (Color.white, Bright, 0.35f, 1f),
            State.Focus => (Color.white, Bright, 1f, 1f),
            State.Pressed => (new Color(0.7f, 0.68f, 0.64f), Gold, 1f, 0.97f),
            State.Disabled => (new Color(0.5f, 0.5f, 0.53f, 0.75f), new Color(Muted.r, Muted.g, Muted.b, 0.7f), 0f, 1f),
            _ => (new Color(0.85f, 0.85f, 0.85f), rest, 0f, 1f),
        };

        // ---------- focus ----------

        /// Where the keyboard focus goes now (null: it stays). It lives in the top screen, `scope` (the last opened: a dialog
        /// over its page). When it is on nothing, on a hidden or disabled control, or outside that screen, it goes back to the
        /// control there that had it last, else to the screen's First, else to its first usable control.
        public static Selectable FocusTarget(GameObject current, Scope scope)
        {
            if (scope == null) return null;
            var now = current != null ? current.GetComponent<Selectable>() : null;
            if (Usable(now, scope)) { scope.Last = now; return null; }
            if (Usable(scope.Last, scope)) return scope.Last;
            if (Usable(scope.First, scope)) return scope.First;
            foreach (var s in scope.GetComponentsInChildren<Selectable>())
                if (Usable(s, scope)) return s;
            return null;
        }

        static bool Usable(Selectable s, Scope scope) => s != null && s.IsActive() && s.IsInteractable() && s.transform.IsChildOf(scope.transform);

        // ---------- layout ----------

        /// A screen-space canvas on the 1920x1080 reference that only grows past it (Expand): a layout made for 1920x1080
        /// fits every 16:9 and 16:10 window.
        public static RectTransform Root(Transform parent, string name, int order)
        {
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            return (RectTransform)go.transform;
        }

        /// A screen, or a dialog's layer: the whole canvas. Its Scope keeps the focus in it while it is on top, runs `back` on
        /// Esc, and fades it in when it opens.
        public static Scope Page(Transform parent, string name, Action back)
        {
            var rt = Box(parent, name);
            Stretch(rt);
            rt.gameObject.AddComponent<CanvasGroup>();
            var scope = rt.gameObject.AddComponent<Scope>();
            scope.Back = back;
            return scope;
        }

        /// A carved stone panel, `size` big. It catches the pointer: nothing behind it is clicked through it.
        public static RectTransform Panel(Transform parent, Vector2 size)
        {
            var rt = Frame(parent, "Panel", Art.Panel).rectTransform;
            Size(rt, size);
            return rt;
        }

        /// A panel `width` wide that stacks its children top-down (`Pad` in from its sides) and is as tall as they are; it
        /// stays centred where it is put.
        public static RectTransform PanelColumn(Transform parent, float width)
        {
            var panel = Panel(parent, new Vector2(width, 0f));
            var g = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            g.spacing = Gap;
            g.padding = new RectOffset((int)Pad, (int)Pad, (int)Pad, (int)Pad);
            g.childControlWidth = g.childControlHeight = g.childForceExpandWidth = true;
            g.childForceExpandHeight = false;
            panel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return panel;
        }

        /// T107 (SPEC-v4 §9.2, direction A): a menu page's PanelColumn, at the screen's left edge and centred up and down,
        /// where the main menu's list stands; the live scene stays free beside it.
        public static RectTransform EdgeColumn(Transform parent, float width)
        {
            var panel = PanelColumn(parent, width);
            Place(panel, new Vector2(0f, 0.5f), new Vector2(100f, 0f), panel.sizeDelta);
            return panel;
        }

        /// Fills its parent and stacks its children top-down, each as wide as it is and as tall as it asks; `pad` in from
        /// every side.
        public static RectTransform Column(Transform parent, float spacing = Gap, float pad = 0f)
        {
            var rt = Box(parent, "Column");
            Stretch(rt);
            var g = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            g.spacing = spacing;
            g.padding = new RectOffset((int)pad, (int)pad, (int)pad, (int)pad);
            g.childControlWidth = g.childControlHeight = g.childForceExpandWidth = true;
            g.childForceExpandHeight = false;
            return rt;
        }

        /// Its children side by side, sharing its width; `height` tall.
        public static RectTransform Row(Transform parent, float height = Line, float spacing = Gap)
        {
            var rt = Box(parent, "Row");
            Size(rt, new Vector2(0f, height));
            var g = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            g.spacing = spacing;
            g.childControlWidth = g.childControlHeight = g.childForceExpandWidth = g.childForceExpandHeight = true;
            return rt;
        }

        /// A row whose children keep their own width, put to `align` in it (a pair of buttons under a page).
        public static RectTransform KeepWidths(Transform parent, float height, TextAnchor align)
        {
            var row = Row(parent, height);
            var g = row.GetComponent<HorizontalLayoutGroup>();
            g.childForceExpandWidth = false;
            g.childAlignment = align;
            return row;
        }

        /// The arrows of `s`, set by hand (null: nowhere). The automatic ones measure against everything on the screen,
        /// a page behind included (T41).
        public static void Link(Selectable s, Selectable up, Selectable down, Selectable left, Selectable right) =>
            s.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnDown = down, selectOnLeft = left, selectOnRight = right };

        /// Puts a box `size` big at `pos` from `anchor` on its parent (its pivot on the same point).
        public static void Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        /// Fills the parent, `x` and `y` in from its sides (negative: out past them).
        public static void Stretch(RectTransform rt, float x = 0f, float y = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(x, y);
            rt.offsetMax = new Vector2(-x, -y);
        }

        // ---------- text and icons ----------

        /// Text in the body font (or `font`). It never catches the pointer.
        public static TextMeshProUGUI Text(Transform parent, string text, float size = BodySize, Color? color = null, TMP_FontAsset font = null)
        {
            var t = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            t.transform.SetParent(parent, false);
            t.font = font != null ? font : Art.Body;
            t.text = text;
            t.fontSize = size;
            t.color = color ?? Ink;
            t.raycastTarget = false;
            return t;
        }

        /// A heading: the serif, in capitals as the language writes them (Strings.Upper), gold, centred.
        public static TextMeshProUGUI Heading(Transform parent, string text, float size = HeadingSize)
        {
            var t = Text(parent, Strings.Upper(text), size, Gold, Art.Heading);
            t.alignment = TextAlignmentOptions.Center;
            return t;
        }

        /// A control's label: the serif's capitals, centred; a long one shrinks to fit instead of spilling out.
        static TextMeshProUGUI Label(Transform parent, string text)
        {
            var t = Text(parent, Strings.Upper(text), BodySize, Ink, Art.Heading);
            t.alignment = TextAlignmentOptions.Center;
            t.fontStyle = FontStyles.Bold;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.enableAutoSizing = true;
            t.fontSizeMin = SmallSize * 0.75f;
            t.fontSizeMax = BodySize;
            Stretch(t.rectTransform, 18f, 4f);
            return t;
        }

        /// T90: a part of the art (UiArt.Part) by its file name, tinted `color`; 9-sliced when it is a frame. It never catches
        /// the pointer.
        public static Image Part(Transform parent, string name, Color color)
        {
            var img = Frame(parent, name, Art.Part(name));
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        /// T90: a key's name on a stone keycap `height` tall, as wide as the name and never narrower than tall. Returns the
        /// name; the badge is its parent.
        public static TextMeshProUGUI Badge(Transform parent, string key, float height = 30f)
        {
            var badge = BadgeFrame(parent, height);
            int pad = Mathf.RoundToInt(height * 0.28f);
            var g = badge.gameObject.AddComponent<HorizontalLayoutGroup>();
            g.padding = new RectOffset(pad, pad, 0, 0);
            g.childAlignment = TextAnchor.MiddleCenter;
            g.childControlWidth = g.childControlHeight = true;
            g.childForceExpandWidth = g.childForceExpandHeight = false;
            badge.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            var e = badge.gameObject.AddComponent<LayoutElement>();   // in a row too: `height` tall, as wide as its name
            e.minHeight = e.preferredHeight = height;
            var t = Text(badge.transform, key, Mathf.Round(height * 0.6f), Bright, Art.Bold);
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.gameObject.AddComponent<LayoutElement>().minWidth = height - 2 * pad;
            return t;
        }

        /// T90: a square badge with the mouse on it, its left or right button pressed.
        public static RectTransform MouseBadge(Transform parent, bool right, float height = 30f)
        {
            var badge = BadgeFrame(parent, height);
            var icon = Icon(badge, right ? "mouse_right" : "mouse_left", height * 0.74f, Bright);
            Place(icon.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, icon.rectTransform.sizeDelta);
            return badge;
        }

        static RectTransform BadgeFrame(Transform parent, float height)
        {
            var badge = Box(parent, "Badge");
            badge.sizeDelta = new Vector2(height, height);
            // The frame is a child the layout skips: a frame's own size would count as the badge's width.
            var frame = Frame(badge, "Frame", Art.Part("keycap"));
            frame.raycastTarget = false;
            frame.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            Stretch(frame.rectTransform);
            var b = frame.sprite != null ? frame.sprite.border : Vector4.zero;   // its rim drawn to its height
            frame.pixelsPerUnitMultiplier = Mathf.Max(1f, Mathf.Max(b.x + b.z, b.y + b.w) / height);
            return badge;
        }

        /// T90 (SPEC-v4 §9.2): the game's name as a logo, `size` big: the serif in gold, lit from above, with a soft shadow
        /// under the letters; the first line small and spaced out, the last big; the carved stone rune rule under it; centred.
        public static RectTransform Logo(Transform parent, string title, float size)
        {
            var logo = Box(parent, "Logo");
            var g = logo.gameObject.AddComponent<VerticalLayoutGroup>();
            g.childAlignment = TextAnchor.UpperCenter;
            g.childControlWidth = g.childControlHeight = g.childForceExpandWidth = true;
            g.childForceExpandHeight = false;
            var lines = Strings.Upper(title).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                bool big = i == lines.Length - 1;
                var t = Text(logo, lines[i], Mathf.Round(big ? size : size * 0.42f), Color.white, Art.Heading);
                t.fontSharedMaterial = Art.Logo;
                t.enableVertexGradient = true;
                t.colorGradient = new VertexGradient(Bright, Bright, Gold, Gold);
                t.alignment = TextAlignmentOptions.Center;
                t.textWrappingMode = TextWrappingModes.NoWrap;
                t.enableAutoSizing = true;   // a longer name in another language shrinks to the width
                (t.fontSizeMin, t.fontSizeMax) = (t.fontSize * 0.6f, t.fontSize);
                if (!big) t.characterSpacing = 30f;
            }
            var sprite = Art.Part("rule_stone");
            var rule = Frame(logo, "Rule", sprite);
            rule.raycastTarget = false;
            rule.preserveAspect = true;
            var e = rule.gameObject.AddComponent<LayoutElement>();
            e.preferredHeight = e.minHeight = sprite != null ? sprite.rect.height : 48f;
            return logo;
        }

        /// T107: a menu page's title, written the way the logo is (one line) over the same rune rule.
        public static RectTransform Title(Transform parent, string title) => Logo(parent, title, 48f);

        /// T110 (SPEC-v4 §9.1): a weapon's tier as the colour of its icon's rim: bronze, silver, gold.
        public static Color TierColor(int tier) => tier switch
        {
            1 => new Color(0.72f, 0.45f, 0.24f), 2 => new Color(0.78f, 0.82f, 0.88f), _ => new Color(1f, 0.8f, 0.3f),
        };

        /// T110 (SPEC-v4 §9.1, §9.2): an item's icon in a carved slot; a weapon's tier is the slot's rim.
        public sealed class ItemSlot
        {
            public RectTransform Root;
            public Image Icon, Rim;

            /// Shows the icon `icon` (none: an empty slot); `tier` above 0, a weapon's: the rim in the tier's colour.
            public void Show(string icon, int tier)
            {
                Icon.enabled = icon != null;
                if (icon != null) Icon.sprite = Art.Icon(icon);
                Rim.gameObject.SetActive(tier > 0);
                if (tier > 0) Rim.color = TierColor(tier);
            }
        }

        /// An item's slot (ItemSlot), `size` big, named Item: the carved slot, the icon in its well, the rim over its edge.
        public static ItemSlot Item(Transform parent, float size)
        {
            var root = Box(parent, "Item");
            Size(root, new Vector2(size, size));
            var slot = new ItemSlot { Root = root };
            float thin = Mathf.Max(1f, 96f / size);   // the carved edge, thinner on a small slot
            var frame = Frame(root, "Frame", Art.Part("slot"));
            frame.pixelsPerUnitMultiplier = thin;
            slot.Rim = Frame(root, "Rim", Art.Part("rim"));
            slot.Rim.pixelsPerUnitMultiplier = thin;
            foreach (var img in new[] { frame, slot.Rim })
            {
                img.raycastTarget = false;
                Stretch(img.rectTransform);
            }
            slot.Icon = Icon(root, "ui_question", Mathf.Round(size * 0.6f), Color.white);
            slot.Icon.name = "Icon";
            Place(slot.Icon.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, slot.Icon.rectTransform.sizeDelta);
            slot.Rim.gameObject.SetActive(false);
            return slot;
        }

        /// The icon of a spell's kind (T108: the HUD's slots; T109: the lobby's cards).
        public static string SpellIcon(EG.Core.SpellFamily family) => family switch
        {
            EG.Core.SpellFamily.Projectile => "spell_bolt",
            EG.Core.SpellFamily.Beam => "spell_beam",
            EG.Core.SpellFamily.Area => "spell_burst",
            EG.Core.SpellFamily.Ward => "ui_shield",
            _ => "weapon_sword",
        };

        /// An icon of the set by its name (`element_fire`), `size` square, tinted `color`.
        public static Image Icon(Transform parent, string name, float size, Color color)
        {
            var img = Frame(parent, name, Art.Icon(name));
            img.color = color;
            img.raycastTarget = false;
            img.preserveAspect = true;
            Size(img.rectTransform, new Vector2(size, size));
            return img;
        }

        // ---------- controls ----------

        /// A button: a stone frame, its label in the serif's capitals. `click` runs on a click or on Enter.
        public static Button Button(Transform parent, string label, Action click, float width = 400f, float height = Line)
        {
            var frame = Frame(parent, "Button", Art.Button);
            Size(frame.rectTransform, new Vector2(width, height));
            var b = frame.gameObject.AddComponent<Button>();
            b.onClick.AddListener(() => { Sound(Cue.Press); click?.Invoke(); });
            Dress(b, frame, Label(frame.transform, label), frame.rectTransform);
            return b;
        }

        /// A kit button's new label, in the serif's capitals like the first.
        public static void Relabel(Button button, string label) => button.GetComponent<Widget>().Label.text = Strings.Upper(label);

        /// A checkbox and its label; the whole line takes the click.
        public static Toggle Check(Transform parent, string label, bool on, Action<bool> changed)
        {
            var line = Frame(parent, "Check", null);
            line.color = Color.clear;
            Size(line.rectTransform, new Vector2(400f, 48f));
            var box = Frame(line.transform, "Box", Art.Track);
            Place(box.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(40f, 40f));
            var mark = Icon(box.transform, "ui_confirm", 28f, Bright);
            var text = Text(line.transform, label);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            Stretch(text.rectTransform);
            text.rectTransform.offsetMin = new Vector2(58f, 0f);
            var t = line.gameObject.AddComponent<Toggle>();
            t.graphic = mark;
            t.isOn = on;
            t.onValueChanged.AddListener(v => { Sound(Cue.Press); changed?.Invoke(v); });
            Dress(t, box, text, box.rectTransform);
            return t;
        }

        /// A slider: a dark groove, the gold fill, the rune gem. Left and right step it a tenth; `show` writes the value beside it.
        public static Slider Slider(Transform parent, float min, float max, float value, Action<float> changed, Func<float, string> show = null)
        {
            var line = Box(parent, "Slider");
            Size(line, new Vector2(400f, 48f));
            float right = show != null ? 100f : 0f;
            var track = Frame(line, "Track", Art.Track).rectTransform;
            track.anchorMin = new Vector2(0f, 0.5f);
            track.anchorMax = new Vector2(1f, 0.5f);
            track.offsetMin = new Vector2(12f, -9f);
            track.offsetMax = new Vector2(-12f - right, 9f);
            var fill = Frame(Box(track, "Fill Area"), "Fill", Art.Fill);
            Stretch((RectTransform)fill.transform.parent);
            Stretch(fill.rectTransform);
            fill.color = Gold;
            var handleArea = Box(track, "Handle Area");
            Stretch(handleArea);
            var handle = Frame(handleArea, "Handle", Art.Handle);
            handle.rectTransform.sizeDelta = new Vector2(40f, 22f);   // the slider stretches it to the groove's 18: 40 tall
            var s = line.gameObject.AddComponent<Slider>();
            s.fillRect = fill.rectTransform;
            s.handleRect = handle.rectTransform;
            s.minValue = min;
            s.maxValue = max;
            s.value = value;
            TextMeshProUGUI number = null;
            if (show != null)
            {
                number = Text(line, show(value), BodySize, Ink, Art.Bold);
                number.alignment = TextAlignmentOptions.MidlineRight;
                Place(number.rectTransform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(right - 8f, 48f));
            }
            s.onValueChanged.AddListener(v => { if (number != null) number.text = show(v); changed?.Invoke(v); });
            Dress(s, handle, number, line);
            return s;
        }

        /// A dropdown: a stone frame with the chosen option and an arrow. A click or Enter opens TMP's list (in the kit's
        /// frames), the arrows and Enter choose, Esc closes it.
        public static TMP_Dropdown Dropdown(Transform parent, IList<string> options, int value, Action<int> changed)
        {
            const float Item = 52f;
            var frame = Frame(parent, "Dropdown", Art.Button);
            Size(frame.rectTransform, new Vector2(400f, Line));
            var caption = Text(frame.transform, "");
            caption.alignment = TextAlignmentOptions.MidlineLeft;
            Stretch(caption.rectTransform, 24f, 0f);
            caption.rectTransform.offsetMax = new Vector2(-64f, 0f);
            var arrow = Icon(frame.transform, "ui_arrow_down", 24f, Gold);
            Place(arrow.rectTransform, new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(24f, 24f));

            var template = Frame(frame.transform, "Template", Art.Track).rectTransform;
            template.anchorMin = Vector2.zero;
            template.anchorMax = new Vector2(1f, 0f);
            template.pivot = new Vector2(0.5f, 1f);
            template.anchoredPosition = new Vector2(0f, -6f);
            template.sizeDelta = new Vector2(0f, Mathf.Min(options.Count, 7) * Item + 16f);
            var viewport = Box(template, "Viewport");
            Stretch(viewport, 8f, 8f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Box(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = new Vector2(0f, Item);
            var item = Box(content, "Item");
            item.anchorMin = new Vector2(0f, 0.5f);
            item.anchorMax = new Vector2(1f, 0.5f);
            item.sizeDelta = new Vector2(0f, Item);
            var wash = Frame(item, "Item Background", null);
            wash.color = Gold;
            Stretch(wash.rectTransform);
            var tick = Icon(item, "ui_confirm", 24f, Bright);
            Place(tick.rectTransform, new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(24f, 24f));
            var itemText = Text(item, "");
            itemText.alignment = TextAlignmentOptions.MidlineLeft;
            Stretch(itemText.rectTransform);
            itemText.rectTransform.offsetMin = new Vector2(52f, 0f);
            var toggle = item.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = wash;
            toggle.graphic = tick;
            toggle.isOn = true;
            var tint = toggle.colors;   // the option under the pointer or the keys: a gold wash
            tint.normalColor = new Color(1f, 1f, 1f, 0f);
            tint.highlightedColor = tint.selectedColor = new Color(1f, 1f, 1f, 0.22f);
            tint.pressedColor = new Color(1f, 1f, 1f, 0.35f);
            tint.fadeDuration = FadeTime;
            toggle.colors = tint;
            var scroll = template.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = Item;
            template.gameObject.SetActive(false);

            var d = frame.gameObject.AddComponent<TMP_Dropdown>();
            d.template = template;
            d.captionText = caption;
            d.itemText = itemText;
            foreach (var o in options) d.options.Add(new TMP_Dropdown.OptionData(o));
            d.SetValueWithoutNotify(value);
            d.RefreshShownValue();
            d.onValueChanged.AddListener(i => { Sound(Cue.Press); changed?.Invoke(i); });
            Dress(d, frame, caption, frame.rectTransform);
            return d;
        }

        /// A text field. The arrows pass over it; Enter (or a click) starts typing, Enter ends it, Esc takes the typing back.
        public static TMP_InputField Input(Transform parent, string value, string hint, float width = 400f)
        {
            var frame = Frame(parent, "Input", Art.Track);
            Size(frame.rectTransform, new Vector2(width, 60f));
            frame.gameObject.SetActive(false);   // a field makes its caret when it is enabled, and only if its text is set by then
            var area = Box(frame.transform, "Text Area");
            Stretch(area, 20f, 6f);
            area.gameObject.AddComponent<RectMask2D>();
            var text = Text(area, "");
            var placeholder = Text(area, hint, BodySize, Muted);
            placeholder.fontStyle = FontStyles.Italic;
            foreach (var t in new[] { text, placeholder })
            {
                Stretch(t.rectTransform);
                t.alignment = TextAlignmentOptions.MidlineLeft;
                t.textWrappingMode = TextWrappingModes.NoWrap;
            }
            var f = frame.gameObject.AddComponent<TMP_InputField>();
            f.textViewport = area;
            f.textComponent = text;
            f.placeholder = placeholder;
            f.shouldActivateOnSelect = false;
            f.customCaretColor = true;
            f.caretColor = Bright;
            f.caretWidth = 2;
            f.selectionColor = new Color(Gold.r, Gold.g, Gold.b, 0.35f);
            f.text = value;
            Dress(f, frame, null, frame.rectTransform);
            frame.gameObject.SetActive(true);
            return f;
        }

        /// A row of tabs over a page each, filling `parent`; a click or Enter on a tab shows its page (the first to begin with).
        public static (Button[] tabs, RectTransform[] pages) Tabs(Transform parent, IList<string> names)
        {
            const float Height = 56f;
            var root = Box(parent, "Tabs");
            Stretch(root);
            var bar = Box(root, "Bar");
            Place(bar, new Vector2(0f, 1f), Vector2.zero, new Vector2(0f, Height));
            bar.anchorMax = Vector2.one;
            var row = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 6f;
            row.childControlWidth = row.childControlHeight = row.childForceExpandHeight = true;
            row.childForceExpandWidth = false;
            var tabs = new Button[names.Count];
            var pages = new RectTransform[names.Count];
            for (int i = 0; i < names.Count; i++)
            {
                int index = i;
                tabs[i] = Button(bar, names[i], () => Show(index), 250f, Height);
                pages[i] = Box(root, "Page");
                Stretch(pages[i]);
                pages[i].offsetMax = new Vector2(0f, -Height - Gap);
            }
            Show(0);
            return (tabs, pages);

            void Show(int shown)
            {
                for (int i = 0; i < pages.Length; i++)
                {
                    pages[i].gameObject.SetActive(i == shown);
                    tabs[i].image.sprite = i == shown ? Art.TabOn : Art.Tab;
                    tabs[i].GetComponent<Widget>().Rest = i == shown ? Bright : Muted;
                }
            }
        }

        /// Gives `control` a tooltip: shown TipDelay seconds after the pointer or the focus comes onto it, above it (or below),
        /// always on screen.
        public static void Tip(Component control, string text)
        {
            if (!control.TryGetComponent(out Tip tip)) tip = control.gameObject.AddComponent<Tip>();
            tip.Text = text;
        }

        static RectTransform _tip;   // one tooltip, for whichever control shows one
        static TextMeshProUGUI _tipText;

        /// Shows the tooltip for `control` at once (where TipPlace puts it). The kit preview pins one this way.
        public static void ShowTip(RectTransform control, string text)
        {
            var canvas = control.GetComponentInParent<Canvas>();
            if (canvas == null) return;
            var root = (RectTransform)canvas.rootCanvas.transform;
            if (_tip == null)
            {
                var bg = Frame(root, "Tooltip", Art.Track);
                bg.raycastTarget = false;
                _tip = bg.rectTransform;
                _tip.anchorMin = _tip.anchorMax = _tip.pivot = Vector2.zero;
                _tipText = Text(_tip, "", SmallSize);
                Stretch(_tipText.rectTransform, 18f, 10f);
            }
            _tip.SetParent(root, false);
            _tip.SetAsLastSibling();
            _tipText.text = text;
            var size = _tipText.GetPreferredValues(text, 420f, 0f) + new Vector2(36f, 20f);
            var corners = new Vector3[4];
            control.GetWorldCorners(corners);
            Vector2 half = root.rect.size / 2f, min = (Vector2)root.InverseTransformPoint(corners[0]) + half, max = (Vector2)root.InverseTransformPoint(corners[2]) + half;
            _tip.sizeDelta = size;
            _tip.anchoredPosition = TipPlace(Rect.MinMaxRect(min.x, min.y, max.x, max.y), size, root.rect.size, Gap);
            _tip.gameObject.SetActive(true);
        }

        public static void HideTip()
        {
            if (_tip != null) _tip.gameObject.SetActive(false);
        }

        /// Where a tooltip `size` big goes (its lower left corner) for a control at `control`, both in canvas units from the
        /// lower left: centred above it, `gap` away; below it when the top has no room; slid sideways to stay on the `screen`.
        public static Vector2 TipPlace(Rect control, Vector2 size, Vector2 screen, float gap)
        {
            float x = Mathf.Clamp(control.center.x - size.x / 2f, gap, screen.x - gap - size.x);
            float y = control.yMax + gap;
            if (y + size.y > screen.y - gap) y = control.yMin - gap - size.y;
            return new Vector2(x, y);
        }

        /// Asks a yes-or-no question over everything else on the canvas `root`. A shade stops the pointer; the focus goes to
        /// `no` (the safe answer) and the arrows stay in the dialog; Esc is `no`. `done` gets the answer once the dialog has
        /// closed. A canvas has one dialog, used again.
        public static Scope Confirm(Transform root, string title, string text, string yes, string no, Action<bool> done)
        {
            var dialog = root.Find("Confirm")?.GetComponent<Dialog>();
            if (dialog == null)
            {
                var scope = Page(root, "Confirm", null);
                scope.gameObject.AddComponent<Image>().color = Shade;   // the pointer stops here
                dialog = scope.gameObject.AddComponent<Dialog>();
                var panel = PanelColumn(scope.transform, 860f);
                panel.GetComponent<VerticalLayoutGroup>().spacing = Gap * 1.5f;
                dialog.Title = Heading(panel, "");
                dialog.Text = Text(panel, "");
                dialog.Text.alignment = TextAlignmentOptions.Center;
                var buttons = Row(panel);
                dialog.No = Button(buttons, "", null);
                dialog.Yes = Button(buttons, "", null);
                dialog.No.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = dialog.Yes };
                dialog.Yes.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = dialog.No };
                scope.First = dialog.No;
            }
            var layer = dialog.GetComponent<Scope>();
            dialog.Title.text = Strings.Upper(title);
            dialog.Text.text = text;
            Relabel(dialog.No, no);
            Relabel(dialog.Yes, yes);
            dialog.No.onClick.RemoveAllListeners();
            dialog.Yes.onClick.RemoveAllListeners();
            dialog.No.onClick.AddListener(() => { Sound(Cue.Press); Close(false); });
            dialog.Yes.onClick.AddListener(() => { Sound(Cue.Press); Close(true); });
            layer.Back = () => Close(false);
            layer.Last = null;
            dialog.transform.SetAsLastSibling();
            dialog.gameObject.SetActive(true);
            return layer;

            void Close(bool answer)
            {
                dialog.gameObject.SetActive(false);
                done?.Invoke(answer);
            }
        }

        // ---------- parts ----------

        static RectTransform Box(Transform parent, string name)
        {
            var rt = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// An image of `sprite`, 9-sliced when the sprite has borders (a frame).
        static Image Frame(Transform parent, string name, Sprite sprite)
        {
            var img = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            img.transform.SetParent(parent, false);
            img.sprite = sprite;
            img.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            return img;
        }

        /// Sets a box's size and asks a layout group for the same (0: as wide or as tall as the layout makes it).
        static void Size(RectTransform rt, Vector2 size)
        {
            rt.sizeDelta = size;
            var e = rt.gameObject.AddComponent<LayoutElement>();
            if (size.x > 0f) e.preferredWidth = size.x; else e.flexibleWidth = 1f;
            if (size.y > 0f) e.preferredHeight = e.minHeight = size.y; else e.flexibleHeight = 1f;
        }

        /// The kit's look and feel on a control (Widget): it draws the states and the focus glow around `glowAround`. uGUI's
        /// own tint is off.
        static void Dress(Selectable control, Graphic frame, TMP_Text label, RectTransform glowAround)
        {
            control.transition = Selectable.Transition.None;
            control.targetGraphic = frame;
            var glow = Frame(glowAround, "Focus", Art.Focus);
            glow.raycastTarget = false;
            glow.color = new Color(Bright.r, Bright.g, Bright.b, 0f);
            Stretch(glow.rectTransform, -Glow, -Glow);
            var w = control.gameObject.AddComponent<Widget>();
            w.Control = control;
            w.Frame = frame;
            w.Label = label;
            w.Glow = glow;
        }
    }

    /// A screen or a dialog (UiKit.Page). While it is the top one (the last opened), the keyboard focus stays in it
    /// (UiKit.FocusTarget); Esc on any of its controls runs Back. It fades in when it opens.
    public sealed class Scope : MonoBehaviour
    {
        static readonly List<Scope> Open = new();
        public static Scope Top => Open.Count > 0 ? Open[Open.Count - 1] : null;

        public Action Back;
        public Selectable First;     // where the focus lands when the screen opens (else its first usable control)
        internal Selectable Last;    // the control that had the focus here last
        CanvasGroup _group;
        float _shown;

        void OnEnable()
        {
            Open.Remove(this);
            Open.Add(this);
            _shown = 0f;
            if (TryGetComponent(out _group)) _group.alpha = 0f;
            UiKit.Sound(UiKit.Cue.Open);
        }

        void OnDisable() => Open.Remove(this);

        void LateUpdate()
        {
            if (_shown < 1f)
            {
                _shown = Mathf.Min(1f, _shown + Time.unscaledDeltaTime / UiKit.OpenTime);
                if (_group != null) _group.alpha = _shown;
                float s = Mathf.Lerp(0.98f, 1f, _shown);
                transform.localScale = new Vector3(s, s, 1f);
            }
            var es = EventSystem.current;
            if (Top != this || es == null) return;
            var to = UiKit.FocusTarget(es.currentSelectedGameObject, this);
            if (to == null) return;
            UiKit.Quiet = true;
            es.SetSelectedGameObject(to.gameObject);
            UiKit.Quiet = false;
        }
    }

    /// The look and feel every kit control shares (UiKit.Dress). It draws the control's state (UiKit.Look), moving to a new
    /// one in UiKit.FadeTime. A pointer moving onto the control focuses it, so the pointer and the keys share one focus (not
    /// a text field: it takes the focus when clicked). Enter flashes the pressed look; Esc runs the screen's Back; a focus
    /// step is a Move cue.
    public sealed class Widget : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler,
        ISelectHandler, ISubmitHandler, ICancelHandler
    {
        public Selectable Control;
        public Graphic Frame, Glow;
        public TMP_Text Label;
        public Color Rest = UiKit.Ink;   // the label's colour at rest (a chosen tab's is brighter)
        public UiKit.State? Pin;         // a state shown whatever the input is (the kit preview)
        bool _hover, _down, _drawn;
        float _flash, _glow, _scale = 1f;
        Color _frame, _label;

        public void OnPointerEnter(PointerEventData e)
        {
            _hover = true;
            // Only a pointer that moves onto the control: one that opens under a resting pointer (a dialog's yes) stays unfocused,
            // and so does the one under the mouse when the window opens (the first sample "moves" from the corner: delta = position).
            bool moved = e.IsPointerMoving() && e.delta != e.position;
            if (moved && Control.IsActive() && Control.IsInteractable() && Control is not TMP_InputField) e.selectedObject = gameObject;
        }

        public void OnPointerExit(PointerEventData e) => _hover = false;
        public void OnPointerDown(PointerEventData e) => _down = e.button == PointerEventData.InputButton.Left;
        public void OnPointerUp(PointerEventData e) => _down = false;

        public void OnSelect(BaseEventData e)
        {
            if (!UiKit.Quiet) UiKit.Sound(UiKit.Cue.Move);
        }

        public void OnSubmit(BaseEventData e) => _flash = 0.12f;

        public void OnCancel(BaseEventData e)
        {
            var scope = GetComponentInParent<Scope>();
            if (scope == null || scope.Back == null) return;
            UiKit.Sound(UiKit.Cue.Back);
            scope.Back();
        }

        void OnDisable() => _hover = _down = _drawn = false;

        void LateUpdate()
        {
            var es = EventSystem.current;
            bool focused = (es != null && es.currentSelectedGameObject == gameObject) || (Control is TMP_InputField f && f.isFocused);
            var state = Pin ?? UiKit.StateOf(Control.IsInteractable(), _down || _flash > 0f, focused, _hover);
            var (frame, label, glow, scale) = UiKit.Look(state, Rest);
            _flash -= Time.unscaledDeltaTime;
            float step = _drawn ? Time.unscaledDeltaTime / UiKit.FadeTime : 100f;   // the first look at once, then a short fade
            _drawn = true;
            _frame = Vector4.MoveTowards(_frame, frame, step);
            _label = Vector4.MoveTowards(_label, label, step);
            _glow = Mathf.MoveTowards(_glow, glow, step);
            _scale = Mathf.MoveTowards(_scale, scale, step * 0.1f);
            if (Frame != null) Frame.color = _frame;
            if (Label != null) Label.color = _label;
            if (Glow != null) Glow.color = new Color(UiKit.Bright.r, UiKit.Bright.g, UiKit.Bright.b, _glow);
            if (transform.localScale.x != _scale) transform.localScale = new Vector3(_scale, _scale, 1f);
        }
    }

    /// A control's tooltip (UiKit.Tip): it waits UiKit.TipDelay while the pointer or the focus is on the control.
    public sealed class Tip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        public string Text;
        float _at = -1f;
        bool _shown;

        public void OnPointerEnter(PointerEventData e) => Wait();
        public void OnSelect(BaseEventData e) => Wait();
        public void OnPointerExit(PointerEventData e) => Off();
        public void OnDeselect(BaseEventData e) => Off();
        void OnDisable() => Off();

        void Wait()
        {
            if (!_shown) _at = Time.unscaledTime + UiKit.TipDelay;
        }

        void Off()
        {
            _at = -1f;
            if (_shown) UiKit.HideTip();
            _shown = false;
        }

        void Update()
        {
            if (_at < 0f || _shown || Time.unscaledTime < _at) return;
            _shown = true;
            UiKit.ShowTip((RectTransform)transform, Text);
        }
    }

    /// The parts of a canvas's confirm dialog (UiKit.Confirm), kept for the next question.
    sealed class Dialog : MonoBehaviour
    {
        public TextMeshProUGUI Title, Text;
        public Button Yes, No;
    }
}
