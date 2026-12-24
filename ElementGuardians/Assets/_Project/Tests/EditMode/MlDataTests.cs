using System.IO;
using System.Linq;
using EG.AI;
using EG.AI.Learning;
using EG.Core;
using EG.EditorTools;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// T29 (AC-ML6, plan §3.8): the final boss's training data, from boss-only CampaignSim runs where it picks uniformly
    /// among the allowed arms.
    public class MlDataTests
    {
        static string Write(int seed, int rows)
        {
            var w = new StringWriter();
            MlData.Write(w, seed, rows, maxSeconds: 30f);
            return w.ToString();
        }

        [Test] public void EveryRowIsARewardedDecisionOfTheMagmaTitan()
        {
            var lines = Write(1, 60).Split('\n').Where(l => l.Length > 0).ToArray();
            Assert.GreaterOrEqual(lines.Length, 60);
            foreach (var l in lines)
            {
                var r = JsonUtility.FromJson<MlData.Row>(l);
                Assert.AreEqual(1, r.seed);
                Assert.AreEqual(Features.Dim, r.x.Length);
                Assert.IsTrue(r.x.All(v => v >= 0f && v <= 1f), l);
                Assert.That(r.phase, Is.InRange(1, 3));
                Assert.AreEqual(1f, r.x[Features.Players * Features.PerPlayer + 2 + r.phase - 1], "the phase is the one in the context");
                Assert.IsTrue(r.mask[r.arm], "the arm was allowed: " + l);
                Assert.That(r.reward, Is.InRange(0f, 1f));
                Assert.AreEqual(2, r.elements.Length);
                Assert.AreEqual(r.style == nameof(PlayStyle.Beam), r.heldout, "beam, and only beam, is held out");
                Assert.AreEqual(2, r.novice.Length); Assert.AreEqual(2, r.profiled.Length); Assert.AreEqual(2, r.scripted.Length);
            }
            Assert.Greater(lines.Select(l => JsonUtility.FromJson<MlData.Row>(l).episode).Distinct().Count(), 1, "more than one fight");
        }

        [Test] public void TheSameSeedWritesTheSameFile()
        {
            Assert.AreEqual(Write(3, 40), Write(3, 40));
            Assert.AreNotEqual(Write(3, 40), Write(4, 40));
        }

        [Test] public void FightsCoverEveryStylePairAndSkill()
        {
            var eps = Enumerable.Range(0, 400).Select(i => MlData.Sample(1, i)).ToArray();
            CollectionAssert.AreEquivalent(System.Enum.GetValues(typeof(PlayStyle)), eps.Select(e => e.Style).Distinct());
            Assert.AreEqual(16, eps.Select(e => (e.Elements[0], e.Elements[1])).Distinct().Count());
            CollectionAssert.AreEquivalent(MlData.Reactions, eps.SelectMany(e => e.Reaction).Distinct());
            CollectionAssert.AreEquivalent(new[] { false, true }, eps.SelectMany(e => e.Novice).Distinct(), "aware players and novices");
            CollectionAssert.AreEquivalent(new[] { false, true }, eps.SelectMany(e => e.Profiled).Distinct(), "with and without a campaign profile");
            CollectionAssert.AreEquivalent(new[] { false, true }, eps.SelectMany(e => e.Scripted).Distinct(), "the AI player and the scripted novice");
            Assert.AreEqual(MlData.Sample(1, 7).SimSeed, MlData.Sample(1, 7).SimSeed);
        }

        /// The second skill (T33): an aware player holds fire while the boss's mirror is up; a novice keeps shooting into it.
        [Test] public void ANoviceFeedsTheMirrorAnAwarePlayerHolds()
        {
            int Firing(bool novice)
            {
                var c = EG.Data.ContentRegistry.Load().Build();
                var map = MlData.Arena(c);
                var sim = new CombatSim(c, new[] { Element.Earth, Element.Water }, 5, 100, map: map, respawn: CampaignSim.InsideTheArena(map));
                var a = new AllyBrain(0) { Leader = true, Style = PlayStyle.Ranged, FeedsCounters = novice };
                sim.Step();   // the ring seals
                sim.StartAttack(1023);   // the mirror: telegraph, then 3 s of reflection
                int firing = 0;
                for (int t = 0; t < 60; t++)
                {
                    var it = a.Think(sim);
                    if (it.HeldSpell != 0 && it.Aim == sim.Boss.Pos) firing++;
                    sim.SetInput(0, it);
                    sim.Step();
                }
                return firing;
            }
            Assert.AreEqual(0, Firing(novice: false), "aware: no projectile into the mirror");
            Assert.AreEqual(60, Firing(novice: true), "novice: keeps firing");
        }

        /// The scripted novice (the process bots' way of playing): it circles the boss at its weapon's distance (the median:
        /// the boss's own attacks push it about), keeps firing into the mirror; the switch style takes the book after its time.
        [Test] public void TheScriptedNoviceCirclesAtItsWeaponsDistanceAndFeedsTheMirror()
        {
            (float median, int firing, uint switched) Run(PlayStyle style, int switchAfter = 0)
            {
                var c = EG.Data.ContentRegistry.Load().Build();
                var map = MlData.Arena(c);
                var sim = new CombatSim(c, new[] { Element.Earth, Element.Water }, 5, 100, map: map, respawn: CampaignSim.InsideTheArena(map));
                var p = new ScriptedPlayer(0, style, 0.5f, switchAfter);
                var distances = new System.Collections.Generic.List<float>(); int firing = 0;
                for (int t = 0; t < 12 * SimConstants.TickRate; t++)
                {
                    if (t == 6 * SimConstants.TickRate) sim.StartAttack(1023);   // the mirror
                    var it = p.Think(sim);
                    if (t > 6 * SimConstants.TickRate && t < 8 * SimConstants.TickRate && it.HeldSpell != 0) firing++;
                    sim.SetInput(0, it);
                    sim.Step();
                    sim.Players[0].Hp = sim.Players[0].MaxHp;   // only where it goes counts here
                    if (t > 4 * SimConstants.TickRate) distances.Add(System.Numerics.Vector2.Distance(sim.Players[0].Pos, sim.Boss.Pos));
                }
                distances.Sort();
                return (distances[distances.Count / 2], firing, p.SwitchedAt);
            }
            var ranged = Run(PlayStyle.Ranged);
            Assert.That(ranged.median, Is.InRange(6f, 8f), "book: about 7 m");
            Assert.Greater(ranged.firing, 50, "keeps shooting into the mirror");
            var melee = Run(PlayStyle.Melee);
            Assert.Less(melee.median, 3.5f, "sword: about 2.6 m");
            Assert.Greater(Run(PlayStyle.Melee, 3 * SimConstants.TickRate).switched, 0u, "the switch style records when it took the book");
        }

        /// T34: the sim-level comparison writes one line per scenario, method and seed, the same lines for the same seeds.
        [Test] public void TheEvaluationCoversEveryScenarioAndMethod()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var magma = c.Bosses.Values.Single(b => b.Key == MlData.Boss);
            using var model = EG.ML.InferenceRewardModel.ForArms(BossBrain.ArmsOf(c, magma).arms);
            string Eval() { var w = new StringWriter(); MlData.WriteEvaluation(w, 2, model); return w.ToString(); }
            string text = Eval();
            var rows = text.Split('\n').Where(l => l.Length > 0).Select(JsonUtility.FromJson<MlData.EvalRow>).ToArray();
            Assert.AreEqual(4 * 4 * 2, rows.Length);
            CollectionAssert.AreEquivalent(new[] { "Melee", "Ranged", "Switch", "Beam" }, rows.Select(r => r.scenario).Distinct());
            CollectionAssert.AreEquivalent(new[] { "Model", "Bt", "LinUcb", "Random" }, rows.Select(r => r.policy).Distinct());
            Assert.IsTrue(rows.All(r => r.decisions >= MlData.AfterSwitch && r.taken > 0f && r.quake + r.far <= 1f), text);
            Assert.AreEqual(text, Eval(), "same seeds, same lines");
        }

        /// The skill knob: a player slow to react stays in the boss's danger longer and loses more health.
        [Test] public void ASlowPlayerTakesMoreDamage()
        {
            int Hp(int reaction)
            {
                var c = EG.Data.ContentRegistry.Load().Build();
                var map = MlData.Arena(c);
                var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 5, 100, map: map, respawn: CampaignSim.InsideTheArena(map));
                var a = new[] { new AllyBrain(0) { Leader = true, ReactionTicks = reaction }, new AllyBrain(1) { Leader = true, ReactionTicks = reaction } };
                int lost = 0;
                for (int t = 0; t < 40 * SimConstants.TickRate && sim.Outcome == Outcome.None; t++)
                {
                    int before = sim.Players.Sum(p => p.Hp);
                    for (int i = 0; i < 2; i++) sim.SetInput(i, a[i].Think(sim));
                    sim.Step();
                    lost += System.Math.Max(0, before - sim.Players.Sum(p => p.Hp));
                }
                return lost;
            }
            Assert.Greater(Hp(MlData.Reactions.Max()), Hp(0));
        }
    }
}
