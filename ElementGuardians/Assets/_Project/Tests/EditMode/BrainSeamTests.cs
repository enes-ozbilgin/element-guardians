using System.Collections.Generic;
using System.Numerics;
using EG.AI;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T13 (plan §3.3): the sim knows a boss brain only through IBossBrain's hooks, so any brain can be plugged in.
    public class BrainSeamTests
    {
        /// Always slams; counts what the sim told it.
        sealed class Recorder : IBossBrain
        {
            public int NewBattles, Decides, Starts, Dashes, BossHits, PlayerHits, Steps;
            public BossDecision Last;
            public Recorder(BossDef boss) => Boss = boss;
            public BossDef Boss { get; }
            public ushort[] Arms { get; } = { Slam };
            public IReadOnlyList<(uint tick, ushort attack)> History => _history;
            public List<BossDecision> Rewarded { get; } = new();
            readonly List<(uint, ushort)> _history = new();

            public BossDecision Decide(CombatSim sim) { Decides++; _history.Add((sim.Tick, Slam)); return Last = new BossDecision { Tick = sim.Tick, Attack = Slam }; }
            public void Started(CombatSim sim, BossDecision d) { Starts++; Assert.AreSame(Last, d); Assert.AreEqual(Slam, sim.Boss.Current.Def.Id); }
            public void OnDash(uint tick, int slot) => Dashes++;
            public float[] BattleBehaviour(int slot) => null;
            public void OnBossDamaged(CombatSim sim, int amount, int sourceSlot, ushort def) { BossHits++; Assert.Greater(amount, 0); }
            public void OnPlayerDamaged(int amount) => PlayerHits++;
            public void Step(CombatSim sim) => Steps++;
            public void NewBattle() => NewBattles++;
            public List<CounterMemory> ExportCounters() => new();
            public void ImportCounters(List<CounterMemory> memory) { }
        }

        [Test] public void TheSimDrivesAnyBossBrainThroughItsHooks()
        {
            var c = Build(); c.Boss.Policy = BossPolicy.LinUcb; c.Boss.FirstAttackDelay = 0.5f;
            var brain = new Recorder(c.Boss);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100, brain);
            Assert.AreSame(brain, sim.Brain, "the brain handed in drives the boss");
            Assert.AreEqual(1, brain.NewBattles);
            byte presses = 0;
            for (int t = 0; t < 10 * SimConstants.TickRate; t++)
            {
                if (t % 16 == 0) presses++;
                Hold(sim, 0, EmberBolt, sim.Boss.Pos, presses);
                sim.SetInput(1, new InputIntent { Seq = sim.Tick + 1, ClientTick = sim.Tick, Aim = sim.Boss.Pos, DashPresses = (byte)(t / 100) });
                sim.Step();
            }
            Assert.Greater(brain.Decides, 1); Assert.AreEqual(brain.Decides, brain.Starts);
            Assert.Greater(brain.Dashes, 0); Assert.Greater(brain.BossHits, 0); Assert.Greater(brain.PlayerHits, 0);
            Assert.AreEqual(10 * SimConstants.TickRate, brain.Steps, "once at the end of every tick");
        }

        static readonly EnemyDef Grunt = new() { Id = 801, Key = "npc.melee", Archetype = Archetype.Melee, MaxHp = 60, Speed = 4f, Damage = 10 };

        /// T14: Brains.Factory is the one place brains come from; without one the sim still runs, with no AI.
        [Test] public void WithoutAFactoryNpcsHaveNoBrainAndTheBossUsesTheClassicPicker()
        {
            var registered = Brains.Factory;
            try
            {
                Brains.Factory = null;
                var c = Build(); c.Boss.Policy = BossPolicy.LinUcb; c.Boss.FirstAttackDelay = 0.5f;
                var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100);
                Assert.IsNull(sim.Brain);
                var e = sim.SpawnEnemy(Grunt, new Vector2(0, -3));
                Assert.IsNull(e.Npc); Assert.AreSame(Grunt, e.Def);
                RunSilent(sim, 2 * SimConstants.TickRate);
                Assert.IsNotNull(sim.Boss.Current, "the v1 picker attacks");
            }
            finally { Brains.Factory = registered; }
        }

        /// Counts what it was asked for and hands the work to the registered factory.
        sealed class Counting : IBrainFactory
        {
            readonly IBrainFactory _inner;
            public int Npcs, Bosses, Allies, StandIns, Elements;
            public Counting(IBrainFactory inner) => _inner = inner;
            public IEnemyBrain Npc(EnemyDef def, Vector2 home) { Npcs++; return _inner.Npc(def, home); }
            public IBossBrain Boss(Content c, BossDef boss, int seed) { Bosses++; return _inner.Boss(c, boss, seed); }
            public IPlayerBrain Ally(int slot, bool standIn) { Allies++; if (standIn) StandIns++; return _inner.Ally(slot, standIn); }
            public IPlayerBrain Leader(int slot, PlayStyle style) => _inner.Leader(slot, style);
            public Element AllyElement(Content c, Element player, Element level) { Elements++; return _inner.AllyElement(c, player, level); }
        }

        [Test] public void EveryBrainComesFromTheRegisteredFactory()
        {
            var registered = Brains.Factory;
            Assert.IsNotNull(registered, "TestSetup registers the game's factory");
            var counting = new Counting(registered);
            try
            {
                Brains.Factory = counting;
                var c = Build(); c.Add(Grunt); c.Boss.Policy = BossPolicy.LinUcb; c.Boss.FirstAttackDelay = 1000f;
                var m = new MatchMachine(c, 1) { Solo = true };
                m.Join(); m.Tick(1);
                m.SelectElement(0, Element.Fire);
                Assert.AreEqual(1, counting.Elements); Assert.AreEqual(Element.Water, m.Slots[1].Element);
                m.SetReady(0, true);
                uint t = 1;
                while (m.State != MatchState.InBattle) m.Tick(++t);
                Assert.AreEqual(1, counting.Bosses); Assert.AreEqual(1, counting.Allies); Assert.AreEqual(0, counting.StandIns);
                Assert.AreEqual(1, m.Allies.Count); Assert.IsFalse(m.Allies[0].brain.StandIn);
                Assert.AreEqual(Stat.Magic, m.Allies[0].brain.PreferredStat(Element.Water));
                m.Sim.SpawnEnemy(Grunt, new Vector2(0, -3));
                Assert.AreEqual(1, counting.Npcs);
            }
            finally { Brains.Factory = registered; }
        }
    }
}
