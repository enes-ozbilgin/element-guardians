using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T45 (SPEC-v2 §6.2): each biome's NPCs and boss have ×1.25 the HP and deal ×1.08 the damage of the one before
    /// (×1.15 in the first draft: a party gains about a level a biome, and the Volcano was out of reach — user's call).
    /// The scale is the level's data (MapDef.HpScale, DamageScale).
    public class DifficultyTests
    {
        static readonly EnemyDef Brute = new() { Id = 801, Key = "npc.melee", Archetype = Archetype.Melee, MaxHp = 60, Speed = 4f, Damage = 10 };

        static MapDef Level(float hp, float damage) => new()
        {
            Id = 1, Key = "map.test",
            Boundary = new[] { new Vector2(-30, -30), new Vector2(30, -30), new Vector2(30, 30), new Vector2(-30, 30) },
            ArenaRadius = 11f, Spawns = new[] { new Vector2(-3, -20), new Vector2(3, -20) },
            HpScale = hp, DamageScale = damage,
        };

        static CombatSim On(MapDef map)
        {
            var c = Build(); c.Add(Brute);
            return new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100, null, null, map);
        }

        [Test] public void ALevelsScaleToughensItsNpcsAndItsBoss()
        {
            var sim = On(Level(2f, 1f));
            Assert.AreEqual(3600, sim.Boss.MaxHp);
            Assert.AreEqual(3600, sim.Boss.Hp);
            Assert.AreEqual(120, sim.SpawnEnemy(Brute, new Vector2(0, -25)).MaxHp);
            sim.Boss.Hp = 1700;   // under half of the scaled HP (but not of the unscaled 1800)
            sim.Step();
            Assert.IsTrue(sim.Boss.Transitioning, "phases follow the scaled HP");
        }

        [Test] public void ALevelsScaleSharpensItsEnemiesBlows()
        {
            int Lost(float scale)
            {
                var sim = On(Level(1f, scale));
                sim.Players[1].Hp = 0; sim.Players[1].Alive = false;
                sim.SpawnEnemy(Brute, sim.Players[0].Pos + new Vector2(1.5f, 0));
                int hp = sim.Players[0].Hp;
                for (int t = 0; t < 4 * SimConstants.TickRate; t++) sim.Step();
                return hp - sim.Players[0].Hp;
            }
            int plain = Lost(1f), sharp = Lost(1.5f);
            Assert.Greater(plain, 0, "the brute hits");
            Assert.AreEqual(plain * 1.5f, sharp, 1.5f);
        }

        [Test] public void TougherNpcsPayInProportion()   // our call (T45): XP and gold keep up with the HP scale
        {
            (int xp, int gold) Paid(float scale)
            {
                var sim = On(Level(scale, 1f));
                var e = sim.SpawnEnemy(Brute, sim.Players[0].Pos + new Vector2(0, 8f));
                e.Hp = 0; sim.Step();
                return (sim.Players[0].Character.Xp, sim.Players[0].Character.Gold);
            }
            var (xp1, gold1) = Paid(1f); var (xp2, gold2) = Paid(2f);
            Assert.AreEqual(Brute.Xp, xp1); Assert.AreEqual(Brute.Gold, gold1);
            Assert.AreEqual(2 * xp1, xp2); Assert.AreEqual(2 * gold1, gold2);
        }

        [Test] public void TheFiveLevelsHardenInCampaignOrder()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var maps = LevelMapTests.Biomes.Select(b => c.Maps.Values.Single(m => m.Key == $"map.{b.ToLowerInvariant()}")).ToArray();
            for (int n = 0; n < maps.Length; n++)
            {
                Assert.AreEqual(System.Math.Pow(1.25, n), maps[n].HpScale, 1e-3, maps[n].Key);
                Assert.AreEqual(System.Math.Pow(1.08, n), maps[n].DamageScale, 1e-3, maps[n].Key);
            }
            var bosses = maps.Select(m => c.BossOf(m.Boss)).ToArray();
            Assert.IsTrue(bosses.All(b => b.MaxHp == bosses[0].MaxHp), "the same base HP: the level's scale is the progression");
        }
    }
}
