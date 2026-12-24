using System;
using System.Collections.Generic;
using System.Numerics;
using EG.AI.Learning;
using EG.Core;

namespace EG.AI
{
    /// The boss's brain (SPEC-v2 §4, plan §3.5). Arms are the boss's own attacks (every phase) plus the shared counters.
    /// Each decision reads the telemetry context, narrows the arms with the phase and the fairness rules and hands them
    /// to the policy's chooser (Choosers.cs: LinUCB, the `Random` baseline or the `Bt` rule tree); whichever chose,
    /// the bandit learns from the reward that arrives `Reward.Delay` s after the attack's recovery.
    /// Deterministic for a given seed and input stream.
    /// It keeps its own telemetry, fed by the sim's hooks (IBossBrain).
    public sealed class BossBrain : IBossBrain
    {
        /// A decision waiting for its reward, and how the fight looked when it started.
        sealed class Pending
        {
            public BossDecision D;
            public float DamageToPlayers, BossDamageBefore;
            public bool[] Alive, Melee, Measured, MovedOut;
        }

        public ushort[] Arms { get; }
        public readonly bool[] IsCounter;
        public readonly LinUcb Bandit;
        /// Picks among the allowed arms: the policy's own part of the brain.
        public IArmChooser Chooser { get; }
        /// How the players fight (SPEC-v2 §4.2); a new battle starts it afresh.
        public Telemetry Telemetry { get; private set; } = new();
        /// Every pick, oldest first (also the fairness memory).
        public IReadOnlyList<(uint tick, ushort attack)> History => _history;
        public List<BossDecision> Rewarded { get; } = new();

        readonly BossDef _def;
        readonly List<int> _recent = new();
        readonly List<(uint tick, ushort attack)> _history = new();
        readonly List<Pending> _pending = new();
        readonly Queue<(uint tick, int amount)> _bossHits = new();
        /// The arms with a cooldown: their group and its length in ticks.
        readonly Dictionary<ushort, (string group, uint ticks)> _cooldowns = new();
        static readonly uint WindowTicks = Ticks.From(Reward.Window), KeepTicks = Ticks.From(20f);

        /// The boss these arms belong to: a new boss brings a new brain (only the shared counters carry over).
        public BossDef Boss => _def;

        public BossBrain(Content c, int seed) : this(c, c.Boss, seed) { }

        /// `model`: the reward model a `Model` boss asks (required for that policy, unused otherwise).
        public BossBrain(Content c, BossDef boss, int seed, IRewardModel model = null)
        {
            _def = boss;
            (Arms, IsCounter) = ArmsOf(c, boss);
            foreach (var id in Arms)
            {
                var a = c.Attack(id);
                if (a.Cooldown > 0f) _cooldowns[id] = (string.IsNullOrEmpty(a.CooldownGroup) ? a.Key : a.CooldownGroup, Ticks.From(a.Cooldown));
            }
            Bandit = new LinUcb(Arms.Length, Telemetry.Dim, boss.Alpha, seed);
            Chooser = boss.Policy switch
            {
                BossPolicy.Random => new RandomChooser(seed),
                BossPolicy.Bt => new BtChooser(c, boss, Arms, IsCounter, seed),
                BossPolicy.Model => new ModelChooser(model ?? throw new InvalidOperationException($"{boss.Key} decides by a model, but none was given"),
                                                     Arms.Length, boss.Explore, seed),
                _ => new LinUcbChooser(Bandit),
            };
        }

        /// A boss's arms in the brain's order: its own attacks, phase by phase, then the shared counters. A trained model's
        /// outputs follow this order (the model card lists it; T32 checks it at startup).
        public static (ushort[] arms, bool[] isCounter) ArmsOf(Content c, BossDef boss)
        {
            var arms = new List<ushort>(); var counter = new List<bool>();
            foreach (var ph in boss.Phases)
                foreach (var id in ph.Attacks)
                    if (!arms.Contains(id) && Array.IndexOf(c.Counters, id) < 0) { arms.Add(id); counter.Add(false); }
            foreach (var id in c.Counters)
                if (!arms.Contains(id) && c.Attack(id) != null) { arms.Add(id); counter.Add(true); }
            return (arms.ToArray(), counter.ToArray());
        }

        /// The shared counters' learning, for the save. The boss's own arms stay behind: the next boss starts them fresh.
        public List<CounterMemory> ExportCounters()
        {
            var list = new List<CounterMemory>();
            for (int a = 0; a < Arms.Length; a++)
                if (IsCounter[a]) { var (aInv, b) = Bandit.GetArm(a); list.Add(new CounterMemory { attack = Arms[a], aInv = aInv, b = b }); }
            return list;
        }

        public void ImportCounters(List<CounterMemory> memory)
        {
            if (memory == null) return;
            foreach (var m in memory)
            {
                int a = Array.IndexOf(Arms, m.attack);
                if (a >= 0 && IsCounter[a]) Bandit.SetArm(a, m.aInv, m.b);
            }
        }

        /// A new battle with the same boss: what it learned stays, rewards still owed to the last battle are dropped.
        public void NewBattle() { _pending.Clear(); _bossHits.Clear(); Rewarded.Clear(); Telemetry = new Telemetry(); }

        /// Allowed arms: the current phase's own attacks and every counter, then
        /// the same arm at most twice in a row and at least one own attack in every three picks, and none `cooling` (T101).
        /// Never empty: if the rules rule out everything, the phase's own attacks that are not cooling stay (ContentValidator:
        /// every phase has an attack without a cooldown), and failing those the phase's own attacks.
        public static bool[] Mask(ushort[] arms, bool[] isCounter, ushort[] phase, IReadOnlyList<int> recent, bool[] cooling = null)
        {
            int n = recent.Count;
            int twice = n >= 2 && recent[n - 1] == recent[n - 2] ? recent[n - 1] : -1;
            bool twoCounters = n >= 2 && isCounter[recent[n - 1]] && isCounter[recent[n - 2]];
            var m = new bool[arms.Length]; bool any = false;
            for (int a = 0; a < arms.Length; a++)
            {
                bool inPhase = isCounter[a] || Array.IndexOf(phase, arms[a]) >= 0;
                m[a] = inPhase && a != twice && !(twoCounters && isCounter[a]) && !(cooling != null && cooling[a]);
                any |= m[a];
            }
            if (!any) for (int a = 0; a < arms.Length; a++) any |= m[a] = !isCounter[a] && Array.IndexOf(phase, arms[a]) >= 0 && !(cooling != null && cooling[a]);
            if (!any) for (int a = 0; a < arms.Length; a++) m[a] = !isCounter[a] && Array.IndexOf(phase, arms[a]) >= 0;
            return m;
        }

        /// The arms whose cooldown has not run out at `tick`: their group was picked less than its cooldown before
        /// (from the brain's own history: an attack starts on the tick it is decided). Null when no arm has one.
        bool[] Cooling(uint tick)
        {
            if (_cooldowns.Count == 0) return null;
            var m = new bool[Arms.Length];
            for (int a = 0; a < Arms.Length; a++)
            {
                if (!_cooldowns.TryGetValue(Arms[a], out var mine)) continue;
                for (int i = _history.Count - 1; i >= 0 && tick - _history[i].tick < mine.ticks; i--)   // a new battle's ticks start again: an older one ends the scan
                    if (_cooldowns.TryGetValue(_history[i].attack, out var used) && used.group == mine.group) { m[a] = true; break; }
            }
            return m;
        }

        public BossDecision Decide(CombatSim sim)
        {
            var features = Features.Build(Telemetry, sim);
            return Decide(sim.Tick, Telemetry.Context(sim), sim.BossRules.Phases[sim.Boss.Phase - 1].Attacks, features);
        }

        /// One decision for context `x` among the phase's attacks and the counters. A `Model` chooser is handed `features`
        /// (the final boss's context) instead, and its predictions are the decision's scores.
        public BossDecision Decide(uint tick, float[] x, ushort[] phase, float[] features = null)
        {
            var allowed = Mask(Arms, IsCounter, phase, _recent, Cooling(tick));
            var model = Chooser as ModelChooser;
            int arm = Chooser.Choose(tick, model != null ? features : x, allowed, _recent.Count > 0 ? _recent[_recent.Count - 1] : -1);
            _recent.Add(arm);
            if (_recent.Count > 2) _recent.RemoveAt(0);
            _history.Add((tick, Arms[arm]));
            return new BossDecision { Tick = tick, Arm = arm, Attack = Arms[arm], Context = x, Features = features, Allowed = allowed,
                                     Scores = model != null ? Array.ConvertAll(model.Scores, s => (double)s) : Bandit.Scores(x) };
        }

        /// The decided attack is running: remember when its reward is due and how the fight looked before it.
        public void Started(CombatSim sim, BossDecision d)
        {
            if (sim.Boss.Current == null) return;
            d.AttackEnd = sim.Boss.Current.End;
            d.RewardTick = d.AttackEnd + Ticks.From(Reward.Delay);
            int n = sim.Players.Length;
            var w = new Pending { D = d, BossDamageBefore = BossDamage(d.Tick > WindowTicks ? d.Tick - WindowTicks : 0, d.Tick),
                                  Alive = new bool[n], Melee = new bool[n], Measured = new bool[n], MovedOut = new bool[n] };
            for (int i = 0; i < n; i++) { w.Alive[i] = sim.Players[i].Alive; w.Melee[i] = IsMelee(sim, sim.Players[i]); }
            _pending.Add(w);
        }

        /// Boss damage to players goes to the newest attack.
        public void OnPlayerDamaged(int amount) { if (_pending.Count > 0) _pending[_pending.Count - 1].DamageToPlayers += amount; }

        public void OnDash(uint tick, int slot) => Telemetry.OnDash(tick, slot);

        public float[] BattleBehaviour(int slot) => Telemetry.Battle(slot);

        public void OnBossDamaged(CombatSim sim, int amount, int sourceSlot, ushort def)
        {
            _bossHits.Enqueue((sim.Tick, amount));
            if (sourceSlot >= 0)
                Telemetry.OnBossDamage(sim.Tick, amount, Vector2.Distance(sim.Players[sourceSlot].Pos, sim.Boss.Pos) - sim.Boss.Radius, sim.C.Spell(def)?.Family, sourceSlot);
        }

        /// End of every sim step: sample the players' spacing, see where pushed or pulled players landed, pay out due rewards.
        public void Step(CombatSim sim)
        {
            uint tick = sim.Tick;
            Telemetry.Sample(tick, sim.Players, sim.Boss.Pos);
            while (_bossHits.Count > 0 && tick - _bossHits.Peek().tick > KeepTicks) _bossHits.Dequeue();
            for (int k = 0; k < _pending.Count; k++)
            {
                var w = _pending[k]; var d = w.D;
                for (int i = 0; i < sim.Players.Length; i++)
                {
                    var p = sim.Players[i];
                    if (w.Measured[i] || !w.Alive[i] || p.DisplaceStart < d.Tick || p.DisplaceStart == 0 || p.IsDisplaced(tick)) continue;
                    w.Measured[i] = true;
                    w.MovedOut[i] = IsMelee(sim, p) != w.Melee[i];
                }
                if (tick < d.RewardTick) continue;
                int displaced = 0, moved = 0, maxHp = 0;
                for (int i = 0; i < sim.Players.Length; i++)
                {
                    maxHp += sim.Players[i].MaxHp;
                    if (w.Measured[i]) { displaced++; if (w.MovedOut[i]) moved++; }
                }
                d.Reward = Reward.Compute(_def, w.DamageToPlayers, maxHp, w.BossDamageBefore, BossDamage(d.RewardTick - WindowTicks, d.RewardTick), displaced, moved);
                Bandit.Update(d.Arm, d.Context, d.Reward);
                Rewarded.Add(d);
                _pending.RemoveAt(k--);
            }
        }

        static bool IsMelee(CombatSim sim, PlayerState p) =>
            Vector2.Distance(p.Pos, sim.Boss.Pos) - sim.Boss.Radius <= Telemetry.MeleeRange;

        float BossDamage(uint from, uint to)
        {
            float sum = 0f;
            foreach (var (t, amount) in _bossHits) if (t >= from && t < to) sum += amount;
            return sum;
        }
    }
}
