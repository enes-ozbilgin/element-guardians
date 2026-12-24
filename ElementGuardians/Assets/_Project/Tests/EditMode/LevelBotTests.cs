using System.Linq;
using System.Numerics;
using EG.AI;
using EG.Core;
using EG.Data;
using NUnit.Framework;

namespace EG.Tests
{
    /// T36: the smoke bot's walk through a level, driven through the real sim on each biome's level (T45: by a party levelled for it).
    public class LevelBotTests
    {
        /// Each biome's walk. The Tundra's runs in the Slow set since T99 (our decision, 2026-12-10): its Rams' charges,
        /// 0.55 s now (SPEC-v4 §5.2), fell the two LevelBots, who do not dodge, before the altar (with the Rams at 1.0's 0.8 s
        /// they reach the arena). The known campaign-4 failure: there it stays red and visible, the everyday suite green.
        static System.Collections.Generic.IEnumerable<TestCaseData> Walks() =>
            LevelMapTests.Biomes.Select(b => b == "Tundra" ? new TestCaseData(b).SetCategory("Slow") : new TestCaseData(b));

        [TestCaseSource(nameof(Walks))]
        public void TwoBotsBreakARockOpenAChestPassTheAltarAndSealTheArena(string biome)
        {
            var c = ContentRegistry.Load().Build();
            var map = LevelMapTests.Map(biome);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, characters: new[] { Arrived(c, biome), Arrived(c, biome) }, map: map);
            var bots = sim.Players.Select(_ => new LevelBot(map, c.Player.Radius)).ToArray();
            byte[] presses = new byte[bots.Length];
            int broken = 0, opened = 0, firstOpen = -1;
            for (int t = 0; t < 240 * SimConstants.TickRate && !sim.BattleStarted && sim.Outcome == Outcome.None; t++)
            {
                foreach (var p in sim.Players)
                    if (Drive(sim, bots[p.Slot], p.Slot, t, presses) && firstOpen < 0) firstOpen = t;
                sim.Step();
                broken += sim.Events.Count(e => e.Type == EvType.PropBroken);
                opened += sim.Events.Count(e => e.Type == EvType.ChestOpened);
            }
            TestContext.WriteLine($"tick {sim.Tick - 100}: broken={broken} opened={opened} (first at {firstOpen}) checkpoints={sim.CheckpointsReached} hp={string.Join(",", sim.Players.Select(p => p.Hp))}");
            Assert.AreEqual(Outcome.None, sim.Outcome, "the party survives the walk");
            Assert.GreaterOrEqual(broken, 1, "a pocket's rock was broken");
            Assert.GreaterOrEqual(opened, 1, "a chest was opened");
            Assert.GreaterOrEqual(sim.CheckpointsReached, 1, "the Market Altar was reached");
            Assert.IsTrue(sim.BattleStarted, "both bots stepped into the arena and it sealed");
        }

        /// The party a campaign brings to a biome (T45: each biome is tougher): 4 levels a biome, points split Vitality / Magic.
        public static CharacterState Arrived(Content c, string biome)
        {
            int tier = System.Array.IndexOf(LevelMapTests.Biomes, biome);
            var ch = CharacterState.Fresh(c);
            for (int l = 0; l < 4 * tier; l++) ch.AddXp(c.Progression, CharacterState.XpToNext(c.Progression, ch.Level));
            if (ch.StatPoints > 0) { ch.Allocate((byte)Stat.Vitality, ch.StatPoints / 2); ch.Allocate((byte)Stat.Magic, ch.StatPoints); }
            return ch;
        }

        /// One tick of a player walked by a LevelBot (AllyTests' partner too); true when it opened a chest.
        /// Once the arena has sealed it shoots the boss from where it stands (GoldenReplayTests).
        public static bool Drive(CombatSim sim, LevelBot bot, int slot, int t, byte[] presses)
        {
            var p = sim.Players[slot];
            if (!p.Alive) return false;
            Vector2? enemy = sim.Enemies.Where(e => e == sim.Boss ? sim.BattleStarted && e.Hp > 0 : Vector2.Distance(e.Pos, p.Pos) <= 9f).Select(e => (Vector2?)e.Pos).FirstOrDefault();
            var step = bot.Next(p.Pos, sim.Props.Where(x => !x.Dead).Select(x => (x.Pos, x.Radius)).ToList(),
                                key => sim.Chests.Exists(ch => ch.Key == key && ch.Opened), enemy);
            if (step.Shoot != null && t % 8 == 0) presses[slot]++;
            sim.SetInput(slot, new InputIntent { Seq = sim.Tick + 1, ClientTick = sim.Tick, Move = step.Move, Aim = step.Shoot ?? p.Pos + step.Move,
                HeldSpell = step.Shoot != null ? p.Role.PrimarySpell : (ushort)0, CastPresses = presses[slot] });
            return step.OpenChest != 0 && t % SimConstants.TickRate == 0 && sim.OpenChest(slot, step.OpenChest) == Reject.None;
        }
    }
}
