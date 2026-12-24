using System;
using System.Collections.Generic;
using System.Linq;
using EG.Core;
using EG.Data;
using NUnit.Framework;
using Object = UnityEngine.Object;
using Vector2 = System.Numerics.Vector2;

namespace EG.Tests
{
    /// T99 (SPEC-v4 §5.2): an attack that marks ground and strikes when its telegraph ends takes the longer the more ground
    /// it marks, t₀ · 1.2^log₂(A / A₀) clamped to [t_min, t_max]: a melee NPC's swing and a charger's charge (t₀ 0.45 s); a
    /// boss's own circles, spike lines, meteor and lightning clusters and wind cone (t₀ 0.70 s). Everything else keeps its
    /// v1.0 time.
    public class TelegraphTimingTests
    {
        static ContentRegistry Registry => ContentRegistry.Load();

        /// The spec's scope in its own words: a swing or a charge that hurts; a boss's own attack whose every emitter marks
        /// ground (the counters every boss shares are not its own).
        static bool InScope(EnemyDef d) => d.Damage > 0f && d.Archetype is Archetype.Melee or Archetype.Charger;
        static bool InScope(BossAttackDef a, Content c) => Array.IndexOf(c.Counters, a.Id) < 0 && a.Emitters.Length > 0
            && a.Emitters.All(e => e.Pattern is PatternKind.Circles or PatternKind.Spikes or PatternKind.Lightning or PatternKind.Gust);

        static float Formula(TelegraphRules t, float t0, float area) =>
            Math.Clamp(t0 * (float)Math.Pow(t.Growth, Math.Log(area / t.BaseArea, 2)), t.Min, t.Max);

        /// The ground one target sees marked, from the shapes the server strikes with: a swing's lunge and arc, a charge's
        /// path (CombatSim.NpcStrikeShape); a boss's circle round each target, the marks of a target's cluster and of the
        /// whole spike line (LightningPoints, SpikePoints), a gust's whole cone from the boss's centre.
        static float Area(EnemyDef d)
        {
            var s = CombatSim.NpcStrikeShape(d, Vector2.Zero, Vector2.UnitX);
            return s.Length * 2f * s.HalfWidth + s.HalfAngle * s.Reach * s.Reach;
        }

        static float Area(BossAttackDef a, float bodyRadius) => a.Emitters.Sum(em =>
        {
            float circle = MathF.PI * em.Radius * em.Radius, cone = bodyRadius + em.Radius;
            return em.Pattern switch
            {
                PatternKind.Circles => circle,
                PatternKind.Lightning => CombatSim.LightningPoints(em, Vector2.Zero, Vector2.Zero, false).Length * circle,
                PatternKind.Spikes => CombatSim.SpikePoints(em, Vector2.Zero, bodyRadius, new Vector2(0f, 10f)).Length * circle,
                PatternKind.Gust => em.SpreadDeg / 360f * MathF.PI * cone * cone,
                _ => throw new ArgumentException(a.Key),
            };
        });

        static IEnumerable<(BossAttackDef attack, BossDef boss)> BossAttacks(Content c) =>
            new[] { c.Boss }.Concat(c.Bosses.Values).SelectMany(b => b.Phases.SelectMany(p => p.Attacks).Distinct().Select(id => (c.Attack(id), b)));

        [Test] public void TheParametersAreTheSpecsDefaults()
        {
            var t = Registry.Telegraphs;
            Assert.AreEqual(0.45f, t.NpcBase, 1e-6f); Assert.AreEqual(0.7f, t.BossBase, 1e-6f); Assert.AreEqual(4.2f, t.BaseArea, 1e-6f);
            Assert.AreEqual(0.35f, t.Min, 1e-6f); Assert.AreEqual(2f, t.Max, 1e-6f); Assert.AreEqual(1.2f, t.Growth, 1e-6f);
        }

        /// AC-YB8: every swing and charge that hurts winds up, every boss area attack telegraphs, for the formula's time
        /// (± 1 tick), from the parameters in the data and the area of the shape the server strikes.
        [Test] public void EveryAttackInScopeTakesTheFormulasTime()
        {
            var c = Registry.Build();
            var t = Registry.Telegraphs;
            int npcs = 0, attacks = 0;
            foreach (var d in c.Enemies.Values.Where(InScope))
            {
                npcs++;
                Assert.AreEqual(Ticks.From(Formula(t, t.NpcBase, Area(d))), Ticks.From(d.Windup), 1.0, $"{d.Key}: {Area(d):0.00} m²");
            }
            foreach (var (a, boss) in BossAttacks(c).Where(x => InScope(x.attack, c)))
            {
                attacks++;
                float area = Area(a, boss.BodyRadius);
                Assert.AreEqual(Ticks.From(Formula(t, t.BossBase, area)), Ticks.From(a.Telegraph), 1.0, $"{a.Key}: {area:0.00} m²");
            }
            Assert.Greater(npcs, 0); Assert.Greater(attacks, 0);
        }

        /// AC-YB8: the times come from the parameters in the data: other parameters, other times (and the clamp holds).
        [Test] public void OtherParametersGiveOtherTimes()
        {
            var copy = Object.Instantiate(Registry);
            copy.Telegraphs = new TelegraphRules { NpcBase = 0.5f, BossBase = 0.9f, BaseArea = 8f, Min = 0.4f, Max = 1.5f, Growth = 1.5f };
            var c = copy.Build();
            var brute = c.Enemies.Values.First(d => d.Key == "npc.highland_brute");
            var ram = c.Enemies.Values.First(d => d.Key == "npc.highland_ram");
            Assert.AreEqual(0.4f, brute.Windup, 1e-5f, "0.5 · 1.5^log₂(4.17 / 8) = 0.34, clamped to Min");
            Assert.AreEqual(Formula(copy.Telegraphs, 0.5f, Area(ram)), ram.Windup, 1e-4f);
            var (spores, boss) = BossAttacks(c).First(x => x.attack.Key == "root.spores");
            Assert.AreEqual(Formula(copy.Telegraphs, 0.9f, Area(spores, boss.BodyRadius)), spores.Telegraph, 1e-4f);
            Assert.AreEqual(1.5f, c.Attacks.Values.First(a => a.Key == "storm.gust").Telegraph, 1e-5f, "the wind cone's 56 m², clamped to Max");
        }

        /// AC-YB9: what is out of scope keeps its v1.0 time: the bosses' projectiles, beams, expanding rings, twisters,
        /// walls, summons and burrows, the counters every boss shares; a Seer's shot and a sapling's harmless swing.
        static readonly Dictionary<string, float> V10 = new()
        {
            ["boss.core_beam"] = 1f, ["boss.rune_volley"] = 0.8f, ["boss.rune_volley_p2"] = 0.8f, ["boss.shockwave"] = 1.2f, ["boss.twin_beam"] = 1f,
            ["counter.quake_wave"] = 0.8f, ["counter.vortex"] = 1f, ["counter.mirror"] = 0.6f, ["counter.prism"] = 0.6f,
            ["frost.glacier"] = 1f, ["frost.glacier_p2"] = 1f, ["magma.blast"] = 1f, ["magma.blast_p2"] = 1f, ["magma.blast_p3"] = 1f,
            ["root.grove_call"] = 1f, ["root.saplings"] = 1f, ["storm.tornado"] = 0.9f, ["storm.tornado_p2"] = 0.9f,
            ["sun.beam"] = 1f, ["sun.beam_p2"] = 1f, ["sun.burrow"] = 0.8f, ["sun.burrow_p2"] = 0.8f,
            ["npc.rune_seer"] = 0.7f, ["npc.highland_seer"] = 0.7f, ["npc.forest_seer"] = 0.7f, ["npc.desert_seer"] = 0.7f,
            ["npc.tundra_seer"] = 0.7f, ["npc.volcano_seer"] = 0.7f, ["minion.root_sapling"] = 0.6f,
        };

        [Test] public void WhatIsOutOfScopeKeepsItsV10Time()
        {
            var c = Registry.Build();
            foreach (var (key, v10) in V10)
            {
                var a = c.Attacks.Values.FirstOrDefault(x => x.Key == key);
                var d = c.Enemies.Values.FirstOrDefault(x => x.Key == key);
                Assert.IsTrue(a != null ? !InScope(a, c) : d != null && !InScope(d), $"{key} ships, out of scope");
                Assert.AreEqual(v10, a?.Telegraph ?? d.Windup, 0f, key);
            }
        }

        /// AC-YB10: no boss attack telegraphs under its floor (0.6 s), no NPC winds up under t_min.
        [Test] public void NoAttackIsQuickerThanItsFloor()
        {
            var c = Registry.Build();
            foreach (var a in c.Attacks.Values) Assert.GreaterOrEqual(a.Telegraph, c.Boss.MinTelegraph, a.Key);
            foreach (var d in c.Enemies.Values) Assert.GreaterOrEqual(d.Windup, Registry.Telegraphs.Min, d.Key);
        }

        /// AC-YB10: the validator holds the floors on the time an attack will take, not on the one written in it: a boss's
        /// circle too small for 0.6 s fails though it reads 1 s; a brute written at 0.2 s is fine (it takes the formula's
        /// 0.45 s); a Seer's shot (out of scope) fails under t_min and passes at 0.5 s, under the old 0.6 s floor.
        [Test] public void TheValidatorHoldsTheFloorsOnTheTimesTaken()
        {
            var copy = Object.Instantiate(Registry);
            var boss = Object.Instantiate(copy.Boss);
            var small = Object.Instantiate(boss.Phases[0].Attacks[0]);
            small.Def = new BossAttackDef { Id = 1099, Key = "boss.small_circle", Telegraph = 1f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 0.5f, Damage = 10f } } };
            boss.Phases[0].Attacks.Add(small);
            copy.Boss = boss;
            EnemyDef Npc(Archetype archetype, float windup)
            {
                int i = copy.Enemies.FindIndex(e => e.Def.Archetype == archetype && e.Def.Damage > 0f);
                var en = Object.Instantiate(copy.Enemies[i]);
                en.Def = UnityEngine.JsonUtility.FromJson<EnemyDef>(UnityEngine.JsonUtility.ToJson(en.Def));
                en.Def.Windup = windup;
                copy.Enemies[i] = en;
                return en.Def;
            }
            var brute = Npc(Archetype.Melee, 0.2f);
            var seer = Npc(Archetype.Ranged, 0.3f);
            var errors = ContentValidator.Validate(copy);
            Assert.IsTrue(errors.Any(e => e.Contains("boss.small_circle") && e.Contains("readability floor")), string.Join(" | ", errors));
            Assert.IsFalse(errors.Any(e => e.Contains(brute.Key)), string.Join(" | ", errors));
            Assert.IsTrue(errors.Any(e => e.Contains(seer.Key) && e.Contains("readability floor")), string.Join(" | ", errors));
            seer.Windup = 0.5f;
            Assert.IsFalse(ContentValidator.Validate(copy).Any(e => e.Contains(seer.Key)), "t_min is an NPC's floor now");
        }

        /// The parameters themselves: a positive base area, bases and growth, and 0 < Min <= Max.
        [Test] public void TheValidatorRejectsBrokenParameters()
        {
            var copy = Object.Instantiate(Registry);
            copy.Telegraphs = new TelegraphRules { Min = 2.5f };
            Assert.IsTrue(ContentValidator.Validate(copy).Any(e => e.Contains("Telegraphs")));
            copy.Telegraphs = new TelegraphRules { BaseArea = 0f };
            Assert.IsTrue(ContentValidator.Validate(copy).Any(e => e.Contains("Telegraphs")));
        }

        /// SPEC-v4 §5.2's sample times, ± 0.03 s.
        [TestCase("npc.highland_brute", 0.45f)]
        [TestCase("npc.highland_elite", 0.50f)]
        [TestCase("npc.highland_ram", 0.55f)]
        [TestCase("root.spikes", 0.95f)]
        [TestCase("root.spores", 1.00f)]
        [TestCase("magma.pools", 1.05f)]
        [TestCase("frost.freeze", 1.05f)]
        [TestCase("magma.meteors", 1.10f)]
        [TestCase("sun.whirl_p2", 1.25f)]
        [TestCase("magma.meteors_p3", 1.35f)]
        public void TheSpecsSampleTimes(string key, float seconds)
        {
            var c = Registry.Build();
            float time = c.Enemies.Values.FirstOrDefault(d => d.Key == key)?.Windup ?? c.Attacks.Values.Single(a => a.Key == key).Telegraph;
            Assert.AreEqual(seconds, time, 0.03f, key);
        }
    }
}
