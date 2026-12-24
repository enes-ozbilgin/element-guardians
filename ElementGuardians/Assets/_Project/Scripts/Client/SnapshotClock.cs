using System.Collections.Generic;
using EG.Core;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// Render clock + pose buffer for server player snapshots. The world is drawn DelayTicks behind the newest
    /// snapshot so there is normally a real sample on both sides to interpolate; after a lost packet it
    /// extrapolates at most MaxExtrapolateTicks and then eases back onto the authoritative path.
    public sealed class SnapshotClock
    {
        public const float DelayTicks = 1.25f;
        const float MaxExtrapolateTicks = 2f;
        const float TeleportDistance = 3.5f;

        struct Sample { public uint Tick; public Vector2 Pos; public float Facing; }

        readonly List<Sample>[] _history = { new(), new() };
        uint _latest;
        float _latestArrival, _renderTick;
        bool _has;

        public float RenderTick => _renderTick;
        public float RenderTime => _renderTick * SimConstants.Dt;
        public bool Ready => _has;

        public SnapshotClock() => MatchServer.ClientSnapshot += OnSnapshot;
        public void Dispose() => MatchServer.ClientSnapshot -= OnSnapshot;
        /// The game is over (T133): the next one's server is a new process that counts its ticks from 0 again.
        public void Reset() { _history[0].Clear(); _history[1].Clear(); _has = false; }

        void OnSnapshot(PlayerSnap[] snaps, uint tick)
        {
            foreach (var s in snaps)
            {
                if (s.Slot > 1) continue;
                var list = _history[s.Slot];
                int i = list.Count;
                while (i > 0 && list[i - 1].Tick > tick) i--;           // tolerate out-of-order arrival
                if (i > 0 && list[i - 1].Tick == tick) continue;        // duplicate
                list.Insert(i, new Sample { Tick = tick, Pos = s.Pos, Facing = s.Facing });
                if (list.Count > 90) list.RemoveAt(0);
            }
            if (!_has || tick > _latest)
            {
                _latest = tick; _latestArrival = Time.unscaledTime;
                if (!_has) _renderTick = tick - DelayTicks;
                _has = true;
            }
        }

        public void Advance(float deltaTime)
        {
            if (!_has) return;
            float target = _latest + (Time.unscaledTime - _latestArrival) / SimConstants.Dt - DelayTicks;
            float error = target - _renderTick;
            if (Mathf.Abs(error) > 4f) _renderTick = target;
            else _renderTick += deltaTime / SimConstants.Dt * (1f + Mathf.Clamp(error * 0.3f, -0.25f, 0.25f));
            _renderTick = Mathf.Min(_renderTick, _latest + MaxExtrapolateTicks);
        }

        public bool TryPose(int slot, out Vector2 pos, out float facing)
        {
            pos = default; facing = 0f;
            var list = _history[slot];
            if (list.Count == 0) return false;
            float t = _renderTick;
            int b = list.FindIndex(s => s.Tick > t);
            if (b == 0) { pos = list[0].Pos; facing = list[0].Facing; return true; }
            if (b < 0)
            {
                // Past the newest sample: short extrapolation from the last two samples.
                var last = list[list.Count - 1];
                pos = last.Pos; facing = last.Facing;
                if (list.Count >= 2)
                {
                    var prev = list[list.Count - 2];
                    uint span = last.Tick - prev.Tick;
                    if (span > 0 && span <= 3 && (last.Pos - prev.Pos).magnitude < TeleportDistance)
                        pos += (last.Pos - prev.Pos) / span * Mathf.Min(t - last.Tick, MaxExtrapolateTicks);
                }
                return true;
            }
            var a = list[b - 1]; var n = list[b];
            if ((n.Pos - a.Pos).magnitude > TeleportDistance * (n.Tick - a.Tick)) { pos = t >= n.Tick - 0.5f ? n.Pos : a.Pos; facing = n.Facing; return true; }
            float k = (t - a.Tick) / (n.Tick - a.Tick);
            pos = Vector2.Lerp(a.Pos, n.Pos, k);
            facing = Mathf.LerpAngle(a.Facing * Mathf.Rad2Deg, n.Facing * Mathf.Rad2Deg, k) * Mathf.Deg2Rad;
            return true;
        }
    }
}
