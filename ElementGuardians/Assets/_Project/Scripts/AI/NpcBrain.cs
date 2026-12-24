using System.Numerics;
using EG.AI.BehaviorTree;
using EG.Core;

namespace EG.AI
{
    /// One NPC (SPEC-v2 §5.1, SPEC-v3 §4.3): its tree (NpcTrees) and the blackboard the tree reads and writes.
    /// State is a label for tests and the log: the running branch's, else Chase with a target and Idle without.
    public sealed class NpcBrain : IEnemyBrain, IBlackboard
    {
        public EnemyDef Def { get; }
        public Vector2 Home { get; }
        public NpcState State { get; private set; }
        public int Target { get; private set; } = -1;
        public Node<NpcBrain> Tree { get; }

        CombatSim _sim;
        Enemy _e;
        Vector2 _dir;
        float _charged;
        int _hit;   // the players this charge has hit, a bit each: no array to make on the first charge (AC-B5)
        uint _strikeAt;   // the T1 its last windup announced: the tick its strike lands, when the client's bar is full
        /// The last charge ended against a wall.
        internal bool Blocked;
        /// Written by the running branch's tag.
        internal NpcState Doing;

        public uint Now => _sim.Tick;

        public NpcBrain(EnemyDef def, Vector2 home) { Def = def; Home = home; Tree = NpcTrees.Build(def); }

        public void Step(CombatSim sim, Enemy e)
        {
            if (e.Hp <= 0) return;
            if (sim.Tick > e.DisplaceStart && sim.Tick <= e.DisplaceEnd)   // being pushed: MoveEnemies moves it
            {
                if (sim.Tick != _strikeAt) return;
                e.DisplaceEnd = 0;   // its windup is over: the strike breaks out of the push, as a dash does, and lands with the bar (SPEC-v4 §5.1)
            }
            _sim = sim; _e = e;
            State = Tree.Tick(this) == Status.Running ? Doing : Target >= 0 ? NpcState.Chase : NpcState.Idle;
        }

        public void Provoke(int slot) { if (Target < 0) Target = slot; }

        // ---------- what the tree asks ----------

        internal bool PastLeash => Vector2.Distance(_e.Pos, Home) > Def.Leash;
        internal bool TargetDown => !_sim.Players[Target].Alive;

        internal bool Ready
        {
            get
            {
                float d = Vector2.Distance(_sim.Players[Target].Pos, _e.Pos);
                return Def.Archetype switch
                {
                    Archetype.Melee => d - _e.Radius - _sim.C.Player.Radius <= Def.Reach,
                    Archetype.Charger => d <= Def.ChargeDistance * 0.8f,
                    _ => d >= Def.KeepMin && d <= Def.KeepMax,
                };
            }
        }

        // ---------- what the tree does ----------

        internal Status Look() { Target = _sim.NearestTargetable(_e.Pos, Def.Aggro); return Status.Success; }
        internal Status LetGo() { Target = -1; return Status.Success; }

        internal Status WalkHome()
        {
            if (Vector2.Distance(_e.Pos, Home) <= 0.3f) { _e.Hp = _e.MaxHp; return Status.Success; }
            Move(Home - _e.Pos);
            return Status.Running;
        }

        internal Status Chase()
        {
            Vector2 to = _sim.Players[Target].Pos - _e.Pos;
            Move(Def.Archetype == Archetype.Ranged && to.Length() < Def.KeepMin ? -to : to);
            return Status.Success;
        }

        /// The way is locked here for a melee NPC and a charger (the sim keeps the strike, SPEC-v4 §5.1); a ranged NPC aims
        /// again on release.
        internal Status Announce()
        {
            _dir = Geo.SafeNormalize(_sim.Players[Target].Pos - _e.Pos, new Vector2(0, -1));
            _strikeAt = Now + Ticks.From(Def.Windup);
            _sim.NpcAnnounce(_e, _dir, _strikeAt);
            return Status.Success;
        }

        internal Status Release()
        {
            if (Def.Archetype == Archetype.Melee) { _sim.NpcSwing(_e); return Status.Success; }   // down its strike: no aiming again
            _dir = Geo.SafeNormalize(_sim.Players[Target].Pos - _e.Pos, _dir);
            _sim.NpcShoot(_e, _dir);
            return Status.Success;
        }

        internal Status Brace()
        {
            _charged = 0f; _hit = 0;
            return Status.Success;
        }

        /// Straight down the strike its windup announced at ChargeSpeed, ChargeDistance and no further; anyone it touches on
        /// the strike is hit once (one pushed aside off it is not, SPEC-v4 §5.1). Done when blocked or the distance is run.
        internal Status Charge()
        {
            float step = System.MathF.Min(Def.ChargeSpeed * SimConstants.Dt, Def.ChargeDistance - _charged);
            Vector2 next = _sim.Walk(_e.Pos, _dir * (step / SimConstants.Dt), _e.Radius, npc: true);
            float moved = Vector2.Distance(_e.Pos, next);
            _e.Pos = next; _charged += moved;
            float pr = _sim.C.Player.Radius;
            for (int i = 0; i < _sim.Players.Length; i++)
            {
                var p = _sim.Players[i];
                if ((_hit & 1 << i) == 0 && Vector2.Distance(p.Pos, _e.Pos) <= _e.Radius + pr && _e.Strike.Hits(p.Pos, pr) && _sim.NpcHit(_e, p))
                    _hit |= 1 << i;
            }
            Blocked = moved < step * 0.5f;
            return Blocked || _charged >= Def.ChargeDistance - 1e-3f ? Status.Success : Status.Running;
        }

        void Move(Vector2 toward)
        {
            Vector2 dir = Geo.SafeNormalize(toward, Vector2.Zero);
            if (dir == Vector2.Zero) return;
            _e.Pos = _sim.Walk(_e.Pos, dir * Def.Speed * _e.Statuses.SpeedMultiplier(), _e.Radius, npc: true);
        }
    }
}
