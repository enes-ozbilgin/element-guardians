using System.Linq;
using System.Numerics;
using EG.AI;
using EG.Core;
using EG.AI.Learning;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// boss-learning (SPEC-v2 §4): the context vector the boss decides on, from the last 8 s of play.
    public class TelemetryTests
    {
        const ushort Slash = 601, SwordT1 = 704;

        static CombatSim Duo(Element e = Element.Air)
        {
            var c = Build();
            c.Add(new SpellDef { Id = Slash, Key = "sword.combo", Element = Element.None, Family = SpellFamily.Melee, Cooldown = 0.3f,
                Range = 1.8f, ArcDeg = 100, Damage = 10, ComboSteps = 3, ComboWindow = 0.8f });
            c.Add(new WeaponDef { Id = SwordT1, Key = "sword.t1", Kind = WeaponKind.Sword, LeftSpell = Slash, RightSpell = Slash });
            c.Boss.Policy = BossPolicy.LinUcb;   // the telemetry lives in the learning brain (T13); attacks stay off (FirstAttackDelay)
            return new CombatSim(c, e, e, 7, 100);
        }

        static float[] Context(CombatSim sim) => ((BossBrain)sim.Brain).Telemetry.Context(sim);

        /// Both players press `spell` at the boss every 16 ticks for `seconds`.
        static void Attack(CombatSim sim, ushort spell, float seconds)
        {
            byte presses = 0;
            for (int t = 0; t < seconds * SimConstants.TickRate; t++)
            {
                if (t % 16 == 0) presses++;
                for (int i = 0; i < 2; i++) Hold(sim, i, spell, sim.Boss.Pos, presses);
                sim.Step();
            }
        }

        [Test] public void SwordFightersReadAsMelee()
        {
            var sim = Duo();
            sim.Equip(0, SwordT1); sim.Equip(1, SwordT1);
            sim.Players[0].Pos = new Vector2(-0.8f, 0f); sim.Players[1].Pos = new Vector2(0.8f, 0f);   // hugging the boss at (0, 2)
            Attack(sim, Slash, 4f);
            var x = Context(sim);
            Assert.AreEqual(Telemetry.Dim, x.Length);
            Assert.GreaterOrEqual(x[0], 0.9f, "x1 melee share");
            Assert.AreEqual(0f, x[2], 1e-5f, "x3 projectile share");
            Assert.AreEqual(0f, x[3], 1e-5f, "x4 beam share");
            Assert.Less(x[1], 0.25f, "x2 close to the boss");
            Assert.AreEqual(1f, x[7], "x8 bias");
        }

        [Test] public void CastersAtRangeReadAsRanged()
        {
            var sim = Duo(Element.Fire);
            sim.Players[0].Pos = new Vector2(-6, -5); sim.Players[1].Pos = new Vector2(6, -5);          // ~9.2 m from the boss
            Attack(sim, EmberBolt, 4f);
            var x = Context(sim);
            Assert.GreaterOrEqual(x[1], 0.6f, "x2 distance / 12 m");
            Assert.AreEqual(0f, x[0], 1e-5f, "x1 melee share");
            Assert.GreaterOrEqual(x[2], 0.9f, "x3 projectile share (burn ticks are neither)");
            Assert.AreEqual(1f, x[5], 1e-5f, "x6 players 12 m apart, clamped to 1");
        }

        [Test] public void OldEventsLeaveTheEightSecondWindow()
        {
            var sim = Duo();
            sim.Equip(0, SwordT1); sim.Equip(1, SwordT1);
            sim.Players[0].Pos = new Vector2(-0.8f, 0f); sim.Players[1].Pos = new Vector2(0.8f, 0f);
            Attack(sim, Slash, 2f);
            Assert.Greater(Context(sim)[0], 0.9f);
            RunSilent(sim, 9 * SimConstants.TickRate);
            Assert.AreEqual(0f, Context(sim)[0], 1e-5f, "no damage in the last 8 s: shares are 0");
        }

        [Test] public void DashRateBossHealthAndOnlyLivingPlayersCount()
        {
            var sim = Duo();
            sim.Players[0].Pos = new Vector2(0, -6); sim.Players[1].Pos = new Vector2(0, -6);
            Baseline(sim, 0);
            for (byte d = 1; d <= 2; d++)
            {
                sim.SetInput(0, new InputIntent { Seq = sim.Tick + 1, ClientTick = sim.Tick, Aim = new Vector2(0, 5), DashPresses = d });
                RunSilent(sim, 105);                                        // 3.5 s: past the 3 s dash cooldown, both dashes stay inside 8 s
            }
            sim.Boss.Hp = 450;
            var x = Context(sim);
            Assert.AreEqual(0.5f, x[4], 0.01f, "2 dashes in 8 s = 0.25/s, / 0.5");
            Assert.AreEqual(0.25f, x[6], 1e-4f, "x7 boss health");

            sim.Players[1].Hp = 0; sim.Step();                             // P2 dies: distances come from P1 alone
            RunSilent(sim, 9 * SimConstants.TickRate);
            Assert.AreEqual(0f, Context(sim)[5], 1e-5f, "no pair with one survivor");
        }
    }

    /// The bandit itself (T13), on synthetic data: no sim, no game rules.
    public class LinUcbTests
    {
        const int Arms = 4, D = 8;

        /// A "play style": one dominant feature (0..3) out of four, plus noise and the bias term.
        static float[] Style(System.Random rng, out int style)
        {
            style = rng.Next(Arms);
            var x = new float[D];
            for (int i = 0; i < D - 1; i++) x[i] = (float)rng.NextDouble() * 0.2f;
            x[style] += 0.8f;
            x[D - 1] = 1f;
            return x;
        }

        /// Linear reward: arm k pays off on feature k (the counter to that style), plus a little noise.
        static float Reward(System.Random rng, int arm, float[] x) =>
            0.1f + 0.8f * x[arm] + ((float)rng.NextDouble() - 0.5f) * 0.1f;

        [Test] public void LearnsTheBestArmPerContext()
        {
            var bandit = new LinUcb(Arms, D, 0.6f, 1);
            var rng = new System.Random(5);
            int hits = 0;
            for (int t = 0; t < 400; t++)
            {
                var x = Style(rng, out int best);
                int arm = bandit.Choose(x);
                if (t >= 300 && arm == best) hits++;
                bandit.Update(arm, x, Reward(rng, arm, x));
            }
            Assert.GreaterOrEqual(hits, 90, "best arm in the last 100 rounds");
        }

        static int[] Run(int seed)
        {
            var bandit = new LinUcb(Arms, D, 0.6f, seed);
            var rng = new System.Random(5);
            var picks = new int[100];
            for (int t = 0; t < picks.Length; t++)
            {
                var x = Style(rng, out _);
                picks[t] = bandit.Choose(x);
                bandit.Update(picks[t], x, Reward(rng, picks[t], x));
            }
            return picks;
        }

        [Test] public void SameSeedSameChoices()
        {
            CollectionAssert.AreEqual(Run(3), Run(3));
            // all arms tie on the first call, so the seed has to matter there
            var firsts = new System.Collections.Generic.HashSet<int>();
            for (int s = 0; s < 10; s++) firsts.Add(new LinUcb(Arms, D, 0.6f, s).Choose(new float[] { 0, 0, 0, 0, 0, 0, 0, 1 }));
            Assert.Greater(firsts.Count, 1, "ties are broken by the seeded RNG, not by arm order");
        }

        [Test] public void MaskedArmIsNeverChosen()
        {
            var bandit = new LinUcb(Arms, D, 0.6f, 1);
            var rng = new System.Random(5);
            var allowed = new[] { true, true, false, true };
            for (int t = 0; t < 300; t++)
            {
                var x = Style(rng, out _);
                int arm = bandit.Choose(x, allowed);
                Assert.AreNotEqual(2, arm);
                bandit.Update(arm, x, Reward(rng, arm, x));
            }
            Assert.AreEqual(-1, bandit.Choose(new float[D], new bool[Arms]), "nothing allowed");
        }

        [Test] public void SaveLoadKeepsScores()
        {
            var bandit = new LinUcb(Arms, D, 0.6f, 1);
            var rng = new System.Random(5);
            for (int t = 0; t < 50; t++)
            {
                var x = Style(rng, out _);
                int arm = bandit.Choose(x);
                bandit.Update(arm, x, Reward(rng, arm, x));
            }
            var json = UnityEngine.JsonUtility.ToJson(bandit.Save());
            var copy = new LinUcb(Arms, D, 0.6f, 1);
            copy.Load(UnityEngine.JsonUtility.FromJson<LinUcb.State>(json));
            var probe = Style(rng, out _);
            var a = bandit.Scores(probe); var b = copy.Scores(probe);
            for (int k = 0; k < Arms; k++) Assert.AreEqual(a[k], b[k], 1e-9, $"arm {k}");
            Assert.AreNotEqual(new LinUcb(Arms, D, 0.6f, 1).Scores(probe)[0], a[0], "the probe sees learned state");
        }
    }

    /// T16: the boss picks attacks with LinUCB under the fairness rules and learns from a delayed reward (SPEC-v2 §4.3-4.5).
    public class BossBrainTests
    {
        static CombatSim Learner(int seed, BossPolicy policy = BossPolicy.LinUcb)
        {
            var c = WithCounters(Build());
            c.Boss.Policy = policy; c.Boss.FirstAttackDelay = 1f;
            c.Boss.MaxHp = 100000; c.ElementOf(Element.Fire).MaxHp = 100000;   // a long fight: decisions, not a result
            return new CombatSim(c, Element.Fire, Element.Fire, seed, 100);
        }

        /// Both players keep throwing ember bolts at the boss from range; the brain's rewards are collected.
        static System.Collections.Generic.List<BossDecision> Fight(CombatSim sim, float seconds)
        {
            var rewarded = new System.Collections.Generic.List<BossDecision>();
            byte presses = 0;
            for (int t = 0; t < seconds * SimConstants.TickRate && sim.Outcome == Outcome.None; t++)
            {
                if (t % 16 == 0) presses++;
                for (int i = 0; i < 2; i++) if (sim.Players[i].Alive) Hold(sim, i, EmberBolt, sim.Boss.Pos, presses);
                sim.Step();
                rewarded.AddRange(sim.Brain.Rewarded);
            }
            return rewarded;
        }

        [Test] public void ClassicBossHasNoBrain() => Assert.IsNull(Sim().Brain, "v1 content keeps the v1 attack picker");

        [Test] public void SameSeedSameDecisions()   // AC-L5
        {
            CombatSim a = Learner(3), b = Learner(3);
            Fight(a, 90); Fight(b, 90);
            Assert.GreaterOrEqual(a.Brain.History.Count, 10);
            CollectionAssert.AreEqual(a.Brain.History, b.Brain.History);
        }

        [Test] public void FairnessRulesHoldInAFight([Values(BossPolicy.LinUcb, BossPolicy.Random)] BossPolicy policy)
        {
            var sim = Learner(5, policy);
            Fight(sim, 150);
            var h = sim.Brain.History;
            Assert.GreaterOrEqual(h.Count, 20);
            for (int i = 2; i < h.Count; i++)
            {
                Assert.IsFalse(h[i].attack == h[i - 1].attack && h[i].attack == h[i - 2].attack, $"same arm three times at {i}");
                Assert.IsFalse(sim.C.Counters.Contains(h[i].attack) && sim.C.Counters.Contains(h[i - 1].attack) && sim.C.Counters.Contains(h[i - 2].attack),
                    $"three counters in a row at {i}");
            }
            Assert.IsTrue(h.Any(d => sim.C.Counters.Contains(d.attack)), "counters get picked");
        }

        [Test] public void MaskDropsARepeatedArmAndCountersAfterTwoCounters()
        {
            ushort[] arms = { Volley, CoreBeam, Quake, Mirror };
            bool[] counter = { false, false, true, true };
            ushort[] phase = { Volley, CoreBeam };
            CollectionAssert.AreEqual(new[] { true, true, true, true }, BossBrain.Mask(arms, counter, phase, new int[0]));
            CollectionAssert.AreEqual(new[] { false, true, true, true }, BossBrain.Mask(arms, counter, phase, new[] { 0, 0 }), "third Volley in a row");
            CollectionAssert.AreEqual(new[] { true, true, false, false }, BossBrain.Mask(arms, counter, phase, new[] { 2, 3 }), "two counters: the next is the boss's own");
            CollectionAssert.AreEqual(new[] { true, false, false, false }, BossBrain.Mask(arms, counter, new[] { Volley }, new[] { 2, 3 }), "only the phase's attacks");
            CollectionAssert.AreEqual(new[] { true }, BossBrain.Mask(new[] { Volley }, new[] { false }, new[] { Volley }, new[] { 0, 0 }), "never empty: the phase's attacks stay");
        }

        [Test] public void RewardArrivesOneSecondAfterRecoveryAndIsLogged()
        {
            var sim = Learner(7);
            var rewarded = Fight(sim, 30);
            Assert.IsNotEmpty(rewarded);
            var d = rewarded[0];
            Assert.AreEqual(Telemetry.Dim, d.Context.Length);
            Assert.AreEqual(sim.Brain.Arms.Length, d.Scores.Length);
            Assert.That(d.Reward, Is.InRange(0f, 1f));
            Assert.AreEqual(d.AttackEnd + Ticks.From(1f), d.RewardTick);
            Assert.AreEqual(sim.Brain.History[0].tick, d.Tick);
        }

        [Test] public void RewardFollowsTheSpecFormula()
        {
            var w = new BossDef { W1 = 0.5f, W2 = 0.3f, W3 = 0.2f };
            Assert.AreEqual(0.5f * 0.25f + 0.3f * 0.75f + 0.2f * 0.5f, Reward.Compute(w, 50, 200, 100, 25, 2, 1), 1e-5f);
            Assert.AreEqual(0f, Reward.Compute(w, 0, 200, 0, 40, 0, 0), 1e-5f, "nothing before the attack: no respite term");
            Assert.AreEqual(0f, Reward.Compute(w, 0, 200, 10, 40, 0, 0), 1e-5f, "more damage after: no negative term");
            Assert.AreEqual(1f, Reward.Compute(w, 1000, 200, 100, 0, 1, 1), 1e-5f, "clipped to 1");
        }
    }

    /// T17: the shipped boss against scripted play styles in the bare sim (fast; the AC-L evidence itself comes from
    /// real server + bot processes, Tools/smoke.py melee-only|ranged-only|switch). Health is topped up every tick so a
    /// run is a long sequence of decisions, not a match result.
    public class LearningSimTests
    {
        const ushort Sword = 704, Book = 701;
        public enum Style { Melee, Ranged }

        public sealed class Run { public readonly System.Collections.Generic.List<ushort> Picks = new(); public float DamageToPlayers, DamageToBoss, Reward; }

        /// `styleAt(decision index)` says how the pair plays while the boss makes that decision.
        public static Run Play(int seed, BossPolicy policy, int decisions, System.Func<int, Style> styleAt, System.Action<BossDef> tune = null)
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            c.Boss.Policy = policy;
            tune?.Invoke(c.Boss);
            var sim = new CombatSim(c, new[] { Element.Earth, Element.Water }, seed, 100);   // the smoke scenarios' pair
            var run = new Run();
            var presses = new byte[2]; var dashes = new byte[2]; var held = new ushort[2]; Style current = (Style)(-1);
            for (int t = 0; run.Picks.Count < decisions && t < 20000; t++)
            {
                var style = styleAt(sim.Brain.History.Count);
                if (style != current) { current = style; for (int i = 0; i < 2; i++) sim.Equip(i, style == Style.Melee ? Sword : Book); }
                for (int i = 0; i < 2; i++)
                {
                    // Like BotDriver: keep firing the primary, the secondary every 5 s, a dash every 170 ticks.
                    var p = sim.Players[i];
                    int bt = t + i * 40;
                    // BotDriver's orbit: front half circle at 2.6 m (sword) or 7 m, pausing 0.5 s every 4 s.
                    float orbit = seed * 1.7f + i * 2.1f + bt * 0.35f * SimConstants.Dt;
                    var spot = sim.Boss.Pos + new Vector2(System.MathF.Sin(orbit), -System.MathF.Abs(System.MathF.Cos(orbit))) * (style == Style.Melee ? 2.6f : 7f);
                    var to = spot - p.Pos;
                    var move = bt % 120 < 15 || to.Length() <= 0.3f ? Vector2.Zero : Vector2.Normalize(to);
                    var (primary, secondary) = c.MouseSpells(p.Weapon?.Id ?? 0, p.Element);
                    if (bt % 150 == 0) { held[i] = secondary; presses[i]++; }
                    else if (bt % 150 == 2 || held[i] == 0) { held[i] = primary; presses[i]++; }
                    else if (held[i] == primary && bt % 8 == 0) presses[i]++;
                    if (bt % 170 == 85) dashes[i]++;
                    Baseline(sim, i);
                    sim.SetInput(i, new InputIntent { Seq = (uint)(sim.Tick + 1), ClientTick = sim.Tick, Aim = sim.Boss.Pos, Move = move,
                        HeldSpell = held[i], CastPresses = presses[i], DashPresses = dashes[i] });
                }
                int before = sim.Brain.History.Count;
                sim.Step();
                foreach (var e in sim.Events)
                {
                    if (e.Type == EvType.Damage && e.B == Actor.Boss && e.A >= 0) run.DamageToPlayers += e.F1;
                    if (e.Type == EvType.Damage && e.A == Actor.Boss) run.DamageToBoss += e.F1;
                }
                foreach (var d in sim.Brain.Rewarded) run.Reward += d.Reward;
                if (sim.Brain.History.Count > before) run.Picks.Add(sim.Brain.History[^1].attack);
                foreach (var p in sim.Players) p.Hp = p.MaxHp;
                sim.Boss.Hp = sim.Boss.MaxHp;
            }
            return run;
        }

        static readonly ushort[] RangedCounters = { 1022, 1023, 1024 };
        const ushort QuakeWave = 1021;
        static bool IsCounter(ushort a) => a == QuakeWave || System.Array.IndexOf(RangedCounters, a) >= 0;

        /// Share of `good` among the counter picks in decisions [from, from + count) (SPEC-v2 AC-L1/L2 measure).
        static float CounterShare(System.Collections.Generic.List<ushort> picks, int from, int count, System.Func<ushort, bool> good)
        {
            var c = picks.Skip(from).Take(count).Where(IsCounter).ToList();
            return c.Count == 0 ? 0f : c.Count(good) / (float)c.Count;
        }

        [Test] public void MeleePairTeachesTheQuakeWave([Values(1, 2, 3, 4, 5)] int seed)   // AC-L1 in the bare sim
        {
            var run = Play(seed, BossPolicy.LinUcb, 30, _ => Style.Melee);
            Assert.GreaterOrEqual(CounterShare(run.Picks, 10, 20, a => a == QuakeWave), 0.7f, string.Join(",", run.Picks));
        }

        [Test] public void RangedPairTeachesTheRangedCounters([Values(1, 2, 3, 4, 5)] int seed)   // AC-L2
        {
            var run = Play(seed, BossPolicy.LinUcb, 30, _ => Style.Ranged);
            Assert.GreaterOrEqual(CounterShare(run.Picks, 10, 20, a => a != QuakeWave), 0.7f, string.Join(",", run.Picks));
        }

        /// AC-L3: within 15 decisions of the switch the ranged counters (AC-L2's group) outnumber the quake wave.
        [Test] public void SwitchingToRangeMovesTheBossOver([Values(1, 2, 3, 4, 5)] int seed)
        {
            var run = Play(seed, BossPolicy.LinUcb, 30, i => i < 15 ? Style.Melee : Style.Ranged);
            var after = run.Picks.Skip(15).Take(15).ToList();
            Assert.Greater(after.Count(a => System.Array.IndexOf(RangedCounters, a) >= 0), after.Count(a => a == QuakeWave), string.Join(",", run.Picks));
        }

        /// AC-L4: the learner's damage trade (damage to players / damage taken) beats the random picker's by 25 %.
        [Test] public void LearnerWinsTheDamageTrade([Values(Style.Melee, Style.Ranged)] Style style)
        {
            float ld = 0f, lt = 0f, rd = 0f, rt = 0f;
            for (int seed = 1; seed <= 5; seed++)
            {
                var l = Play(seed, BossPolicy.LinUcb, 30, _ => style); ld += l.DamageToPlayers; lt += l.DamageToBoss;
                var r = Play(seed, BossPolicy.Random, 30, _ => style); rd += r.DamageToPlayers; rt += r.DamageToBoss;
            }
            Assert.GreaterOrEqual(ld / lt, rd / rt * 1.25f, $"learner {ld}/{lt} vs random {rd}/{rt}");
        }

        /// The boss keeps what it learned from one match to the next (SPEC-v2 §4.1); the save file comes in T28.
        [Test] public void BrainCarriesOverToTheNextMatch()
        {
            var c = WithCounters(Build());
            c.Boss.Policy = BossPolicy.LinUcb; c.Boss.FirstAttackDelay = 1f;
            var m = new MatchMachine(c, 1);
            m.Join(); m.Join(); m.Tick(1);
            m.SelectElement(0, Element.Fire); m.SelectElement(1, Element.Fire);
            m.SetReady(0, true); m.SetReady(1, true);
            uint t = 1;
            while (m.State != MatchState.InBattle) m.Tick(++t);
            while (m.Sim.Brain.History.Count < 2) m.Tick(++t);
            var brain = m.Sim.Brain; int decided = brain.History.Count;
            m.Sim.Boss.Hp = 0; m.Tick(++t);
            m.RequestRematch(0); m.RequestRematch(1); m.Tick(++t);
            m.SetReady(0, true); m.SetReady(1, true);
            while (m.State != MatchState.InBattle) m.Tick(++t);
            Assert.AreSame(brain, m.Sim.Brain);
            Assert.AreEqual(decided, brain.History.Count, "history kept, nothing new decided yet");
            while (brain.History.Count == decided) m.Tick(++t);
            Assert.Greater(brain.History[^1].tick, t - 5, "decides in the new battle");
        }
    }
}
