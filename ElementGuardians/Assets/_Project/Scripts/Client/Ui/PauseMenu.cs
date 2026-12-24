using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EG.Client.Ui
{
    /// The pause menu (T46, SPEC-v3 §7.2): Resume, Settings, Main menu, Quit, over the game. In a solo game it holds the
    /// battle while it is open (`pause`: the server's pause, MatchMachine.SetPaused); in a game of two it says the game
    /// goes on and asks for nothing. Esc is Resume. T110 (SPEC-v4 §9.2): its title written the way the logo is; it stays in
    /// the middle, over the game.
    public sealed class PauseMenu
    {
        public readonly Scope Scope;
        public bool IsOpen => Scope.gameObject.activeSelf;
        /// The frame it last closed: the Esc that closed it is not one that opens it again.
        public int ClosedAt { get; private set; } = -1;

        readonly Action<bool> _pause;
        readonly TextMeshProUGUI _title, _note;
        bool _solo;

        public PauseMenu(Transform root, Action<bool> pause, Action settings, Action leave, Action quit)
        {
            _pause = pause;
            Scope = UiKit.Page(root, "Pause", Close);
            Scope.gameObject.AddComponent<Image>().color = UiKit.Shade;   // the game behind it, dimmed; no clicks reach it
            var panel = UiKit.PanelColumn(Scope.transform, 640f);
            _title = UiKit.Title(panel, "").GetComponentInChildren<TextMeshProUGUI>();
            _note = UiKit.Text(panel, "", UiKit.SmallSize, UiKit.Muted);
            _note.alignment = TextAlignmentOptions.Center;
            var resume = UiKit.Button(panel, Strings.T("pause.resume"), Close);
            UiKit.Button(panel, Strings.T("menu.settings"), settings);
            UiKit.Button(panel, Strings.T("pause.main"), () => { Close(); leave(); });
            UiKit.Button(panel, Strings.T("pause.quit"), quit);
            Scope.First = resume;
            Scope.gameObject.SetActive(false);
        }

        /// Opens over the game; `solo`: a game of one, which it holds while open.
        public void Open(bool solo)
        {
            _solo = solo;
            _title.text = Strings.Upper(Strings.T(solo ? "pause.title_solo" : "pause.title"));
            _note.text = Strings.T(solo ? "pause.note_solo" : "pause.note_multi");
            Scope.Last = null;   // it opens on Resume
            Scope.transform.SetAsLastSibling();
            Scope.gameObject.SetActive(true);
            if (solo) _pause(true);
        }

        public void Close()
        {
            if (!IsOpen) return;
            Scope.gameObject.SetActive(false);
            ClosedAt = Time.frameCount;
            if (_solo) _pause(false);
        }
    }
}
