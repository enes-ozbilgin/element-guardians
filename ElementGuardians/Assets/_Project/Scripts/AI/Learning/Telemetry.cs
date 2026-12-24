using System;
using System.Collections.Generic;
using System.Numerics;
using EG.Core;

namespace EG.AI.Learning
{
    /// The boss's view of how the players fight (SPEC-v2 §4.2): an 8-value context over the last 8 s,
    /// each value in [0, 1]. Fed by the sim; read by the boss brain when it picks an attack.
    /// T28: the same measures per player too (Window, for Features) and over the whole battle (Battle, for the campaign profile).
    public sealed class Telemetry
    {
        public const int Dim = 8;
        public const float WindowSeconds = 8f, MeleeRange = 3f, DistanceScale = 12f, DashRateScale = 0.5f;
        static readonly uint WindowTicks = Ticks.From(WindowSeconds);

        public const int MaxSlots = 4;

        readonly Queue<(uint tick, float amount, bool melee, SpellFamily? family, int slot)> _hits = new();
        readonly Queue<(uint tick, int slot)> _dashes = new();
        readonly Queue<(uint tick, float toBoss, float pair)> _samples = new();
        readonly Queue<(uint tick, int slot, float toBoss)> _own = new();   // each living player's distance to the boss, every tick
        readonly Sums[] _battle = new Sums[MaxSlots];

        /// One player's whole battle so far.
        sealed class Sums { public float Damage, Melee, Projectile, Beam, ToBoss; public int Dashes, Samples; }

        Sums BattleOf(int slot) => slot >= 0 && slot < MaxSlots ? _battle[slot] ??= new Sums() : null;

        /// Damage a player dealt to the boss. `edgeDistance` is from the player to the boss's surface;
        /// `family` is null for damage that is not a spell hit (burn ticks, statuses). `slot`: whose (-1: not known).
        public void OnBossDamage(uint tick, float amount, float edgeDistance, SpellFamily? family, int slot = -1)
        {
            bool melee = edgeDistance <= MeleeRange;
            _hits.Enqueue((tick, amount, melee, family, slot));
            var b = BattleOf(slot);
            if (b == null) return;
            b.Damage += amount;
            if (melee) b.Melee += amount;
            if (family == SpellFamily.Projectile) b.Projectile += amount; else if (family == SpellFamily.Beam) b.Beam += amount;
        }

        public void OnDash(uint tick, int slot = -1)
        {
            _dashes.Enqueue((tick, slot));
            var b = BattleOf(slot);
            if (b != null) b.Dashes++;
        }

        /// Once per tick: mean distance of the living players to the boss centre, and mean distance between them.
        public void Sample(uint tick, PlayerState[] players, Vector2 bossPos)
        {
            float toBoss = 0f, pair = 0f; int alive = 0, pairs = 0;
            for (int i = 0; i < players.Length; i++)
            {
                if (!players[i].Alive) continue;
                alive++;
                float d = Vector2.Distance(players[i].Pos, bossPos);
                toBoss += d;
                var b = BattleOf(i);
                if (b != null) { _own.Enqueue((tick, i, d)); b.ToBoss += d; b.Samples++; }
                for (int j = i + 1; j < players.Length; j++)
                    if (players[j].Alive) { pair += Vector2.Distance(players[i].Pos, players[j].Pos); pairs++; }
            }
            if (alive > 0) _samples.Enqueue((tick, toBoss / alive, pairs > 0 ? pair / pairs : 0f));
            Prune(tick);
        }

        public float[] Context(CombatSim sim) => Context(sim.Tick, sim.Boss.MaxHp > 0 ? sim.Boss.Hp / (float)sim.Boss.MaxHp : 0f);

        /// x1 melee share, x2 distance to boss, x3 projectile share, x4 beam share, x5 dash rate,
        /// x6 distance between players, x7 boss health, x8 bias.
        public float[] Context(uint tick, float bossHealth)
        {
            Prune(tick);
            float total = 0f, melee = 0f, projectile = 0f, beam = 0f;
            foreach (var h in _hits)
            {
                total += h.amount;
                if (h.melee) melee += h.amount;
                if (h.family == SpellFamily.Projectile) projectile += h.amount;
                else if (h.family == SpellFamily.Beam) beam += h.amount;
            }
            float toBoss = 0f, pair = 0f;
            foreach (var s in _samples) { toBoss += s.toBoss; pair += s.pair; }
            int n = Math.Max(1, _samples.Count);
            float Share(float part) => total > 0f ? part / total : 0f;
            float Unit(float v) => Math.Clamp(v, 0f, 1f);
            return new[]
            {
                Unit(Share(melee)),
                Unit(toBoss / n / DistanceScale),
                Unit(Share(projectile)),
                Unit(Share(beam)),
                Unit(_dashes.Count / WindowSeconds / DashRateScale),
                Unit(pair / n / DistanceScale),
                Unit(bossHealth),
                1f,
            };
        }

        /// Mean distance between the living players over the window, over DistanceScale, in [0, 1].
        public float Pair(uint tick)
        {
            Prune(tick);
            float pair = 0f;
            foreach (var s in _samples) pair += s.pair;
            return Math.Clamp(pair / Math.Max(1, _samples.Count) / DistanceScale, 0f, 1f);
        }

        /// One player's last 8 s into v[at..at+5]: melee share, distance to the boss, projectile share, beam share, dash rate
        /// (CharacterState.ProfileDim values, each in [0, 1]; zero for a player with nothing in the window).
        public void Window(int slot, uint tick, float[] v, int at)
        {
            Prune(tick);
            float total = 0f, melee = 0f, projectile = 0f, beam = 0f, toBoss = 0f; int dashes = 0, n = 0;
            foreach (var h in _hits)
            {
                if (h.slot != slot) continue;
                total += h.amount;
                if (h.melee) melee += h.amount;
                if (h.family == SpellFamily.Projectile) projectile += h.amount; else if (h.family == SpellFamily.Beam) beam += h.amount;
            }
            foreach (var d in _dashes) if (d.slot == slot) dashes++;
            foreach (var o in _own) if (o.slot == slot) { toBoss += o.toBoss; n++; }
            Behaviour(total, melee, projectile, beam, n > 0 ? toBoss / n : 0f, dashes / WindowSeconds, v, at);
        }

        /// One player's whole battle, in Window's order (the campaign profile folds it in); null if they were never in it.
        public float[] Battle(int slot)
        {
            var b = slot >= 0 && slot < MaxSlots ? _battle[slot] : null;
            if (b == null || b.Samples == 0) return null;
            var v = new float[CharacterState.ProfileDim];
            Behaviour(b.Damage, b.Melee, b.Projectile, b.Beam, b.ToBoss / b.Samples, b.Dashes / (b.Samples * SimConstants.Dt), v, 0);
            return v;
        }

        static void Behaviour(float total, float melee, float projectile, float beam, float toBoss, float dashesPerSecond, float[] v, int at)
        {
            float Share(float part) => total > 0f ? Math.Clamp(part / total, 0f, 1f) : 0f;
            v[at] = Share(melee);
            v[at + 1] = Math.Clamp(toBoss / DistanceScale, 0f, 1f);
            v[at + 2] = Share(projectile);
            v[at + 3] = Share(beam);
            v[at + 4] = Math.Clamp(dashesPerSecond / DashRateScale, 0f, 1f);
        }

        void Prune(uint tick)
        {
            bool Old(uint t) => t + WindowTicks <= tick;
            while (_hits.Count > 0 && Old(_hits.Peek().tick)) _hits.Dequeue();
            while (_dashes.Count > 0 && Old(_dashes.Peek().tick)) _dashes.Dequeue();
            while (_samples.Count > 0 && Old(_samples.Peek().tick)) _samples.Dequeue();
            while (_own.Count > 0 && Old(_own.Peek().tick)) _own.Dequeue();
        }
    }
}
