using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    public class DamageTests
    {
        [Test] public void ResistanceIsClampedBothWays()
        {
            Assert.AreEqual(20f, Damage.Compute(10f, 3f, 1f), 1e-4f);
            Assert.AreEqual(2.5f, Damage.Compute(10f, 0.1f, 1f), 1e-4f);
        }

        [Test] public void TakenMultiplierProductIsClamped()
        {
            var set = new StatusSet();
            set.Apply(new StatusDef { Id = 5, Kind = StatusKind.DamageTakenMultiplier, Magnitude = 1.5f, Duration = 5 }, Element.Fire, 0, 0);
            set.Apply(new StatusDef { Id = 6, Kind = StatusKind.DamageTakenMultiplier, Magnitude = 1.6f, Duration = 5 }, Element.Fire, 0, 0);
            Assert.AreEqual(2f, set.DamageTakenMultiplier(), 1e-4f);
        }

        [Test] public void AccumulatorKeepsFractionsSoTotalsDoNotDependOnTickRate()
        {
            float acc = 0f; int total = 0;
            for (int i = 0; i < 30; i++) total += Damage.Accumulate(ref acc, 22f / 30f);   // 1 s at 30 Hz
            float acc15 = 0f; int total15 = 0;
            for (int i = 0; i < 15; i++) total15 += Damage.Accumulate(ref acc15, 22f / 15f);
            Assert.That(total, Is.InRange(21, 22));
            Assert.That(total15, Is.InRange(21, 22));
            Assert.That(System.Math.Abs(total - total15), Is.LessThanOrEqualTo(1));
        }

        [Test] public void SameStatusRefreshesInsteadOfStacking()
        {
            var set = new StatusSet();
            var burn = new StatusDef { Id = 1, Kind = StatusKind.DamageOverTime, Magnitude = 3, Duration = 3 };
            set.Apply(burn, Element.Fire, 0, 0);
            set.Apply(burn, Element.Fire, 30, 1);
            Assert.AreEqual(1, set.Items.Count);
            Assert.AreEqual(30 + 90, (int)set.Items[0].EndTick);
        }

        [Test] public void AbsorbTakesDamageFirst()
        {
            var set = new StatusSet();
            set.Apply(new StatusDef { Id = 3, Kind = StatusKind.Absorb, Magnitude = 30, Duration = 3 }, Element.Air, 0, 0);
            Assert.AreEqual(0f, set.Absorb(20f));
            Assert.AreEqual(15f, set.Absorb(25f));
            Assert.AreEqual(0, set.Items.Count);
        }

        [Test] public void ProjectileHitAppliesResistanceAndBurn()
        {
            var sim = Sim();
            sim.Players[0].Pos = new Vector2(0, -2);
            Hold(sim, 0, EmberBolt, sim.Boss.Pos, 1);
            Run(sim, 20);
            Assert.IsTrue(sim.Boss.Statuses.Items.Any(s => s.Id == Burn));
            Assert.That(1800 - sim.Boss.Hp, Is.InRange(12, 12 + 2), "12 impact damage plus at most ~0.5 s of burn");
        }
    }

    public class CastingTests
    {
        [Test] public void CooldownAndManaAreEnforcedAndDuplicatePressesDoNotRecast()
        {
            var sim = Sim();
            Hold(sim, 0, EmberBolt, new Vector2(0, 5), 1); sim.Step();
            Assert.AreEqual(1, sim.Projectiles.Count);
            Hold(sim, 0, EmberBolt, new Vector2(0, 5), 1); sim.Step();          // same counter: no new cast
            Assert.AreEqual(1, sim.Projectiles.Count(p => p.Team == Team.Players));
            Hold(sim, 0, EmberBolt, new Vector2(0, 5), 2); sim.Step();          // new press but still on cooldown
            Assert.IsTrue(sim.Events.Any(e => e.Type == EvType.Reject && e.Code == (byte)Reject.Cooldown));

            sim.Players[0].Mana = 1; Run(sim, 20);
            Hold(sim, 0, EmberBolt, new Vector2(0, 5), 3); sim.Step();
            Assert.IsTrue(sim.Events.Any(e => e.Type == EvType.Reject && e.Code == (byte)Reject.Mana));
        }

        [Test] public void FirstIntentOfABattleIsOnlyAPressBaseline()
        {
            var sim = Sim();
            // A client that pressed 5 casts and 3 dashes earlier (lobby, previous match) joins a fresh battle.
            sim.SetInput(0, new InputIntent { Seq = 1, Aim = new Vector2(0, 5), HeldSpell = EmberBolt, CastPresses = 5, DashPresses = 3 });
            sim.Step();
            Assert.AreEqual(0, sim.Projectiles.Count, "no phantom cast");
            Assert.IsFalse(sim.Players[0].IsDashing(sim.Tick), "no phantom dash");
            sim.SetInput(0, new InputIntent { Seq = 2, Aim = new Vector2(0, 5), HeldSpell = EmberBolt, CastPresses = 6, DashPresses = 3 });
            sim.Step();
            Assert.AreEqual(1, sim.Projectiles.Count, "a real new press still casts");
        }

        [Test] public void StalledInputIsReleased()
        {
            var sim = Sim();
            Hold(sim, 0, FlameStream, sim.Boss.Pos, 1, new Vector2(1, 0));
            Run(sim, 3);
            Assert.AreEqual(1, sim.Beams.Count);
            RunSilent(sim, (int)CombatSim.InputHoldTicks + 2);
            Assert.AreEqual(0, sim.Beams.Count, "channel ends when the client goes silent");
            var pos = sim.Players[0].Pos; RunSilent(sim, 5);
            Assert.AreEqual(pos, sim.Players[0].Pos, "no running on after a stall");
        }

        [Test] public void LethalHitIsNotUndoneByASameTickHeal()
        {
            var sim = Sim(Element.Fire, Element.Water);
            var victim = sim.Players[0];
            victim.Pos = new Vector2(0, -6); sim.Players[1].Pos = new Vector2(2, -6); victim.Hp = 5;
            Hold(sim, 1, Spring, victim.Pos, 1);
            Run(sim, 9);                                         // spring cast on tick 101, first pulse on tick 110
            // Bolt 0.25 m from contact at 1 m/tick: it lands in step 6 of tick 110, the heal pulse runs in step 8 of the same tick.
            sim.SpawnProjectile(Team.Boss, Actor.Boss, Volley, Element.Arcane, victim.Pos + new Vector2(0, 1f), new Vector2(0, -1), 30, 0.3f, 30, 10, 1, 30, 0);
            Run(sim, 1);
            Assert.IsTrue(sim.Events.Exists(e => e.Type == EvType.Damage && e.A == 0), "hit landed this tick");
            Assert.IsFalse(victim.Alive, "heal pulse in the same tick must not revive");
        }

        [Test] public void SpellFromAnotherElementIsRejected()
        {
            var sim = Sim(Element.Fire, Element.Water);
            Hold(sim, 0, TideOrb, new Vector2(0, 5), 1); sim.Step();
            Assert.IsTrue(sim.Events.Any(e => e.Type == EvType.Reject && e.Code == (byte)Reject.SpellNotOwned));
            Hold(sim, 0, 9999, new Vector2(0, 5), 2); sim.Step();
            Assert.IsTrue(sim.Events.Any(e => e.Type == EvType.Reject && e.Code == (byte)Reject.UnknownSpell));
            Assert.AreEqual(0, sim.Projectiles.Count);
        }

        [Test] public void DeadPlayerCannotAct()
        {
            var sim = Sim();
            sim.Players[0].Hp = 0; sim.Step();
            Assert.IsFalse(sim.Players[0].Alive);
            Hold(sim, 0, EmberBolt, new Vector2(0, 5), 1); sim.Step();
            Assert.AreEqual(0, sim.Projectiles.Count);
        }

        [Test] public void WallBlocksBossProjectileButNotAllyProjectile()
        {
            var sim = Sim(Element.Earth, Element.Fire);
            sim.Players[0].Pos = new Vector2(0, -6); sim.Players[1].Pos = new Vector2(0, -8);
            Hold(sim, 0, Bulwark, new Vector2(0, 0), 1); sim.Step();
            Assert.AreEqual(1, sim.Walls.Count);
            var boss = sim.SpawnProjectile(Team.Boss, Actor.Boss, Volley, Element.Arcane, new Vector2(0, -1), new Vector2(0, -1), 10, 0.3f, 30, 10, 1, 30, 0);
            Run(sim, 10);
            Hold(sim, 1, EmberBolt, sim.Boss.Pos, 1);
            Run(sim, 20);
            Assert.IsTrue(boss.Dead);
            Assert.AreEqual(100, sim.Players[0].Hp);
            Assert.Less(sim.Walls.Count == 0 ? 0 : sim.Walls[0].Durability, 150f);
            Assert.Less(sim.Boss.Hp, 1800, "ally bolt passed through the wall");
        }

        [Test] public void DashGivesInvulnerabilityAndHasCooldown()
        {
            var sim = Sim();
            Baseline(sim, 0);
            var i = new InputIntent { Seq = 1000, Move = new Vector2(1, 0), DashPresses = 1, Aim = new Vector2(0, 5) };
            sim.SetInput(0, i); sim.Step();
            Assert.IsTrue(sim.Players[0].IsInvulnerable(sim.Tick));
            Run(sim, 10);
            Assert.AreEqual(-3f + 4f, sim.Players[0].Pos.X, 5 * SimConstants.Dt * 10 + 0.3f);
            i.DashPresses = 2; sim.SetInput(0, i); sim.Step();
            Assert.IsTrue(sim.Events.Any(e => e.Type == EvType.Reject && e.Code == (byte)Reject.Cooldown));
        }

        [Test] public void SelfWardAppliesShieldAndHaste()
        {
            var sim = Sim(Element.Air, Element.Air);
            Hold(sim, 0, Zephyr, new Vector2(0, 5), 1); sim.Step();
            Assert.AreEqual(2, sim.Players[0].Statuses.Items.Count);
            Assert.AreEqual(1.3f, sim.Players[0].Statuses.SpeedMultiplier(), 1e-4f);
        }

        [Test] public void HealingSpringHealsAllyOnly()
        {
            var sim = Sim(Element.Water, Element.Fire);
            sim.Players[1].Hp = 50; sim.Players[1].Pos = new Vector2(0, -4); sim.Players[0].Pos = new Vector2(0, -6);
            Hold(sim, 0, Spring, new Vector2(0, -4), 1);
            Run(sim, 60);
            Assert.Greater(sim.Players[1].Hp, 50);
            Assert.LessOrEqual(sim.Players[1].Hp, 100);
        }
    }

    public class ProjectileClashTests
    {
        static Projectile Proj(CombatSim sim, Team team, Vector2 at, Vector2 dir, float energy, float speed = 10)
            => sim.SpawnProjectile(team, team == Team.Boss ? Actor.Boss : 0, team == Team.Boss ? Volley : EmberBolt,
                team == Team.Boss ? Element.Arcane : Element.Fire, at, dir, speed, 0.3f, energy, 10, 1, 30, 0);

        [Test] public void TenVersusSixLeavesFour()
        {
            var a = new Projectile { Energy = 10, InitialEnergy = 10, K = 1 };
            var b = new Projectile { Energy = 6, InitialEnergy = 6, K = 1 };
            CombatSim.ResolveProjectileClash(a, b, out float ea, out float eb);
            Assert.AreEqual(4f, ea, 1e-5f);
            Assert.AreEqual(0f, eb);
        }

        [Test] public void OpposingProjectilesClashOnceAndSurvivorScalesDamage()
        {
            var sim = Sim();
            var mine = Proj(sim, Team.Players, new Vector2(-5, -2), new Vector2(1, 0), 10);
            var theirs = Proj(sim, Team.Boss, new Vector2(5, -2), new Vector2(-1, 0), 6);
            int clashes = 0;
            for (int i = 0; i < 40; i++) { sim.Step(); clashes += sim.Events.Count(e => e.Type == EvType.Clash); }
            Assert.AreEqual(1, clashes);
            Assert.IsTrue(theirs.Dead);
            Assert.AreEqual(4f, mine.Energy, 1e-4f);
            Assert.AreEqual(10f * 0.4f, mine.EffectiveDamage, 1e-4f);
        }

        [Test] public void AllyProjectilesNeverCancel()
        {
            var sim = Sim();
            var a = Proj(sim, Team.Players, new Vector2(-5, -2), new Vector2(1, 0), 10);
            var b = Proj(sim, Team.Players, new Vector2(5, -2), new Vector2(-1, 0), 6);
            Run(sim, 40);
            Assert.AreEqual(10f, a.Energy); Assert.AreEqual(6f, b.Energy);
        }

        [Test] public void ProjectileDestroyedInClashCannotHitInSameTick()
        {
            var sim = Sim();
            // Weak player bolt 0.1 m from the boss body, a stronger boss bolt overlapping it right now.
            float edge = 1.6f + 0.3f + 0.1f;
            var mine = Proj(sim, Team.Players, sim.Boss.Pos + new Vector2(0, -edge), new Vector2(0, 1), 6, speed: 30);
            Proj(sim, Team.Boss, sim.Boss.Pos + new Vector2(0, -edge + 0.2f), new Vector2(0, -1), 10, speed: 1);
            sim.Step();
            Assert.IsTrue(mine.Dead);
            Assert.AreEqual(1800, sim.Boss.Hp);
            Assert.IsFalse(sim.Events.Any(e => e.Type == EvType.Damage));
        }

        [Test] public void ThreeWayClashIsDeterministic()
        {
            float[] Run3()
            {
                var sim = Sim();
                // Lane at z = -3.5 stays clear of the boss body (center z = 2, radius 1.6).
                var a = Proj(sim, Team.Players, new Vector2(-4, -3.5f), new Vector2(1, 0), 10);
                var b = Proj(sim, Team.Players, new Vector2(-4, -3.3f), new Vector2(1, 0), 10);
                var c = Proj(sim, Team.Boss, new Vector2(4, -3.4f), new Vector2(-1, 0), 15);
                Run(sim, 30);
                return new[] { a.Energy, b.Energy, c.Energy };
            }
            var first = Run3();
            CollectionAssert.AreEqual(first, Run3());
            Assert.AreEqual(0f, first[2]);
            Assert.AreEqual(15f, 20f - first[0] - first[1], 1e-4f, "boss energy removed exactly once from the pair sum");
        }

        [Test] public void FastProjectileDoesNotTunnel()
        {
            var sim = Sim();
            sim.Players[0].Pos = new Vector2(0, -8);
            Proj(sim, Team.Boss, new Vector2(0, -1), new Vector2(0, -1), 30, speed: 60);   // 2 m per tick, player radius 0.45
            Run(sim, 10);
            Assert.AreEqual(90, sim.Players[0].Hp);
        }
    }

    public class BeamTests
    {
        static CombatSim BeamDuel(Element e0, Element e1, bool secondPlayerHelps)
        {
            var sim = Sim(e0, e1);
            sim.Players[0].Pos = new Vector2(0, -6);
            sim.Players[1].Pos = new Vector2(4, -3);
            sim.StartAttack(CoreBeam);                                   // aims at the locked primary target
            Run(sim, 31);                                                // telegraph 1 s -> beam fires
            Assert.AreEqual(1, sim.Beams.Count(b => b.Team == Team.Boss));
            return sim;
        }

        static Beam BossBeam(CombatSim sim) => sim.Beams.First(b => b.Team == Team.Boss);

        [Test] public void WeakerPlayerBeamIsCutAndBossKeepsNetPower()
        {
            var sim = BeamDuel(Element.Fire, Element.Fire, false);
            int target = sim.Boss.Current.Primary;
            var p = sim.Players[target];
            Hold(sim, target, FlameStream, sim.Boss.Pos, 1);
            Run(sim, 2);
            var boss = BossBeam(sim);
            var mine = sim.Beams.First(b => b.Team == Team.Players);
            Assert.AreEqual(0f, mine.Scale);
            Assert.AreEqual(3f / 25f, boss.Scale, 1e-4f);
            Assert.AreEqual(boss.Id, mine.ClashWith);
        }

        [Test] public void TwoPlayerBeamsSumAndCutTheBossBeam()
        {
            var sim = Sim(Element.Fire, Element.Air);
            sim.Players[0].Pos = new Vector2(0, -6);
            sim.Players[1].Pos = new Vector2(4, -3);
            sim.Boss.LastTarget = 1; sim.Boss.Streak = 5;               // force primary = slot 0
            sim.StartAttack(CoreBeam);
            Run(sim, 31);
            Hold(sim, 0, FlameStream, sim.Boss.Pos, 1);
            Hold(sim, 1, GaleLance, new Vector2(0, -3), 1);             // crosses the boss beam at a right angle
            Run(sim, 2);
            var boss = BossBeam(sim);
            Assert.AreEqual(0f, boss.Scale);
            foreach (var b in sim.Beams.Where(b => b.Team == Team.Players))
                Assert.AreEqual((22f + 30f - 25f) / 52f, b.Scale, 1e-4f);
        }

        [Test] public void EqualPowerStopsBoth()
        {
            var c = Build();
            c.Spells[FlameStream].Power = 25f;
            var sim = Sim(content: c);
            sim.Players[0].Pos = new Vector2(0, -6); sim.Players[1].Pos = new Vector2(6, -6);
            sim.Boss.LastTarget = 1; sim.Boss.Streak = 5;
            sim.StartAttack(CoreBeam); Run(sim, 31);
            Hold(sim, 0, FlameStream, sim.Boss.Pos, 1); Run(sim, 2);
            Assert.AreEqual(0f, BossBeam(sim).Scale);
            Assert.AreEqual(0f, sim.Beams.First(b => b.Team == Team.Players).Scale);
        }

        [Test] public void ProjectilesPassThroughBeams()
        {
            var sim = BeamDuel(Element.Fire, Element.Fire, false);
            var boss = BossBeam(sim);
            Vector2 mid = Vector2.Lerp(boss.Start, boss.End, 0.3f);
            var pr = sim.SpawnProjectile(Team.Players, 0, EmberBolt, Element.Fire, mid - new Vector2(2, 0), new Vector2(1, 0), 10, 0.25f, 20, 12, 1, 30, 0);
            Run(sim, 10);
            Assert.AreEqual(20f, pr.Energy);
            Assert.IsFalse(sim.Events.Any(e => e.Type == EvType.Clash && e.Code == 0));
        }

        [Test] public void BeamChannelDrainsManaAndStartsCooldownWhenReleased()
        {
            var sim = Sim();
            Hold(sim, 0, FlameStream, sim.Boss.Pos, 1); Run(sim, 30);
            Assert.AreEqual(100f - 18f, sim.Players[0].Mana, 1f);
            Hold(sim, 0, 0, sim.Boss.Pos, 1); sim.Step();
            Assert.AreEqual(0, sim.Beams.Count);
            Assert.Greater(sim.Players[0].CooldownEnd[1], sim.Tick);
        }

        [Test] public void BeamDamageMatchesPowerOverTime()
        {
            var sim = Sim();
            sim.Players[0].Pos = new Vector2(0, -4);
            Hold(sim, 0, FlameStream, sim.Boss.Pos, 1);
            Run(sim, 30);
            int dealt = 1800 - sim.Boss.Hp;
            Assert.That(dealt, Is.InRange(22 - 1 + 0, 22 + 3 + 1), "22 power/s for 1 s plus a little burn");
        }
    }
    /// hostile-actors: the boss is enemy 0 in a list; every enemy has its own health, statuses and body.
    public class EnemyListTests
    {
        [Test] public void ActorEncodingRoundTrips()
        {
            foreach (int id in new[] { 0, 1, 39 })
            {
                Assert.IsTrue(Actor.IsEnemy(Actor.Enemy(id)));
                Assert.AreEqual(id, Actor.EnemyId(Actor.Enemy(id)));
            }
            Assert.AreEqual(Actor.Enemy(0), Actor.Boss);
            foreach (int a in new[] { 0, 1, 3, Actor.Wall, Actor.None }) Assert.IsFalse(Actor.IsEnemy(a), $"{a}");
        }

        [Test] public void BossIsEnemyZero()
        {
            var sim = Sim();
            Assert.AreSame(sim.Boss, sim.Enemies[0]);
            Assert.AreEqual(0, sim.Boss.Id);
        }

        [Test] public void TwoEnemiesTakeDamageAndStatusesSeparately()
        {
            var sim = Sim();                                     // player 0 spawns at (-3, -6)
            var a = sim.SpawnEnemy(new Vector2(-3, -2), 100, 0.6f);
            var b = sim.SpawnEnemy(new Vector2(6, -6), 100, 0.6f);
            Hold(sim, 0, EmberBolt, a.Pos, 1);
            Run(sim, 20);
            Assert.That(100 - a.Hp, Is.InRange(12, 14), "impact plus a little burn");
            Assert.IsTrue(a.Statuses.Items.Any(s => s.Id == Burn));
            Run(sim, 60);
            Assert.AreEqual(100, b.Hp);
            Assert.IsEmpty(b.Statuses.Items);
            Assert.AreEqual(1800, sim.Boss.Hp);
        }

        [Test] public void ProjectileHitsTheNearestEnemyInItsPath()
        {
            var sim = Sim();
            sim.Players[0].Pos = new Vector2(0, -4);
            var shield = sim.SpawnEnemy(new Vector2(0, -1.5f), 100, 0.5f);   // between the player and the boss
            Hold(sim, 0, EmberBolt, sim.Boss.Pos, 1);
            Run(sim, 20);
            Assert.Less(shield.Hp, 100);
            Assert.AreEqual(1800, sim.Boss.Hp);
        }

        [Test] public void ASpawnBetweenStepsIsReportedOnceOnTheNextStep()
        {
            var sim = Sim();
            var e = sim.SpawnEnemy(new Vector2(5, -5), 200, 0.5f);
            sim.Step();
            var ev = sim.Events.Single(x => x.Type == EvType.EnemySpawn);
            Assert.AreEqual(Actor.Enemy(e.Id), ev.A);
            Assert.AreEqual(e.Pos, ev.P);
            Assert.AreEqual(0.5f, ev.F1);
            Assert.AreEqual(200f, ev.F2);
            sim.Step();
            Assert.IsFalse(sim.Events.Any(x => x.Type == EvType.EnemySpawn));
        }

        [Test] public void AKilledEnemyDiesAloneAndTheBattleGoesOn()
        {
            var sim = Sim();
            var a = sim.SpawnEnemy(new Vector2(-3, -2), 5, 0.6f);
            Hold(sim, 0, EmberBolt, a.Pos, 1);
            int deaths = 0;
            for (int i = 0; i < 20; i++) { Run(sim, 1); deaths += sim.Events.Count(e => e.Type == EvType.Death && e.A == Actor.Enemy(a.Id)); }
            Assert.AreEqual(1, deaths);
            Assert.IsFalse(sim.Enemies.Contains(a));
            Assert.AreEqual(Outcome.None, sim.Outcome);
        }
    }

    /// boss-learning (SPEC-v2 §4.3): the four counters every boss shares. Distances are to the boss's surface.
    public class CounterTests
    {
        static CombatSim CounterSim() => Sim(content: WithCounters(Build()));

        static float Edge(CombatSim sim, int slot) => Vector2.Distance(sim.Players[slot].Pos, sim.Boss.Pos) - sim.Boss.Radius;

        /// Starts `id` and steps until its telegraph is over.
        static void UntilActive(CombatSim sim, ushort id)
        {
            sim.StartAttack(id);
            while (sim.Boss.Current.Stage == AttackStage.Telegraph) sim.Step();
        }

        static void UntilDone(CombatSim sim) { while (sim.Boss.Current != null) sim.Step(); }

        [Test] public void QuakeWaveHitsAndPushesOnlyTheCloseOnes()
        {
            var sim = CounterSim();
            sim.Players[0].Pos = sim.Boss.Pos + new Vector2(0, -(sim.Boss.Radius + 1f));   // 1 m from the surface
            sim.Players[1].Pos = sim.Boss.Pos + new Vector2(sim.Boss.Radius + 7f, 0);       // 7 m
            var far = sim.Players[1].Pos;
            UntilActive(sim, Quake); UntilDone(sim);
            Assert.AreEqual(sim.Players[0].MaxHp - 15, sim.Players[0].Hp);
            Assert.AreEqual(7f, Edge(sim, 0), 0.3f, "pushed 6 m away");
            Assert.AreEqual(sim.Players[1].MaxHp, sim.Players[1].Hp);
            Assert.AreEqual(far, sim.Players[1].Pos);
        }

        [Test] public void VortexPullsOnlyTheFarOnesThenStrikesClose()
        {
            var sim = CounterSim();
            sim.Players[0].Pos = sim.Boss.Pos + new Vector2(sim.Boss.Radius + 2f, 0);       // 2 m: below the 6 m threshold
            sim.Players[1].Pos = sim.Boss.Pos + new Vector2(0, -(sim.Boss.Radius + 7f));    // 7 m
            var near = sim.Players[0].Pos;
            UntilActive(sim, Vortex); UntilDone(sim);
            Assert.AreEqual(near, sim.Players[0].Pos, "not pulled");
            Assert.AreEqual(2f, Edge(sim, 1), 0.3f, "pulled 5 m in");
            Assert.AreEqual(sim.Players[0].MaxHp - 15, sim.Players[0].Hp);
            Assert.AreEqual(sim.Players[1].MaxHp - 15, sim.Players[1].Hp, "the strike lands on the pulled player");
        }

        [Test] public void MirrorSendsProjectilesBackAtTheCaster()
        {
            var sim = CounterSim();
            sim.Players[0].Pos = new Vector2(0, -4);
            UntilActive(sim, Mirror);
            Hold(sim, 0, EmberBolt, sim.Boss.Pos, 1);
            Run(sim, SimConstants.TickRate);
            Assert.AreEqual(sim.Boss.MaxHp, sim.Boss.Hp, "the boss takes nothing");
            Assert.LessOrEqual(sim.Players[0].Hp, sim.Players[0].MaxHp - 12, "the reflected bolt hits its caster");
            UntilDone(sim);
            Hold(sim, 0, EmberBolt, sim.Boss.Pos, 2);
            Run(sim, SimConstants.TickRate);
            Assert.Less(sim.Boss.Hp, sim.Boss.MaxHp, "after the mirror bolts land again");
        }

        [Test] public void PrismCutsBeamsAndAnswersWithACounterBeam()
        {
            var sim = CounterSim();
            sim.Players[0].Pos = new Vector2(0, -4);
            UntilActive(sim, Prism);
            Hold(sim, 0, FlameStream, sim.Boss.Pos, 1);
            Run(sim, SimConstants.TickRate);
            Assert.AreEqual(sim.Boss.MaxHp, sim.Boss.Hp, "player beams deal nothing through the prism");
            Assert.IsTrue(sim.Beams.Any(b => b.Team == Team.Boss && b.TrackTarget == 0), "counter beam at the source");
            Assert.Less(sim.Players[0].Hp, sim.Players[0].MaxHp);
            UntilDone(sim);
            Assert.IsFalse(sim.Beams.Any(b => b.Team == Team.Boss), "the counter beam ends with the prism");
        }
    }
}
