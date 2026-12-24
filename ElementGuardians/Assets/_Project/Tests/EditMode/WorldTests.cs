using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// destructibles (SPEC-v2 §13.3, AC-D1, AC-D2): rocks and trees that stand in the way until a player breaks them.
    public class DestructibleTests
    {
        static readonly PropDef Rock = new() { Id = 851, Key = "prop.rock", Radius = 0.8f, MaxHp = 40 };
        static readonly PropDef Rich = new() { Id = 852, Key = "prop.rich", Radius = 0.8f, MaxHp = 5, GoldChance = 1f, Gold = 7, PotionChance = 1f };

        static CombatSim World(int seed = 7)
        {
            var c = Build();
            c.Add(new ItemDef { Id = 901, Key = "item.health_potion", Kind = ItemKind.HealthPotion, Amount = 0.4f, StackLimit = 5 });
            return new CombatSim(c, new[] { Element.Fire, Element.Fire }, seed, 100);
        }

        [Test] public void APropStopsPlayersUntilItBreaks()
        {
            var sim = World();
            var rock = sim.SpawnProp(Rock, new Vector2(0, -3));
            sim.Players[0].Pos = new Vector2(0, -6);
            Baseline(sim, 0);
            for (int i = 0; i < 30; i++) { Hold(sim, 0, 0, sim.Boss.Pos, 0, new Vector2(0, 1)); sim.Step(); }
            Assert.GreaterOrEqual(Vector2.Distance(sim.Players[0].Pos, rock.Pos), rock.Radius + sim.C.Player.Radius - 1e-3f);
            rock.Hp = 1f;
            Hold(sim, 0, EmberBolt, rock.Pos, 1); Run(sim, 10);
            Assert.IsTrue(rock.Dead);
            Assert.IsFalse(sim.Props.Contains(rock), "nothing left to bump into");
        }

        [Test] public void OnlyPlayersDamageItAndEnemyShotsStopAtIt()
        {
            var sim = World();
            var rock = sim.SpawnProp(Rock, new Vector2(0, -3));
            sim.Players[0].Pos = new Vector2(0, -6);
            Hold(sim, 0, EmberBolt, sim.Boss.Pos, 1); Run(sim, 15);   // the bolt flies at the boss, the rock is in the way
            Assert.AreEqual(sim.C.Boss.MaxHp, sim.Boss.Hp, "the rock took the bolt");
            Assert.Less(rock.Hp, Rock.MaxHp);
            float hp = rock.Hp;
            sim.Players[0].Hp = 0; sim.Players[1].Pos = new Vector2(0, -6); sim.Step();
            sim.StartAttack(Volley);                                    // the boss fans bolts at player 1, through the rock
            Run(sim, 2 * SimConstants.TickRate);
            Assert.AreEqual(hp, rock.Hp, "enemy attacks never break props");
            Assert.AreEqual(sim.Players[1].MaxHp, sim.Players[1].Hp, "and the rock shielded the player");
        }

        [Test] public void BeamsStopAtItAndWearItDown()
        {
            var sim = World();
            var rock = sim.SpawnProp(Rock, new Vector2(0, -3));
            sim.Players[0].Pos = new Vector2(0, -6);
            Hold(sim, 0, FlameStream, sim.Boss.Pos, 1); Run(sim, 20);
            var beam = sim.Beams.Single();
            Assert.Less(Vector2.Distance(beam.End, rock.Pos), rock.Radius + 0.05f, "cut at the rock");
            Assert.Less(rock.Hp, Rock.MaxHp);
            Assert.AreEqual(sim.C.Boss.MaxHp, sim.Boss.Hp);
        }

        [Test] public void NpcsWalkRoundItAndChargersStunOnIt()
        {
            var sim = World();
            var charger = new EnemyDef { Id = 803, Key = "npc.ram", Archetype = Archetype.Charger, MaxHp = 50, Speed = 3f, Damage = 15 };
            sim.SpawnProp(Rock, new Vector2(0, -6));
            sim.Players[0].Pos = new Vector2(0, -9.5f); sim.Players[1].Hp = 0; sim.Step();
            var e = sim.SpawnEnemy(charger, new Vector2(0, -2.5f));
            bool stunned = false;
            for (int t = 0; t < 4 * SimConstants.TickRate && !stunned; t++) { sim.Step(); stunned = e.Npc.State == NpcState.Stunned; }
            Assert.IsTrue(stunned, "the rock is a wall for a charge");
            Assert.Greater(e.Pos.Y, -6f + 0.8f, "never inside the rock");
        }

        [Test] public void SwordAndAreaBreakItToo()
        {
            const ushort Slash = 601, Sword = 704;
            var c = Build();
            c.Add(new SpellDef { Id = Slash, Key = "sword.combo", Family = SpellFamily.Melee, Cooldown = 0.3f, Range = 1.8f, ArcDeg = 100, Damage = 10 });
            c.Add(new WeaponDef { Id = Sword, Key = "sword.t1", Kind = WeaponKind.Sword, LeftSpell = Slash, RightSpell = Slash });
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100);
            var rock = sim.SpawnProp(Rock, new Vector2(-3, -6));
            sim.Equip(0, Sword); sim.Players[0].Pos = new Vector2(-3, -7.6f);
            Hold(sim, 0, Slash, rock.Pos, 1); Run(sim, 2);
            Assert.AreEqual(Rock.MaxHp - 10, rock.Hp, 1e-3f, "one sword hit");
            var tree = sim.SpawnProp(Rock, new Vector2(4, -6));
            sim.Players[1].Pos = new Vector2(4, -9);
            sim.C.Spell(Spring).Damage = 5;   // a damaging pulse for this test only
            Hold(sim, 1, Spring, tree.Pos, 1); Run(sim, 2 * SimConstants.TickRate);
            Assert.Less(tree.Hp, Rock.MaxHp, "area pulses wear it down");
        }

        [Test] public void LootComesFromTheSeededRng()   // AC-D2
        {
            int Gold(int seed)
            {
                var sim = World(seed);
                var prop = sim.SpawnProp(new PropDef { Id = 853, Key = "prop.chancy", Radius = 0.8f, MaxHp = 5, GoldChance = 0.5f, Gold = 10 }, new Vector2(0, -3));
                sim.Players[0].Pos = new Vector2(0, -6);
                Hold(sim, 0, EmberBolt, prop.Pos, 1); Run(sim, 15);
                Assert.IsTrue(prop.Dead);
                return sim.Players[0].Character.Gold;
            }
            for (int seed = 1; seed <= 6; seed++) Assert.AreEqual(Gold(seed), Gold(seed), $"seed {seed}");
            Assert.IsTrue(Enumerable.Range(1, 12).Select(Gold).Distinct().Count() == 2, "50 % gold: some seeds pay, some do not");
        }

        [Test] public void BreakingPaysEveryLivingPlayerAndRaisesOneEvent()
        {
            var sim = World();
            var prop = sim.SpawnProp(Rich, new Vector2(0, -3));
            sim.Players[0].Pos = new Vector2(0, -6);
            Hold(sim, 0, EmberBolt, prop.Pos, 1);
            int events = 0;
            for (int i = 0; i < 15; i++) { Run(sim, 1); events += sim.Events.Count(e => e.Type == EvType.PropBroken); }
            Assert.AreEqual(1, events);
            foreach (var p in sim.Players) { Assert.AreEqual(7, p.Character.Gold); Assert.AreEqual(1, p.Character.HealthPotions); }
            Assert.IsFalse(sim.Props.Contains(prop), "gone from the world");
        }
    }

    /// treasures (SPEC-v2 �13.4, AC-T1): a chest opens once, from close by, with no enemy near, and pays every living player.
    public class ChestTests
    {
        const ushort Sword = 704, Fireball = 111, Spellbook = 960;
        static readonly ChestDef Full = new() { Id = 871, Key = "chest.full", Gold = 10, PotionChance = 1f, ItemChance = 1f, Item = Sword };
        static readonly Vector2 Spot = new(0, -9.5f);   // > 8 m from the boss at (0, 2)

        static CombatSim World(CharacterState[] chars = null)
        {
            var c = InventoryTests.Shop();
            c.Add(new SpellSetDef { Id = Spellbook, Key = "set.book", Spells = new[] { Fireball, (ushort)211 } });
            chars ??= new[] { CharacterState.Fresh(c), CharacterState.Fresh(c) };
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, null, chars);
            foreach (var p in sim.Players) p.Pos = Spot + new Vector2(p.Slot == 0 ? 0.6f : -0.6f, 0.5f);
            return sim;
        }

        [Test] public void OpensOnceAndEveryLivingPlayerGetsItAll()
        {
            var sim = World();
            var chest = sim.SpawnChest(Full, Spot, 101);
            Assert.AreEqual(Reject.None, sim.OpenChest(0, 101));
            foreach (var p in sim.Players)
            {
                Assert.AreEqual(10, p.Character.Gold); Assert.AreEqual(1, p.Character.HealthPotions);
                CollectionAssert.Contains(p.Character.Weapons, Sword);
                CollectionAssert.Contains(p.Character.OpenedChests, 101);
            }
            Assert.IsTrue(chest.Opened);
            Assert.AreEqual(Reject.AlreadyOpen, sim.OpenChest(1, 101));
            Assert.AreEqual(10, sim.Players[1].Character.Gold, "paid once");
            sim.Step();
            Assert.AreEqual(1, sim.Events.Count(e => e.Type == EvType.ChestOpened && e.Id == 101));
        }

        [Test] public void EveryRejectionLeavesItShut()
        {
            var sim = World();
            sim.SpawnChest(Full, Spot, 101);
            Assert.AreEqual(Reject.NoChest, sim.OpenChest(0, 999));
            sim.Players[0].Pos = Spot + new Vector2(0, 1.6f);
            Assert.AreEqual(Reject.TooFar, sim.OpenChest(0, 101));
            sim.Players[0].Pos = Spot + new Vector2(0, 1.4f);
            sim.Players[1].Hp = 0; sim.Players[1].Alive = false;
            Assert.AreEqual(Reject.Dead, sim.OpenChest(1, 101));
            var npc = sim.SpawnEnemy(Spot + new Vector2(7.5f, 0), 30, 0.5f);
            Assert.AreEqual(Reject.EnemiesNear, sim.OpenChest(0, 101));
            Assert.AreEqual(0, sim.Players[0].Character.Gold);
            Assert.AreEqual(0, sim.Players[0].Character.OpenedChests.Count);
            sim.Enemies.Remove(npc);
            Assert.AreEqual(Reject.None, sim.OpenChest(0, 101));
            Assert.AreEqual(10, sim.Players[0].Character.Gold);
            Assert.AreEqual(0, sim.Players[1].Character.Gold, "the fallen get nothing");
        }

        [Test] public void ASpellSetGivesEachPlayerTheirOwnSpell()
        {
            var sim = World();
            sim.SpawnChest(new ChestDef { Id = 872, Key = "chest.book", ItemChance = 1f, Item = Spellbook }, Spot, 102);
            Assert.AreEqual(Reject.None, sim.OpenChest(0, 102));
            CollectionAssert.Contains(sim.Players[0].Character.Spells, Fireball);
            CollectionAssert.Contains(sim.Players[1].Character.Spells, (ushort)211);
        }

        [Test] public void AChestOpenedInASaveStaysOpen()
        {
            var first = World();
            first.SpawnChest(Full, Spot, 101);
            first.OpenChest(0, 101);
            var later = World(first.Players.Select(p => p.Character).ToArray());
            Assert.IsTrue(later.SpawnChest(Full, Spot, 101).Opened);
            Assert.AreEqual(Reject.AlreadyOpen, later.OpenChest(0, 101));
        }
    }

    /// T105 (SPEC-v4 §7.1, AC-BM10): a walking boss steps as often as it goes fast, sways and leans; one that stands does not.
    public class BossGaitTests
    {
        static EG.Client.BossGait Walk(float speed, float seconds, out float maxSway, out float minLean)
        {
            var gait = new EG.Client.BossGait();
            maxSway = 0f; minLean = float.MaxValue;
            const float dt = 1f / 60f;
            for (int f = 0; f <= seconds * 60; f++)
            {
                gait.Step(new UnityEngine.Vector3(3f + speed * f * dt, 0f, -2f), dt);
                if (f > 60) { maxSway = System.Math.Max(maxSway, System.Math.Abs(gait.Sway)); minLean = System.Math.Min(minLean, gait.Lean); }
            }
            return gait;
        }

        [Test] public void AStandingBossNeitherSwaysNorSteps()
        {
            var gait = Walk(0f, 10f, out float sway, out float lean);
            Assert.AreEqual((0, 0f, 0f, 0f), (gait.Steps, gait.Speed, sway, lean));
        }

        [Test] public void AWalkingBossStepsAsOftenAsItGoesFast()
        {
            var slow = Walk(1.25f, 20f, out float slowSway, out float slowLean);
            var fast = Walk(2.5f, 20f, out float fastSway, out float fastLean);
            Assert.AreEqual(2.5f * 20f / EG.Client.BossGait.Stride, fast.Steps, 1.5f, "a step every stride");
            Assert.AreEqual(2f, (float)fast.Steps / slow.Steps, 0.1f, "twice as fast, twice as many steps");
            Assert.Greater(fastSway, slowSway, "it sways with the speed");
            Assert.Greater(slowSway, 0f);
            Assert.Greater(fastLean, slowLean, "and leans forward with it");
            Assert.Greater(slowLean, 0f);
        }

        [Test] public void AfterItStopsItStandsStill()
        {
            var gait = Walk(2.5f, 5f, out _, out _);
            int steps = gait.Steps;
            for (int f = 0; f < 120; f++) gait.Step(new UnityEngine.Vector3(3f + 2.5f * 5f, 0f, -2f), 1f / 60f);
            Assert.AreEqual(0f, gait.Speed, "still within two seconds");
            Assert.AreEqual(0f, gait.Sway);
            Assert.LessOrEqual(gait.Steps - steps, 1, "no more steps once still");
        }

        /// T113: its legs swing from the hip with the walk: at a footfall the leg on the side the foot comes down is ahead and
        /// the other as far behind, as far as it walks fast; mid-step they pass each other; standing, they hang straight.
        [Test] public void ItsLegsSwingWithTheWalk()
        {
            var still = Walk(0f, 5f, out _, out _);
            Assert.AreEqual((0f, 0f), (still.Swing(1f), still.Swing(-1f)), "standing, straight");
            var ahead = new System.Collections.Generic.Dictionary<float, float>();
            foreach (float speed in new[] { 2.5f, 1.25f })
            {
                var gait = new EG.Client.BossGait();
                const float dt = 1f / 60f;
                int footfalls = 0; float mid = 0f;
                ahead[speed] = 0f;
                for (int f = 0; f <= 10 * 60; f++)
                {
                    bool down = gait.Step(new UnityEngine.Vector3(3f + speed * f * dt, 0f, -2f), dt);
                    if (f < 60) continue;   // up to speed
                    if (down)
                    {
                        footfalls++;
                        float lead = gait.Swing(gait.FootSide);
                        Assert.Greater(lead, 0f, $"{speed} m/s, step {gait.Steps}: the leg on the side the foot comes down is ahead");
                        Assert.AreEqual(-lead, gait.Swing(-gait.FootSide), 1e-4f, $"{speed} m/s, step {gait.Steps}: the other as far behind");
                        ahead[speed] = System.Math.Max(ahead[speed], lead);
                    }
                    if (System.Math.Abs(gait.Cycle - System.Math.Floor(gait.Cycle) - 0.5) < 0.02) mid = System.Math.Max(mid, System.Math.Abs(gait.Swing(1f)));
                }
                Assert.Greater(footfalls, 5, $"{speed} m/s: it walked");
                Assert.Less(mid, 0.1f * ahead[speed], $"{speed} m/s: mid-step the legs pass each other");
            }
            Assert.That(ahead[2.5f], Is.InRange(15f, 35f), "a giant's stride at the full walk");
            Assert.AreEqual(2f, ahead[2.5f] / ahead[1.25f], 0.1f, "twice as fast, twice as far");
        }

        /// T113, on the models themselves: walking the way it faces (its -Z), as a foot comes down the leg on that side
        /// reaches ahead of its hip and the other as far behind (no walking backwards).
        [TestCase("FrostGiant"), TestCase("MagmaTitan")]
        public void AsAFootComesDownItsLegIsAheadOfTheHip(string boss)
        {
            var model = UnityEngine.Object.Instantiate(UnityEngine.Resources.Load<UnityEngine.GameObject>($"Bosses/{boss}"));
            try
            {
                var gait = new EG.Client.BossGait();
                const float dt = 1f / 60f;
                int f = 0;
                while (!(gait.Step(new UnityEngine.Vector3(0f, 0f, -2.5f * f * dt), dt) && f > 60) && f < 600) f++;
                Assert.Less(f, 600, "a foot came down");
                var legs = model.GetComponentsInChildren<UnityEngine.Transform>().Where(t => t.name.StartsWith("Leg.")).ToList();
                Assert.AreEqual(2, legs.Count, boss);
                foreach (var leg in legs)
                {
                    float side = System.Math.Sign(leg.localPosition.x);
                    leg.localRotation = gait.LegTurn(side);
                    var verts = leg.GetComponent<UnityEngine.MeshFilter>().sharedMesh.vertices;
                    float bottom = verts.Min(v => v.y);
                    float ahead = leg.position.z - verts.Where(v => v.y < bottom + 0.25f).Average(v => leg.TransformPoint(v).z);   // -Z is ahead
                    if (side == gait.FootSide) Assert.Greater(ahead, 0.2f, $"{boss}: {leg.name}'s foot, coming down, ahead of its hip");
                    else Assert.Less(ahead, -0.2f, $"{boss}: {leg.name}'s foot behind its hip");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(model); }
        }

        [Test] public void ANewSimsJumpIsNoWalk()
        {
            var gait = new EG.Client.BossGait();
            gait.Step(new UnityEngine.Vector3(-4f, 0f, -6f), 1f / 60f);
            Assert.IsFalse(gait.Step(new UnityEngine.Vector3(0f, 0f, 2f), 1f / 60f), "back at the spawn in a frame");
            Assert.AreEqual(0f, gait.Speed);
        }
    }
}
