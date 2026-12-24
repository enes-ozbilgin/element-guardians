using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    public class MovementTests
    {
        [Test] public void MovesAtSpeedAndStaysInsideArena()
        {
            var arena = new ArenaDef { Radius = 11f };
            var p = Movement.Step(Vector2.Zero, new Vector2(5, 0), SimConstants.Dt, 0.45f, arena, new Vector2(0, 50), 1f);
            Assert.AreEqual(5f / 30f, p.X, 1e-5f);
            var edge = Movement.Step(new Vector2(10.5f, 0), new Vector2(50, 0), 1f, 0.45f, arena, new Vector2(0, 50), 1f);
            Assert.AreEqual(11f - 0.45f, edge.Length(), 1e-4f);
        }

        [Test] public void PillarsAndBossBodyPushOut()
        {
            var arena = new ArenaDef { Radius = 11f, Pillars = new[] { new Pillar(new Vector2(5, 0), 1f) } };
            var p = Movement.Step(new Vector2(3.5f, 0), new Vector2(1, 0), 0.5f, 0.45f, arena, new Vector2(-5, 0), 1.6f);
            Assert.GreaterOrEqual(Vector2.Distance(p, new Vector2(5, 0)), 1.45f - 1e-4f);
            var q = Movement.Step(new Vector2(-3f, 0), new Vector2(-1, 0), 0.5f, 0.45f, arena, new Vector2(-5, 0), 1.6f);
            Assert.GreaterOrEqual(Vector2.Distance(q, new Vector2(-5, 0)), 2.05f - 1e-4f);
        }

        [Test] public void MouseRayHitsCombatPlane()
        {
            // Camera 55 deg pitch looking at the origin from 20 m away.
            float pitch = 55f * Geo.Deg2Rad;
            var dir = new Vector3(0, -(float)System.Math.Sin(pitch), (float)System.Math.Cos(pitch));
            var origin = -dir * 20f + new Vector3(3, 0, 2);
            Assert.IsTrue(Geo.RayToPlane(origin, dir, 0f, out var hit));
            Assert.AreEqual(3f, hit.X, 1e-4f); Assert.AreEqual(2f, hit.Y, 1e-4f);
            Assert.IsFalse(Geo.RayToPlane(origin, new Vector3(0, 1, 0), 0f, out _));
        }
    }

    public class IntentGateTests
    {
        static InputIntent I(uint seq, uint tick) => new() { Seq = seq, ClientTick = tick, Move = new Vector2(1, 0), Aim = new Vector2(0, 1) };

        [Test] public void DuplicateAndOlderSequencesAreDropped()
        {
            var g = new IntentGate(); var i = I(5, 100);
            Assert.AreEqual(Reject.None, g.Check(ref i, 100));
            i = I(5, 100); Assert.AreEqual(Reject.StaleOrDuplicate, g.Check(ref i, 101));
            i = I(4, 100); Assert.AreEqual(Reject.StaleOrDuplicate, g.Check(ref i, 101));
            i = I(6, 101); Assert.AreEqual(Reject.None, g.Check(ref i, 101));
        }

        [Test] public void NonFiniteTooOldAndFutureAreRejected()
        {
            var g = new IntentGate();
            var i = I(1, 100); i.Aim = new Vector2(float.NaN, 0); Assert.AreEqual(Reject.NonFinite, g.Check(ref i, 100));
            i = I(2, 100); i.Move = new Vector2(float.PositiveInfinity, 0); Assert.AreEqual(Reject.NonFinite, g.Check(ref i, 100));
            i = I(3, 10); Assert.AreEqual(Reject.TooOld, g.Check(ref i, 100));
            i = I(4, 500); Assert.AreEqual(Reject.FromFuture, g.Check(ref i, 100));
        }

        [Test] public void OversizedMoveIsClamped()
        {
            var g = new IntentGate(); var i = I(1, 100); i.Move = new Vector2(10, 0);
            Assert.AreEqual(Reject.None, g.Check(ref i, 100));
            Assert.AreEqual(1f, i.Move.Length(), 1e-5f);
        }

        /// T126: the way of the last dash press. Not finite: refused like the move and the aim. Any other length is made 1, so
        /// no way sent makes a dash go farther (10 long would be a 40 m dash); none stays none (the sim's own way).
        [Test] public void ADashWayIsFiniteAndOfUnitLength()
        {
            var g = new IntentGate();
            var i = I(1, 100); i.DashDir = new Vector2(float.NaN, 0); Assert.AreEqual(Reject.NonFinite, g.Check(ref i, 100));
            i = I(2, 100); i.DashDir = new Vector2(0, 10); Assert.AreEqual(Reject.None, g.Check(ref i, 100));
            Assert.AreEqual(new Vector2(0, 1), i.DashDir, "made 1 long");
            i = I(3, 100); i.DashDir = new Vector2(0.06f, -0.08f); Assert.AreEqual(Reject.None, g.Check(ref i, 100));
            Assert.AreEqual(1f, i.DashDir.Length(), 1e-6f, "a short one too");
            i = I(4, 100); Assert.AreEqual(Reject.None, g.Check(ref i, 100));
            Assert.AreEqual(Vector2.Zero, i.DashDir, "none stays none");
        }

        /// T36: a level stretches ~200 m from the arena, so the aim limit is measured from the player, not the origin.
        [Test] public void AimIsLimitedAroundThePlayerNotTheOrigin()
        {
            var g = new IntentGate(); var i = I(1, 100); i.Aim = new Vector2(17, -150);
            Assert.AreEqual(Reject.None, g.Check(ref i, 100));
            Assert.AreEqual(new Vector2(17, -150), i.Aim, "a rock 150 m down the corridor is a fine target");

            var sim = TestContent.Sim();
            var p = sim.Players[0];
            TestContent.Hold(sim, 0, 0, p.Pos + new Vector2(1000, 0), 0); sim.Step();
            Assert.AreEqual(IntentGate.MaxAimDistance, Vector2.Distance(p.Aim, p.Pos), 1e-3f, "but not a kilometre away");
        }

        [Test] public void FloodIsRateLimited()
        {
            var g = new IntentGate(); int rejected = 0;
            for (uint s = 1; s <= 200; s++) { var i = I(s, 100); if (g.Check(ref i, 100) == Reject.RateLimited) rejected++; }
            Assert.AreEqual(200 - IntentGate.MaxIntentsPerSecond, rejected);
        }
    }

    /// T74: the server keeps a small queue per player and applies one intent per tick, so two intents that arrive in the
    /// same tick are both applied, in order, and the snapshot can say which was applied last (the client's replay, T76).
    public class IntentQueueTests
    {
        static InputIntent I(uint seq) => new() { Seq = seq };

        [Test] public void IntentsComeOutOneAtATimeInTheirOrder()
        {
            var q = new IntentQueue();
            q.Push(I(1)); q.Push(I(2));
            Assert.IsTrue(q.TryTake(out var a)); Assert.AreEqual((1u, 1u), (a.Seq, q.Ack));
            q.Push(I(3));
            Assert.IsTrue(q.TryTake(out var b)); Assert.AreEqual((2u, 2u), (b.Seq, q.Ack));
            Assert.IsTrue(q.TryTake(out var c)); Assert.AreEqual((3u, 3u), (c.Seq, q.Ack));
        }

        /// A tick that brings none takes none (T76: the server holds the player for it, CombatSim.Hold).
        [Test] public void AnEmptyQueueGivesNothingAndKeepsItsAck()
        {
            var q = new IntentQueue();
            Assert.IsFalse(q.TryTake(out _)); Assert.AreEqual(0u, q.Ack, "nothing applied yet");
            q.Push(I(7)); q.TryTake(out _);
            Assert.IsFalse(q.TryTake(out _), "nothing came: nothing is guessed");
            Assert.AreEqual(7u, q.Ack);
        }

        /// Jitter bunches two intents into one tick and none into the next: both are applied, nothing is lost.
        [Test] public void JitterLosesNothing()
        {
            var q = new IntentQueue(); var taken = new System.Collections.Generic.List<uint>();
            q.Push(I(1)); q.Push(I(2));
            for (int t = 0; t < 2; t++) { q.TryTake(out var i); taken.Add(i.Seq); }
            q.Push(I(3)); q.Push(I(4));
            for (int t = 0; t < 2; t++) { q.TryTake(out var i); taken.Add(i.Seq); }
            CollectionAssert.AreEqual(new uint[] { 1, 2, 3, 4 }, taken);
            Assert.AreEqual(0, q.Dropped);
        }

        /// One extra intent, then one a tick as usual: the backlog waits its turn, and every intent is applied once, in order
        /// (T76; T74 let the oldest go after 3 ticks, and the server then stood a step from the client's prediction).
        [Test] public void ABacklogWaitsItsTurn()
        {
            var q = new IntentQueue(); var taken = new System.Collections.Generic.List<uint>();
            q.Push(I(1)); q.Push(I(2));
            for (uint next = 3; next <= 6; next++) { q.TryTake(out var i); taken.Add(i.Seq); q.Push(I(next)); }
            q.TryTake(out var last); taken.Add(last.Seq);
            CollectionAssert.AreEqual(new uint[] { 1, 2, 3, 4, 5 }, taken);
            Assert.AreEqual((0, 1), (q.Dropped, q.Count), "6 waits a tick: the prediction hides it");
        }

        [Test] public void AFullQueueDropsTheOldest()
        {
            var q = new IntentQueue();
            for (uint s = 1; s <= IntentQueue.Capacity + 2; s++) q.Push(I(s));
            Assert.AreEqual(2, q.Dropped);
            for (uint s = 3; s <= IntentQueue.Capacity + 2; s++) { Assert.IsTrue(q.TryTake(out var i)); Assert.AreEqual(s, i.Seq); }
            Assert.AreEqual(IntentQueue.Capacity + 2u, q.Ack);
        }
    }

    public class BossAndOutcomeTests
    {
        [Test] public void PhaseTransitionHappensExactlyOnce()
        {
            var sim = Sim();
            int started = 0, phase2 = 0;
            void Count() { started += sim.Events.Count(e => e.Type == EvType.Phase && e.Code == 1); phase2 += sim.Events.Count(e => e.Type == EvType.Phase && e.Code == 2); }
            sim.Boss.Hp = 899; sim.Step(); Count();
            Assert.IsTrue(sim.Boss.Transitioning);
            sim.Players[0].Pos = new Vector2(0, -3);
            Hold(sim, 0, EmberBolt, sim.Boss.Pos, 1); Run(sim, 20);
            Assert.AreEqual(899, sim.Boss.Hp, "invulnerable while transitioning");
            for (int i = 0; i < 120; i++) { sim.Step(); Count(); }
            sim.Boss.Hp = 400; for (int i = 0; i < 60; i++) { sim.Step(); Count(); }
            Assert.AreEqual(1, started); Assert.AreEqual(1, phase2); Assert.AreEqual(2, sim.Boss.Phase);
        }

        [Test] public void LethalHitAcrossThresholdSkipsTransition()
        {
            var sim = Sim(); sim.Boss.Hp = 0; sim.Step();
            Assert.AreEqual(Outcome.Victory, sim.Outcome);
            Assert.IsFalse(sim.Boss.Transitioning);
        }

        [Test] public void SimultaneousLethalDamageGivesOneResult()
        {
            var sim = Sim();
            sim.Players[0].Pos = new Vector2(0, -6); sim.Players[1].Pos = new Vector2(1, -6);
            sim.Players[0].Hp = 5; sim.Players[1].Hp = 5;
            sim.Boss.Phase = 2; sim.Boss.Hp = 5;                               // already past the phase threshold
            sim.Boss.LastTarget = 1; sim.Boss.Streak = 5;
            sim.StartAttack(Slam);                                             // circles land on both players
            // Player bolt timed to land on the same tick the slam lands (telegraph 1.2 s = 36 ticks).
            sim.SpawnProjectile(Team.Players, 0, EmberBolt, Element.Fire, sim.Boss.Pos + new Vector2(0, -1.6f - 0.25f - 1f), new Vector2(0, 1), 30f / 35.5f, 0.25f, 20, 12, 1, 30, 0);
            int results = 0;
            for (int i = 0; i < 80; i++) { sim.Step(); results += sim.Events.Count(e => e.Type == EvType.Result); }
            Assert.AreEqual(1, results);
            Assert.AreEqual(Outcome.Victory, sim.Outcome, "boss death has priority over a same-tick team wipe");
            Assert.IsFalse(sim.Players[0].Alive || sim.Players[1].Alive);
        }

        [Test] public void TargetStreakIsCapped()
        {
            var sim = Sim();
            sim.Players[0].RecentDamage.Enqueue((sim.Tick, 500));   // slot 0 has all the threat
            var targets = new System.Collections.Generic.List<int>();
            for (int k = 0; k < 6; k++) { sim.StartAttack(Volley); targets.Add(sim.Boss.Current.Primary); sim.Players[0].RecentDamage.Enqueue((sim.Tick, 500)); }
            for (int k = 2; k < targets.Count; k++)
                Assert.IsFalse(targets[k] == targets[k - 1] && targets[k] == targets[k - 2], string.Join(",", targets));
        }

        [Test] public void AttackHasTelegraphActiveRecoveryAndVulnerableWindow()
        {
            var sim = Sim();
            sim.StartAttack(Volley);
            var run = sim.Boss.Current;
            Assert.AreEqual(24u, run.ActiveStart - run.TelegraphStart);
            int spawned = 0;
            while (sim.Boss.Current != null && sim.Boss.Current.Stage != AttackStage.Recovery)
            {
                sim.Step();
                Assert.AreEqual(0, sim.Tick < run.ActiveStart ? sim.Events.Count(e => e.Type == EvType.ProjSpawn) : 0, "nothing fires during the telegraph");
                spawned += sim.Events.Count(e => e.Type == EvType.ProjSpawn);
            }
            Assert.AreEqual(5, spawned);
            Assert.AreEqual(1.25f, sim.Boss.Statuses.DamageTakenMultiplier(), 1e-4f);
        }
    }

    public class MatchMachineTests
    {
        static MatchMachine Ready()
        {
            var m = new MatchMachine(Build(), 1);
            Assert.AreEqual(0, m.Join()); Assert.AreEqual(1, m.Join()); Assert.AreEqual(-1, m.Join());
            m.Tick(1);
            Assert.AreEqual(Reject.None, m.SelectElement(0, Element.Fire));
            Assert.AreEqual(Reject.None, m.SelectElement(1, Element.Fire));
            Assert.AreEqual(Reject.UnknownElement, m.SelectElement(1, (Element)77));
            m.SetReady(0, true); m.SetReady(1, true);
            return m;
        }

        static void TickUntil(MatchMachine m, MatchState state, ref uint t) { for (int i = 0; i < 400 && m.State != state; i++) m.Tick(++t); }

        [Test] public void ThreeConsecutiveMatchesRestartCleanly()
        {
            var m = Ready(); uint t = 1;
            for (int match = 0; match < 3; match++)
            {
                TickUntil(m, MatchState.InBattle, ref t);
                Assert.AreEqual(MatchState.InBattle, m.State);
                Assert.AreEqual(1800, m.Sim.Boss.Hp, "fresh boss every match");
                Assert.AreEqual(100, m.Sim.Players[0].Hp);
                m.Sim.Boss.Hp = 0; m.Tick(++t);
                Assert.AreEqual(MatchState.Results, m.State);
                m.RequestRematch(0); m.RequestRematch(1); m.Tick(++t);
                Assert.AreEqual(MatchState.Lobby, m.State);
                m.SetReady(0, true); m.SetReady(1, true);
            }
            Assert.AreEqual(3, m.MatchesStarted);
            Assert.AreEqual(3, m.Notes.Count(n => n.note == MatchNote.Finished));
        }

        [Test] public void LeavingDuringBattleAbortsAndWaits()
        {
            var m = Ready(); uint t = 1;
            TickUntil(m, MatchState.InBattle, ref t);
            m.Leave(1);
            Assert.AreEqual(MatchState.WaitingForPlayers, m.State);
            Assert.IsNull(m.Sim);
            Assert.IsTrue(m.Notes.Any(n => n.note == MatchNote.Aborted));
            Assert.AreEqual(1, m.Join(), "freed slot can be reused");
        }

        [Test] public void UnreadyDuringCountdownReturnsToLobby()
        {
            var m = Ready(); uint t = 1;
            m.Tick(++t); Assert.AreEqual(MatchState.Countdown, m.State);
            m.SetReady(1, false);
            Assert.AreEqual(MatchState.Lobby, m.State);
        }

        [Test] public void LobbyCommandsAreRejectedOutsideLobby()
        {
            var m = Ready(); uint t = 1;
            TickUntil(m, MatchState.InBattle, ref t);
            Assert.AreEqual(Reject.NotInLobby, m.SelectElement(0, Element.Water));
            Assert.AreEqual(Reject.WrongState, m.RequestRematch(0));
        }
    }
    /// party-n: player count comes from data (Player.MaxPlayers), not a hard-coded pair.
    public class PartyTests
    {
        static Content Party(int max)
        {
            var c = Build();
            c.Player.MaxPlayers = max;
            c.Arena.Spawns = new[] { new Vector2(-3, -6), new Vector2(3, -6), new Vector2(0, -7) };
            return c;
        }

        static void Kill(CombatSim sim, int slot) { sim.Players[slot].Hp = 0; sim.Step(); }

        [Test] public void SoloSimTargetsTheOnlyPlayerAndLosesWhenItDies()
        {
            var sim = new CombatSim(Party(1), new[] { Element.Fire }, 7, 100);
            Assert.AreEqual(1, sim.Players.Length);
            sim.StartAttack(Volley);
            Assert.AreEqual(0, sim.Boss.Current.Primary);
            Assert.AreEqual(0, sim.Boss.Current.Secondary);
            Kill(sim, 0);
            Assert.AreEqual(Outcome.Defeat, sim.Outcome);
        }

        [Test] public void ThreePlayerSimSpawnsEachAtItsOwnSpawn()
        {
            var c = Party(3);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water, Element.Earth }, 7, 100);
            Assert.AreEqual(3, sim.Players.Length);
            for (int i = 0; i < 3; i++) { Assert.AreEqual(i, sim.Players[i].Slot); Assert.AreEqual(c.Arena.Spawns[i], sim.Players[i].Pos); }
            Assert.AreEqual(Element.Earth, sim.Players[2].Element);
        }

        [Test] public void ThreePlayerTeamIsDefeatedOnlyWhenEveryoneIsDown()
        {
            var sim = new CombatSim(Party(3), new[] { Element.Fire, Element.Water, Element.Earth }, 7, 100);
            Kill(sim, 0); Kill(sim, 1);
            Assert.AreEqual(Outcome.None, sim.Outcome);
            sim.StartAttack(Volley);
            Assert.AreEqual(2, sim.Boss.Current.Primary, "only the living player can be targeted");
            Assert.AreEqual(2, sim.Boss.Current.Secondary);
            Kill(sim, 2);
            Assert.AreEqual(Outcome.Defeat, sim.Outcome);
        }

        [Test] public void BossTargetsTheHighestThreatOfThreeAndBreaksStreaks()
        {
            var sim = new CombatSim(Party(3), new[] { Element.Fire, Element.Water, Element.Earth }, 7, 100);
            sim.Players[0].RecentDamage.Enqueue((sim.Tick, 10));
            sim.Players[1].RecentDamage.Enqueue((sim.Tick, 50));
            sim.Players[2].RecentDamage.Enqueue((sim.Tick, 30));
            var picks = new int[sim.C.Boss.MaxSameTargetStreak + 1];
            for (int i = 0; i < picks.Length; i++) { sim.StartAttack(Volley); picks[i] = sim.Boss.Current.Primary; }
            for (int i = 0; i < picks.Length - 1; i++) Assert.AreEqual(1, picks[i]);
            Assert.AreEqual(2, picks[^1], "streak cap hands the target to the next-highest threat");
        }

        [Test] public void MatchMachineSizesTheLobbyFromData()
        {
            var m = new MatchMachine(Party(3), 1);
            Assert.AreEqual(0, m.Join()); Assert.AreEqual(1, m.Join());
            m.Tick(1);
            Assert.AreEqual(MatchState.WaitingForPlayers, m.State, "lobby waits for all three");
            Assert.AreEqual(2, m.Join()); Assert.AreEqual(-1, m.Join());
            m.Tick(2);
            Assert.AreEqual(MatchState.Lobby, m.State);
            for (int i = 0; i < 3; i++) { m.SelectElement(i, Element.Air); m.SetReady(i, true); }
            uint t = 2;
            for (int i = 0; i < 400 && m.State != MatchState.InBattle; i++) m.Tick(++t);
            Assert.AreEqual(3, m.Sim.Players.Length);
        }
    }
    /// Bosses have N phases, each entered once when health falls to its threshold (Magma Titan has 3).
    public class BossPhaseTests
    {
        static CombatSim ThreePhase()
        {
            var c = Build();
            var fireResistant = Resistances.Neutral(); fireResistant[(int)Element.Fire] = Damage.MinResist;
            c.Boss.Phases = new[]
            {
                new BossPhaseDef { Attacks = new[] { Volley } },
                new BossPhaseDef { Attacks = new[] { CoreBeam }, AtFraction = 0.6f },
                new BossPhaseDef { Attacks = new[] { Slam }, AtFraction = 0.3f, Resist = fireResistant },
            };
            return new CombatSim(c, Element.Fire, Element.Fire, 7, 100);
        }

        static int[] Entered(CombatSim sim, int ticks)
        {
            var codes = new System.Collections.Generic.List<int>();
            for (int i = 0; i < ticks; i++) { sim.Step(); codes.AddRange(sim.Events.Where(e => e.Type == EvType.Phase && e.Code >= 2).Select(e => (int)e.Code)); }
            return codes.ToArray();
        }

        [Test] public void EntersEachPhaseInOrderAtItsThreshold()
        {
            var sim = ThreePhase();
            sim.Boss.Hp = 1081;                                          // just above 60 %
            CollectionAssert.IsEmpty(Entered(sim, 10));
            sim.Boss.Hp = 1080;
            CollectionAssert.AreEqual(new[] { 2 }, Entered(sim, 90));
            Assert.AreEqual(2, sim.Boss.Phase);
            sim.Boss.Hp = 540;
            CollectionAssert.AreEqual(new[] { 3 }, Entered(sim, 90));
            Assert.AreEqual(3, sim.Boss.Phase);
            sim.Boss.Hp = 10;
            CollectionAssert.IsEmpty(Entered(sim, 90), "no phase after the last");
        }

        [Test] public void OneHugeHitWalksThroughEveryPhase()
        {
            var sim = ThreePhase();
            sim.Boss.Hp = 100;
            CollectionAssert.AreEqual(new[] { 2, 3 }, Entered(sim, 200));
        }

        [Test] public void LastPhaseUsesItsOwnAttacksAndResistances()
        {
            var sim = ThreePhase();
            sim.Boss.Hp = 100;
            Entered(sim, 200);
            for (int i = 0; i < 60 && sim.Boss.Current == null; i++) sim.Step();
            Assert.AreEqual(Slam, sim.Boss.Current.Def.Id);
            sim.Players[0].Pos = new Vector2(0, -3);
            Hold(sim, 0, EmberBolt, sim.Boss.Pos, 1); Run(sim, 20);
            Assert.That(100 - sim.Boss.Hp, Is.InRange(3, 4), "phase 3 takes a quarter of the 12 fire damage (+ a little burn)");
        }
    }

    /// T32 (SPEC-v2 §6.1, §13.1–13.2, plan §3.3): lobby → level select → one sim per level → result → level select.
    public class CampaignFlowTests
    {
        const ushort Wolf = 801;

        /// A 30 × 104 m corridor running north into the boss arena at the origin: an encounter, the altar, the gate.
        static MapDef Corridor(ushort id) => new()
        {
            Id = id, Key = $"map.test{id}",
            Boundary = new[] { new Vector2(-15, -90), new Vector2(15, -90), new Vector2(15, 14), new Vector2(-15, 14) },
            ArenaRadius = 11f,
            Spawns = new[] { new Vector2(-1, -85), new Vector2(1, -85) },
            Zones = new[] { new Zone(ZoneKind.Encounter, new Vector2(0, -60), 6f, new[] { Wolf, Wolf }) },
            Altar = new Vector2(0, -30), Shop = 952, Gate = new Vector2(0, -12),
        };

        static Content World()
        {
            var c = Build();
            c.Add(new EnemyDef { Id = Wolf, Key = "npc.wolf", Archetype = Archetype.Melee, MaxHp = 30, Speed = 3f, Damage = 5, Gold = 5, Xp = 10 });
            c.Add(Corridor(1)); c.Add(Corridor(2));
            return c;
        }

        static void TickUntil(MatchMachine m, MatchState state, ref uint t) { for (int i = 0; i < 400 && m.State != state; i++) m.Tick(++t); }

        /// Two players in the level select, then in level `level`.
        static MatchMachine InLevel(Content c, ref uint t, int level = 0)
        {
            var m = new MatchMachine(c, 1) { Campaign = new Campaign(c) };
            m.Join(); m.Join(); m.Tick(++t);
            m.SelectElement(0, Element.Fire); m.SelectElement(1, Element.Water);
            m.SetReady(0, true); m.SetReady(1, true);
            TickUntil(m, MatchState.LevelSelect, ref t);
            Assert.AreEqual(MatchState.LevelSelect, m.State, "all ready: pick a level, no arena countdown");
            Assert.AreEqual(Reject.None, m.SelectLevel(1, level));
            TickUntil(m, MatchState.InBattle, ref t);
            return m;
        }

        static void Put(CombatSim sim, Vector2 at) { sim.Players[0].Pos = at; sim.Players[1].Pos = at + new Vector2(1, 0); }

        [Test] public void ACampaignLevelFromSpawnToVictory()
        {
            var c = World(); uint t = 0;
            var m = InLevel(c, ref t);
            var sim = m.Sim;
            Assert.AreSame(c.Map(1), sim.Map);
            Assert.AreEqual(new Vector2(-1, -85), sim.Players[0].Pos);
            Assert.IsFalse(sim.BattleStarted, "the boss sleeps until the party is in the arena");

            Put(sim, new Vector2(0, -60)); m.Tick(++t);
            var wolves = sim.Enemies.Where(e => e != sim.Boss).ToList();
            Assert.AreEqual(2, wolves.Count, "walking into the encounter wakes its group");
            m.Tick(++t);
            Assert.AreEqual(2, sim.Enemies.Count(e => e != sim.Boss), "once only");
            foreach (var w in wolves) w.Hp = 0;
            m.Tick(++t);
            Assert.AreEqual(10, m.Characters[0].Gold);

            Put(sim, new Vector2(0, -30)); m.Tick(++t);
            Assert.AreEqual(1, sim.CheckpointsReached, "the Market Altar is a checkpoint");

            Put(sim, new Vector2(0, -5)); m.Tick(++t);
            Assert.IsTrue(sim.BattleStarted);
            Assert.IsTrue(sim.Events.Any(e => e.Type == EvType.ArenaSealed));
            for (int i = 0; i < 2 * SimConstants.TickRate; i++) { sim.SetInput(0, new InputIntent { Seq = (uint)(i + 1), ClientTick = sim.Tick, Move = new Vector2(0, -1), Aim = Vector2.Zero }); m.Tick(++t); }
            Assert.LessOrEqual(sim.Players[0].Pos.Length(), 11f - c.Player.Radius + 1e-3f, "the rune wall holds the party in");

            sim.Boss.Hp = 0; m.Tick(++t);
            Assert.AreEqual(MatchState.Results, m.State);
            Assert.AreEqual(2, m.Characters[0].UnlockedBiomes); Assert.AreEqual(2, m.Characters[1].UnlockedBiomes);
            m.RequestRematch(0); m.RequestRematch(1); m.Tick(++t);
            Assert.AreEqual(MatchState.LevelSelect, m.State, "back to the level select, not the arena lobby");
            Assert.AreEqual(Reject.None, m.SelectLevel(0, 1), "biome 2 is open now");
        }

        /// T45: the result says what each player earned in the level (XP across level-ups, gold, wipes and all) and which
        /// biome it opened; a level already open opens nothing.
        [Test] public void TheResultSaysWhatTheLevelEarnedAndOpened()
        {
            var c = World(); uint t = 0;
            var m = InLevel(c, ref t);
            var sim = m.Sim;
            Put(sim, new Vector2(0, -60)); m.Tick(++t); m.Tick(++t);
            foreach (var w in sim.Enemies.Where(e => e != sim.Boss).ToList()) w.Hp = 0;
            m.Tick(++t);
            Put(sim, new Vector2(0, -5)); m.Tick(++t);
            sim.Boss.Hp = 0; m.Tick(++t);
            Assert.AreEqual(MatchState.Results, m.State);
            var d = c.Progression;
            for (int i = 0; i < 2; i++)
            {
                var (xp, gold, opened) = m.Earned(i);
                Assert.AreEqual(CharacterState.TotalXp(d, m.Characters[i].Level, m.Characters[i].Xp), xp, $"slot {i}: all the XP, from a fresh character");
                Assert.Greater(xp, 0);
                Assert.AreEqual(m.Characters[i].Gold, gold, $"slot {i}: a fresh character's gold is all earned");
                Assert.AreEqual(2, opened, "biome 2 opened");
            }
            m.RequestRematch(0); m.RequestRematch(1); m.Tick(++t);
            Assert.AreEqual(Reject.None, m.SelectLevel(0, 0), "level 1 again");
            for (int i = 0; i < 400 && m.State != MatchState.InBattle; i++) m.Tick(++t);
            Put(m.Sim, new Vector2(0, -5)); m.Tick(++t);
            m.Sim.Boss.Hp = 0; m.Tick(++t);
            Assert.AreEqual(MatchState.Results, m.State);
            Assert.AreEqual(0, m.Earned(0).opened, "nothing new opened");
            Assert.AreEqual(0, m.Earned(0).gold, "no wolves this time");
        }

        /// T46: pausing. Only a solo game's player may pause, and only in a battle: the sim holds its tick and goes on from
        /// there when unpaused; a leave ends the pause. A game of two refuses it: it goes on.
        [Test] public void OnlyASoloGameCanPauseAndThePauseHoldsTheSim()
        {
            var c = World(); uint t = 0;
            var duo = InLevel(c, ref t);
            Assert.AreEqual(Reject.SoloOnly, duo.SetPaused(0, true), "two people: the game goes on");
            Assert.IsFalse(duo.Paused);

            var m = new MatchMachine(c, 1) { Campaign = new Campaign(c), Solo = true };
            m.Join(); m.Tick(++t);
            m.SelectElement(0, Element.Fire); m.SetReady(0, true);
            TickUntil(m, MatchState.LevelSelect, ref t);
            Assert.AreEqual(Reject.WrongState, m.SetPaused(0, true), "not before the battle");
            m.SelectLevel(0, 0);
            TickUntil(m, MatchState.InBattle, ref t);
            Assert.AreEqual(Reject.None, m.SetPaused(0, true));
            uint held = m.Sim.Tick;
            for (int i = 0; i < 30; i++) m.Tick(++t);
            Assert.AreEqual(held, m.Sim.Tick, "paused: the sim holds");
            Assert.AreEqual(Reject.None, m.SetPaused(0, false));
            m.Tick(++t);
            Assert.AreEqual(held + 1, m.Sim.Tick, "and goes on from there");
            m.SetPaused(0, true);
            m.Leave(0);
            Assert.IsFalse(m.Paused, "a leave ends the pause");
        }

        /// T28 (SPEC-v3 §6.1): when a boss 1–4 fight ends, each player's behaviour in it joins their campaign profile.
        [Test] public void ABossFightJoinsEachPlayersCampaignProfile()
        {
            var c = World(); c.Boss.Policy = BossPolicy.Random; uint t = 0;
            var m = InLevel(c, ref t);
            var sim = m.Sim;
            Put(sim, new Vector2(0, -5)); m.Tick(++t);
            Assert.IsTrue(sim.BattleStarted);
            sim.Players[0].Pos = sim.Boss.Pos + new Vector2(0, -2.5f);
            sim.Players[1].Pos = sim.Boss.Pos + new Vector2(0, -9f);
            for (int i = 0; i < 2 * SimConstants.TickRate; i++) m.Tick(++t);
            CollectionAssert.AreEqual(new float[CharacterState.ProfileDim], m.Characters[0].Profile, "not before the fight ends");
            sim.Boss.Hp = 0; m.Tick(++t);
            Assert.AreEqual(MatchState.Results, m.State);
            Assert.AreEqual(1, m.Characters[0].ProfileBattles); Assert.AreEqual(1, m.Characters[1].ProfileBattles);
            Assert.Less(m.Characters[0].Profile[1], m.Characters[1].Profile[1], "the one at the boss's side, the one standing back");
        }

        [Test] public void ALockedBiomeCannotBeChosen()
        {
            var c = World(); uint t = 0;
            var m = new MatchMachine(c, 1) { Campaign = new Campaign(c) };
            m.Join(); m.Join(); m.Tick(++t);
            Assert.AreEqual(Reject.WrongState, m.SelectLevel(0, 0), "not before everyone is ready");
            m.SelectElement(0, Element.Fire); m.SelectElement(1, Element.Water); m.SetReady(0, true); m.SetReady(1, true);
            TickUntil(m, MatchState.LevelSelect, ref t);
            Assert.AreEqual(Reject.Locked, m.SelectLevel(0, 1));
            Assert.AreEqual(Reject.UnknownLevel, m.SelectLevel(0, 2));
            Assert.AreEqual(Reject.UnknownLevel, m.SelectLevel(0, -1));
            Assert.AreEqual(MatchState.LevelSelect, m.State);
            m.Characters[1].UnlockedBiomes = 2;   // a friend who has been further brings you along
            Assert.AreEqual(Reject.None, m.SelectLevel(0, 1));
        }

        /// T43: "change element" in the level select. A player who is no longer ready takes the party back to the lobby,
        /// where elements can be changed; when everyone is ready again, the party is back in the level select. A "ready"
        /// there changes nothing.
        [Test] public void NotReadyInTheLevelSelectGoesBackToTheLobby()
        {
            var c = World(); uint t = 0;
            var m = new MatchMachine(c, 1) { Campaign = new Campaign(c) };
            m.Join(); m.Join(); m.Tick(++t);
            m.SelectElement(0, Element.Fire); m.SelectElement(1, Element.Water); m.SetReady(0, true); m.SetReady(1, true);
            TickUntil(m, MatchState.LevelSelect, ref t);
            Assert.AreEqual(Reject.None, m.SetReady(0, true), "ready again: nothing changes");
            Assert.AreEqual(MatchState.LevelSelect, m.State);
            Assert.AreEqual(Reject.None, m.SetReady(1, false));
            Assert.AreEqual(MatchState.Lobby, m.State);
            Assert.AreEqual(Reject.None, m.SelectElement(1, Element.Earth), "the element can be changed there");
            Assert.AreEqual(Reject.WrongState, m.SelectLevel(0, 0), "no level until everyone is ready again");
            m.SetReady(1, true);
            m.Tick(++t);
            Assert.AreEqual(MatchState.LevelSelect, m.State);
            Assert.AreEqual(Element.Earth, m.Slots[1].Element);
        }

        [Test] public void ATeamWipeReturnsToTheLastCheckpoint()
        {
            var c = World(); uint t = 0;
            var m = InLevel(c, ref t);
            var sim = m.Sim;
            m.Characters[0].Gold = 40;
            Put(sim, new Vector2(0, -30)); m.Tick(++t);   // the altar
            m.Characters[0].Gold += 25;
            Put(sim, new Vector2(0, -5)); m.Tick(++t);
            Assert.IsTrue(sim.BattleStarted);
            sim.Boss.Hp = 900;
            foreach (var p in sim.Players) p.Hp = 0;
            m.Tick(++t);
            Assert.AreEqual(MatchState.Countdown, m.State, "no result screen: the level goes on");
            Assert.AreEqual(40, m.Characters[0].Gold, "gold since the checkpoint is lost");
            TickUntil(m, MatchState.InBattle, ref t);
            Assert.AreNotSame(sim, m.Sim);
            sim = m.Sim;
            Assert.AreSame(c.Map(1), sim.Map);
            foreach (var p in sim.Players) { Assert.IsTrue(p.Alive); Assert.Less(Vector2.Distance(p.Pos, new Vector2(0, -30)), 2f, "back at the altar"); }
            Assert.IsFalse(sim.BattleStarted); Assert.AreEqual(sim.Boss.MaxHp, sim.Boss.Hp, "the boss fight starts over");
        }

        [Test] public void OnlyTheBossIsInTheArenaWhenTheBattleStarts()   // AC-M7
        {
            var c = World(); uint t = 0;
            var m = InLevel(c, ref t);
            var sim = m.Sim;
            Put(sim, new Vector2(0, -14));
            Hold(sim, 0, EmberBolt, sim.Boss.Pos, 1);
            for (int i = 0; i < 20; i++) m.Tick(++t);
            Assert.AreEqual(sim.Boss.MaxHp, sim.Boss.Hp, "a sleeping boss takes no damage");
            Assert.IsFalse(sim.Events.Any(e => e.Type == EvType.BossAttack));

            var sneaked = sim.SpawnEnemy(c.Enemy(Wolf), new Vector2(3, -3));   // inside the ring somehow
            var outside = sim.SpawnEnemy(c.Enemy(Wolf), new Vector2(0, -16));
            sim.Players[1].Hp = 0; m.Tick(++t);                                 // player 1 falls outside the arena
            sim.Players[0].Pos = new Vector2(0, -7); m.Tick(++t);
            Assert.IsTrue(sim.BattleStarted, "every living player is inside");
            Assert.IsFalse(sim.Enemies.Contains(sneaked));
            Assert.Less(sim.Players[1].Pos.Length(), 11f, "the fallen are brought into the arena");
            Assert.IsTrue(sim.Enemies.Contains(outside));
            sim.Players[0].Pos = new Vector2(0, -10);   // at the rim, near the NPC outside
            for (int i = 0; i < 3 * SimConstants.TickRate; i++) m.Tick(++t);
            Assert.GreaterOrEqual(outside.Pos.Length(), 11f + outside.Radius - 1e-3f, "an NPC never steps into the arena");
            Assert.IsTrue(sim.Enemies.All(e => e == sim.Boss || e.Summoned || e.Pos.Length() >= 11f));
        }

        // ---------- T10 (SPEC-v3 §3.3, AC-A8): a player who drops out of a level, and comes back ----------

        [Test] public void ALevelGoesOnWhenAPlayerDropsOutAndTheAiPlaysTheSlot()
        {
            var c = World(); uint t = 0;
            var m = InLevel(c, ref t);
            var sim = m.Sim;
            m.Characters[1].Gold = 70; m.Characters[1].StatPoints = 3;
            m.Notes.Clear();
            m.Leave(1);
            Assert.AreEqual(MatchState.InBattle, m.State);
            Assert.AreSame(sim, m.Sim, "the level is not started over");
            Assert.IsFalse(m.Notes.Any(n => n.note == MatchNote.Aborted));
            Assert.IsTrue(m.Notes.Contains((MatchNote.Left, 1, (byte)2)), "code 2: the AI took the slot over");
            Assert.IsTrue(m.Slots[1].Connected && m.Slots[1].Away, "the slot is kept for its person");
            Assert.AreEqual(-1, m.Join(), "nobody else gets it");

            sim.Players[0].Pos = new Vector2(0, -70);   // the one still there walks on
            for (int i = 0; i < SimConstants.TickRate; i++) m.Tick(++t);
            Assert.Greater(sim.Players[1].Pos.Y, -84f, "the AI keeps up with them");
            Assert.AreEqual(70, m.Characters[1].Gold);
            Assert.AreEqual(3, m.Characters[1].StatPoints, "what is the person's is not spent for them");
        }

        [Test] public void TheOneWhoComesBackGetsTheSlotAndTheCharacterAsTheLevelLeftThem()
        {
            var c = World(); uint t = 0;
            var m = InLevel(c, ref t);
            var sim = m.Sim;
            var character = m.Characters[1];
            m.Leave(1);
            sim.Players[0].Pos = new Vector2(0, -70);
            for (int i = 0; i < SimConstants.TickRate; i++) m.Tick(++t);
            m.Notes.Clear();
            m.Return(1);
            Assert.IsFalse(m.Slots[1].Away);
            Assert.IsEmpty(m.Allies, "the AI lets go");
            Assert.AreSame(character, m.Characters[1]);
            Assert.IsTrue(m.Notes.Contains((MatchNote.Joined, 1, (byte)2)), "code 2: back in a slot that was kept");

            var at = sim.Players[1].Pos;
            for (int i = 0; i < 5; i++) m.Tick(++t);
            Assert.AreEqual(at, sim.Players[1].Pos, "the AI's last order does not carry on");
            sim.SetInput(1, new InputIntent { Seq = 1, ClientTick = sim.Tick, Move = new Vector2(1, 0), Aim = at });
            m.Tick(++t);
            Assert.Greater(sim.Players[1].Pos.X, at.X, "its person moves it again");
        }

        [Test] public void APlayerWhoDropsOutBeforeTheLevelBeginsIsStoodInForFromItsStart()
        {
            var c = World(); uint t = 0;
            var m = new MatchMachine(c, 1) { Campaign = new Campaign(c) };
            m.Join(); m.Join(); m.Tick(++t);
            m.SelectElement(0, Element.Fire); m.SelectElement(1, Element.Water); m.SetReady(0, true); m.SetReady(1, true);
            TickUntil(m, MatchState.LevelSelect, ref t);
            m.SelectLevel(0, 0);
            m.Leave(1);
            Assert.AreEqual(MatchState.Countdown, m.State);
            TickUntil(m, MatchState.InBattle, ref t);
            Assert.AreEqual(1, m.Allies.Count);
            Assert.IsTrue(m.Allies[0].slot == 1 && m.Allies[0].brain.StandIn);
            Assert.AreEqual(Element.Water, m.Sim.Players[1].Element, "it plays the element its person chose");
        }

        [Test] public void AStandInSeesTheLevelThroughAndGoesOnToTheNext()
        {
            var c = World(); uint t = 0;
            var m = InLevel(c, ref t);
            m.Leave(1);
            Put(m.Sim, new Vector2(0, -5)); m.Tick(++t);
            m.Sim.Boss.Hp = 0; m.Tick(++t);
            Assert.AreEqual(MatchState.Results, m.State);
            m.RequestRematch(0); m.Tick(++t);
            Assert.AreEqual(MatchState.LevelSelect, m.State, "nobody waits for an answer from the one who is away");
            Assert.AreEqual(Reject.None, m.SelectLevel(0, 1));
            TickUntil(m, MatchState.InBattle, ref t);
            Assert.IsTrue(m.Slots[1].Away);
            Assert.AreEqual(1, m.Allies.Count);
        }

        [Test] public void WhenTheLastPersonLeavesTheLevelIsOverAndNoSlotIsKept()
        {
            var c = World(); uint t = 0;
            var m = InLevel(c, ref t);
            m.Leave(1);
            m.Notes.Clear();
            m.Leave(0);
            Assert.AreEqual(MatchState.WaitingForPlayers, m.State);
            Assert.IsNull(m.Sim);
            Assert.IsFalse(m.Slots[0].Connected || m.Slots[1].Connected);
            Assert.IsTrue(m.Notes.Any(n => n.note == MatchNote.Aborted));
            Assert.IsTrue(m.Notes.Contains((MatchNote.Left, 1, (byte)1)), "code 1: the stand-in goes, like an ally");
            Assert.IsEmpty(m.Allies);
        }

        [Test] public void OutsideALevelLeavingFreesTheSlotAsBefore()
        {
            var c = World(); uint t = 0;
            var m = new MatchMachine(c, 1) { Campaign = new Campaign(c) };
            m.Join(); m.Join(); m.Tick(++t);
            m.SelectElement(0, Element.Fire); m.SelectElement(1, Element.Water); m.SetReady(0, true); m.SetReady(1, true);
            TickUntil(m, MatchState.LevelSelect, ref t);
            m.Leave(1);
            Assert.AreEqual(MatchState.WaitingForPlayers, m.State);
            Assert.IsFalse(m.Slots[1].Connected);
            Assert.AreEqual(1, m.Join());
        }

        /// What a client that was not there needs to draw the level as it stands (the server sends it to one who comes back).
        [Test] public void TheRecapListsTheNpcsAliveAndThePropsBroken()
        {
            var c = World(); uint t = 0;
            var m = InLevel(c, ref t);
            var sim = m.Sim;
            Put(sim, new Vector2(0, -60)); m.Tick(++t);
            var wolves = sim.Enemies.Where(e => e != sim.Boss).ToList();
            wolves[0].Hp = 0; m.Tick(++t);
            var rock = new PropDef { Id = 901, Radius = 0.6f, MaxHp = 10 };
            sim.SpawnProp(rock, new Vector2(5, -70));
            var broken = sim.SpawnProp(rock, new Vector2(-5, -70));
            broken.Dead = true; m.Tick(++t);   // the sim forgets a broken prop at the end of its tick

            var recap = sim.Recap();
            var npc = recap.Single(e => e.Type == EvType.EnemySpawn);
            Assert.AreEqual(Actor.Enemy(wolves[1].Id), npc.A, "the boss and the dead are not in it");
            Assert.AreEqual((wolves[1].Pos, wolves[1].Radius, Wolf), (npc.P, npc.F1, npc.Def));
            var prop = recap.Single(e => e.Type == EvType.PropBroken);
            Assert.AreEqual((broken.Id, 0f, (byte)0), (prop.Id, prop.F1, prop.Code), "the prop, with no loot to show again");
        }
    }
}
