#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System.Collections;
using System.Linq;
using EG.Client.Ui;
using EG.Net;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace EG.Client
{
    /// Development builds: `-keys down,enter,type:127.0.0.1:7770,enter` presses keys the way a player would (T39, AC-U1: the
    /// menus walked with the keyboard alone, or with the mouse alone: `click:Tek oyunculu` moves the mouse onto the kit
    /// button with that label and clicks it). Keys and mouse go through the Input System, so the UI module and the kit get
    /// what the devices give them; a step every 0.6 s, the first after `-keys-delay` seconds (3). `type:` puts text in the
    /// focused field (TMP reads typing from IMGUI, which injected device events never reach); `wait` is a pause. Every step
    /// is logged with the control that has the focus. `set:Quality=0` changes a setting as the settings screen would (T40:
    /// saved and applied at once, window included) and logs what the engine then runs with. `shot:<file>` takes an image.
    public sealed class KeyScript : MonoBehaviour
    {
        IEnumerator Start()
        {
            var steps = GameArgs.Get("-keys")?.Split(',');
            if (steps == null) yield break;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;   // a window without the focus hears them too
            var keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
            var mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();
            yield return new WaitForSecondsRealtime(GameArgs.GetFloat("-keys-delay", 3f));
            foreach (var step in steps)
            {
                EventLog.Begin("key", 0).Add("step", step).Add("focus", Focused()).End();
                if (step.StartsWith("type:")) Type(step.Substring(5));
                else if (step.StartsWith("click:")) yield return Click(mouse, step.Substring(6));
                else if (step.StartsWith("set:")) yield return Set(step.Substring(4));
                else if (step.StartsWith("shot:")) yield return ScreenshotTool.Capture(step.Substring(5));   // an image of this moment
                else if (step != "wait")
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Parse(step)));
                    yield return null;
                    yield return null;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                }
                yield return new WaitForSecondsRealtime(0.6f);
            }
            EventLog.Begin("key", 0).Add("step", "done").Add("focus", Focused()).End();
        }

        static IEnumerator Set(string assignment)
        {
            var app = ClientApp.Instance;
            int at = assignment.IndexOf('=');
            app.Prefs.Set(assignment.Substring(0, at), assignment.Substring(at + 1));
            app.Prefs.Save();
            app.Prefs.Apply(app.Camera, !Application.isEditor);
            yield return null;   // a new window size shows from the next frame
            yield return null;
            GameSettings.LogState(app.Camera, "set " + assignment);
        }

        static Key Parse(string step) => step switch
        {
            "up" => Key.UpArrow, "down" => Key.DownArrow, "left" => Key.LeftArrow, "right" => Key.RightArrow,
            "enter" => Key.Enter, "esc" => Key.Escape, _ => System.Enum.Parse<Key>(step, true),
        };

        static GameObject Selected() => EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;

        /// The focused control's label (a field: its text), for the log.
        static string Focused()
        {
            var go = Selected();
            if (go == null) return "";
            var label = go.GetComponentInChildren<TMP_Text>();
            return label != null ? label.text : go.name;
        }

        static void Type(string text)
        {
            var go = Selected();
            if (go != null && go.TryGetComponent(out TMP_InputField field)) field.text = text;
        }

        /// The mouse onto the middle of the button labelled `label` (a kit button or an older one), then a left click there.
        static IEnumerator Click(Mouse mouse, string label)
        {
            if (label.StartsWith("@")) label = Strings.T(label.Substring(1));   // T48: a key of the text table, in any language
            string want = Strings.Upper(label);
            var button = FindObjectsByType<Button>(FindObjectsSortMode.None)
                .FirstOrDefault(b => b.IsActive() && b.GetComponentInChildren<TMP_Text>() is { } t
                    && System.Text.RegularExpressions.Regex.Replace(t.text, "<[^>]+>", "") is var plain   // a lobby card's name is in tags
                    && (plain == want || plain.StartsWith(want) || plain.StartsWith(label)));   // or its start: "1." for a level
            if (button == null) { EventLog.Begin("key", 0).Add("step", "no button " + want).End(); yield break; }
            var rt = (RectTransform)button.transform;
            Vector2 at = RectTransformUtility.WorldToScreenPoint(null, rt.TransformPoint(rt.rect.center));
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at }.WithButton(MouseButton.Left));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
        }
    }
}
#endif
