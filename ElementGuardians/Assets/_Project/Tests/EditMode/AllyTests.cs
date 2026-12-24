using System.Linq;
using System.Numerics;
using EG.AI;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// ai-ally (SPEC-v2 §7): the server-side teammate that plays through the same intents as a person.
    public class AllyTests
    {
        /// Player 0 is out of the fight; the ally in slot 1 is the boss's only target.
        static CombatSim Alone(Element ally, out AllyBrain brain)
        {
            var sim = Sim(Element.Fire, ally);
            sim.Players[0].Hp = 0; sim.Step();
            brain = new AllyBrain(1);
            return sim;
        }

        static void Think(CombatSim sim, AllyBrain brain, int ticks)
        {
            for (int i = 0; i < ticks; i++) { sim.SetInput(1, brain.Think(sim)); sim.Step(); }
        }

        [Test] public void StepsOutOfTheCircleAimedAtIt()
        {
            var sim = Alone(Element.Fire, out var brain);
            sim.Players[1].Pos = new Vector2(2, -5);
            sim.StartAttack(Slam);
            var run = sim.Boss.Current;
            var at = run.LockA; float radius = sim.C.Attack(Slam).Emitters[0].Radius;
            while (sim.Boss.Current == run && run.Stage == AttackStage.Telegraph) Think(sim, brain, 1);
            Assert.Greater(Vector2.Distance(sim.Players[1].Pos, at), radius + sim.C.Player.Radius, "out of the slam before it lands");
            Assert.AreEqual(sim.Players[1].MaxHp, sim.Players[1].Hp);
            Assert.Greater(brain.DangerTicks, 0); Assert.AreEqual(1, brain.AttacksSeen);
        }

        /// T46: on a level the ally keeps up with its partner along the map's paths, fights what it meets,
        /// stocks up at the Market Altar and steps into the arena with it, so the arena seals.
        [Test] public void FollowsItsPartnerThroughTheHighlandShopsAndEntersTheArena()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = LevelMapTests.Map("Highland");
            var mine = CharacterState.Fresh(c); mine.Gold = 100;
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, characters: new[] { CharacterState.Fresh(c), mine }, map: map);
            var bot = new LevelBot(map, c.Player.Radius);
            var brain = new AllyBrain(1);
            var presses = new byte[2];
            float farthest = 0f;
            for (int t = 0; t < 240 * SimConstants.TickRate && !sim.BattleStarted && sim.Outcome == Outcome.None; t++)
            {
                LevelBotTests.Drive(sim, bot, 0, t, presses);
                sim.SetInput(1, brain.Think(sim));
                sim.Step();
                if (sim.CheckpointsReached == 0 && sim.Players[0].Alive && sim.Players[1].Alive)   // up to the altar: past it the ally shops while the partner walks on
                    farthest = System.Math.Max(farthest, Vector2.Distance(sim.Players[0].Pos, sim.Players[1].Pos));
            }
            TestContext.WriteLine($"tick {sim.Tick - 100}: farthest {farthest:0.0} m, potions {mine.HealthPotions}, gold {mine.Gold}, hp {sim.Players[0].Hp},{sim.Players[1].Hp}");
            Assert.IsTrue(sim.BattleStarted, "both stepped into the arena and it sealed");
            Assert.IsTrue(sim.Players[1].Alive, "the ally made it");
            Assert.AreEqual(3, mine.HealthPotions, "it stocked up to three potions at the altar");
            Assert.Less(farthest, 10f, "it kept up with its partner up to the altar");
        }

        /// T46: a partner across a wall is reached along the waypoints, through the gap, not by walking into the wall.
        /// The Highland's first pocket: a wall across x 17.2 with the rock in its gap at z -150, the chest behind it.
        [Test] public void GoesRoundAWallToItsPartnerInAPocket()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = LevelMapTests.Map("Highland");
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, map: map);
            var rock = sim.Props.OrderBy(x => Vector2.Distance(x.Pos, map.Chests[0].Pos)).First();
            rock.Dead = true;   // the partner broke it on the way in
            sim.Players[0].Pos = map.Chests[0].Pos + new Vector2(-1.5f, 3.5f);
            sim.Players[1].Pos = new Vector2(4f, sim.Players[0].Pos.Y);   // the corridor, the wall in between
            Assert.IsTrue(map.Walls.Any(w => Geo.SegmentsIntersect(sim.Players[1].Pos, sim.Players[0].Pos, w.A, w.B, out _, out _)), "a wall between them");
            var brain = new AllyBrain(1);
            float closest = float.MaxValue;
            for (int t = 0; t < 15 * SimConstants.TickRate; t++)
            {
                sim.SetInput(1, brain.Think(sim)); sim.Step();
                closest = System.Math.Min(closest, Vector2.Distance(sim.Players[0].Pos, sim.Players[1].Pos));
            }
            TestContext.WriteLine($"closest {closest:0.0} m, ally at {sim.Players[1].Pos}");
            Assert.LessOrEqual(closest, 5f, "it walked round through the gap");
        }

        /// T47 (SPEC-v2 §7 Dirilt): the ally walks to its fallen partner and stands by until it is back up.
        [Test] public void LiftsItsFallenPartner()
        {
            var sim = Sim(Element.Fire, Element.Water);
            var brain = new AllyBrain(1);
            sim.Players[1].Pos = sim.Players[0].Pos + new Vector2(5f, 0f);
            sim.Players[0].Hp = 0; sim.Step();
            Think(sim, brain, 6 * SimConstants.TickRate);
            Assert.IsTrue(sim.Players[0].Alive);
            Assert.IsTrue(sim.Players[1].Alive);
        }

        [Test] public void ShootsTheBossWhenNothingThreatens()
        {
            var sim = Sim(Element.Fire, Element.Fire);   // the partner stands idle (a fallen one would be lifted first)
            var brain = new AllyBrain(1);
            Think(sim, brain, 2 * SimConstants.TickRate);
            Assert.Less(sim.Boss.Hp, sim.Boss.MaxHp);
            Assert.AreEqual(AllyBrain.Mode.Fight, brain.State);
        }

        [Test] public void WaterAllyHealsAHurtPartner()
        {
            var sim = Sim(Element.Fire, Element.Water);
            var brain = new AllyBrain(1);
            sim.Players[0].Pos = new Vector2(-2, -6); sim.Players[1].Pos = new Vector2(2, -6);
            sim.Players[0].Hp = sim.Players[0].MaxHp / 4;
            int before = sim.Players[0].Hp;
            Think(sim, brain, 3 * SimConstants.TickRate);
            Assert.Greater(sim.Players[0].Hp, before, "the spring heals the partner");
        }

        [Test] public void HoldsFireWhileTheMirrorIsUp()
        {
            var c = WithCounters(Build()); c.Boss.FirstAttackDelay = 1000f;
            var sim = Sim(Element.Fire, Element.Fire, c);
            sim.Players[0].Hp = 0; sim.Step();
            var brain = new AllyBrain(1);
            sim.StartAttack(Mirror);
            while (sim.Boss.Current.Stage == AttackStage.Telegraph) sim.Step();
            for (int i = 0; i < 40; i++) { var it = brain.Think(sim); Assert.AreEqual(0, it.HeldSpell, "no bolts into the mirror"); sim.SetInput(1, it); sim.Step(); }
            Assert.AreEqual(sim.Players[1].MaxHp, sim.Players[1].Hp);
        }

        [Test] public void DashesThroughAShockwaveRing()
        {
            var c = EG.Data.ContentRegistry.Load().Build(); c.Boss.Policy = BossPolicy.Classic; c.Boss.FirstAttackDelay = 1000f;
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 3, 100);
            sim.Players[0].Hp = 0; sim.Step();
            var brain = new AllyBrain(1);
            sim.StartAttack(1013);
            int dashes = 0, hits = 0;
            while (sim.Boss.Current != null || sim.Rings.Count > 0)
            {
                sim.SetInput(1, brain.Think(sim)); sim.Step();
                dashes += sim.Events.Count(e => e.Type == EvType.Dash && e.A == 1);
                hits += sim.Events.Count(e => e.Type == EvType.Damage && e.A == 1 && e.Def == 1013);
            }
            Assert.AreEqual(1, dashes, "one dash, through a ring");
            Assert.AreEqual(2, hits, "three rings, one dodged");
        }

        /// T18 (SPEC-v3 §4.3): the tree re-checks its priorities every tick; a telegraph to step out of comes
        /// before the fallen partner, who is lifted once the attack is over.
        [Test] public void DangerComesBeforeTheFallenPartner()
        {
            var sim = Alone(Element.Water, out var brain);
            sim.Players[1].Pos = new Vector2(2, -5);
            sim.StartAttack(Slam);
            Think(sim, brain, 1);
            Assert.AreEqual(AllyBrain.Mode.Flee, brain.State);
            Assert.AreEqual("ally > act > flee > step out", brain.Tree.ActivePath());
            while (sim.Boss.Current != null) Think(sim, brain, 1);
            Think(sim, brain, 1);
            Assert.AreEqual(AllyBrain.Mode.Revive, brain.State);
            Assert.AreEqual("ally > act > revive > stand by", brain.Tree.ActivePath());
        }

        /// T18: a hurt partner past the follow range is walked to as support (to cast in range), not merely followed.
        [Test] public void AHurtPartnerFarAwayIsSupportedBeforeItIsFollowed()
        {
            var sim = Sim(Element.Fire, Element.Water);
            var brain = new AllyBrain(1);
            sim.Players[0].Pos = new Vector2(-6, -6); sim.Players[1].Pos = new Vector2(6, -6);   // 12 m apart
            sim.Players[0].Hp = sim.Players[0].MaxHp / 2;
            Think(sim, brain, 1);
            Assert.AreEqual(AllyBrain.Mode.Support, brain.State);
            Assert.AreEqual("ally > act > support > heal or shield", brain.Tree.ActivePath());
            sim.Players[0].Hp = sim.Players[0].MaxHp;
            Think(sim, brain, 1);
            Assert.AreEqual(AllyBrain.Mode.Follow, brain.State);
            Assert.AreEqual("ally > act > follow > catch up", brain.Tree.ActivePath());
        }

        [Test] public void ComplementPicksTheMissingRole()
        {
            Assert.AreEqual(Element.Water, AllyBrain.Complement(Element.Fire));
            Assert.AreEqual(Element.Fire, AllyBrain.Complement(Element.Water));
            Assert.AreEqual(Element.Air, AllyBrain.Complement(Element.Earth));
            Assert.AreEqual(Element.Earth, AllyBrain.Complement(Element.Air));
        }

        /// T25 (SPEC-v3 §5.2): the ally takes the element strong against the level's when the person has not; else the missing role.
        [Test] public void TheAllyTakesTheElementStrongAgainstTheLevel()
        {
            var a = EG.Data.ContentRegistry.Load().Build().Affinity;
            Assert.AreEqual(Element.Earth, AllyBrain.ElementFor(a, Element.Fire, Element.Water), "Tundra: Earth beats Water");
            Assert.AreEqual(Element.Air, AllyBrain.ElementFor(a, Element.Fire, Element.Earth), "Forest: Air beats Earth");
            Assert.AreEqual(Element.Water, AllyBrain.ElementFor(a, Element.Fire, Element.Air), "Highland: the person's Fire already beats Air");
            Assert.AreEqual(Element.Water, AllyBrain.ElementFor(a, Element.Earth, Element.Fire), "Desert: Water beats Fire");
            Assert.AreEqual(Element.Air, AllyBrain.ElementFor(a, Element.Earth, Element.None), "no level yet: the missing role");
            Assert.AreEqual(Element.Air, AllyBrain.ElementFor(new AffinityDef(), Element.Earth, Element.Water), "no matrix: the missing role");
        }

        [Test] public void ALevelHasTheElementOfMostOfItsEnemies()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var levels = new Campaign(c).Levels;
            CollectionAssert.AreEqual(new[] { Element.Air, Element.Earth, Element.Fire, Element.Water, Element.Fire }, levels.Select(l => Campaign.ElementOf(c, l)));
            Assert.AreEqual(Element.None, Campaign.ElementOf(c, null), "the arena test bed");
        }

        [Test] public void ThePickedLevelSetsTheAllysElement()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var m = new MatchMachine(c, 1) { Solo = true, Campaign = new Campaign(c) };
            m.Join(); m.Tick(1);
            m.SelectElement(0, Element.Fire);
            Assert.AreEqual(Element.Water, m.Slots[1].Element, "the lobby: the missing role");
            m.SetReady(0, true);
            uint t = 1;
            while (m.State != MatchState.LevelSelect) m.Tick(++t);
            foreach (var ch in m.Characters) ch.UnlockedBiomes = 5;
            Assert.AreEqual(Reject.None, m.SelectLevel(0, 3));
            Assert.AreEqual(Element.Earth, m.Slots[1].Element, "Tundra is Water: Earth beats it");
            while (m.State != MatchState.InBattle) m.Tick(++t);
            Assert.AreEqual(Element.Earth, m.Sim.Players[1].Element);
        }

        [Test] public void SoloLobbyFillsTheSecondSlotWithAnAlly()
        {
            var c = Build(); c.Boss.FirstAttackDelay = 1000f;
            var m = new MatchMachine(c, 1) { Solo = true };
            Assert.AreEqual(0, m.Join());
            Assert.IsTrue(m.Slots[1].Connected && m.Slots[1].Ally);
            Assert.AreEqual(-1, m.Join(), "solo: no second person");
            m.Tick(1);
            m.SelectElement(0, Element.Fire);
            Assert.AreEqual(Element.Water, m.Slots[1].Element); Assert.IsTrue(m.Slots[1].Ready);
            m.SetReady(0, true);
            uint t = 1;
            while (m.State != MatchState.InBattle) m.Tick(++t);
            var start = m.Sim.Players[1].Pos;
            for (int i = 0; i < 30; i++) m.Tick(++t);
            Assert.AreNotEqual(start, m.Sim.Players[1].Pos, "the ally moves on its own");
            m.Sim.GrantXp(1, 150); m.Tick(++t);
            Assert.AreEqual(0, m.Characters[1].StatPoints); Assert.AreEqual(2, m.Characters[1][Stat.Magic], "a Water ally puts its points into Magic");
            m.Sim.Boss.Hp = 0; m.Tick(++t);
            Assert.AreEqual(MatchState.Results, m.State);
            Assert.IsTrue(m.Slots[1].WantsRematch);
            m.Leave(0);
            Assert.IsFalse(m.Slots[1].Connected, "the ally leaves with its player");
        }
    }
}
