using EG.Client.Ui;
using EG.Core;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// Points the player has placed but not yet sent. Nothing here changes the character: the server answers by
    /// updating the CharacterView SyncVar, and the draft is cleared on send, so a rejected allocation simply vanishes.
    public sealed class StatDraft
    {
        readonly int[] _pending = new int[5];
        public int Spent { get; private set; }
        public int this[Stat s] => _pending[(int)s];

        public bool Add(Stat s, int available)
        {
            if (Spent >= available) return false;
            _pending[(int)s]++; Spent++;
            return true;
        }

        public bool Remove(Stat s)
        {
            if (_pending[(int)s] == 0) return false;
            _pending[(int)s]--; Spent--;
            return true;
        }

        public void Clear() { System.Array.Clear(_pending, 0, _pending.Length); Spent = 0; }

        /// The character as the server holds it, optionally with this draft applied (for the before/after column).
        public CharacterState Preview(CharacterView v, bool withDraft)
        {
            var c = new CharacterState { Level = v.Level, Xp = v.Xp, Gold = v.Gold, StatPoints = v.StatPoints };
            for (int i = 0; i < 5; i++) c.Stats[i] = v.Stat((Stat)i) + (withDraft ? _pending[i] : 0);
            return c;
        }
    }

    /// The level-up stat screen (SPEC-v2 §5.3; T45: StatsScreen, in the kit): opens when the player levels up and with the
    /// stats key, never pauses the game.
    public sealed partial class GameUi
    {
        StatsScreen _stats;
        int _seenLevel = -1;

        void BuildStats() => _stats = new StatsScreen(_canvas, (stat, points) => InputSender.Own()?.CmdAllocateStat((byte)stat, points));

        void UpdateStats(PlayerAvatar self, MatchServer match)
        {
            if (self == null || match == null) { _stats.Panel.SetActive(false); _seenLevel = -1; return; }
            var v = self.Character.Value;
            if (_seenLevel >= 1 && v.Level > _seenLevel) _stats.Panel.SetActive(true);   // levelled up: open, the fight goes on
            _seenLevel = v.Level;
            if (match.MatchState == MatchState.Results) { _stats.Panel.SetActive(false); return; }   // the result is read first; points wait for the next level
            var keys = _app.Prefs.Controls;
            if (keys.Pressed(Controls.Act.Stats) && !_settings.IsOpen) _stats.Panel.SetActive(!_stats.Panel.activeSelf);   // a key being bound is not a press here
            if (_stats.Draft.Spent > v.StatPoints) _stats.Draft.Clear();
            if (!_stats.Panel.activeSelf) return;
            var role = match.Content.ElementOf((Element)self.Element.Value);
            if (role != null) _stats.Show(v, role, match.Content.Talisman(v.Talisman), match.Content.Progression, Controls.Name(keys[Controls.Act.Stats]));
        }
    }
}
