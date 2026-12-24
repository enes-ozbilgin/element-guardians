using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// element-roles (SPEC-v2 §2): per-element health, speed and damage multipliers; Water heals others, Air buffs others.
    public class RoleTests
    {
        const ushort Empower = 5, WindMarch = 403;

        static Content Roles()
        {
            var c = Build();
            void Set(Element e, float hp, float speed, float dmgOut, float dmgTaken)
            {
                var d = c.ElementOf(e);
                d.MaxHp = hp; d.Speed = speed; d.DamageOut = dmgOut; d.DamageTaken = dmgTaken;
            }
            Set(Element.Earth, 160, 4.5f, 0.7f, 0.75f);
            Set(Element.Fire, 70, 5, 1.4f, 1f);
            Set(Element.Water, 100, 5, 0.6f, 1f);
            Set(Element.Air, 100, 5, 1f, 1f);
            c.ElementOf(Element.Water).HealOthers = 1.5f;
            c.ElementOf(Element.Water).SelfHeal = false;
            c.ElementOf(Element.Air).SelfBuff = 0.5f;
            var zephyr = c.Spell(Zephyr); zephyr.WardKind = WardKind.Ally; zephyr.Range = 9;
            c.Add(new StatusDef { Id = Empower, Key = "empower", Kind = StatusKind.DamageDealtMultiplier, Magnitude = 1.2f, Duration = 6 });
            c.Add(new SpellDef { Id = WindMarch, Key = "air.wind_march", Element = Element.Air, Family = SpellFamily.Ward, WardKind = WardKind.Ally, ManaCost = 25, Cooldown = 14, Range = 9, StatusId = Empower });
            return c;
        }

        [Test] public void HealthAndSpeedComeFromTheElement()
        {
            var sim = new CombatSim(Roles(), Element.Earth, Element.Fire, 7, 100);
            Assert.AreEqual(160, sim.Players[0].MaxHp); Assert.AreEqual(160, sim.Players[0].Hp);
            Assert.AreEqual(70, sim.Players[1].MaxHp);
            sim.Players[0].Pos = Vector2.Zero - new Vector2(0, 6);
            Hold(sim, 0, 0, Vector2.Zero, 0, new Vector2(1, 0));
            Run(sim, 30);
            Assert.AreEqual(4.5f, sim.Players[0].Pos.X, 0.2f, "Earth walks 4.5 m/s");
        }

        [Test] public void FireDealsTwiceWhatEarthDealsWithTheSameSpell()
        {
            var sim = new CombatSim(Roles(), Element.Fire, Element.Earth, 7, 100);
            sim.Players[0].Spells[0] = StoneShard;                     // same spell for both: 22 damage, no status
            var a = sim.SpawnEnemy(new Vector2(-3, -2), 500, 0.6f);
            var b = sim.SpawnEnemy(new Vector2(3, -2), 500, 0.6f);
            Hold(sim, 0, StoneShard, a.Pos, 1);
            Hold(sim, 1, StoneShard, b.Pos, 1);
            Run(sim, 20);
            int fire = 500 - a.Hp, earth = 500 - b.Hp;
            Assert.AreEqual(30, fire, "22 x 1.4");
            Assert.AreEqual(15, earth, "22 x 0.7");
        }

        [Test] public void EarthTakesThreeQuartersOfWhatFireTakes()
        {
            var sim = new CombatSim(Roles(), Element.Fire, Element.Earth, 7, 100);
            foreach (var p in sim.Players)
                sim.SpawnProjectile(Team.Boss, Actor.Boss, Volley, Element.Arcane, p.Pos + new Vector2(0, 1f), new Vector2(0, -1), 30, 0.3f, 30, 40, 1, 30, 0);
            Run(sim, 3);
            Assert.AreEqual(40, 70 - sim.Players[0].Hp);
            Assert.AreEqual(30, 160 - sim.Players[1].Hp);
        }

        [Test] public void WaterCannotHealItselfButHealsItsAllyOneAndAHalfTimes()
        {
            var sim = new CombatSim(Roles(), Element.Water, Element.Fire, 7, 100);
            var water = sim.Players[0]; var fire = sim.Players[1];
            water.Pos = new Vector2(0, -6); fire.Pos = new Vector2(1, -6);
            water.Hp = 50; fire.Hp = 50;
            Hold(sim, 0, Spring, water.Pos, 1);
            Run(sim, 60);                                               // two 5 hp pulses
            Assert.AreEqual(50, water.Hp, "own spring never heals the caster");
            Assert.AreEqual(65, fire.Hp, "2 pulses x 5 x 1.5");
        }

        [Test] public void AirWardIsFullOnTheAllyAndHalfOnTheCaster()
        {
            var sim = new CombatSim(Roles(), Element.Air, Element.Fire, 7, 100);
            var air = sim.Players[0]; var ally = sim.Players[1];
            air.Pos = new Vector2(0, -6); ally.Pos = new Vector2(3, -6);
            Hold(sim, 0, Zephyr, ally.Pos, 1);
            sim.Step();
            Assert.AreEqual(30f, ally.Statuses.Items.Single(s => s.Id == Shield).Remaining, 1e-4f);
            Assert.AreEqual(1.3f, ally.Statuses.SpeedMultiplier(), 1e-4f);
            Assert.AreEqual(15f, air.Statuses.Items.Single(s => s.Id == Shield).Remaining, 1e-4f);
            Assert.AreEqual(1.15f, air.Statuses.SpeedMultiplier(), 1e-4f);
        }

        [Test] public void AirWardOutOfRangeOnlyReachesTheCaster()
        {
            var sim = new CombatSim(Roles(), Element.Air, Element.Fire, 7, 100);
            sim.Players[0].Pos = new Vector2(-9, 0); sim.Players[1].Pos = new Vector2(9, -2);   // 18 m apart, range 9
            Hold(sim, 0, Zephyr, sim.Players[1].Pos, 1);
            sim.Step();
            Assert.IsEmpty(sim.Players[1].Statuses.Items);
            Assert.AreEqual(15f, sim.Players[0].Statuses.Items.Single(s => s.Id == Shield).Remaining, 1e-4f);
        }

        [Test] public void WindMarchRaisesTheAllysDamageByAFifth()
        {
            var sim = new CombatSim(Roles(), Element.Air, Element.Fire, 7, 100);
            var air = sim.Players[0]; var fire = sim.Players[1];
            air.Spells[1] = WindMarch;
            fire.Spells[0] = StoneShard;
            air.Pos = new Vector2(-1, -6); fire.Pos = new Vector2(1, -6);
            Hold(sim, 0, WindMarch, fire.Pos, 1);
            sim.Step();
            Assert.AreEqual(1.2f, fire.Statuses.DamageDealtMultiplier(), 1e-4f);
            Assert.AreEqual(1.1f, air.Statuses.DamageDealtMultiplier(), 1e-4f);
            var dummy = sim.SpawnEnemy(new Vector2(1, -2), 500, 0.6f);
            Hold(sim, 1, StoneShard, dummy.Pos, 1);
            Run(sim, 20);
            Assert.AreEqual(36, 500 - dummy.Hp, "22 x 1.4 x 1.2");
        }
    }
}
