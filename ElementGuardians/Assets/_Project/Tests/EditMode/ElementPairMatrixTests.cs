using System;
using System.Collections.Generic;
using System.Numerics;
using EG.Core;
using EG.Data;
using NUnit.Framework;

namespace EG.Tests
{
    /// Pair gameplay test (Form2 deliverable): each of the 16 two-player element teams plays 60 s against the shipped boss
    /// with scripted input. Not the affinity matrix (that is AffinityMatrixTests, SPEC-v3 AC-E1).
    /// Each pair must run without exceptions, both players must hurt the boss, and every player must
    /// carry its element's role (health, and damage-out on the projectile primaries).
    public class ElementPairMatrixTests
    {
        static readonly Element[] Elements = { Element.Fire, Element.Water, Element.Earth, Element.Air };

        static IEnumerable<TestCaseData> Pairs()
        {
            foreach (var a in Elements)
                foreach (var b in Elements)
                    yield return new TestCaseData(a, b).SetName($"{a}_{b}");
        }

        [TestCaseSource(nameof(Pairs))]
        public void PairPlaysSixtySeconds(Element a, Element b)
        {
            var c = ContentRegistry.Load().Build();
            var sim = new CombatSim(c, a, b, seed: 11, startTick: 0);
            var maxPrimaryHit = new int[2];
            byte presses = 0;

            for (uint t = 1; t <= 60 * SimConstants.TickRate && sim.Outcome == Outcome.None; t++)
            {
                if (t % 15 == 0) presses++;
                for (int i = 0; i < 2; i++)
                {
                    var p = sim.Players[i]; var ally = sim.Players[1 - i];
                    var role = c.ElementOf(p.Element);
                    bool support = t % 300 < 30;                       // one secondary cast every 10 s
                    var spell = c.Spell(support ? role.SecondarySpell : role.PrimarySpell);
                    bool atAlly = spell.WardKind == WardKind.Ally || spell.Heal > 0;
                    float phase = t * 0.05f + i * MathF.PI;           // slow strafe, opposite sides
                    sim.SetInput(i, new InputIntent
                    {
                        Seq = t, ClientTick = t, HeldSpell = spell.Id, CastPresses = presses,
                        Aim = atAlly ? ally.Pos : sim.Boss.Pos,
                        Move = new Vector2(MathF.Cos(phase), MathF.Sin(phase)) * 0.6f,
                    });
                }
                bool phaseOne = sim.Boss.Phase == 1 && !sim.Boss.Transitioning;
                sim.Step();
                if (!phaseOne) continue;
                foreach (var e in sim.Events)
                    if (e.Type == EvType.Damage && e.A == Actor.Boss && e.B >= 0 && e.Def == c.ElementOf(sim.Players[e.B].Element).PrimarySpell)
                        maxPrimaryHit[e.B] = Math.Max(maxPrimaryHit[e.B], (int)e.F1);
            }

            for (int i = 0; i < 2; i++)
            {
                var p = sim.Players[i];
                var role = c.ElementOf(p.Element);
                TestContext.WriteLine($"P{i} {p.Element}: dealt {p.DamageDealt:0}, healed {p.HealingDone:0}, hp {p.Hp}/{p.MaxHp}, max primary hit {maxPrimaryHit[i]}");
                Assert.AreEqual((int)role.MaxHp, p.MaxHp, $"P{i} {p.Element} health comes from its role");
                Assert.Greater(p.DamageDealt, 0f, $"P{i} {p.Element} hurt the boss");

                var primary = c.Spell(role.PrimarySpell);
                if (primary.Family != SpellFamily.Projectile) continue;   // beam ticks are too small to read the multiplier from
                float hit = primary.Damage * role.DamageOut * Resistances.Of(c.Boss.Phases[0].Resist, p.Element);
                Assert.That(maxPrimaryHit[i], Is.InRange((int)MathF.Floor(hit), (int)MathF.Floor(hit * c.Boss.VulnerableMultiplier + 1f)),
                    $"P{i} {p.Element} primary hit = {primary.Damage} x {role.DamageOut} x resist (x vulnerable)");
            }
            TestContext.WriteLine($"outcome {sim.Outcome} at tick {sim.Tick}, boss {sim.Boss.Hp}/{sim.Boss.MaxHp}");
        }
    }
}
