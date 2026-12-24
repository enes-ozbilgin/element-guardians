using EG.AI.BehaviorTree;
using EG.AI.Learning;
using EG.Core;

namespace EG.AI
{
    /// Picks one of the allowed arms (plan §3.5). The boss brain around it keeps the telemetry, the fairness mask,
    /// the delayed reward and the decision record, so every chooser goes down the same path and is judged the same way.
    public interface IArmChooser
    {
        /// `x`: the telemetry context; `allowed`: the fairness mask (never empty); `last`: the previous pick, -1 for none.
        int Choose(uint tick, float[] x, bool[] allowed, int last);
    }

    /// v2's learner: the arm with the highest upper confidence bound.
    public sealed class LinUcbChooser : IArmChooser
    {
        readonly LinUcb _bandit;
        public LinUcbChooser(LinUcb bandit) => _bandit = bandit;
        public int Choose(uint tick, float[] x, bool[] allowed, int last) => _bandit.Choose(x, allowed);
    }

    /// The final boss (SPEC-v3 §6.1): the allowed arm with the highest predicted reward; with probability `explore`
    /// (BossDef.Explore, seeded) a uniform allowed arm instead, so one strategy does not always meet the same answer.
    /// `x` is the Features vector. Ties go to the lower arm.
    public sealed class ModelChooser : IArmChooser
    {
        readonly IRewardModel _model;
        readonly float _explore;
        readonly System.Random _rng;
        /// The model's prediction for every arm at the last decision (the decision record keeps it).
        public float[] Scores { get; }

        public ModelChooser(IRewardModel model, int arms, float explore, int seed)
        {
            _model = model; _explore = explore; _rng = new System.Random(seed * 31 + 7); Scores = new float[arms];
        }

        public int Choose(uint tick, float[] x, bool[] allowed, int last)
        {
            _model.Predict(x, Scores);
            if (_explore > 0f && _rng.NextDouble() < _explore)
            {
                int count = 0; foreach (bool a in allowed) if (a) count++;
                int k = _rng.Next(count);
                for (int a = 0; a < allowed.Length; a++) if (allowed[a] && k-- == 0) return a;
            }
            int best = -1;
            for (int a = 0; a < allowed.Length; a++) if (allowed[a] && (best < 0 || Scores[a] > Scores[best])) best = a;
            return best;
        }
    }

    /// The learning experiments' baseline: uniform over the allowed arms.
    public sealed class RandomChooser : IArmChooser
    {
        readonly System.Random _rng;
        public RandomChooser(int seed) => _rng = new System.Random(seed * 31 + 7);

        public int Choose(uint tick, float[] x, bool[] allowed, int last)
        {
            int count = 0; foreach (bool a in allowed) if (a) count++;
            int k = _rng.Next(count);
            for (int a = 0; a < allowed.Length; a++) if (allowed[a] && k-- == 0) return a;
            return -1;
        }
    }

    /// Bosses 1–4 (SPEC-v3 §4.3): a rule tree over the telemetry. The counter that answers how the players fight
    /// (melee-heavy: the quake wave; otherwise far away: the vortex, projectile-heavy: the mirror, beam-heavy: the
    /// prism), never the one it just used; else the phase's own attacks, seeded, all weighted alike. The cues are
    /// BossDef's MeleeCue, FarCue, ProjectileCue and BeamCue. Counters are told apart by their first emitter.
    public sealed class BtChooser : IArmChooser, IBlackboard
    {
        readonly BossDef _def;
        readonly bool[] _isCounter;
        readonly int _quake = -1, _vortex = -1, _mirror = -1, _prism = -1;
        readonly System.Random _rng;
        float[] _x;
        bool[] _allowed;
        int _last, _pick;

        public Node<BtChooser> Tree { get; }
        public uint Now { get; private set; }

        public BtChooser(Content c, BossDef def, ushort[] arms, bool[] isCounter, int seed)
        {
            _def = def; _isCounter = isCounter; _rng = new System.Random(seed * 31 + 7);
            for (int a = 0; a < arms.Length; a++)
            {
                var em = isCounter[a] ? c.Attack(arms[a])?.Emitters : null;
                if (em == null || em.Length == 0) continue;
                if (em[0].Pattern == PatternKind.Shove) { if (em[0].Push > 0f) _quake = a; else if (em[0].Push < 0f) _vortex = a; }
                else if (em[0].Pattern == PatternKind.Mirror) _mirror = a;
                else if (em[0].Pattern == PatternKind.Prism) _prism = a;
            }
            Tree = new Selector<BtChooser>("bt",
                new Selector<BtChooser>("counter",
                    new Sequence<BtChooser>("melee", MeleeHeavy(), new Action<BtChooser>("quake wave", b => b.Counter(b._quake))),
                    new Sequence<BtChooser>("ranged", new Inverter<BtChooser>("not melee", MeleeHeavy()),
                        new Selector<BtChooser>("answer",
                            new Sequence<BtChooser>("far", new Condition<BtChooser>("players far", b => b._x[1] >= b._def.FarCue), new Action<BtChooser>("vortex", b => b.Counter(b._vortex))),
                            new Sequence<BtChooser>("projectiles", new Condition<BtChooser>("projectile heavy", b => b._x[2] >= b._def.ProjectileCue), new Action<BtChooser>("mirror", b => b.Counter(b._mirror))),
                            new Sequence<BtChooser>("beams", new Condition<BtChooser>("beam heavy", b => b._x[3] >= b._def.BeamCue), new Action<BtChooser>("prism", b => b.Counter(b._prism)))))),
                new Action<BtChooser>("own attacks", b => b.Own()));
        }

        static Node<BtChooser> MeleeHeavy() => new Condition<BtChooser>("melee heavy", b => b._x[0] >= b._def.MeleeCue);

        public int Choose(uint tick, float[] x, bool[] allowed, int last)
        {
            Now = tick; _x = x; _allowed = allowed; _last = last; _pick = -1;
            Tree.Tick(this);
            return _pick;
        }

        Status Counter(int arm)
        {
            if (arm < 0 || !_allowed[arm] || arm == _last) return Status.Failure;
            _pick = arm;
            return Status.Success;
        }

        /// One of the allowed own attacks; if the mask left none, any allowed arm.
        Status Own()
        {
            int own = 0, any = 0;
            for (int a = 0; a < _allowed.Length; a++) if (_allowed[a]) { any++; if (!_isCounter[a]) own++; }
            int k = _rng.Next(own > 0 ? own : any);
            for (int a = 0; a < _allowed.Length; a++)
                if (_allowed[a] && (own == 0 || !_isCounter[a]) && k-- == 0) { _pick = a; return Status.Success; }
            return Status.Failure;
        }
    }
}
