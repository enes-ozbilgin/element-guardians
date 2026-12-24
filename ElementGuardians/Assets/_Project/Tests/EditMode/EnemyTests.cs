using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// enemies-npc (SPEC-v2 §5.1): the three archetypes and the 15 m leash (AC-E2).
    public class EnemyTests
    {
        static readonly EnemyDef Melee = new() { Id = 801, Key = "npc.melee", Archetype = Archetype.Melee, MaxHp = 60, Speed = 4f, Damage = 10 };
        static readonly EnemyDef Ranged = new() { Id = 802, Key = "npc.ranged", Archetype = Archetype.Ranged, MaxHp = 40, Speed = 4f, Damage = 8, Aggro = 13f };
        static readonly EnemyDef Charger = new() { Id = 803, Key = "npc.charger", Archetype = Archetype.Charger, MaxHp = 50, Speed = 3f, Damage = 15 };

        /// Player 0 stands at `at`; player 1 is out of the fight.
        static CombatSim Arena(Vector2 at)
        {
            var sim = Sim();
            sim.Players[0].Pos = at;
            sim.Players[1].Alive = false; sim.Players[1].Hp = 0;
            return sim;
        }

        static Content WithEnemies(Content c) { c.Add(Melee); c.Add(Ranged); c.Add(Charger); return c; }

        [Test] public void WaveRingsTheArenaFromData()
        {
            var sim = Sim(content: WithEnemies(Build()));
            var wave = sim.SpawnWave(9);
            Assert.AreEqual(9, wave.Count);
            Assert.AreEqual(3, wave.Count(e => e.Npc.Def == Melee)); Assert.AreEqual(3, wave.Count(e => e.Npc.Def == Charger));
            foreach (var e in wave)
            {
                Assert.LessOrEqual(e.Pos.Length(), sim.C.Arena.Radius - e.Radius);
                Assert.Greater(Vector2.Distance(e.Pos, sim.Boss.Pos), sim.Boss.Radius + 2f);
            }
            sim.Step();
            Assert.AreEqual(9, sim.Events.Count(x => x.Type == EvType.EnemySpawn && x.Def != 0), "spawns name their enemy def for the client");
        }

        [Test] public void WindupIsAnnouncedWithItsEnd()
        {
            var sim = Arena(new Vector2(-4, -6));
            var e = sim.SpawnEnemy(Melee, new Vector2(-2.5f, -6));
            while (e.Npc.State != NpcState.Windup) sim.Step();
            var ev = sim.Events.Single(x => x.Type == EvType.NpcWindup);
            Assert.AreEqual(Actor.Enemy(e.Id), ev.A);
            Assert.AreEqual(Melee.Id, ev.Def);
            Assert.AreEqual(sim.Tick + Ticks.From(Melee.Windup), ev.T1);
            Assert.Less(Vector2.Distance(ev.V, new Vector2(-1, 0)), 0.01f, "aim direction");
        }

        // ---------- the strike a windup locks (T97, SPEC-v4 §5.1) ----------

        static float Next(System.Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);

        /// Steps until `e` announces its windup: that event.
        static SimEvent WindupOf(CombatSim sim, Enemy e)
        {
            for (int t = 0; t < 3 * SimConstants.TickRate; t++)
            {
                sim.Step();
                foreach (var ev in sim.Events) if (ev.Type == EvType.NpcWindup && ev.A == Actor.Enemy(e.Id)) return ev;
            }
            Assert.Fail("no windup");
            return default;
        }

        /// Steps up to and through tick `through`, `eachTick` after every step: the damage NPCs of `def` dealt each player.
        static float[] Dealt(CombatSim sim, ushort def, uint through, System.Action eachTick = null)
        {
            var dealt = new float[sim.Players.Length];
            while (sim.Tick < through)
            {
                sim.Step();
                foreach (var ev in sim.Events) if (ev.Type == EvType.Damage && ev.Def == def) dealt[ev.A] += ev.F1;
                eachTick?.Invoke();
            }
            return dealt;
        }

        /// AC-YB3: a melee NPC's swing lands exactly on the strike its windup announced. In 1000 random spots (two players a
        /// swing, put there once the windup is announced) a player whose body is clear of the strike is never hit and one on
        /// it always is. AC-YB5 on the way: on no tick does the lunge take the NPC into a player it did not start inside.
        [Test] public void ASwingLandsExactlyOnTheStrikeItsWindupAnnounced()
        {
            var rng = new System.Random(97);
            int on = 0, clear = 0;
            for (int swing = 0; swing < 500; swing++)
            {
                var sim = Sim();
                var e = sim.SpawnEnemy(Melee, new Vector2(0, -5));
                sim.Players[0].Pos = new Vector2(1.6f, -5); sim.Players[1].Pos = new Vector2(-6, 6);   // player 0 within its reach
                var ev = WindupOf(sim, e);
                var strike = CombatSim.NpcStrikeShape(Melee, ev.P, ev.V);
                float pr = sim.C.Player.Radius;
                var apart = new bool[sim.Players.Length];
                foreach (var p in sim.Players)
                {
                    p.Pos = ev.P + new Vector2(Next(rng, -1.5f, 4f), Next(rng, -2.6f, 2.6f));
                    apart[p.Slot] = Vector2.Distance(p.Pos, e.Pos) >= e.Radius + pr;
                }
                var dealt = Dealt(sim, Melee.Id, ev.T1 + 1, () =>
                {
                    foreach (var p in sim.Players)
                        if (apart[p.Slot]) Assert.GreaterOrEqual(Vector2.Distance(p.Pos, e.Pos), e.Radius + pr - 1e-3f, $"swing {swing}: AC-YB5, into the player at {p.Pos}");
                });
                foreach (var p in sim.Players)
                {
                    bool inside = strike.Hits(p.Pos, pr);
                    if (inside) on++; else clear++;
                    Assert.AreEqual(inside, dealt[p.Slot] > 0f, $"swing {swing}: the player at {p.Pos}, {(inside ? "on" : "clear of")} the strike");
                }
            }
            TestContext.WriteLine($"{on} spots on the strike, {clear} clear of it");
            Assert.Greater(on, 150); Assert.Greater(clear, 150);
        }

        /// AC-YB3 for the charge: a charger hits nobody clear of the path its windup announced. 1000 random spots round the
        /// path (two players a charge, put there once the windup is announced); some on it are run through.
        [Test] public void AChargeHitsNobodyClearOfThePathItsWindupAnnounced()
        {
            var rng = new System.Random(970);
            int hit = 0, clear = 0;
            for (int charge = 0; charge < 500; charge++)
            {
                var sim = Sim();
                var e = sim.SpawnEnemy(Charger, new Vector2(-3.5f, -5));
                sim.Players[0].Pos = new Vector2(1.5f, -5); sim.Players[1].Pos = new Vector2(-8, 6);   // player 0 within its charge
                var ev = WindupOf(sim, e);
                var path = CombatSim.NpcStrikeShape(Charger, ev.P, ev.V);
                foreach (var p in sim.Players) p.Pos = ev.P + new Vector2(Next(rng, -1.5f, 9f), Next(rng, -2f, 2f));
                var dealt = Dealt(sim, Charger.Id, ev.T1 + Ticks.From(Charger.ChargeDistance / Charger.ChargeSpeed) + 4);
                foreach (var p in sim.Players)
                {
                    if (path.Hits(p.Pos, sim.C.Player.Radius)) { if (dealt[p.Slot] > 0f) hit++; continue; }
                    clear++;
                    Assert.AreEqual(0f, dealt[p.Slot], $"charge {charge}: the player at {p.Pos}, clear of the path");
                }
            }
            TestContext.WriteLine($"{hit} run through on the path, {clear} spots clear of it");
            Assert.Greater(hit, 150); Assert.Greater(clear, 150);
        }

        /// AC-YB4: the swing keeps the way its windup locked. Its target steps aside during the windup, still within the
        /// reach of a swing aimed again but clear of the strike: it is not hit, and the NPC lunges the locked way.
        [Test] public void ASwingKeepsTheWayItsWindupLocked()
        {
            var sim = Arena(new Vector2(1.6f, -5));
            var e = sim.SpawnEnemy(Melee, new Vector2(0, -5));
            var ev = WindupOf(sim, e);
            Assert.Less(Vector2.Distance(ev.V, new Vector2(1, 0)), 1e-3f, "locked on its target");
            sim.Players[0].Pos = new Vector2(0, -3.3f);   // 1.7 m to its side: 0.8 m from its body, within its Reach
            Assert.IsFalse(CombatSim.NpcStrikeShape(Melee, ev.P, ev.V).Hits(sim.Players[0].Pos, sim.C.Player.Radius), "clear of the strike");
            var dealt = Dealt(sim, Melee.Id, ev.T1 + 1);
            Assert.AreEqual(0f, dealt[0], "it stepped out of the strike in time");
            Assert.AreEqual(Melee.Lunge, e.Pos.X, 0.01f, "it lunged the locked way, its whole Lunge");
            Assert.AreEqual(-5f, e.Pos.Y, 1e-3f);
        }

        /// AC-YB5: the lunge goes through nothing. It stops at the player in its way, on the near side of a thin pillar on
        /// its line and at the arena's rim, and on no tick is the NPC inside any of them.
        [Test] public void TheLungeStopsAtWhatIsInItsWay()
        {
            {   // its target stands in the way
                var sim = Arena(new Vector2(1.6f, -5));
                var e = sim.SpawnEnemy(Melee, new Vector2(0, -5));
                var ev = WindupOf(sim, e);
                Dealt(sim, Melee.Id, ev.T1 + 1, () => Assert.GreaterOrEqual(Vector2.Distance(e.Pos, sim.Players[0].Pos), e.Radius + sim.C.Player.Radius - 1e-3f, "inside its target"));
                Assert.Greater(e.Pos.X, 0.6f, "it lunged up to its target");
            }
            {   // a pillar 0.2 m thick on its line, short of the target
                var c = Build();
                c.Arena.Pillars = new[] { new Pillar(new Vector2(1f, -5f), 0.1f) };
                var sim = Sim(content: c);
                sim.Players[0].Pos = new Vector2(1.75f, -5);
                sim.Players[1].Alive = false; sim.Players[1].Hp = 0;
                var e = sim.SpawnEnemy(Melee, new Vector2(0, -5));
                var ev = WindupOf(sim, e);
                Dealt(sim, Melee.Id, ev.T1 + 1, () => Assert.GreaterOrEqual(Vector2.Distance(e.Pos, new Vector2(1f, -5f)), e.Radius + 0.1f - 1e-3f, "inside the pillar"));
                Assert.That(e.Pos.X, Is.InRange(0.3f, 0.4f + 1e-3f), "it stopped on the pillar's near side");
            }
            {   // its target leaves during the windup: the lunge runs out at the rim
                var sim = Arena(new Vector2(0, -10.6f));
                var e = sim.SpawnEnemy(Melee, new Vector2(0, -9.6f));
                var ev = WindupOf(sim, e);
                sim.Players[0].Pos = new Vector2(-4, -6);
                float rim = sim.C.Arena.Radius - e.Radius;
                Dealt(sim, Melee.Id, ev.T1 + 1, () => Assert.LessOrEqual(e.Pos.Length(), rim + 1e-3f, "past the rim"));
                Assert.AreEqual(rim, e.Pos.Length(), 1e-3f, "it lunged up to the rim");
            }
        }

        /// The ticks between `def`'s windup's T1 and its strike (its hit on player 0 standing at `player`, or its shot
        /// leaving); with `pushed`, a push away from its target (a sword's finisher: 0.2 s) carries it through T1.
        static long StrikeAfterItsT1(EnemyDef def, Vector2 player, bool pushed)
        {
            var sim = Arena(player);
            var e = sim.SpawnEnemy(def, new Vector2(0, -5));
            var ev = WindupOf(sim, e);
            while (sim.Tick < ev.T1 - 3) sim.Step();
            if (pushed) sim.Displace(Actor.Enemy(e.Id), e.Pos - player, 1f, 0.2f);   // the six ticks from here on
            for (int t = 0; t < SimConstants.TickRate; t++)
            {
                sim.Step();
                foreach (var x in sim.Events)
                    if ((x.Type == EvType.Damage && x.B == Actor.Enemy(e.Id)) || (x.Type == EvType.ProjSpawn && x.A == Actor.Enemy(e.Id))) return (long)x.Tick - ev.T1;
            }
            Assert.Fail(def.Key + ": no strike");
            return 0;
        }

        /// AC-YB2 on the server (T98): the strike lands at the tick its windup announced, its T1, when the client's bar is full;
        /// also when a push carries the NPC through that tick: the strike breaks out of the push, as a dash does. Before
        /// T98 a pushed NPC thought again only once the push was over, and struck after its bar had filled.
        [Test] public void TheStrikeLandsAtItsWindupsEndEvenWhenPushed()
        {
            Assert.AreEqual(0, StrikeAfterItsT1(Melee, new Vector2(1.6f, -5), pushed: false), "a swing lands at its T1");
            Assert.AreEqual(0, StrikeAfterItsT1(Melee, new Vector2(1.6f, -5), pushed: true), "a swing pushed through its T1");
            Assert.AreEqual(0, StrikeAfterItsT1(Ranged, new Vector2(7f, -5), pushed: false), "a shot leaves at its T1");
            Assert.AreEqual(0, StrikeAfterItsT1(Ranged, new Vector2(7f, -5), pushed: true), "a shot pushed through its T1");
        }

        // ---------- summon (T19b, SPEC-v2 §13.2) ----------

        const ushort Call = 1050;

        static CombatSim Summoner(int count = 4, int cap = 6)
        {
            var c = WithEnemies(Build());
            c.Add(new BossAttackDef { Id = Call, Key = "boss.call", Telegraph = 0.8f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Summon, Count = count, EnemyIds = new[] { Melee.Id, Charger.Id } } } });
            c.Boss.SummonCap = cap;
            return Sim(content: c);
        }

        static void Cast(CombatSim sim) { sim.StartAttack(Call); while (sim.Boss.Current != null) sim.Step(); }

        [Test] public void SummonBringsTheListedNpcsToTheArenaEdge()
        {
            var sim = Summoner();
            Cast(sim);
            var called = sim.Enemies.Where(e => e.Summoned).ToList();
            Assert.AreEqual(4, called.Count);
            Assert.AreEqual(2, called.Count(e => e.Npc.Def == Melee)); Assert.AreEqual(2, called.Count(e => e.Npc.Def == Charger));
            var points = CombatSim.SummonPoints(sim.C.Attack(Call).Emitters[0], sim.C.Arena);
            foreach (var e in called) Assert.IsTrue(points.Any(p => Vector2.Distance(p, e.Npc.Home) < 1e-3f), "spawned on a summon point");
            foreach (var p in points) Assert.AreEqual(sim.C.Arena.Radius - CombatSim.SummonInset, p.Length(), 1e-3f);
        }

        [Test] public void SummonNeverExceedsTheCap()
        {
            var sim = Summoner(count: 4, cap: 6);
            Cast(sim); Cast(sim);
            Assert.AreEqual(6, sim.Enemies.Count(e => e.Summoned));
        }

        [Test] public void PhaseTransitionSendsTheSummonsAway()
        {
            var sim = Summoner();
            Cast(sim);
            var ids = sim.Enemies.Where(e => e.Summoned).Select(e => Actor.Enemy(e.Id)).ToList();
            sim.Boss.Hp = 899; sim.Step();
            Assert.IsTrue(sim.Boss.Transitioning);
            Assert.IsFalse(sim.Enemies.Any(e => e.Summoned));
            var gone = sim.Events.Where(x => x.Type == EvType.Death && ids.Contains(x.A)).ToList();
            Assert.AreEqual(ids.Count, gone.Count);
            Assert.IsTrue(gone.All(x => x.Code == 1), "despawned, not killed: no loot");
        }

        static float Dist(CombatSim sim, Enemy e) => Vector2.Distance(e.Pos, sim.Players[0].Pos);

        [Test] public void IdleUntilAPlayerComesWithinAggro()
        {
            var sim = Arena(new Vector2(-8, -6));
            var e = sim.SpawnEnemy(Melee, new Vector2(6, -6));   // 14 m away, aggro 10
            RunSilent(sim, 60);
            Assert.AreEqual(NpcState.Idle, e.Npc.State);
            Assert.AreEqual(new Vector2(6, -6), e.Pos);
        }

        [Test] public void MeleeRunsInAndHitsWithItsArc()
        {
            var sim = Arena(new Vector2(-4, -6));
            var e = sim.SpawnEnemy(Melee, new Vector2(2, -6));
            RunSilent(sim, 3 * SimConstants.TickRate);
            Assert.LessOrEqual(Dist(sim, e) - e.Radius - sim.C.Player.Radius, Melee.Reach + 0.05f, "closed to its reach");
            Assert.Less(sim.Players[0].Hp, sim.Players[0].MaxHp, "the arc landed");
        }

        [Test] public void RangedKeepsSixToNineMetresAndShoots()
        {
            var sim = Arena(new Vector2(0, -7));
            var e = sim.SpawnEnemy(Ranged, new Vector2(3, -7));   // too close: backs off
            RunSilent(sim, 2 * SimConstants.TickRate);
            for (int t = 0; t < 4 * SimConstants.TickRate; t++)
            {
                sim.Step();
                Assert.That(Dist(sim, e), Is.InRange(5.7f, 9.3f), $"tick {t}");
            }
            Assert.Less(sim.Players[0].Hp, sim.Players[0].MaxHp, "its projectiles land");
        }

        [Test] public void RangedClosesInFromFarAway()
        {
            var sim = Arena(new Vector2(-6, -5));
            var e = sim.SpawnEnemy(Ranged, new Vector2(6, -5));   // 12 m, inside aggro 13
            RunSilent(sim, 3 * SimConstants.TickRate);
            Assert.That(Dist(sim, e), Is.InRange(5.7f, 9.3f));
        }

        [Test] public void ChargerStunsWhenItRunsIntoAWall()
        {
            var sim = Arena(new Vector2(0, -9.5f));                // at the rim: the charge overshoots into the wall
            var e = sim.SpawnEnemy(Charger, new Vector2(0, -4f));
            NpcState seen = NpcState.Idle;
            for (int t = 0; t < 4 * SimConstants.TickRate && seen != NpcState.Stunned; t++) { sim.Step(); seen = e.Npc.State; }
            Assert.AreEqual(NpcState.Stunned, seen);
            Assert.Less(sim.Players[0].Hp, sim.Players[0].MaxHp, "ran through the player on the way");
            var at = e.Pos;
            RunSilent(sim, (int)(Charger.Stun * SimConstants.TickRate) - 2);
            Assert.AreEqual(NpcState.Stunned, e.Npc.State);
            Assert.AreEqual(at, e.Pos, "a stunned charger does not move");
        }

        [Test] public void ChargerWithRoomToSpareRecoversWithoutAStun()
        {
            var sim = Arena(new Vector2(-6, -4));
            var e = sim.SpawnEnemy(Charger, new Vector2(1, -4));   // charge ends mid-arena
            bool stunned = false, recovered = false;
            for (int t = 0; t < 4 * SimConstants.TickRate; t++)
            {
                sim.Step();
                stunned |= e.Npc.State == NpcState.Stunned;
                recovered |= e.Npc.State == NpcState.Recovery;
            }
            Assert.IsTrue(recovered); Assert.IsFalse(stunned);
        }

        [Test] public void LeashedNpcWalksHomeAndHeals()   // AC-E2
        {
            var sim = Arena(new Vector2(-1, -4));
            var home = new Vector2(-9, -4);
            var e = sim.SpawnEnemy(Melee, home);
            e.Hp = 20;
            sim.Players[0].Pos = new Vector2(-2, -4);               // inside aggro: the chase starts
            RunSilent(sim, 5);
            sim.Players[0].Pos = new Vector2(9, -4);                // kite it past 15 m from home
            NpcState seen = NpcState.Idle;
            for (int t = 0; t < 8 * SimConstants.TickRate && seen != NpcState.Return; t++) { sim.Step(); seen = e.Npc.State; }
            Assert.AreEqual(NpcState.Return, seen);
            Assert.LessOrEqual(Vector2.Distance(e.Pos, home), Melee.Leash + 0.3f);
            sim.Players[0].Pos = new Vector2(9.5f, -2);              // stays out of aggro
            RunSilent(sim, 6 * SimConstants.TickRate);
            Assert.AreEqual(NpcState.Idle, e.Npc.State);
            Assert.Less(Vector2.Distance(e.Pos, home), 0.6f);
            Assert.AreEqual(e.MaxHp, e.Hp, "healed");
        }

        /// T47 (SPEC-v2 §5.1, Should): an elite drops its weapon to every living player on a seeded 30 % roll.
        static readonly EnemyDef Elite = new() { Id = 899, Key = "npc.test_elite", Archetype = Archetype.Melee, MaxHp = 40, Gold = 5, Xp = 10, Aggro = 0.1f, Drop = 705, DropChance = 0.3f };
        static Content _real;

        static bool Drops(int seed)
        {
            if (_real == null) { _real = EG.Data.ContentRegistry.Load().Build(); _real.Add(Elite); }
            var sim = new CombatSim(_real, new[] { Element.Fire, Element.Water }, seed, 100);
            var e = sim.SpawnEnemy(Elite, new Vector2(6, -2));
            e.Hp = 0; sim.Step();
            bool got = sim.Players[0].Character.Weapons.Contains(Elite.Drop);
            Assert.AreEqual(got, sim.Players[1].Character.Weapons.Contains(Elite.Drop), "both or neither");
            Assert.AreEqual(got ? 2 : 0, sim.Events.Single(x => x.Type == EvType.Death && x.A == Actor.Enemy(e.Id)).Code, "the death says so (Code 2)");
            return got;
        }

        [Test] public void AnEliteDropsItsWeaponOnASeededThirtyPercent()
        {
            var rolls = Enumerable.Range(1, 200).Select(Drops).ToArray();
            float rate = rolls.Count(x => x) / 200f;
            TestContext.WriteLine($"dropped {rate:P0}");
            Assert.That(rate, Is.InRange(0.2f, 0.4f));
            for (int seed = 1; seed <= 10; seed++) Assert.AreEqual(rolls[seed - 1], Drops(seed), "the same seed, the same roll");
        }

        [Test] public void EveryLevelHasOneEliteStrongerThanItsBrute()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            foreach (var biome in LevelMapTests.Biomes)
            {
                var met = LevelMapTests.Map(biome).Zones.SelectMany(z => z.Enemies).Select(c.Enemy).ToList();
                var elites = met.Where(d => d.Drop != 0).ToList();
                Assert.AreEqual(1, elites.Count, biome);
                var elite = elites[0]; var brute = c.Enemies.Values.Single(d => d.Key == $"npc.{biome.ToLowerInvariant()}_brute");
                Assert.Greater(elite.MaxHp, brute.MaxHp, biome); Assert.Greater(elite.Damage, brute.Damage, biome);
                Assert.Greater(elite.Gold, brute.Gold, biome); Assert.Greater(elite.Radius, brute.Radius, biome);
                Assert.AreEqual(0.3f, elite.DropChance, 1e-5f, biome);
                Assert.IsNotNull(c.Weapon(elite.Drop), $"{biome}: drops a weapon");
            }
        }
    }
}
