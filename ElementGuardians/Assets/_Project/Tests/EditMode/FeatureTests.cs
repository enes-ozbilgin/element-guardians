using System.Linq;
using System.Numerics;
using EG.AI.Learning;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T28 (SPEC-v3 §6.1, plan §3.8): the final boss's context, version 1. Per player: the last 8 s of how they fight,
    /// their health, element and campaign profile; then the players' spacing, the boss's health and its phase.
    public class FeatureTests
    {
        const int P = Features.PerPlayer;

        /// Player 0 fights at the boss's side with the sword; player 1 stands back and shoots. 4 s of it.
        static (CombatSim sim, Telemetry t) TwoWays()
        {
            var sim = Sim(Element.Fire, Element.Water);
            sim.Players[0].Pos = sim.Boss.Pos + new Vector2(0, -2.5f);
            sim.Players[1].Pos = sim.Boss.Pos + new Vector2(0, -11f);
            sim.Players[1].Hp = sim.Players[1].MaxHp / 2;
            var t = new Telemetry();
            uint tick = sim.Tick;
            for (int i = 0; i < 4 * SimConstants.TickRate; i++, tick++)
            {
                t.Sample(tick, sim.Players, sim.Boss.Pos);
                if (i % 10 == 0) { t.OnBossDamage(tick, 12f, 0.9f, SpellFamily.Melee, 0); t.OnBossDamage(tick, 8f, 9.4f, SpellFamily.Projectile, 1); }
                if (i % 30 == 0) t.OnDash(tick, 1);
            }
            return (sim, t);
        }

        static float[] Build((CombatSim sim, Telemetry t) w) => Features.Build(w.t, w.sim, w.sim.Tick + 4 * SimConstants.TickRate);

        [Test] public void EveryValueIsInZeroToOneAndTheVersionIsOne()
        {
            Assert.AreEqual(1, Features.Version);
            var v = Build(TwoWays());
            Assert.AreEqual(Features.Dim, v.Length);
            Assert.AreEqual(2 * P + 5, Features.Dim);
            for (int i = 0; i < v.Length; i++) Assert.That(v[i], Is.InRange(0f, 1f), $"value {i}");
        }

        [Test] public void TheSameInputGivesTheSameVector()
        {
            CollectionAssert.AreEqual(Build(TwoWays()), Build(TwoWays()));
        }

        [Test] public void TheTwoPlayersDoNotMix()
        {
            var v = Build(TwoWays());
            Assert.AreEqual(1f, v[0], "p0: all its damage in melee");
            Assert.AreEqual(0f, v[P], "p1: none");
            Assert.AreEqual(0f, v[2], "p0 shoots nothing");
            Assert.AreEqual(1f, v[P + 2], "p1 only shoots");
            Assert.Less(v[1], 0.25f, "p0 stands by the boss");
            Assert.Greater(v[P + 1], 0.85f, "p1 stands back");
            Assert.AreEqual(0f, v[4], "p0 never dashed");
            Assert.Greater(v[P + 4], 0f, "p1 dashed");
            Assert.AreEqual(1f, v[5], "p0 at full health");
            Assert.AreEqual(0.5f, v[P + 5], 0.01f, "p1 at half");
            Assert.AreEqual(1f, v[6], "p0 Fire"); Assert.AreEqual(1f, v[P + 7], "p1 Water");
            Assert.AreEqual(1f, v.Skip(6).Take(4).Sum() + v.Skip(P + 6).Take(4).Sum() - 1f, 1e-6f, "one element each");
            int b = 2 * P;
            Assert.AreEqual(8.5f / Telemetry.DistanceScale, v[b], 0.01f, "the players' spacing");
            Assert.AreEqual(1f, v[b + 1], "the boss is unhurt");
            CollectionAssert.AreEqual(new[] { 1f, 0f, 0f }, v.Skip(b + 2).Take(3), "phase 1");
        }

        [Test] public void TheCampaignProfileIsEachPlayersOwn()
        {
            var w = TwoWays();
            w.sim.Players[0].Character.FoldProfile(new[] { 0.9f, 0.1f, 0.2f, 0f, 0.3f });
            w.sim.Players[1].Character.FoldProfile(new[] { 0f, 0.8f, 0.7f, 0.3f, 0.6f });
            var v = Build(w);
            CollectionAssert.AreEqual(new[] { 0.9f, 0.1f, 0.2f, 0f, 0.3f }, v.Skip(10).Take(5));
            CollectionAssert.AreEqual(new[] { 0f, 0.8f, 0.7f, 0.3f, 0.6f }, v.Skip(P + 10).Take(5));
        }

        [Test] public void AProfileIsAnExponentialAverageOfTheBattles()
        {
            var ch = new CharacterState();
            CollectionAssert.AreEqual(new float[CharacterState.ProfileDim], ch.Profile, "zero before the first battle");
            ch.FoldProfile(new[] { 1f, 0f, 1f, 0f, 1f });
            CollectionAssert.AreEqual(new[] { 1f, 0f, 1f, 0f, 1f }, ch.Profile, "the first battle is the profile");
            ch.FoldProfile(new[] { 0f, 1f, 0f, 0f, 0f });
            CollectionAssert.AreEqual(new[] { 0.5f, 0.5f, 0.5f, 0f, 0.5f }, ch.Profile);
            Assert.AreEqual(2, ch.ProfileBattles);
        }

        [Test] public void ABattlesBehaviourIsEachPlayersOwn()
        {
            var w = TwoWays();
            float[] a = w.t.Battle(0), b = w.t.Battle(1);
            Assert.AreEqual(CharacterState.ProfileDim, a.Length);
            Assert.AreEqual(1f, a[0]); Assert.AreEqual(0f, a[2]); Assert.AreEqual(0f, a[4]);
            Assert.AreEqual(0f, b[0]); Assert.AreEqual(1f, b[2]); Assert.Greater(b[4], 0f);
            Assert.Less(a[1], b[1]);
            Assert.IsNull(w.t.Battle(2), "nobody in slot 2");
        }

        /// The bandit's own context is untouched: 8 values, the same as before per-player telemetry.
        [Test] public void TheLinUcbContextStaysEightValues()
        {
            var w = TwoWays();
            var x = w.t.Context(w.sim.Tick + 4 * SimConstants.TickRate, 1f);
            Assert.AreEqual(Telemetry.Dim, x.Length);
            Assert.AreEqual(8, Telemetry.Dim);
            Assert.AreEqual(12f * 1 / 20f, x[0], 1e-5f, "melee share of all the damage");
        }
    }
}
