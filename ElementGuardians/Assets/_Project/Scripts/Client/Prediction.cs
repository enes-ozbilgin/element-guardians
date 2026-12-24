using System;
using System.Collections.Generic;
using EG.Core;
using EG.Net;
using V2 = System.Numerics.Vector2;

namespace EG.Client
{
    /// T76 (SPEC-v3 §11; AC-F1, AC-F2): the own character walks and dashes the moment its intent is sent, through the sim's
    /// own step (Movement.StepWorld, CombatSim.DashSpeed, IntentGate.ClampMove), and the server's word corrects it. Each
    /// snapshot says which intent its pose includes (Ack, T74): that pose is taken as it is, and the intents sent since are
    /// walked again from it. What that moves is folded into the drawing and fades out evenly over SmoothSeconds; past
    /// SnapDistance it is taken at once. While the server says the steps cannot be foreseen (a push, ice, the arena wind, a fallen
    /// character: CombatSim.Unpredictable), the character is drawn where the server is. Other players, NPCs, spells and
    /// damage come from the server as before, and the server never takes a pose from a client.
    public sealed class Prediction
    {
        public const float SmoothSeconds = 0.1f, SnapDistance = 2f, SwitchSnapDistance = 8f;   // 8 m: 1.6 s at walking speed
        /// AC-F2: a correction moving the drawn character this far within one frame (or a snap, other than a teleport) is
        /// a visible jump. Faded over 100 ms, only a correction past 3 m at 60 fps could, and those snap.
        public const float JumpDistance = 0.5f;
        const int Capacity = 128;   // intents a snapshot may still owe: some 4 s
        /// A snap this soon after the server's own pose jumped is that teleport: a respawn is heard in the countdown, and
        /// prediction picks up at the next battle (campaign-4: the snap came a frame after the jump was heard).
        const float TeleportWindow = 1f;
        /// Smaller than this an offset is none: near 0 a float's squared length underflows to 0 while the vector is not
        /// (AHairsBreadthNearZeroIsNoCorrection), and the fade would divide 0 by 0.
        const float Nothing = 1e-5f;

        /// One intent sent, and the state its step left the character in.
        struct Step
        {
            public uint Seq; public V2 Move, Aim, PressDir; public bool DashStart, Foreseen;   // PressDir: the intent's DashDir (T126); Foreseen: sent while predicting
            public V2 Pos, Facing, DashDir; public int DashLeft; public bool Dashed;  // Dashed: this step was a dash's
        }

        readonly Content _c;
        readonly float _radius, _dashSpeed;
        readonly int _dashTicks, _cooldownTicks;
        readonly List<Prop> _props = new();
        readonly List<Wall> _walls = new();
        readonly List<Step> _owed = new();   // sent and not yet in a snapshot's pose, oldest first
        Step _base = new() { Facing = new V2(0f, 1f) };   // the last intent the server's pose includes, at that pose
        bool _heard, _active, _predictable, _started, _dashed, _hasDrawn, _drawnPredicting;
        float _teleportAt = float.NegativeInfinity;   // when the server's own pose last jumped (a respawn)
        uint _snapTick, _lastDash;
        byte _dashPresses;
        float _speed, _sentAt, _drawnAt, _fade;   // _fade: m/s, the offset gone SmoothSeconds after the last correction
        V2 _offset, _drawn, _server;

        public MapDef Map { get; private set; }
        /// The campaign level Map is (MatchServer.Level; -1: the arena). InputSender predicts only on the battle's own (T79).
        public int Level { get; private set; } = -1;
        /// The level's arena is sealed: its rune wall holds the party in (MatchServer.ArenaSealed).
        public bool Sealed;
        public float BossRadius;
        /// Where the boss stands as the last snapshot has it (T104): the own character's steps meet its body there.
        public V2 BossPos;
        /// In battle, and the server's last word was that the own character's next steps can be foreseen.
        public bool Predicting => _active && _predictable;
        /// Where the latest intent puts the character.
        public V2 Current => Last.Pos;
        Step Last => _owed.Count > 0 ? _owed[_owed.Count - 1] : _base;

        /// Intents sent that move the character and are not yet in the server's pose (the drawing may be ahead of it).
        public int Pending
        {
            get { int n = 0; foreach (var s in _owed) if (s.Move != V2.Zero || s.Dashed) n++; return n; }
        }

        // Evidence (AC-F2) since the last ClearEvidence: each walking step's distance from the server's pose when the server's
        // word on it came in; the largest correction; the most a correction moved the drawn character in one frame; visible
        // jumps; teleports; switches to and from following the server.
        public readonly List<float> Errors = new();
        public int Jumps, Teleports, Switches;
        public float MaxCorrection, MaxStep;
        /// Each correction past JumpDistance, for the log: when, which intent, how far, a dash among the steps walked again?
        public readonly List<(uint tick, uint ack, float size, bool dash, int owed)> BigFixes = new();
        /// Each snap that was no teleport, for the log: when (the last snapshot's tick), how far, at a switch to or from
        /// following?, seconds since the server's pose last jumped, where the server last was and where it was drawn.
        public readonly List<(uint tick, float size, bool atSwitch, float sinceJump, V2 server, V2 drawn)> Snaps = new();

        public Prediction(Content c)
        {
            _c = c; _radius = c.Player.Radius; BossRadius = c.Boss.BodyRadius; BossPos = c.Arena.BossPosition;
            _dashSpeed = CombatSim.DashSpeed(c.Player, 0f);   // frozen ground is never predicted
            _dashTicks = (int)Ticks.From(c.Player.DashDuration);
            _cooldownTicks = (int)Ticks.From(c.Player.DashCooldown);
        }

        /// A level (null: the arena), or a new sim of it: its props stand again, in the sim's order (ids from 1), and no
        /// glacier wall stands.
        public void SetLevel(MapDef map, int level = -1)
        {
            Map = map; Level = level; _props.Clear(); _walls.Clear();
            if (map == null) return;
            uint id = 1;
            foreach (var pl in map.Props)
                if (_c.Prop(pl.Def) is { } d) _props.Add(new Prop { Id = id++, Def = d, Pos = pl.Pos, Radius = d.Radius, Hp = d.MaxHp });
        }

        /// What changes the shapes in the way: a prop broken, a glacier wall raised or gone (a player's wall stops nobody).
        public void OnEvent(in NetEvent e)
        {
            switch (e.Kind)
            {
                case EvType.PropBroken:
                    foreach (var p in _props) if (p.Id == e.Id) p.Dead = true;
                    break;
                case EvType.WallSpawn when e.A == Actor.Boss:
                    _walls.Add(new Wall { Id = e.Id, Team = Team.Boss, Owner = Actor.Boss, A = new V2(e.P.x, e.P.y), B = new V2(e.V.x, e.V.y) });
                    break;
                case EvType.WallEnd:
                    for (int i = _walls.Count - 1; i >= 0; i--) if (_walls[i].Id == e.Id) _walls.RemoveAt(i);
                    break;
            }
        }

        /// Out of battle: nothing is owed, and the server is followed until intents are sent again.
        public void Reset()
        {
            _owed.Clear();
            _active = _started = _dashed = false;
        }

        /// The game is over (T133): nothing of it is kept, for the next one's server counts its ticks from 0 again and its
        /// snapshots would all be older than the last one heard.
        public void Forget()
        {
            Reset();
            _heard = _hasDrawn = false;
            _base = new Step { Facing = new V2(0f, 1f) };
            _offset = V2.Zero; _fade = 0f;
        }

        /// One intent, sent now: its step is taken at once.
        public void Predict(in InputIntent sent, float now)
        {
            _active = true;
            var s = new Step { Seq = sent.Seq, Move = IntentGate.ClampMove(sent.Move), Aim = sent.Aim, PressDir = IntentGate.UnitDashDir(sent.DashDir), Foreseen = Predicting };
            // A press is a change of the counter, the first intent of a battle only its baseline (CombatSim.SetInput); the
            // server takes it once the dash has cooled down, one intent a tick.
            bool press = _started && sent.DashPresses != _dashPresses;
            _started = true; _dashPresses = sent.DashPresses;
            if (press && (!_dashed || sent.Seq - _lastDash >= _cooldownTicks)) { s.DashStart = true; _dashed = true; _lastDash = sent.Seq; }
            s = Advance(Last, s);
            if (_owed.Count == Capacity) _owed.RemoveAt(0);   // a server silent that long: the oldest debt is let go
            _owed.Add(s);
            _sentAt = now;
        }

        /// T126: the way a dash pressed with this intent goes, as the sim starts one from where the prediction has the
        /// character: along the move, standing toward the aim. InputSender puts it in this intent and every one after it.
        public V2 DashDirOf(in InputIntent sent)
        {
            var from = Last;
            return Geo.SafeNormalize(IntentGate.ClampMove(sent.Move), Geo.SafeNormalize(sent.Aim - from.Pos, from.Facing));
        }

        /// The sim's step for one intent (CombatSim.ApplyInput, MovePlayer): facing toward the aim, a dash the way it was
        /// pressed (CombatSim.DashWay), else a walk at the speed the server last gave.
        Step Advance(in Step from, Step s)
        {
            s.Facing = Geo.SafeNormalize(s.Aim - from.Pos, from.Facing);
            s.DashDir = from.DashDir; s.DashLeft = from.DashLeft;
            if (s.DashStart) { s.DashDir = CombatSim.DashWay(s.PressDir, s.Move, s.Facing); s.DashLeft = _dashTicks; }
            s.Dashed = s.DashLeft > 0;
            V2 velocity = s.Dashed ? s.DashDir * _dashSpeed : s.Move * _speed;
            s.Pos = Movement.StepWorld(from.Pos, velocity, SimConstants.Dt, _radius, false, _c.Arena, Map, Sealed, BossPos, BossRadius, _props, _walls);
            if (s.Dashed) s.DashLeft--;
            return s;
        }

        /// The server's word on the own character: its pose after intent Ack, how fast it walks now, whether its next steps
        /// can be foreseen. Snapshots come unreliably: one older than the last heard, or the same again, is news to nobody.
        public void OnSnapshot(in PlayerSnap snap, uint tick, float now)
        {
            if (_heard && (tick < _snapTick || tick == _snapTick && snap.Ack <= _base.Seq)) return;
            var pos = new V2(snap.Pos.x, snap.Pos.y);
            // The server's own pose went farther than any step takes it in the ticks between (a dash's): a respawn.
            // A few ticks at most: snapshots lost in a row; past that the ticks between are a countdown (a respawn), not steps.
            bool teleport = _heard && V2.Distance(pos, _server) > SnapDistance + _dashSpeed * SimConstants.Dt * Math.Min(tick - _snapTick, 3u);
            if (teleport) _teleportAt = now;
            bool was = Predicting;
            var before = Pose(now);
            int n = 0;
            while (n < _owed.Count && _owed[n].Seq <= snap.Ack) n++;
            // T79: the steps owed go on from the server's dash (how much is left, which way), not the client's, once it has
            // taken more of our intents (a snapshot of a held tick, the same Ack, has the dash a step longer only until the
            // intent it waited for comes).
            if (n > 0) { _base = _owed[n - 1]; _owed.RemoveRange(0, n); _base.DashLeft = snap.DashLeft; _base.DashDir = new V2(snap.DashDir.x, snap.DashDir.y); }
            else if (_base.Seq != snap.Ack) _base = new Step { Seq = snap.Ack, Facing = _base.Facing, DashLeft = snap.DashLeft, DashDir = new V2(snap.DashDir.x, snap.DashDir.y) };   // none of ours it knows of
            if (was && !snap.Unpredictable && !teleport && _base.Foreseen && !_base.Dashed && _base.Move != V2.Zero)
                Errors.Add(V2.Distance(_base.Pos, pos));   // a walking step: where the client put it, where the server did
            _base.Pos = pos;
            _server = pos; _heard = true; _snapTick = tick; _speed = snap.Speed;
            _predictable = !snap.Unpredictable;
            var from = _base;
            for (int i = 0; i < _owed.Count; i++) { _owed[i] = Advance(from, _owed[i]); from = _owed[i]; }
            if (!was || !Predicting) return;   // a switch to or from following: Draw folds it in
            if (teleport) { Teleports++; _offset = V2.Zero; _teleportAt = float.NegativeInfinity; return; }
            var moved = before - Pose(now);
            float size = moved.Length();
            MaxCorrection = MathF.Max(MaxCorrection, size);
            if (size > JumpDistance) BigFixes.Add((tick, snap.Ack, size, _base.Dashed || _owed.Exists(s => s.Dashed), _owed.Count));
            Fold(moved, now, false);
        }

        /// The drawing keeps an offset from where the prediction (or the server) has the character, and lets it go evenly.
        /// `fresh` is what a correction moved the prediction, or at a switch the whole gap between the two poses: it fades
        /// over SmoothSeconds on top of what was still fading; past SnapDistance it is let go at once: a visible jump, or
        /// the server's own teleport. A switch to or from following fades at walking speed instead (T79): at the battle's
        /// end, 200 ms behind, the snapshot clock's pose trails a walking character by some 3.5 m and catches up while the
        /// gap fades, so the character comes to rest in place; only past SwitchSnapDistance is a switch taken at once. Only
        /// the fresh part is weighed: a small correction during a switch's fade is no jump.
        void Fold(V2 fresh, float now, bool atSwitch)
        {
            var offset = atSwitch ? fresh : _offset + fresh;   // a switch's gap already holds what was left
            float d = fresh.Length(), snapAt = atSwitch ? SwitchSnapDistance : SnapDistance;
            if (d > snapAt && now - _teleportAt <= TeleportWindow) { Teleports++; _teleportAt = float.NegativeInfinity; }
            else if (d > snapAt)
            {
                float seen = offset.Length();
                Jumps++; MaxStep = MathF.Max(MaxStep, seen);
                Snaps.Add((_snapTick, seen, atSwitch, now - _teleportAt, _server, _drawn));
            }
            if (d > snapAt || offset.Length() < Nothing) { _offset = V2.Zero; _fade = 0f; return; }
            float rate = atSwitch ? MathF.Min(d / SmoothSeconds, MathF.Max(_speed, 1f)) : d / SmoothSeconds;   // m/s
            _fade = (atSwitch || _offset == V2.Zero ? 0f : _fade) + rate;
            _offset = offset;
        }

        /// Where the prediction has the character now: between its last two steps, as far into the tick as the time since
        /// the last intent was sent.
        public V2 Pose(float now)
        {
            if (_owed.Count == 0) return _base.Pos;
            V2 prev = _owed.Count > 1 ? _owed[_owed.Count - 2].Pos : _base.Pos;
            return V2.Lerp(prev, Current, Math.Clamp((now - _sentAt) / SimConstants.Dt, 0f, 1f));
        }

        /// Where to draw the own character now: the prediction, or `server` (the snapshot clock's pose) while the server is
        /// followed, plus what is left of the corrections. A switch between the two is folded in the same way.
        public V2 Draw(V2 server, float now)
        {
            var source = Predicting ? Pose(now) : server;
            if (_hasDrawn && Predicting != _drawnPredicting) { Switches++; Fold(_drawn - source, now, true); }
            else if (_offset != V2.Zero)
            {
                float left = _offset.Length(), step = MathF.Min(left, _fade * Math.Max(0f, now - _drawnAt));
                _offset = left - step < Nothing ? V2.Zero : _offset * ((left - step) / left);
                MaxStep = MathF.Max(MaxStep, step);
                if (step > JumpDistance) Jumps++;   // a slow frame and a big correction
            }
            _hasDrawn = true; _drawnPredicting = Predicting; _drawnAt = now;
            return _drawn = source + _offset;
        }

        /// Which way the drawn character faces while predicted: toward the latest aim, as the sim turns it.
        public float FacingAt(V2 drawn, float fallback)
        {
            var d = (_owed.Count > 0 ? _owed[_owed.Count - 1].Aim : _base.Aim) - drawn;
            return d.LengthSquared() > 1e-6f ? MathF.Atan2(d.X, d.Y) : fallback;
        }

        public void ClearEvidence()
        {
            Errors.Clear(); BigFixes.Clear(); Snaps.Clear();
            Jumps = Teleports = Switches = 0;
            MaxCorrection = MaxStep = 0f;
        }
    }
}
