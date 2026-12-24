using System;
using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// weapons: displacement (push/pull), melee, weapon slots (SPEC-v2 §3).
    public class DisplaceTests
    {
        [Test] public void PushSlidesLinearlyOverItsDuration()
        {
            var sim = Sim();
            var p = sim.Players[0]; p.Pos = new Vector2(0, -6);
            sim.Displace(0, new Vector2(1, 0), 3f, 0.5f);                 // 15 ticks
            RunSilent(sim, 8);
            Assert.AreEqual(1.6f, p.Pos.X, 0.05f);
            RunSilent(sim, 7);
            Assert.AreEqual(3f, p.Pos.X, 0.05f);
            Assert.IsFalse(p.IsDisplaced(sim.Tick));
            RunSilent(sim, 5);
            Assert.AreEqual(3f, p.Pos.X, 0.05f, "no drift afterwards");
        }

        [Test] public void MoveIntentIsIgnoredWhileDisplaced()
        {
            var sim = Sim();
            var p = sim.Players[0]; p.Pos = new Vector2(0, -6);
            Hold(sim, 0, 0, Vector2.Zero, 0, new Vector2(-1, 0));           // running left at full speed
            sim.Displace(0, new Vector2(1, 0), 3f, 0.5f);
            Run(sim, 15);
            Assert.AreEqual(3f, p.Pos.X, 0.05f);
            Run(sim, 6);
            Assert.Less(p.Pos.X, 3f, "control returns when the push ends");
        }

        [Test] public void PushIntoAPillarStopsAtItsSurface()
        {
            var c = Build();
            c.Arena.Pillars = new[] { new Pillar(new Vector2(3, -6), 1f) };
            var sim = new CombatSim(c, Element.Fire, Element.Fire, 7, 100);
            var p = sim.Players[0]; p.Pos = new Vector2(0, -6);
            sim.Displace(0, new Vector2(1, 0), 6f, 0.5f);
            RunSilent(sim, 15);
            Assert.GreaterOrEqual(Vector2.Distance(p.Pos, new Vector2(3, -6)), 1f + c.Player.Radius - 1e-4f);
            Assert.Less(p.Pos.X, 3f, "never ends up on the far side");
            Assert.IsFalse(p.IsDisplaced(sim.Tick), "blocked push ends");
        }

        [Test] public void PushStopsAtTheArenaRim()
        {
            var sim = Sim();
            var p = sim.Players[0]; p.Pos = new Vector2(8, 0);
            sim.Displace(0, new Vector2(1, 0), 6f, 0.5f);
            RunSilent(sim, 15);
            Assert.AreEqual(11f - sim.C.Player.Radius, p.Pos.Length(), 1e-3f);
        }

        [Test] public void DashBreaksOutOfAPush()
        {
            var sim = Sim();
            var p = sim.Players[0]; p.Pos = new Vector2(0, -6);
            Baseline(sim, 0);
            sim.Displace(0, new Vector2(1, 0), 6f, 1f);
            RunSilent(sim, 3);
            sim.SetInput(0, new InputIntent { Seq = sim.Tick + 1, ClientTick = sim.Tick, Aim = new Vector2(0, 5), Move = new Vector2(-1, 0), DashPresses = 1 });
            sim.Step();
            Assert.IsTrue(p.IsDashing(sim.Tick));
            Assert.IsFalse(p.IsDisplaced(sim.Tick));
        }

        [Test] public void EnemiesArePushedButTheBossIsNot()
        {
            var sim = Sim();
            var e = sim.SpawnEnemy(new Vector2(-5, -3), 100, 0.5f);
            var bossAt = sim.Boss.Pos;
            sim.Displace(Actor.Enemy(e.Id), new Vector2(0, -1), 2f, 0.3f);
            sim.Displace(Actor.Boss, new Vector2(1, 0), 5f, 0.3f);
            RunSilent(sim, 12);
            Assert.AreEqual(-5f, e.Pos.Y, 0.05f);
            Assert.AreEqual(bossAt, sim.Boss.Pos);
        }
    }

    public class MeleeTests
    {
        const ushort Slash = 501;

        static CombatSim SwordSim()
        {
            var c = Build();
            c.Add(new SpellDef { Id = Slash, Key = "test.slash", Element = Element.None, Family = SpellFamily.Melee, Cooldown = 0.3f,
                Range = 1.8f, ArcDeg = 100, Damage = 10, ComboSteps = 3, ComboWindow = 0.8f, Push = 2 });
            var sim = new CombatSim(c, Element.Fire, Element.Fire, 7, 100);
            sim.Players[0].Spells[0] = Slash;
            sim.Players[0].Pos = new Vector2(0, -6);
            return sim;
        }

        static Vector2 At(float deg, float dist) => new Vector2(0, -6) + dist * new Vector2(MathF.Cos(deg * MathF.PI / 180f), MathF.Sin(deg * MathF.PI / 180f));

        static int Swing(CombatSim sim, byte press)
        {
            Hold(sim, 0, Slash, new Vector2(5, -6), press);          // facing +x
            sim.Step();
            return sim.Events.Single(e => e.Type == EvType.Cast && e.A == 0).Code;
        }

        [Test] public void SectorHitsOnlyInsideReachAndArc()
        {
            var sim = SwordSim();
            var near = sim.SpawnEnemy(At(0, 2.2f), 100, 0.5f);         // edge 1.7 m: in reach
            var far = sim.SpawnEnemy(At(20, 2.4f), 100, 0.5f);         // edge 1.9 m: out of reach
            var inArc = sim.SpawnEnemy(At(45, 1.5f), 100, 0.5f);       // 45 deg < 50 deg half-arc
            var outArc = sim.SpawnEnemy(At(-60, 1.5f), 100, 0.5f);    // 60 deg: outside
            var behind = sim.SpawnEnemy(At(180, 1.2f), 100, 0.5f);
            Swing(sim, 1);
            Assert.AreEqual(90, near.Hp); Assert.AreEqual(90, inArc.Hp);
            Assert.AreEqual(100, far.Hp); Assert.AreEqual(100, outArc.Hp); Assert.AreEqual(100, behind.Hp);
        }

        [Test] public void ComboWrapsAfterThreeHitsAndOnlyTheFinisherPushes()
        {
            var sim = SwordSim();
            var e = sim.SpawnEnemy(At(0, 1.5f), 100, 0.5f);
            var steps = new System.Collections.Generic.List<int>();
            for (byte i = 1; i <= 4; i++)
            {
                steps.Add(Swing(sim, i));
                if (i < 3) Assert.AreEqual(1.5f, e.Pos.X, 1e-4f, "no push before the finisher");
                if (i == 3) { RunSilent(sim, 8); Assert.AreEqual(3.5f, e.Pos.X, 0.05f, "finisher pushes 2 m"); }
                else RunSilent(sim, 9);                                   // cooldown 0.3 s, well inside the 0.8 s window
            }
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 0 }, steps);
        }

        [Test] public void ComboResetsWhenTheWindowRunsOut()
        {
            var sim = SwordSim();
            Assert.AreEqual(0, Swing(sim, 1));
            RunSilent(sim, 9);
            Assert.AreEqual(1, Swing(sim, 2));
            RunSilent(sim, 30);                                           // > 0.8 s
            Assert.AreEqual(0, Swing(sim, 3));
        }
    }

    /// Weapons pick the two mouse spells; weapon spells are element-less and take the caster's element at cast time.
    public class WeaponDataTests
    {
        const ushort Slash = 601, DashSlash = 602, BookT2 = 702, SwordT1 = 704, SwordT3 = 706;

        static Content Armory()
        {
            var c = Build();
            c.ElementOf(Element.Fire).OnHitStatus = Burn;
            c.ElementOf(Element.Water).OnHitStatus = Soaked;
            c.Add(new SpellDef { Id = Slash, Key = "sword.combo", Element = Element.None, Family = SpellFamily.Melee, Cooldown = 0.3f,
                Range = 1.8f, ArcDeg = 100, Damage = 10, ComboSteps = 3, ComboWindow = 0.8f });
            c.Add(new SpellDef { Id = DashSlash, Key = "sword.dash_slash", Element = Element.None, Family = SpellFamily.Melee, Cooldown = 4,
                Range = 0.9f, ArcDeg = 360, Damage = 18, Lunge = 3, Invulnerable = 0.25f });
            c.Add(new WeaponDef { Id = BookT2, Key = "book.t2", Kind = WeaponKind.Book, Tier = 2, TierMultiplier = 1.2f });
            c.Add(new WeaponDef { Id = SwordT1, Key = "sword.t1", Kind = WeaponKind.Sword, Tier = 1, LeftSpell = Slash, RightSpell = DashSlash });
            c.Add(new WeaponDef { Id = SwordT3, Key = "sword.t3", Kind = WeaponKind.Sword, Tier = 3, LeftSpell = Slash, RightSpell = DashSlash, TierMultiplier = 1.5f });
            return c;
        }

        [Test] public void SwordHitsCarryTheCastersElementStatus()
        {
            var sim = new CombatSim(Armory(), Element.Fire, Element.Water, 7, 100);
            sim.Equip(0, SwordT1); sim.Equip(1, SwordT1);
            var a = sim.SpawnEnemy(sim.Players[0].Pos + new Vector2(0, 1.5f), 100, 0.5f);
            var b = sim.SpawnEnemy(sim.Players[1].Pos + new Vector2(0, 1.5f), 100, 0.5f);
            Hold(sim, 0, Slash, a.Pos, 1); Hold(sim, 1, Slash, b.Pos, 1);
            sim.Step();
            Assert.IsTrue(a.Statuses.Items.Any(x => x.Id == Burn) && !a.Statuses.Items.Any(x => x.Id == Soaked), "Fire sword burns");
            Assert.IsTrue(b.Statuses.Items.Any(x => x.Id == Soaked) && !b.Statuses.Items.Any(x => x.Id == Burn), "Water sword soaks");
        }

        [Test] public void TierMultiplierScalesWeaponDamage()
        {
            var sim = new CombatSim(Armory(), Element.Air, Element.Air, 7, 100);    // Air: DamageOut 1, no on-hit status
            sim.Equip(0, SwordT1); sim.Equip(1, SwordT3);
            var a = sim.SpawnEnemy(sim.Players[0].Pos + new Vector2(0, 1.5f), 100, 0.5f);
            var b = sim.SpawnEnemy(sim.Players[1].Pos + new Vector2(0, 1.5f), 100, 0.5f);
            Hold(sim, 0, Slash, a.Pos, 1); Hold(sim, 1, Slash, b.Pos, 1);
            sim.Step();
            Assert.AreEqual(10, 100 - a.Hp);
            Assert.AreEqual(15, 100 - b.Hp);
        }

        [Test] public void BookCastsTheElementsOwnSpellsAtItsTier()
        {
            var sim = new CombatSim(Armory(), Element.Earth, Element.Earth, 7, 100);
            sim.Equip(0, BookT2);
            CollectionAssert.AreEqual(new[] { StoneShard, Bulwark }, sim.Players[0].Spells.Take(2), "mouse spells");
            var a = sim.SpawnEnemy(sim.Players[0].Pos + new Vector2(0, 4), 100, 0.6f);
            Hold(sim, 0, StoneShard, a.Pos, 1);
            Run(sim, 15);
            Assert.AreEqual(26, 100 - a.Hp, "22 x 1.2");
        }

        [Test] public void DashSlashLungesHitsAlongItsPathAndIsBrieflyInvulnerable()
        {
            var sim = new CombatSim(Armory(), Element.Air, Element.Air, 7, 100);
            sim.Equip(0, SwordT1);
            var p = sim.Players[0]; p.Pos = new Vector2(0, -6);
            var onPath = sim.SpawnEnemy(new Vector2(2, -5.5f), 100, 0.5f);      // 0.5 m off the path
            var aside = sim.SpawnEnemy(new Vector2(2, -3.5f), 100, 0.5f);       // 2.5 m off the path
            Hold(sim, 0, DashSlash, new Vector2(5, -6), 1);
            sim.Step();
            Assert.IsTrue(p.IsInvulnerable(sim.Tick));
            Assert.AreEqual(18, 100 - onPath.Hp);
            Assert.AreEqual(100, aside.Hp);
            Run(sim, 8);
            Assert.AreEqual(3f, p.Pos.X, 0.1f, "lunged 3 m");
        }

        [Test] public void UnknownWeaponIsIgnored()
        {
            var sim = new CombatSim(Armory(), Element.Fire, Element.Fire, 7, 100);
            sim.Equip(0, 9999);
            CollectionAssert.AreEqual(new[] { EmberBolt, FlameStream }, sim.Players[0].Spells.Take(2), "mouse spells");
        }
    }

    /// Three weapon slots, 0.15 s switch, cooldowns per spell keep running (AC-W1), switching ends a channel.
    public class WeaponSlotTests
    {
        const ushort Slash = 601, DashSlash = 602, BookT1 = 701, SwordT1 = 704;

        static CombatSim Loadout(Element e = Element.Fire)
        {
            var c = Build();
            c.Add(new SpellDef { Id = Slash, Key = "sword.combo", Element = Element.None, Family = SpellFamily.Melee, Cooldown = 0.3f,
                Range = 1.8f, ArcDeg = 100, Damage = 10, ComboSteps = 3, ComboWindow = 0.8f });
            c.Add(new SpellDef { Id = DashSlash, Key = "sword.dash_slash", Element = Element.None, Family = SpellFamily.Melee, Cooldown = 4,
                Range = 0.9f, ArcDeg = 360, Damage = 18, Lunge = 3, Invulnerable = 0.25f });
            c.Add(new WeaponDef { Id = BookT1, Key = "book.t1", Kind = WeaponKind.Book });
            c.Add(new WeaponDef { Id = SwordT1, Key = "sword.t1", Kind = WeaponKind.Sword, LeftSpell = Slash, RightSpell = DashSlash });
            c.Player.StartLoadout = new ushort[] { BookT1, SwordT1, 0 };
            return new CombatSim(c, e, e, 7, 100);
        }

        static byte _presses;
        static void Send(CombatSim sim, byte weaponSlot, ushort spell = 0, bool press = false)
        {
            Baseline(sim, 0);
            if (press) _presses++;
            sim.SetInput(0, new InputIntent { Seq = sim.Tick + 1, ClientTick = sim.Tick, Aim = new Vector2(0, 5), HeldSpell = spell, CastPresses = _presses, WeaponSlot = weaponSlot });
        }

        static bool Rejected(CombatSim sim, Reject r) => sim.Events.Any(e => e.Type == EvType.Reject && e.A == 0 && e.Code == (byte)r);

        [SetUp] public void ResetPresses() => _presses = 0;

        [Test] public void StartsHoldingTheFirstLoadoutWeapon()
        {
            var p = Loadout().Players[0];
            Assert.AreEqual(BookT1, p.Weapon.Id);
            Assert.AreEqual(0, p.ActiveSlot);
            CollectionAssert.AreEqual(new[] { EmberBolt, FlameStream }, p.Spells.Take(2), "mouse spells");
        }

        [Test] public void SwitchTakesPointFifteenSecondsAndBlocksCastingMeanwhile()
        {
            var sim = Loadout(); var p = sim.Players[0];
            Send(sim, 1); sim.Step();
            Assert.AreEqual(SwordT1, p.Weapon.Id);
            CollectionAssert.AreEqual(new[] { Slash, DashSlash }, p.Spells.Take(2), "mouse spells");
            Send(sim, 1, Slash, press: true); sim.Step();
            Assert.IsTrue(Rejected(sim, Reject.Switching), "no swing while drawing the sword");
            RunSilent(sim, 3);                                        // 0.15 s = 5 ticks after the request
            Send(sim, 1, Slash, press: true); sim.Step();
            Assert.IsTrue(sim.Events.Any(e => e.Type == EvType.Cast && e.Def == Slash));
        }

        [Test] public void CooldownsKeepRunningWhileAnotherWeaponIsOut()
        {
            var sim = Loadout(); var p = sim.Players[0];
            Send(sim, 1); RunSilent(sim, 6);
            Send(sim, 1, DashSlash, press: true); sim.Step();          // 4 s cooldown starts
            uint dashReady = p.CooldownEnd[1];
            Assert.Greater(dashReady, sim.Tick);
            Send(sim, 0); RunSilent(sim, 6);
            Assert.AreEqual(0u, p.CooldownEnd[1], "the book's secondary has its own cooldown");
            Send(sim, 1); sim.Step();
            Assert.AreEqual(dashReady, p.CooldownEnd[1], "switching back finds the dash still cooling down");
            RunSilent(sim, 6);
            Send(sim, 1, DashSlash, press: true); sim.Step();
            Assert.IsTrue(Rejected(sim, Reject.Cooldown));
        }

        [Test] public void SwitchingEndsABeamChannel()
        {
            var sim = Loadout(); var p = sim.Players[0];
            Send(sim, 0, FlameStream, press: true); sim.Step();
            Assert.AreEqual(1, sim.Beams.Count);
            Send(sim, 1, FlameStream); sim.Step();
            Assert.AreEqual(0, sim.Beams.Count);
            Assert.AreEqual(0, p.ChannelSpell);
        }

        [Test] public void EmptyOrUnknownSlotIsRejectedOncePerRequest()
        {
            var sim = Loadout(); var p = sim.Players[0];
            Send(sim, 2); sim.Step();
            Assert.IsTrue(Rejected(sim, Reject.BadSlot), "slot 3 is empty");
            Send(sim, 2); sim.Step();
            Assert.IsFalse(Rejected(sim, Reject.BadSlot), "reported once, not every tick");
            Send(sim, 7); sim.Step();
            Assert.IsTrue(Rejected(sim, Reject.BadSlot));
            Assert.AreEqual(0, p.ActiveSlot);
            Assert.AreEqual(BookT1, p.Weapon.Id);
        }
    }

    /// Rune staff (Should): a bolt charged by holding (x1 at 0.3 s .. x2.5 at 1.2 s, fires itself when full) and a push wave.
    public class StaffTests
    {
        const ushort Bolt = 603, Wave = 604, StaffT1 = 707;

        static CombatSim StaffSim()
        {
            var c = Build();
            c.Add(new SpellDef { Id = Bolt, Key = "staff.charged_bolt", Element = Element.None, Family = SpellFamily.Projectile, Cooldown = 0.5f, ManaCost = 10,
                Speed = 20, Radius = 0.3f, Range = 16, Damage = 14, Energy = 30, ChargeMin = 0.3f, ChargeMax = 1.2f, ChargeScaleMax = 2.5f });
            c.Add(new SpellDef { Id = Wave, Key = "staff.push_wave", Element = Element.None, Family = SpellFamily.Melee, Cooldown = 3,
                Range = 2.5f, ArcDeg = 120, Damage = 6, Push = 4 });
            c.Add(new WeaponDef { Id = StaffT1, Key = "staff.t1", Kind = WeaponKind.Staff, LeftSpell = Bolt, RightSpell = Wave });
            var sim = new CombatSim(c, Element.Air, Element.Air, 7, 100);   // Air: DamageOut 1, no on-hit status
            sim.Equip(0, StaffT1);
            sim.Players[0].Pos = new Vector2(0, -6);
            return sim;
        }

        /// Presses the bolt, holds it for `ticks` ticks, releases, and returns the damage dealt to a dummy 4 m ahead.
        static int ChargeAndRelease(CombatSim sim, int ticks)
        {
            var dummy = sim.SpawnEnemy(new Vector2(4, -6), 500, 0.6f);
            Hold(sim, 0, Bolt, dummy.Pos, 1);
            for (int i = 0; i < ticks; i++) { Assert.AreEqual(0, sim.Projectiles.Count, "nothing flies while charging"); Run(sim, 1); }
            Hold(sim, 0, 0, dummy.Pos, 1);                                  // release the button
            Run(sim, 20);
            return 500 - dummy.Hp;
        }

        [Test] public void AShortTapFiresAtBaseDamage() => Assert.AreEqual(14, ChargeAndRelease(StaffSim(), 6));

        [Test] public void DamageGrowsLinearlyWithTheHold()
        {
            int dealt = ChargeAndRelease(StaffSim(), 22);                  // ~0.73 s: about half-way from 0.3 to 1.2 s
            float k = (22 * SimConstants.Dt - 0.3f) / 0.9f;
            Assert.AreEqual(14f * (1f + 1.5f * k), dealt, 1.5f);
        }

        [Test] public void AFullChargeFiresItselfAtTwoAndAHalfTimes()
        {
            var sim = StaffSim();
            var dummy = sim.SpawnEnemy(new Vector2(4, -6), 500, 0.6f);
            Hold(sim, 0, Bolt, dummy.Pos, 1);
            Run(sim, 60);                                                   // still holding long after 1.2 s
            Assert.AreEqual(35, 500 - dummy.Hp, "14 x 2.5");
        }

        [Test] public void SwitchingWeaponsDropsTheCharge()
        {
            var sim = StaffSim();
            Hold(sim, 0, Bolt, new Vector2(4, -6), 1);
            Run(sim, 10);
            sim.Equip(0, StaffT1);                                          // any re-equip (weapon switch) cancels
            Hold(sim, 0, 0, new Vector2(4, -6), 1);
            Run(sim, 5);
            Assert.AreEqual(0, sim.Projectiles.Count);
        }

        [Test] public void PushWaveShovesEnemiesInFront()
        {
            var sim = StaffSim();
            var e = sim.SpawnEnemy(new Vector2(1.5f, -6), 100, 0.5f);
            Hold(sim, 0, Wave, new Vector2(5, -6), 1);
            Run(sim, 12);
            Assert.AreEqual(5.5f, e.Pos.X, 0.1f, "pushed 4 m");
            Assert.AreEqual(94, e.Hp);
        }
    }
}
