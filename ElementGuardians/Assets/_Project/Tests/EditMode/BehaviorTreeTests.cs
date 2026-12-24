using System.Collections.Generic;
using System.IO;
using System.Linq;
using EG.AI;
using EG.AI.BehaviorTree;
using EG.Core;
using EG.EditorTools;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Constraints = UnityEngine.TestTools.Constraints;
using Vector2 = System.Numerics.Vector2;

namespace EG.Tests
{
    /// T16 (SPEC-v3 §4.2, plan §3.4, AC-B2): what each behaviour tree node means.
    /// T22 (AC-B5): the trees' diagrams in docs/bt/ are current, and the game's trees allocate nothing while they run.
    public class BehaviorTreeTests
    {
        sealed class Board : IBlackboard
        {
            public uint Now { get; set; }
            public readonly List<string> Log = new();
            public int Hp = 100, Distance = 10;
        }

        /// A leaf that logs its name and returns the next status from `script` (the last one repeats).
        static Action<Board> Leaf(string name, params Status[] script)
        {
            int k = 0;
            return new Action<Board>(name, b => { b.Log.Add(name); return script[System.Math.Min(k++, script.Length - 1)]; });
        }

        static Status Run(Node<Board> tree, Board b) { var s = tree.Tick(b); b.Now++; return s; }

        [Test] public void SelectorStopsAtTheFirstSuccess()
        {
            var b = new Board();
            var tree = new Selector<Board>("pick", Leaf("a", Status.Failure), Leaf("b", Status.Success), Leaf("c", Status.Success));
            Assert.AreEqual(Status.Success, Run(tree, b));
            CollectionAssert.AreEqual(new[] { "a", "b" }, b.Log);
            Assert.AreEqual("pick > b", tree.ActivePath());
        }

        [Test] public void SelectorFailsWhenEveryChildFails()
        {
            var b = new Board();
            var tree = new Selector<Board>("pick", Leaf("a", Status.Failure), Leaf("b", Status.Failure));
            Assert.AreEqual(Status.Failure, Run(tree, b));
            CollectionAssert.AreEqual(new[] { "a", "b" }, b.Log);
        }

        [Test] public void SequenceStopsAtTheFirstFailure()
        {
            var b = new Board();
            var tree = new Sequence<Board>("all", Leaf("a", Status.Success), Leaf("b", Status.Failure), Leaf("c", Status.Success));
            Assert.AreEqual(Status.Failure, Run(tree, b));
            CollectionAssert.AreEqual(new[] { "a", "b" }, b.Log);
            Assert.AreEqual(Status.Success, Run(new Sequence<Board>("ok", Leaf("x", Status.Success), Leaf("y", Status.Success)), b));
        }

        [Test] public void ARunningBranchResumesWhereItLeftOffNextTick()
        {
            var b = new Board();
            var tree = new Sequence<Board>("all", Leaf("a", Status.Success), Leaf("b", Status.Running, Status.Running, Status.Success), Leaf("c", Status.Success));
            Assert.AreEqual(Status.Running, Run(tree, b));
            Assert.AreEqual("all > b", tree.ActivePath());
            Assert.AreEqual(Status.Running, Run(tree, b));
            Assert.AreEqual(Status.Success, Run(tree, b));
            CollectionAssert.AreEqual(new[] { "a", "b", "b", "b", "c" }, b.Log, "a is not re-run while b is running");
            b.Log.Clear();
            Run(tree, b);
            CollectionAssert.AreEqual(new[] { "a", "b", "c" }, b.Log, "once done, the sequence starts over");

            var sel = new Selector<Board>("pick", Leaf("p", Status.Failure, Status.Success), Leaf("q", Status.Running, Status.Success));
            b.Log.Clear();
            Assert.AreEqual(Status.Running, Run(sel, b));
            Assert.AreEqual(Status.Success, Run(sel, b));
            CollectionAssert.AreEqual(new[] { "p", "q", "q" }, b.Log, "a selector with memory does not re-check p while q runs");
        }

        [Test] public void AReactiveSelectorReChecksEveryTickAndAbortsTheLowerBranch()
        {
            var b = new Board();
            var wait = new Wait<Board>("wait", 5);
            var tree = new ReactiveSelector<Board>("root",
                new Condition<Board>("hurt", x => x.Hp < 50),
                new Sequence<Board>("slow", wait, Leaf("done", Status.Success)));
            Assert.AreEqual(Status.Running, Run(tree, b));
            Assert.AreEqual(Status.Running, Run(tree, b));
            Assert.AreEqual("root > slow > wait", tree.ActivePath());
            b.Hp = 10;
            Assert.AreEqual(Status.Success, Run(tree, b));
            Assert.AreEqual("root > hurt", tree.ActivePath());
            b.Hp = 100;
            for (int i = 0; i < 4; i++) Assert.AreEqual(Status.Running, Run(tree, b), "the aborted wait starts again from zero");
            Assert.AreEqual(Status.Running, Run(tree, b));
            Assert.AreEqual(Status.Success, Run(tree, b));
            CollectionAssert.AreEqual(new[] { "done" }, b.Log);
        }

        [Test] public void WaitCountsTicks()
        {
            var b = new Board();
            var tree = new Sequence<Board>("s", new Wait<Board>("wait", 3), Leaf("after", Status.Success));
            for (int i = 0; i < 3; i++) Assert.AreEqual(Status.Running, Run(tree, b), "tick " + i);
            Assert.AreEqual(Status.Success, Run(tree, b), "on the 4th tick the wait is over and the next child runs");
            CollectionAssert.AreEqual(new[] { "after" }, b.Log);
            b.Log.Clear();
            for (int i = 0; i < 3; i++) Run(tree, b);
            Assert.IsEmpty(b.Log, "the next run waits again");
            Assert.AreEqual(Status.Success, Run(new Wait<Board>("zero", 0), b));
        }

        [Test] public void CooldownFailsUntilItsTicksHavePassedAfterASuccess()
        {
            var b = new Board();
            var tree = new Cooldown<Board>("cd", 3, Leaf("hit", Status.Success));
            Assert.AreEqual(Status.Success, Run(tree, b));
            for (int i = 0; i < 2; i++) Assert.AreEqual(Status.Failure, Run(tree, b));
            Assert.AreEqual(Status.Success, Run(tree, b), "3 ticks after the success");
            CollectionAssert.AreEqual(new[] { "hit", "hit" }, b.Log);
            Assert.AreEqual("cd > hit", tree.ActivePath());
            Run(tree, b);
            Assert.AreEqual("cd", tree.ActivePath(), "cooling down, the child did not run");
        }

        [Test] public void InverterAndAlwaysMapTheChildsResult()
        {
            var b = new Board();
            Assert.AreEqual(Status.Failure, Run(new Inverter<Board>("not", Leaf("s", Status.Success)), b));
            Assert.AreEqual(Status.Success, Run(new Inverter<Board>("not", Leaf("f", Status.Failure)), b));
            Assert.AreEqual(Status.Running, Run(new Inverter<Board>("not", Leaf("r", Status.Running)), b));
            Assert.AreEqual(Status.Success, Run(new Always<Board>("ok", Leaf("f", Status.Failure)), b));
            Assert.AreEqual(Status.Failure, Run(new Always<Board>("no", Leaf("s", Status.Success), Status.Failure), b));
            Assert.AreEqual(Status.Running, Run(new Always<Board>("ok", Leaf("r", Status.Running)), b));
        }

        /// An NPC-shaped tree: leash, attack in range, chase.
        static Node<Board> Sample() =>
            new Selector<Board>("npc",
                new Sequence<Board>("leash", new Condition<Board>("far from home", x => x.Distance > 20), new Action<Board>("return", x => { x.Distance--; return Status.Success; })),
                new Sequence<Board>("attack",
                    new Condition<Board>("in range", x => x.Distance <= 2),
                    new Cooldown<Board>("swing cd", 10, new Sequence<Board>("swing", new Wait<Board>("windup", 4), new Action<Board>("hit", x => { x.Hp--; return Status.Success; })))),
                new Inverter<Board>("chase", new Action<Board>("step", x => { x.Distance = x.Distance > 0 ? x.Distance - 1 : 25; return Status.Failure; })),
                new Always<Board>("idle", new Wait<Board>("breathe", 2)));

        [Test] public void DescribeListsTheTree()
        {
            Assert.AreEqual(string.Join("\n",
                "Selector npc",
                "  Sequence leash",
                "    Condition far from home",
                "    Action return",
                "  Sequence attack",
                "    Condition in range",
                "    Cooldown swing cd (10 ticks)",
                "      Sequence swing",
                "        Wait windup (4 ticks)",
                "        Action hit",
                "  Inverter chase",
                "    Action step",
                "  Always idle (Success)",
                "    Wait breathe (2 ticks)") + "\n", Sample().Describe());
        }

        [Test] public void TickingASampleTreeAllocatesNothing()
        {
            var b = new Board();
            var tree = Sample();
            for (int i = 0; i < 100; i++) Run(tree, b);
            Assert.That(() => { System.GC.KeepAlive(new byte[1024]); }, Constraints.Is.AllocatingGCMemory(), "the check sees allocations");
            Assert.That(() => { for (int i = 0; i < 10_000; i++) Run(tree, b); }, Constraints.Is.Not.AllocatingGCMemory(), "10 000 ticks");
            Assert.Less(b.Hp, 100, "the attack branch ran");
        }

        // ---------- T22: the diagrams ----------

        [Test] public void MermaidPutsEachNodeUnderTheLineItIsIndentedBelow()
        {
            var tree = new Selector<Board>("root",
                new Sequence<Board>("a", new Condition<Board>("near", x => x.Distance < 3), new Inverter<Board>("not", Leaf("x", Status.Success))),
                new Wait<Board>("rest", 2));
            Assert.AreEqual(string.Join("\n",
                "flowchart TD",
                "  n0[\"Selector root\"]",
                "  n0 --> n1[\"Sequence a\"]",
                "  n1 --> n2([\"Condition near\"])",
                "  n1 --> n3{{\"Inverter not\"}}",
                "  n3 --> n4(\"Action x\")",
                "  n0 --> n5(\"Wait rest (2 ticks)\")") + "\n", BtDocs.Mermaid(tree.Describe()));
        }

        [Test] public void TheDiagramsInDocsBtAreCurrent()
        {
            var pages = BtDocs.Pages(EG.Data.ContentRegistry.Load().Build()).ToList();
            const string fix = "out of date: run -executeMethod EG.EditorTools.BtDocs.Export and commit docs/bt/";
            var onDisk = Directory.Exists(BtDocs.Folder) ? Directory.GetFiles(BtDocs.Folder, "*.md").Select(Path.GetFileName) : new string[0];
            CollectionAssert.AreEquivalent(pages.Select(p => p.file), onDisk, "docs/bt/ is " + fix);
            foreach (var (file, text) in pages) Assert.AreEqual(text, File.ReadAllText(Path.Combine(BtDocs.Folder, file)), file + " is " + fix);
        }

        // ---------- T22: allocations (Unity's GC.Alloc recorder, as Is.Not.AllocatingGCMemory) ----------

        static bool Allocates(TestDelegate run) => new AllocatingGCMemoryConstraint().ApplyTo(run).IsSuccess;

        /// Stands in for an NPC's brain where the sim calls it (3b) and notes the ticks it allocated in.
        sealed class Watched : IEnemyBrain
        {
            readonly IEnemyBrain _brain;
            readonly List<string> _leaks;
            public readonly HashSet<NpcState> Seen = new();
            public int Shots;
            public Watched(IEnemyBrain brain, List<string> leaks) { _brain = brain; _leaks = leaks; }
            public EnemyDef Def => _brain.Def;
            public Vector2 Home => _brain.Home;
            public NpcState State => _brain.State;
            public int Target => _brain.Target;
            public void Provoke(int slot) => _brain.Provoke(slot);

            public void Step(CombatSim sim, Enemy e)
            {
                int projectiles = sim.Projectiles.Count;
                var was = State;
                bool allocated = Allocates(() => _brain.Step(sim, e));
                if (sim.Projectiles.Count > projectiles) Shots++;   // a shot: the projectile is the sim's object (SpawnProjectile)
                else if (allocated) _leaks.Add($"{sim.Tick} {Def.Key} {was} > {State}");
                Seen.Add(State);
            }
        }

        /// npc40's wave (every NPC in the content) on the arena for 40 s while the players walk round it: the NPCs chase,
        /// strike and give up past the leash.
        static (List<string> leaks, List<Watched> watched) Wave(Content c)
        {
            var sim = new CombatSim(c, new[] { Element.Earth, Element.Water }, 3, 100);
            foreach (var p in sim.Players) p.Hp = p.MaxHp = 1_000_000;   // they stay up: the sim stops when the party falls
            var leaks = new List<string>();
            var watched = new List<Watched>();
            foreach (var e in sim.SpawnWave(40)) { var w = new Watched(e.Npc, leaks); e.Npc = w; watched.Add(w); }
            sim.Events.Capacity = 4096;   // grown up front: the sim's event list growing is not a tree allocating
            for (int t = 0; t < 40 * SimConstants.TickRate; t++)
            {
                float a = t * 0.004f;
                sim.Players[0].Pos = new Vector2(System.MathF.Cos(a), System.MathF.Sin(a)) * 9f;
                sim.Players[1].Pos = -sim.Players[0].Pos;
                sim.Step();
            }
            return (leaks, watched);
        }

        [Test] public void TheNpcTreesAllocateNothingWhileTheyRun()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            Wave(c);   // the first pass warms the process up (first calls, static fields); the second is the one measured
            var (leaks, watched) = Wave(c);
            Assert.IsEmpty(leaks, "NPC ticks that allocated (a shot's projectile aside)");
            foreach (Archetype a in System.Enum.GetValues(typeof(Archetype)))
            {
                var of = watched.Where(w => w.Def.Archetype == a).ToList();
                Assert.IsTrue(of.Any(w => w.Seen.Contains(NpcState.Windup) && w.Seen.Contains(NpcState.Recovery)), a + ": an attack ran");
                Assert.IsTrue(of.Any(w => w.Seen.Contains(NpcState.Return)), a + ": the leash branch ran");
            }
            Assert.IsTrue(watched.Any(w => w.Seen.Contains(NpcState.Attack)), "a charger charged");
            Assert.Greater(watched.Sum(w => w.Shots), 0, "the ranged NPCs shot");
        }

        /// The leader and its ally play the Highland (route, chest, altar, arena, boss) as CampaignSim does. A tick on which
        /// a brain allocated is a leak unless it planned a path (AC-B5) or gave the sim an order that changed its character
        /// (a purchase, a chest, a potion): the sim may grow its lists for the new item, as it does for a person.
        static (List<string> leaks, int plans, bool fought, string summary) Highland(Content c)
        {
            var elements = new[] { Element.Fire, Element.Water };
            var sim = new CombatSim(c, elements, 1, 100, map: new Campaign(c).Levels[0]);
            var brains = new[] { new AllyBrain(0) { Leader = true }, new AllyBrain(1) };
            var leaks = new List<string>();
            int plans = 0, orders = 0, orderAllocs = 0, measured = 0;
            for (int t = 0; t < 300 * SimConstants.TickRate && sim.Outcome == Outcome.None; t++)
            {
                for (int i = 0; i < brains.Length; i++)
                {
                    var b = brains[i]; var ch = sim.Players[i].Character;
                    if (ch.StatPoints > 0 && ch.Allocate((byte)b.PreferredStat(elements[i]), ch.StatPoints) == Reject.None) sim.RefreshStats(i);
                    int before = b.Plans;
                    var had = (ch.Gold, ch.HealthPotions, ch.OpenedChests.Count, ch.Loadout[0], ch.Loadout[1]);
                    InputIntent intent = default;
                    bool allocated = Allocates(() => intent = b.Think(sim));
                    sim.SetInput(i, intent);
                    if (b.Plans != before) { plans++; continue; }
                    if (had != (ch.Gold, ch.HealthPotions, ch.OpenedChests.Count, ch.Loadout[0], ch.Loadout[1])) { orders++; if (allocated) orderAllocs++; continue; }
                    measured++;
                    if (allocated) leaks.Add($"{sim.Tick} p{i} {b.Tree.ActivePath()}");
                }
                sim.Step();
            }
            return (leaks, plans, sim.BattleStarted,
                    $"{sim.Tick - 100} ticks, outcome {sim.Outcome}: {plans} planning, {orders} with an order ({orderAllocs} allocated), {measured} measured");
        }

        [Test] public void ThePlayerTreeAllocatesOnlyOnTicksItPlansAPath()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            Highland(c);   // the first pass warms the process up (first calls, static fields); the second is the one measured
            var (leaks, plans, fought, summary) = Highland(c);
            TestContext.WriteLine(summary);
            Assert.IsEmpty(leaks, $"{leaks.Count} ticks allocated without planning a path:\n" + string.Join("\n",
                leaks.GroupBy(l => l.Substring(l.IndexOf(' ') + 1)).Select(g => $"{g.Count()}x {g.Key}, first at tick {g.First().Split(' ')[0]}")));
            Assert.Greater(plans, 0, "it planned paths");
            Assert.IsTrue(fought, "it walked the level into the arena and fought the boss");
        }
    }
}
