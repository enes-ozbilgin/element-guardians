using System.Linq;
using System.Numerics;
using EG.AI;
using EG.Core;
using NUnit.Framework;

namespace EG.Tests
{
    /// T102 (SPEC-v4 §7, plan §3.5, boss-move): between its attacks the Magma Titan walks toward the living player with
    /// the most threat and stops its preferred distance from it; from an attack's telegraph to its recovery's end it
    /// stands where the telegraph showed it. T112: the Root Guardian and the Frost Giant walk the same way; the Sun Sphinx
    /// moves only under the sand, as its burrow starts, to where it comes up near its target; the Storm Monolith keeps its place.
    public class BossMoveTests
    {
        const string Titan = "boss.magma_titan", Monolith = "boss.storm_monolith", Sphinx = "boss.sun_sphinx";
        const ushort Burrow = 1053;   // sun.burrow
        public static readonly string[] Bosses = { Monolith, "boss.root_guardian", "boss.sun_sphinx", "boss.frost_giant", Titan };

        /// The arena test bed (like -debug-boss) with `key` as its boss and no attack: the opening delay is all walking time.
        static CombatSim TestBed(string key)
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            c.Boss = c.Bosses.Values.Single(b => b.Key == key);
            c.Boss.FirstAttackDelay = 1000f;
            return new CombatSim(c, new[] { Element.Earth, Element.Earth }, 1, 100);   // Earth: the slowest walker
        }

        static float Gap(CombatSim sim, PlayerState p) => Vector2.Distance(sim.Boss.Pos, p.Pos);

        /// AC-BM1: the Titan walks at its phase's speed toward the living player with the most threat, even past a
        /// nearer one, and stops its preferred distance from it.
        [Test] public void TheTitanWalksToItsLeadingTargetAndStopsAtItsPreferredRange()
        {
            var sim = TestBed(Titan);
            var ph = sim.BossRules.Phases[0];
            Assert.AreEqual((2.5f, 5f), (ph.MoveSpeed, ph.PreferredRange), "MagmaTitan.asset");
            PlayerState near = sim.Players[0], far = sim.Players[1];
            near.Pos = new Vector2(-5f, -2f); far.Pos = new Vector2(7f, -7f);   // the boss stands at (0, 2)
            far.RecentDamage.Enqueue((sim.Tick, 40f));
            float last = Gap(sim, far);
            for (int t = 0; t < 4 * SimConstants.TickRate; t++)
            {
                var before = sim.Boss.Pos;
                sim.Step();
                Assert.LessOrEqual(Vector2.Distance(before, sim.Boss.Pos), ph.MoveSpeed * SimConstants.Dt + 1e-4f, "its speed");
                Assert.LessOrEqual(Gap(sim, far), last + 1e-5f, "toward the threat");
                last = Gap(sim, far);
            }
            Assert.That(last, Is.InRange(ph.PreferredRange - 1e-3f, ph.PreferredRange + ph.MoveSpeed * SimConstants.Dt), "stops at its preferred range");
        }

        /// AC-BM1 (T112): the Root Guardian (slowly) and the Frost Giant walk as the Titan does, in every phase: toward the
        /// living player with the most threat, even past a nearer one, at their phase's speed, and stop at their preferred range.
        [TestCase("boss.root_guardian", 1.5f, 5f)]
        [TestCase("boss.frost_giant", 2f, 5f)]
        public void TheRootGuardianAndTheFrostGiantWalkToTheirLeadingTargetToo(string key, float speed, float range)
        {
            for (int phase = 1; phase <= TestBed(key).BossRules.Phases.Length; phase++)
            {
                var sim = TestBed(key);
                sim.Boss.Phase = phase;
                var ph = sim.BossRules.Phases[phase - 1];
                Assert.AreEqual((speed, range), (ph.MoveSpeed, ph.PreferredRange), $"{key}'s asset, phase {phase}");
                PlayerState near = sim.Players[0], far = sim.Players[1];
                near.Pos = new Vector2(-5f, -2f); far.Pos = new Vector2(7f, -7f);   // the boss stands at (0, 2)
                float last = Gap(sim, far);
                int ticks = (int)(((last - range) / speed + 1f) * SimConstants.TickRate);   // the way there, and a second standing
                for (int t = 0; t < ticks; t++)
                {
                    if (t % SimConstants.TickRate == 0) far.RecentDamage.Enqueue((sim.Tick, 40f));   // it keeps the lead
                    var before = sim.Boss.Pos;
                    sim.Step();
                    Assert.LessOrEqual(Vector2.Distance(before, sim.Boss.Pos), speed * SimConstants.Dt + 1e-4f, $"phase {phase}: its speed");
                    Assert.LessOrEqual(Gap(sim, far), last + 1e-5f, $"phase {phase}: toward the threat");
                    last = Gap(sim, far);
                }
                Assert.That(last, Is.InRange(range - 1e-3f, range + speed * SimConstants.Dt), $"phase {phase}: stops at its preferred range");
            }
        }

        /// AC-BM1, AC-BM2's exception, AC-BM4 (T112, SPEC-v4 §7.1): the Sun Sphinx never walks. Its burrow's telegraph shows it
        /// where it stands; as it goes under (the active stage) it locks where it comes up, its preferred range from its primary
        /// target, past it (somewhere else), and moves there under the sand; the active stage's event says where, so its
        /// burst is marked there from the burrow's start. Its body is there already: its target, walking at the spot, is held
        /// off it, and the burst throws it back. It stays where it came up until the attack ends.
        [Test] public void TheSunSphinxComesUpNearItsTargetWhereItsBurstIsMarked()
        {
            var sim = TestBed(Sphinx);
            float body = sim.BossRules.BodyRadius, touch = body + sim.C.Player.Radius;
            foreach (var ph in sim.BossRules.Phases) Assert.AreEqual((0f, 3f), (ph.MoveSpeed, ph.PreferredRange), "SunSphinx.asset: it never walks, and comes up 3 m from its target");
            PlayerState other = sim.Players[0], target = sim.Players[1];
            other.Pos = new Vector2(5f, 3f); target.Pos = new Vector2(-2f, -4f);   // the boss stands at (0, 2)
            target.RecentDamage.Enqueue((sim.Tick, 40f));
            var spawn = sim.Boss.Pos;
            sim.StartAttack(Burrow);
            Assert.AreEqual(1, sim.Boss.Current.Primary, "the target leads");
            Vector2? exit = null;
            for (int t = 0; t < 8 * SimConstants.TickRate && sim.Boss.Current != null; t++)
            {
                var move = exit is { } x && sim.Burrowed ? Geo.SafeNormalize(x - target.Pos, Vector2.Zero) : Vector2.Zero;   // under the sand, it walks at the spot
                sim.SetInput(1, new InputIntent { Seq = (uint)(sim.Tick + 1), ClientTick = sim.Tick, Move = move, Aim = spawn });
                sim.Step();
                foreach (var e in sim.Events.Where(e => e.Type == EvType.BossAttack && e.Code == (byte)AttackStage.Active))
                {
                    exit = sim.Boss.Pos;
                    Assert.IsTrue(sim.Burrowed, "it moves under the sand");
                    Assert.AreEqual(exit.Value, new Vector2(e.F1, e.F2), "the burrow's start says where it comes up: its burst is marked there from then");
                    Assert.AreEqual(3f, Vector2.Distance(exit.Value, target.Pos), 1e-4f, "3 m from its target");
                    Assert.Greater(Vector2.Distance(exit.Value, spawn), 3f, "somewhere else");
                    Assert.LessOrEqual(exit.Value.Length(), sim.C.Arena.Radius - 2f * sim.C.Player.Radius - body + 1e-4f, "a player's width in from the rim");
                }
                Assert.AreEqual(exit ?? spawn, sim.Boss.Pos, $"tick {t}: where it stands through the telegraph, then where it comes up until the attack ends");
                foreach (var p in sim.Players) Assert.GreaterOrEqual(Vector2.Distance(sim.Boss.Pos, p.Pos), touch - 1e-3f, $"tick {t}: in player {p.Slot}");
            }
            Assert.IsNotNull(exit, "it went under");
            Assert.Less(target.Hp, target.MaxHp, "its burst hits the target standing by its body");
            Assert.Greater(Vector2.Distance(target.Pos, exit.Value), touch + 1f, "and throws it back");
        }

        /// AC-BM1, AC-BM4 (T112): where past its target would be beyond the rim (or in a player), the Sphinx turns round its
        /// target, 30 degrees at a time, to the first spot clear of the rim and of every body; still 3 m from its target.
        [Test] public void WherePastItsTargetIsBeyondTheRimTheSphinxTurnsRoundIt()
        {
            var sim = TestBed(Sphinx);
            float body = sim.BossRules.BodyRadius, touch = body + sim.C.Player.Radius;
            PlayerState other = sim.Players[0], target = sim.Players[1];
            target.Pos = new Vector2(0f, -7.5f);   // straight south of the boss at (0, 2), 3.5 m in from the rim
            other.Pos = new Vector2(-3f, -7f);     // where turning one way first would put it
            target.RecentDamage.Enqueue((sim.Tick, 40f));
            sim.StartAttack(Burrow);
            for (int t = 0; t < 3 * SimConstants.TickRate && !sim.Burrowed; t++) sim.Step();
            Assert.IsTrue(sim.Burrowed, "it went under");
            var exit = sim.Boss.Pos;
            Assert.AreEqual(3f, Vector2.Distance(exit, target.Pos), 1e-4f, "3 m from its target");
            Assert.LessOrEqual(exit.Length(), sim.C.Arena.Radius - 2f * sim.C.Player.Radius - body + 1e-4f, "a player's width in from the rim");
            foreach (var p in sim.Players) Assert.GreaterOrEqual(Vector2.Distance(exit, p.Pos), touch - 1e-4f, $"clear of player {p.Slot}");
        }

        /// AC-BM1: with equal threat it walks to the nearer player; a fallen one, whatever its threat, it leaves alone.
        [Test] public void OfEqualThreatsTheNearerLeadsAndTheFallenNever()
        {
            var sim = TestBed(Titan);
            PlayerState fallen = sim.Players[0], near = sim.Players[1];
            fallen.Pos = new Vector2(-6f, -4f); near.Pos = new Vector2(7f, -6f);   // the fallen one is the nearer
            fallen.RecentDamage.Enqueue((sim.Tick, 40f));
            fallen.Hp = 0;
            for (int t = 0; t < 4 * SimConstants.TickRate; t++) sim.Step();
            Assert.IsFalse(fallen.Alive);
            Assert.That(Gap(sim, near), Is.InRange(4.999f, 5.1f), "it went to the living one");

            sim = TestBed(Titan);
            sim.Players[0].Pos = new Vector2(-6f, -4f); sim.Players[1].Pos = new Vector2(7f, -6f);   // no threat either
            for (int t = 0; t < 4 * SimConstants.TickRate; t++) sim.Step();
            Assert.That(Gap(sim, sim.Players[0]), Is.InRange(4.999f, 5.1f), "the nearer of equals");
        }

        /// T103 (AC-BM5's "difference 0"): every stage of an attack tells the clients where the boss stands, in its BossAttack
        /// event's F1 and F2 (fields the event had free: the message keeps its form): the Titan's from wherever it walked to.
        [Test] public void EveryStageOfAnAttackSaysWhereTheBossStands()
        {
            var sim = TestBed(Titan);
            var spawn = sim.Boss.Pos;
            sim.Boss.NextAttackTick = sim.Tick + 2 * SimConstants.TickRate;   // two seconds' walk, then its attacks
            sim.Players[0].Pos = new Vector2(-6f, -7f); sim.Players[1].Pos = new Vector2(7f, -7f);
            int stages = 0, away = 0;
            for (int t = 0; t < 20 * SimConstants.TickRate && sim.Outcome == Outcome.None; t++)
            {
                sim.Step();
                foreach (var p in sim.Players) p.Hp = p.MaxHp;
                foreach (var e in sim.Events.Where(e => e.Type == EvType.BossAttack))
                {
                    Assert.AreEqual(sim.Boss.Pos, new Vector2(e.F1, e.F2), $"tick {sim.Tick}, stage {(AttackStage)e.Code}");
                    stages++;
                    if (Vector2.Distance(sim.Boss.Pos, spawn) > 1f) away++;
                }
            }
            Assert.Greater(stages, 6, "a few attacks, every stage");
            Assert.Greater(away, 3, "attacks from where it walked to");
        }

        /// AC-BM1: the Storm Monolith has no speed in its data and never moves.
        [Test] public void TheStormMonolithNeverMoves()
        {
            var sim = TestBed(Monolith);
            var at = sim.Boss.Pos;
            sim.Players[1].Pos = new Vector2(7f, -7f);
            sim.Players[1].RecentDamage.Enqueue((sim.Tick, 40f));
            for (int t = 0; t < 4 * SimConstants.TickRate; t++) { sim.Step(); Assert.AreEqual(at, sim.Boss.Pos); }
        }

        /// AC-BM2, AC-BM4 (and AC-BM1 in a fight) every day: 400 attacks of each boss. The whole measurement, 2 000 of each
        /// (10 000 decisions, two minutes), runs in the Slow set beside AC-B6.
        [TestCaseSource(nameof(Bosses))]
        public void StandsStillFromTelegraphToRecoveryAndWalksOnlyBetween(string key) => Fights(key, 400);

        [TestCaseSource(nameof(Bosses)), Category("Slow")]
        public void TenThousandDecisionsStandStill(string key) => Fights(key, 2000);

        /// `decisions` attacks of boss `key` on its level's own arena against two scripted players who never fall (slot 0
        /// keeps its book's 7 m, beyond the Titan's 5 m; slot 1 swaps sword and book). Every tick: the boss moves only
        /// between attacks and out of a phase change, at its phase's speed and toward its target; it never overlaps a player
        /// or the ring, nor, in a lava phase, the lava; every attack starts on the tick it was due: the walk takes no time
        /// from the attacks. The one exception (T112): as a burrow starts the Sphinx moves under the sand to where it comes
        /// up, its preferred range from its target, and that stage's event says where.
        static void Fights(string key, int decisions)
        {
            int decided = 0, fights = 0; uint battle = 0;
            int[] walked = null, surfaced = null; bool walker = false, burrower = false;
            for (int seed = 1; decided < decisions; seed++, fights++)
            {
                var c = EG.Data.ContentRegistry.Load().Build();
                foreach (var id in c.Enemies.Keys.ToList())   // T112: the players here never turn on the Root Guardian's saplings, whose mending held it in its first phase
                {
                    if (c.Enemies[id].HealBoss <= 0f) continue;
                    var mends = UnityEngine.JsonUtility.FromJson<EnemyDef>(UnityEngine.JsonUtility.ToJson(c.Enemies[id]));   // a copy: the asset stays as it is
                    mends.HealBoss = 0f;
                    c.Enemies[id] = mends;
                }
                var map = new Campaign(c).Levels.First(m => c.BossOf(m.Boss).Key == key);
                var sim = new CombatSim(c, new[] { Element.Earth, Element.Water }, seed, 100, map: map, respawn: CampaignSim.InsideTheArena(map));
                var brains = new[] { new ScriptedPlayer(0, PlayStyle.Ranged, 0.37f * seed), new ScriptedPlayer(1, PlayStyle.Mixed, 0.5f + 0.21f * seed) };
                walked ??= new int[sim.BossRules.Phases.Length + 1];
                surfaced ??= new int[sim.BossRules.Phases.Length + 1];
                walker = sim.BossRules.Phases.Any(p => p.MoveSpeed > 0f);
                burrower = sim.BossRules.Phases.Any(p => p.Attacks.Any(a => CombatSim.Burrows(c.Attack(a))));
                float body = sim.BossRules.BodyRadius, touch = body + c.Player.Radius;
                AttackRun run = null;
                for (int t = 0; t < 600 * SimConstants.TickRate && sim.Outcome == Outcome.None && decided < decisions; t++)
                {
                    Vector2 before = sim.Boss.Pos; uint due = sim.Boss.NextAttackTick;
                    bool busy = sim.Boss.Current != null || sim.Boss.Transitioning;
                    for (int i = 0; i < 2; i++) sim.SetInput(i, brains[i].Think(sim));
                    sim.Step();
                    foreach (var p in sim.Players) p.Hp = p.MaxHp;   // nobody falls: the fight is about where the boss stands
                    if (sim.BattleStarted) battle++;
                    string at = $"{key} seed {seed} tick {sim.Tick}";
                    var b = sim.Boss.Pos; var ph = sim.BossRules.Phases[sim.Boss.Phase - 1];
                    if (sim.Boss.Current != null && sim.Boss.Current != run)
                    {
                        run = sim.Boss.Current; decided++;
                        Assert.AreEqual(due, sim.Tick, $"{at}: the attack starts when it was due");
                    }
                    if (b != before && sim.Boss.Current is { } r && CombatSim.Burrows(r.Def) && sim.Events.Any(e => e.Type == EvType.BossAttack && e.Code == (byte)AttackStage.Active))
                    {
                        var go = sim.Events.Single(e => e.Type == EvType.BossAttack);
                        Assert.IsTrue(sim.Burrowed, $"{at}: it moves under the sand only");
                        Assert.AreEqual(b, new Vector2(go.F1, go.F2), $"{at}: the burrow's start says where it comes up");
                        Assert.AreEqual(ph.PreferredRange, Vector2.Distance(b, sim.Players[r.Primary].Pos), 1e-3f, $"{at}: near its target");
                        surfaced[sim.Boss.Phase]++;
                    }
                    else if (b != before)
                    {
                        Assert.IsFalse(busy || sim.Boss.Current != null, $"{at}: moved during an attack or a phase change");
                        Assert.LessOrEqual(Vector2.Distance(before, b), ph.MoveSpeed * SimConstants.Dt + 1e-4f, $"{at}: its phase's speed");
                        if (sim.Boss.WalkTarget >= 0)
                        {
                            var target = sim.Players[sim.Boss.WalkTarget].Pos;
                            Assert.LessOrEqual(Vector2.Distance(b, target), Vector2.Distance(before, target) + 1e-4f, $"{at}: toward its target");
                        }
                        walked[sim.Boss.Phase]++;
                    }
                    foreach (var p in sim.Players) Assert.GreaterOrEqual(Vector2.Distance(b, p.Pos), touch - 1e-3f, $"{at}: in player {p.Slot}");
                    Assert.LessOrEqual(Vector2.Distance(b, map.ArenaCenter), map.ArenaRadius - body + 1e-3f, $"{at}: through the ring");
                    if (ph.LavaSpeed > 0f) Assert.LessOrEqual(b.Length() + body, sim.SafeRadius + 1e-3f, $"{at}: in the lava");
                }
            }
            TestContext.WriteLine($"{key}: {decided} attacks in {fights} fights, {battle / (float)SimConstants.TickRate / decided:0.000} s per attack; walked {string.Join("/", walked.Skip(1))} ticks by phase; came up elsewhere {string.Join("/", surfaced.Skip(1))} times");
            if (walker) for (int p = 1; p < walked.Length; p++) Assert.Greater(walked[p], 100, $"{key} walks in phase {p}");
            else Assert.AreEqual(0, walked.Sum(), $"{key} never walks");
            if (burrower) for (int p = 1; p < surfaced.Length; p++) Assert.Greater(surfaced[p], 0, $"{key} comes up elsewhere in phase {p}");
            else Assert.AreEqual(0, surfaced.Sum(), $"{key} never burrows");
        }

        /// AC-BM3: a player of the slowest element walking straight away from any boss, in any of its phases, only gets
        /// farther: no boss walks as fast as a player (ContentValidator: 60 % of the slowest one at most). Walking already
        /// (T112): from a standstill on the Frost Giant's ice a player gathers speed over a few tenths of a second, the boss
        /// gaining up to 0.3 m meanwhile.
        [TestCaseSource(nameof(Bosses))]
        public void APlayerWalkingStraightAwayGetsFarther(string key)
        {
            for (int phase = 1; phase <= TestBed(key).BossRules.Phases.Length; phase++)
            {
                var sim = TestBed(key);
                sim.Boss.Phase = phase;
                var me = sim.Players[1];
                sim.Players[0].Hp = 0;
                float touch = sim.BossRules.BodyRadius + sim.C.Player.Radius;   // out of its body, beyond its preferred range
                me.Pos = sim.Boss.Pos + new Vector2(0f, -(System.Math.Max(sim.BossRules.Phases[phase - 1].PreferredRange, touch) + 1f));
                me.Vel = new Vector2(0f, -me.Role.Speed * me.Stats.Speed);
                float last = Gap(sim, me);
                for (int t = 0; t < 36; t++)   // 1.2 s: the player stays short of the rim
                {
                    sim.SetInput(1, new InputIntent { Seq = (uint)(sim.Tick + 1), ClientTick = sim.Tick, Move = new Vector2(0f, -1f) });
                    sim.Step();
                    Assert.Greater(Gap(sim, me), last, $"{key} phase {phase} tick {t}");
                    last = Gap(sim, me);
                }
            }
        }

        /// AC-BM4: a player in its way stops the Titan short of it: it never walks into a player, nor pushes one.
        [Test] public void APlayerInItsWayStopsTheTitan()
        {
            var sim = TestBed(Titan);
            PlayerState blocker = sim.Players[0], target = sim.Players[1];
            var stand = new Vector2(0.5f, -1.5f);
            blocker.Pos = stand; target.Pos = new Vector2(0f, -9f);   // the boss at (0, 2) walks south, through the blocker
            target.RecentDamage.Enqueue((sim.Tick, 40f));
            float touch = sim.BossRules.BodyRadius + sim.C.Player.Radius;
            for (int t = 0; t < 3 * SimConstants.TickRate; t++)
            {
                sim.Step();
                Assert.GreaterOrEqual(Gap(sim, blocker), touch - 1e-4f, $"tick {t}: in the player");
                Assert.AreEqual(stand, blocker.Pos, "never pushed");
            }
            Assert.Less(Gap(sim, blocker), touch + 0.1f, "it came up to the player in its way and stopped there");
        }

        /// AC-BM4: a pillar and the rim hold the Titan as they hold a player (the same Movement.StepWorld): with no
        /// preferred range it goes round the pillar between it and its target, overlapping neither.
        [Test] public void APillarAndTheRimHoldTheTitan()
        {
            var sim = TestBed(Titan);
            foreach (var ph in sim.BossRules.Phases) ph.PreferredRange = 0f;
            sim.Boss.Pos = new Vector2(8f, 2.8f);   // a player's width in from the rim (8.5 m), the furthest it goes
            var target = sim.Players[1];
            target.Pos = new Vector2(6f, 8.2f);   // the pillar at (8.5, 6.5) stands between them
            sim.Players[0].Hp = 0;
            float body = sim.BossRules.BodyRadius;
            var pillar = sim.C.Arena.Pillars.OrderBy(p => Vector2.Distance(p.Center, new Vector2(8.5f, 6.5f))).First();
            for (int t = 0; t < 4 * SimConstants.TickRate; t++)
            {
                sim.Step();
                Assert.GreaterOrEqual(Vector2.Distance(sim.Boss.Pos, pillar.Center), body + pillar.Radius - 1e-3f, $"tick {t}: in the pillar");
                Assert.LessOrEqual(sim.Boss.Pos.Length(), sim.C.Arena.Radius - body + 1e-3f, $"tick {t}: through the rim");
            }
            Assert.Less(Gap(sim, target), body + sim.C.Player.Radius + 0.1f, "round the pillar to its target");
        }

        /// AC-BM4: in its lava phase the Titan keeps its whole body off the lava: found by the rim when the phase comes,
        /// it walks in ahead of the lava, and it does not follow a player into it.
        [Test] public void InItsLavaPhaseTheTitanKeepsOutOfTheLava()
        {
            var sim = TestBed(Titan);
            sim.Boss.Phase = 3;
            float body = sim.BossRules.BodyRadius;
            sim.Boss.Pos = new Vector2(0f, -(sim.SafeRadius - body - 0.1f));   // its body 0.1 m short of the lava
            var me = sim.Players[1];
            me.Pos = sim.Boss.Pos + new Vector2(0f, -2.2f);   // in the lava soon, right by the boss
            me.RecentDamage.Enqueue((sim.Tick, 40f));
            sim.Players[0].Hp = 0;
            Assert.Greater(sim.Boss.Pos.Length() + body, sim.SafeRadius - 0.6f, "the boss starts by the lava's edge");
            for (int t = 0; t < 25 * SimConstants.TickRate; t++)
            {
                if (t % SimConstants.TickRate == 0) me.RecentDamage.Enqueue((sim.Tick, 40f));
                sim.Step();
                me.Hp = me.MaxHp;
                Assert.LessOrEqual(sim.Boss.Pos.Length() + body, sim.SafeRadius + 1e-3f, $"tick {t}: in the lava");
            }
            Assert.Greater(Gap(sim, me), sim.BossRules.Phases[2].PreferredRange, "it left the player in the lava");
        }

        /// SPEC-v4 §7.1: a boss walks at most 60 % of the slowest element's speed, so a player can always walk away.
        [Test] public void ABossFasterThanItsPlayersCanWalkIsRefused()
        {
            var registry = EG.Data.ContentRegistry.Load();
            Assert.IsEmpty(EG.Data.ContentValidator.Validate(registry).Where(e => e.Contains("MoveSpeed")), "the shipped bosses");
            var copy = UnityEngine.Object.Instantiate(registry);
            copy.Boss = UnityEngine.Object.Instantiate(registry.Boss);
            copy.Boss.Def = UnityEngine.JsonUtility.FromJson<BossDef>(UnityEngine.JsonUtility.ToJson(registry.Boss.Def));
            copy.Boss.Def.Phases[0].MoveSpeed = 2.8f;   // Earth walks 4.5 m/s: 2.7 is the most
            Assert.IsTrue(EG.Data.ContentValidator.Validate(copy).Any(e => e.Contains("phase 1: MoveSpeed")), "too fast");
            copy.Boss.Def.Phases[0].MoveSpeed = -1f;
            Assert.IsTrue(EG.Data.ContentValidator.Validate(copy).Any(e => e.Contains("phase 1: MoveSpeed")), "backwards");
        }
    }
}
