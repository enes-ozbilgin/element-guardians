using EG.Core;
using EG.Net;
using FishNet.Managing;
using UnityEngine;

namespace EG.Client
{
    /// What the local player (human or bot) wants this tick.
    public interface IIntentSource
    {
        void Fill(ref NetIntent intent, PlayerAvatar self, MatchServer match);
    }

    /// Sends one intent per network tick (never per render frame), its step predicted at once (T76). Also measures input ->
    /// visible movement latency: on the drawn character, so on the prediction while there is one.
    public sealed class InputSender
    {
        readonly NetworkManager _nm;
        readonly IIntentSource _source;
        readonly Prediction _prediction;
        uint _seq;
        NetIntent _last;
        bool _wasMoving, _movePredicted; float _moveStartTime = -1f; Vector3 _moveStartPos;
        Vector3 _lastSeenPos; float _stillSince;

        public InputSender(NetworkManager nm, IIntentSource source, Prediction prediction)
        {
            _nm = nm; _source = source; _prediction = prediction;
            _nm.TimeManager.OnTick += OnTick;
        }

        public static PlayerAvatar Own()
        {
            foreach (var a in PlayerAvatar.All) if (a.IsOwner) return a;
            return null;
        }

        void OnTick()
        {
            var self = Own();
            var match = MatchServer.Instance;
            if (self == null || match == null || match.MatchState != MatchState.InBattle) { _wasMoving = false; _prediction.Reset(); return; }

            var intent = _last;
            intent.Seq = ++_seq;
            intent.ClientTick = _nm.TimeManager.Tick;
            _source.Fill(ref intent, self, match);
            if (intent.CastPresses != _last.CastPresses && intent.HeldSpell != 0) self.GetComponent<AvatarView>()?.CastNow(intent.HeldSpell);   // T77: posed at once
            if (intent.DashPresses != _last.DashPresses)   // T126: the press's way, carried by every intent after it (_last)
            {
                var way = _prediction.DashDirOf(intent.ToCore());
                intent.DashDir = new Vector2(way.X, way.Y);
            }
            _last = intent;
            if (MayPredict(match.Level.Value, _prediction)) _prediction.Predict(intent.ToCore(), Time.unscaledTime);   // the step is taken now; the server's word corrects it
            else _prediction.Reset();   // T79: the battle's level has not reached the prediction yet (a mid-level join): follow the server

            TrackLatency(intent, self);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (Cheats.Active != null) { Cheats.Active.Send(intent, self, _nm.TimeManager.Tick); return; }
#endif
            self.CmdInput(intent);
        }

        /// T79: the own character is predicted only through the level the battle is in (-1: the arena); a step walked through
        /// another one's shape comes back as a jump across the map.
        public static bool MayPredict(int battleLevel, Prediction prediction) => battleLevel == prediction.Level;

        void TrackLatency(in NetIntent intent, PlayerAvatar self)
        {
            bool moving = intent.Move.sqrMagnitude > 0.01f;
            // Only sample from visible rest, otherwise the tail of the previous movement would look like a response.
            bool visiblyStill = Time.unscaledTime - _stillSince > 0.1f;
            if (moving && !_wasMoving && self.Alive.Value && visiblyStill)
            {
                _moveStartTime = Time.unscaledTime; _moveStartPos = self.transform.position; _movePredicted = _prediction.Predicting;
            }
            _wasMoving = moving;
        }

        /// Called every render frame by ClientApp to detect the first visible response.
        public void Update(PlayerAvatar self)
        {
            if (self == null) return;
            if ((self.transform.position - _lastSeenPos).sqrMagnitude > 1e-6f) _stillSince = Time.unscaledTime;
            _lastSeenPos = self.transform.position;
            if (_moveStartTime < 0f) return;
            if ((self.transform.position - _moveStartPos).sqrMagnitude > 0.05f * 0.05f)
            {
                float ms = (Time.unscaledTime - _moveStartTime) * 1000f;
                EventLog.Begin("input_latency", _nm.TimeManager.Tick).Add("ms", ms).Add("rttMs", _nm.TimeManager.RoundTripTime)
                    .Add("pred", _movePredicted && _prediction.Predicting).End();   // AC-F1 counts the predicted ones (Tools/check_events.py)
                _moveStartTime = -1f;
            }
            else if (Time.unscaledTime - _moveStartTime > 2f) _moveStartTime = -1f;   // blocked (wall/boss): discard sample
        }
    }
}
