using System.Numerics;
using EG.AI;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T17 (SPEC-v3 §4.3, plan §3.4): the three NPC trees' leash, target-loss and stun branches.
    public class NpcTreeTests
    {
        static readonly EnemyDef Melee = new() { Id = 801, Key = "npc.melee", Archetype = Archetype.Melee, Speed = 4f };
        static readonly EnemyDef Ranged = new() { Id = 802, Key = "npc.ranged", Archetype = Archetype.Ranged, Speed = 4f };
        static readonly EnemyDef Charger = new() { Id = 803, Key = "npc.charger", Archetype = Archetype.Charger, Speed = 3f };
        static readonly object[] All = { Melee, Ranged, Charger };

        static NpcBrain Brain(Enemy e) => (NpcBrain)e.Npc;
        static string Path(Enemy e) => Brain(e).Tree.ActivePath();

        [TestCaseSource(nameof(All))] public void PastTheLeashItLetsGoWalksHomeAndHeals(EnemyDef def)
        {
            var sim = Sim();
            sim.Players[1].Alive = false; sim.Players[1].Hp = 0;
            var home = new Vector2(-9, -4);
            var e = sim.SpawnEnemy(def, home);
            e.Hp = 20;
            sim.Players[0].Pos = new Vector2(-6, -4);
            sim.Step();
            Assert.AreEqual(0, e.Npc.Target, "noticed the player");
            Assert.AreEqual(NpcState.Chase, e.Npc.State);

            e.Pos = new Vector2(7, -4); sim.Players[0].Pos = new Vector2(8, -4);   // 16 m from home
            var at = e.Pos;
            sim.Step();
            Assert.AreEqual(NpcState.Return, e.Npc.State);
            Assert.AreEqual(-1, e.Npc.Target, "it lets go of its target");
            StringAssert.StartsWith($"{def.Archetype.ToString().ToLowerInvariant()} > leash", Path(e));
            Assert.AreEqual(at, e.Pos, "the turn takes the tick");

            sim.Players[0].Pos = new Vector2(9, 4);   // out of aggro from home (and alive: the sim stops when everyone is down)
            for (int t = 0; t < 8 * SimConstants.TickRate && e.Npc.State == NpcState.Return; t++) sim.Step();
            Assert.AreEqual(NpcState.Idle, e.Npc.State);
            Assert.LessOrEqual(Vector2.Distance(e.Pos, home), 0.3f);
            Assert.AreEqual(e.MaxHp, e.Hp, "healed at home");
        }

        [TestCaseSource(nameof(All))] public void ALostTargetIsReplacedByTheNextPlayerThenDropped(EnemyDef def)
        {
            var sim = Sim();
            var e = sim.SpawnEnemy(def, new Vector2(-2, -6));
            sim.Players[0].Pos = new Vector2(def.Archetype == Archetype.Charger ? 4 : 2, -6);   // close, but not yet in range
            sim.Players[1].Pos = new Vector2(-8, -2);                                          // 7.2 m: second nearest
            sim.Step();
            Assert.AreEqual(0, e.Npc.Target);
            var at = e.Pos;

            sim.Players[0].Alive = false; sim.Players[0].Hp = 0;
            sim.Step();
            Assert.AreEqual(1, e.Npc.Target, "the next nearest");
            Assert.AreEqual(NpcState.Chase, e.Npc.State);
            StringAssert.Contains("> lost", Path(e));
            Assert.AreEqual(at, e.Pos, "picking a new target takes the tick");

            sim.Players[1].Alive = false; sim.Players[1].Hp = 0;
            sim.Step();
            Assert.AreEqual(-1, e.Npc.Target);
            Assert.AreEqual(NpcState.Idle, e.Npc.State);
            Assert.AreEqual(at, e.Pos);
        }

        [Test] public void AChargeIntoTheWallTakesTheStunBranchThenChasesAgain()
        {
            var sim = Sim();
            sim.Players[1].Alive = false; sim.Players[1].Hp = 0;
            sim.Players[0].Pos = new Vector2(0, -9.5f);   // near the rim: the charge overshoots into the wall
            var e = sim.SpawnEnemy(Charger, new Vector2(0, -4f));
            for (int t = 0; t < 4 * SimConstants.TickRate && e.Npc.State != NpcState.Stunned; t++) sim.Step();
            Assert.AreEqual(NpcState.Stunned, e.Npc.State);
            StringAssert.Contains("> stun >", Path(e));

            var at = e.Pos;
            int ticks = 0;
            while (e.Npc.State == NpcState.Stunned) { Assert.AreEqual(at, e.Pos, "a stunned charger stands still"); sim.Step(); ticks++; }
            Assert.AreEqual(Ticks.From(Charger.Stun), ticks);
            Assert.AreEqual(NpcState.Chase, e.Npc.State);
        }

        /// T92 (AC-DG2, SPEC-v4 §3.1): an NPC shot from beyond its Aggro takes its attacker as its target the tick the
        /// shot lands, and so do the untargeted NPCs of its encounter; another encounter's stays asleep.
        [TestCaseSource(nameof(All))] public void ShotFromAfarItTurnsOnItsAttackerWithItsGroup(EnemyDef def)
        {
            var sim = Sim();
            var shot = sim.SpawnEnemy(def, new Vector2(6, 6));        // 15 m from player 0, 12.4 m from player 1
            var mate = sim.SpawnEnemy(Melee, new Vector2(8, 4));      // 14.9 m and 11.2 m
            var other = sim.SpawnEnemy(Melee, new Vector2(-8, 6));    // 13 m and 16.3 m
            shot.Group = mate.Group = 0; other.Group = 1;
            sim.Step();
            Assert.AreEqual(-1, shot.Npc.Target, "nobody within its Aggro");

            Hold(sim, 0, EmberBolt, shot.Pos, 1);
            for (int t = 0; t < 2 * SimConstants.TickRate && shot.Hp == shot.MaxHp; t++) sim.Step();
            Assert.Less(shot.Hp, shot.MaxHp, "the bolt landed");
            Assert.AreEqual(0, shot.Npc.Target, "the tick it was hit: its attacker");
            Assert.AreEqual(0, mate.Npc.Target, "its group, the same tick");
            Assert.AreEqual(-1, other.Npc.Target, "another encounter sleeps on");

            sim.Step();
            Assert.AreEqual(NpcState.Chase, mate.Npc.State, "and comes");
        }

        /// One that notices a player wakes its group onto that player; a target it has already is kept.
        [Test] public void ItsGroupTakesTheTargetOfTheOneThatSawAPlayer()
        {
            var sim = Sim();
            var near = sim.SpawnEnemy(Melee, new Vector2(-3, 2));    // 8 m from player 0
            var far = sim.SpawnEnemy(Ranged, new Vector2(7, 6));     // 15.6 m, 12.4 m
            var busy = sim.SpawnEnemy(Melee, new Vector2(4, -3));    // 7.6 m from player 0, 3.2 m from player 1
            near.Group = far.Group = busy.Group = 2;
            sim.Step();
            Assert.AreEqual(0, near.Npc.Target);
            Assert.AreEqual(1, busy.Npc.Target, "its own nearest");
            Assert.AreEqual(0, far.Npc.Target, "woken by the group, onto the first one's target");
        }

        /// The sim writes each encounter's index on the NPCs it spawns for it.
        [Test] public void AnEncountersNpcsCarryItsIndex()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = LevelMapTests.Map("Highland");
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 1, 100, map: map);
            int checkedNpcs = 0;
            for (int z = 0; z < map.Zones.Length; z++)
            {
                if (map.Zones[z].Kind != ZoneKind.Encounter) continue;
                sim.Players[0].Pos = map.Zones[z].Center;
                sim.Step();
                foreach (var e in sim.Enemies)
                    if (Vector2.Distance(e.Pos, map.Zones[z].Center) <= map.Zones[z].Radius) { Assert.AreEqual(z, e.Group, $"an NPC of encounter {z}"); checkedNpcs++; }
            }
            Assert.Greater(checkedNpcs, 6);
        }

        [Test] public void OnlyTheChargerHasAStunBranch()
        {
            StringAssert.Contains(" stun", NpcTrees.Build(Charger).Describe());
            StringAssert.DoesNotContain(" stun", NpcTrees.Build(Melee).Describe());
            StringAssert.DoesNotContain(" stun", NpcTrees.Build(Ranged).Describe());
        }
    }
}
