using System.Linq;
using EG.Core;
using EG.Data;
using NUnit.Framework;
using UnityEditor;
using static EG.Tests.TestContent;
using Object = UnityEngine.Object;
using Vector2 = System.Numerics.Vector2;

namespace EG.Tests
{
    public class ContentDataTests
    {
        static ContentRegistry Registry => ContentRegistry.Load();

        [Test] public void RegistryLoadsAndValidatesClean()
        {
            Assert.IsNotNull(Registry, "Resources/ContentRegistry missing");
            var errors = ContentValidator.Validate(Registry);
            Assert.IsEmpty(errors, string.Join("\n", errors));
        }

        [Test] public void ShippedContentMatchesSpec()
        {
            var c = Registry.Build();
            Assert.AreEqual(32, c.Spells.Count);   // 12 + the 8 extra element spells (T27b) + the Tundra set (T41) + the two Volcano sets (T43)
            Assert.AreEqual(4, c.Elements.Count);
            Assert.AreEqual(42, c.Attacks.Count);   // 6 Ancient Guardian + 4 shared counters (SPEC-v2 §4.3) + 5 Storm Monolith (T35) + 6 Root Guardian (T38) + 6 Sun Sphinx (T40) + 6 Frost Giant (T42) + 9 Magma Titan (T44)
            var families = c.Spells.Values.GroupBy(s => s.Family).ToDictionary(g => g.Key, g => g.Count());
            Assert.AreEqual(10, families[SpellFamily.Projectile]); Assert.AreEqual(7, families[SpellFamily.Beam]);
            Assert.AreEqual(10, families[SpellFamily.Area]); Assert.AreEqual(2, families[SpellFamily.Ward]); Assert.AreEqual(3, families[SpellFamily.Melee]);
            Assert.AreEqual(3, c.Attack(1011).Emitters.Length);
            Assert.AreEqual(12, c.Attack(1011).Emitters[2].Count);
            Assert.AreEqual(0.8f, c.Boss.Phases[0].Resist[(int)Element.Earth], 1e-5f);
            CollectionAssert.AreEquivalent(new ushort[] { 1011, 1012, 1013 }, c.Boss.Phases[1].Attacks);
            Assert.AreEqual(4, c.Arena.Pillars.Length);
        }

        [Test] public void ElementRolesMatchSpecV2()
        {
            var c = Registry.Build();
            var earth = c.ElementOf(Element.Earth); var fire = c.ElementOf(Element.Fire);
            var water = c.ElementOf(Element.Water); var air = c.ElementOf(Element.Air);
            Assert.AreEqual(160f, earth.MaxHp); Assert.AreEqual(4.5f, earth.Speed, 1e-5f);
            Assert.AreEqual(0.7f, earth.DamageOut, 1e-5f); Assert.AreEqual(0.75f, earth.DamageTaken, 1e-5f);
            Assert.AreEqual(70f, fire.MaxHp); Assert.AreEqual(1.4f, fire.DamageOut, 1e-5f);
            Assert.AreEqual(0.6f, water.DamageOut, 1e-5f); Assert.AreEqual(1.5f, water.HealOthers, 1e-5f); Assert.IsFalse(water.SelfHeal);
            Assert.AreEqual(100f, air.MaxHp); Assert.AreEqual(0.5f, air.SelfBuff, 1e-5f);
            Assert.AreEqual(WardKind.Ally, c.Spell(402).WardKind);
        }

        [Test] public void ShippedWeaponsAreBooksAndSwordsInThreeTiers()
        {
            var c = Registry.Build();
            Assert.AreEqual(9, c.Weapons.Count);
            foreach (var kind in new[] { WeaponKind.Book, WeaponKind.Sword, WeaponKind.Staff })
            {
                var tiers = c.Weapons.Values.Where(w => w.Kind == kind).OrderBy(w => w.Tier).ToArray();
                CollectionAssert.AreEqual(new[] { 1, 2, 3 }, tiers.Select(w => w.Tier));
                Assert.That(tiers[1].TierMultiplier, Is.GreaterThan(tiers[0].TierMultiplier));
                Assert.That(tiers[2].TierMultiplier, Is.GreaterThan(tiers[1].TierMultiplier));
            }
            foreach (var w in c.Weapons.Values.Where(w => w.Kind == WeaponKind.Sword))
            {
                Assert.AreEqual(SpellFamily.Melee, c.Spell(w.LeftSpell).Family);
                Assert.Greater(c.Spell(w.RightSpell).Lunge, 0f);
            }
            CollectionAssert.AreEqual(new ushort[] { 701, 704, 707 }, c.Player.StartLoadout, "start with book, sword and staff T1 until the shop exists");
            var bolt = c.Spell(c.Weapon(707).LeftSpell);
            Assert.AreEqual(2.5f, bolt.ChargeScaleMax, 1e-5f); Assert.AreEqual(1.2f, bolt.ChargeMax, 1e-5f);
            Assert.AreEqual(1, c.ElementOf(Element.Fire).OnHitStatus, "Fire weapons burn");
            Assert.AreEqual(2, c.ElementOf(Element.Water).OnHitStatus, "Water weapons soak");
        }

        [Test] public void WeaponsAreInTheContentHash()
        {
            var c = Registry.Build();
            uint before = c.ComputeHash();
            var w = c.Weapons.Values.First();   // replace, never mutate: Build() shares the asset's Def objects
            c.Weapons[w.Id] = new WeaponDef { Id = w.Id, Key = w.Key, Kind = w.Kind, Tier = w.Tier, LeftSpell = w.LeftSpell, RightSpell = w.RightSpell, TierMultiplier = w.TierMultiplier + 0.1f };
            Assert.AreNotEqual(before, c.ComputeHash());
        }

        [Test] public void SharedCountersMatchSpecV2()
        {
            var c = Registry.Build();
            CollectionAssert.AreEqual(new ushort[] { 1021, 1022, 1023, 1024 }, c.Counters);
            Assert.AreEqual(BossPolicy.LinUcb, c.Boss.Policy, "the shipped boss learns");
            Assert.AreEqual(0.25f, c.Boss.Alpha, 1e-5f, "tuned from 0.6 in T17 (sim sweeps + real runs, docs/TEST_REPORT.md)");
            Assert.AreEqual(0.5f, c.Boss.W1, 1e-5f); Assert.AreEqual(0.3f, c.Boss.W2, 1e-5f); Assert.AreEqual(0.2f, c.Boss.W3, 1e-5f);
            var quake = c.Attack(1021).Emitters[0];
            Assert.AreEqual(PatternKind.Shove, quake.Pattern);
            Assert.AreEqual(3.5f, quake.Radius, 1e-5f); Assert.AreEqual(15f, quake.Damage); Assert.AreEqual(6f, quake.Push);
            var vortex = c.Attack(1022);
            Assert.AreEqual(1f, vortex.Telegraph, 1e-5f);
            Assert.AreEqual(6f, vortex.Emitters[0].MinRange); Assert.AreEqual(-5f, vortex.Emitters[0].Push);
            Assert.Greater(vortex.Emitters[1].Damage, 0f, "the close strike after the pull");
            Assert.AreEqual(PatternKind.Mirror, c.Attack(1023).Emitters[0].Pattern); Assert.AreEqual(3f, c.Attack(1023).Emitters[0].Duration);
            Assert.AreEqual(PatternKind.Prism, c.Attack(1024).Emitters[0].Pattern); Assert.AreEqual(2.5f, c.Attack(1024).Emitters[0].Duration);
        }

        [Test] public void ValidatorRejectsACounterBelowTheTelegraphFloor()
        {
            var copy = Object.Instantiate(Registry);
            var fast = Object.Instantiate(copy.Counters[0]);
            fast.Def = UnityEngine.JsonUtility.FromJson<BossAttackDef>(UnityEngine.JsonUtility.ToJson(fast.Def));
            fast.Def.Telegraph = 0.5f;
            copy.Counters[0] = fast;
            Assert.IsTrue(ContentValidator.Validate(copy).Any(e => e.Contains("readability floor")));
        }

        [Test] public void ShippedEnemiesCoverTheThreeArchetypes()
        {
            var c = Registry.Build();
            CollectionAssert.AreEquivalent(new[] { Archetype.Melee, Archetype.Ranged, Archetype.Charger }, c.Enemies.Values.Select(e => e.Archetype).Distinct(), "every archetype ships (each biome has its own set)");
            foreach (var e in c.Enemies.Values)
            {
                Assert.Greater(e.Gold, 0, e.Key); Assert.Greater(e.Xp, 0, e.Key);
                Assert.GreaterOrEqual(e.Windup, Registry.Telegraphs.Min, e.Key);   // T99 (SPEC-v4 §5.2): an NPC's floor is t_min, no longer a boss's 0.6 s
            }
        }

        /// SPEC-v3 §5.1 (AC-E4): Highland Air, Forest Earth, Desert Fire, Tundra Water, Volcano Fire; the arena test bed stays Arcane.
        [Test] public void EveryNpcAndBossPhaseHasAnElement()
        {
            var c = Registry.Build();
            var biome = new[] { Element.Air, Element.Earth, Element.Fire, Element.Water, Element.Fire };   // ids 811.., 821.., .. 851..
            int biomeNpcs = 0;
            foreach (var e in c.Enemies.Values)
            {
                Assert.AreNotEqual(Element.None, e.Element, e.Key);
                Assert.Less((int)e.Element, c.Affinity.Size, e.Key);
                int b = (e.Id - 811) / 10;
                if (e.Id >= 811 && e.Id < 860 && e.Id % 10 >= 1 && e.Id % 10 <= 4) { Assert.AreEqual(biome[b], e.Element, e.Key); biomeNpcs++; }
            }
            Assert.AreEqual(20, biomeNpcs);
            Assert.AreEqual(Element.Earth, c.Enemy(c.Enemies.Values.First(e => e.Key == "minion.root_sapling").Id).Element, "the Root Guardian's sapling");
            foreach (var boss in c.Bosses.Values.Append(c.Boss))
                foreach (var ph in boss.Phases) Assert.AreNotEqual(Element.None, ph.Element, boss.Key);
            Element First(string key) => c.Bosses.Values.First(b => b.Key == key).Phases[0].Element;
            Assert.AreEqual(Element.Air, First("boss.storm_monolith"));
            Assert.AreEqual(Element.Earth, First("boss.root_guardian"));
            Assert.AreEqual(Element.Fire, First("boss.sun_sphinx"));
            Assert.AreEqual(Element.Water, First("boss.frost_giant"));
            CollectionAssert.AreEqual(new[] { Element.Earth, Element.Fire, Element.Fire }, c.Bosses.Values.First(b => b.Key == "boss.magma_titan").Phases.Select(p => p.Element));
        }

        /// SPEC-v3 §5.1: Water › Fire › Air › Earth › Water at ×1.5 / ×0.67; opposite and same elements ×1.
        [Test] public void TheAffinityMatrixIsSquareWithOnesOnItsDiagonalAndShipsTheWheel()
        {
            var a = Registry.Build().Affinity;
            Assert.AreEqual(a.Size * a.Size, a.Table.Length, "square");
            Assert.Greater(a.Size, (int)Element.Arcane);
            for (int i = 0; i < a.Size; i++) Assert.AreEqual(1f, a.Table[i * a.Size + i], $"diagonal {(Element)i}");
            var wheel = new[] { Element.Water, Element.Fire, Element.Air, Element.Earth };
            for (int i = 0; i < 4; i++)
            {
                Element x = wheel[i], y = wheel[(i + 1) % 4], across = wheel[(i + 2) % 4];
                Assert.AreEqual(1.5f, a.Of(x, y), $"{x} on {y}");
                Assert.AreEqual(0.67f, a.Of(y, x), $"{y} on {x}");
                Assert.AreEqual(1f, a.Of(x, across), $"{x} on {across}");
            }
            foreach (Element e in System.Enum.GetValues(typeof(Element))) { Assert.AreEqual(1f, a.Of(Element.Arcane, e)); Assert.AreEqual(1f, a.Of(e, Element.Arcane)); }
        }

        [Test] public void ValidatorRejectsAMissingElementOrABrokenMatrix()
        {
            var copy = Object.Instantiate(Registry);
            var bad = Object.Instantiate(copy.Enemies[0]);
            bad.Def = UnityEngine.JsonUtility.FromJson<EnemyDef>(UnityEngine.JsonUtility.ToJson(bad.Def));
            bad.Def.Element = Element.None;
            copy.Enemies[0] = bad;
            var matrix = Object.Instantiate(copy.Affinity);
            matrix.Def = new AffinityDef { Size = 3, Table = new[] { 1f, 1f, 1f, 1f, 2f, 1f, 1f, 1f } };
            copy.Affinity = matrix;
            var errors = ContentValidator.Validate(copy);
            Assert.IsTrue(errors.Any(e => e.Contains(bad.Def.Key) && e.Contains("no element")), string.Join(" | ", errors));
            Assert.IsTrue(errors.Any(e => e.Contains("Affinity") && e.Contains("square")), string.Join(" | ", errors));
            Assert.IsTrue(errors.Any(e => e.Contains("Affinity") && e.Contains("outside")), string.Join(" | ", errors));
            matrix.Def = new AffinityDef { Size = 6, Table = Enumerable.Repeat(1f, 36).ToArray() };
            matrix.Def.Table[7] = 2f;
            Assert.IsTrue(ContentValidator.Validate(copy).Any(e => e.Contains("Affinity") && e.Contains("diagonal")));
            copy.Affinity = null;
            Assert.IsTrue(ContentValidator.Validate(copy).Any(e => e.Contains("Affinity") && e.Contains("missing")));
        }

        [Test] public void TheShippedMatrixIsInTheContentHash()
        {
            var c = Registry.Build();
            uint before = c.ComputeHash();
            c.Affinity = new AffinityDef();
            Assert.AreNotEqual(before, c.ComputeHash());
        }

        [Test] public void EnemiesAreInTheContentHash()
        {
            var c = Registry.Build();
            uint before = c.ComputeHash();
            var e = c.Enemies.Values.First();   // replace, never mutate: Build() shares the asset's Def objects
            var copy = UnityEngine.JsonUtility.FromJson<EnemyDef>(UnityEngine.JsonUtility.ToJson(e));
            copy.Damage += 1;
            c.Enemies[e.Id] = copy;
            Assert.AreNotEqual(before, c.ComputeHash());
        }

        [Test] public void ValidatorRejectsAnUnreadableOrBrokenEnemy()
        {
            var copy = Object.Instantiate(Registry);
            var i = copy.Enemies.FindIndex(e => e.Def.Archetype == Archetype.Ranged);
            var bad = Object.Instantiate(copy.Enemies[i]);
            bad.Def = UnityEngine.JsonUtility.FromJson<EnemyDef>(UnityEngine.JsonUtility.ToJson(bad.Def));
            bad.Def.Windup = 0.3f; bad.Def.KeepMin = 9f; bad.Def.KeepMax = 6f;   // T99: under t_min (0.35 s); 0.5 s was under the old 0.6 s floor
            copy.Enemies[i] = bad;
            var errors = ContentValidator.Validate(copy);
            Assert.IsTrue(errors.Any(e => e.Contains(bad.Def.Key) && e.Contains("readability floor")), string.Join(" | ", errors));
            Assert.IsTrue(errors.Any(e => e.Contains(bad.Def.Key) && e.Contains("KeepMin")), string.Join(" | ", errors));
        }

        [Test] public void ValidatorRejectsASummonOfAnUnknownEnemy()
        {
            var copy = Object.Instantiate(Registry);
            var call = Object.Instantiate(copy.Counters[0]);
            call.Def = new BossAttackDef { Id = 1099, Key = "boss.bad_call", Telegraph = 0.8f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Summon, Count = 2, EnemyIds = new ushort[] { 999 } } } };
            copy.Counters.Add(call);
            Assert.IsTrue(ContentValidator.Validate(copy).Any(e => e.Contains("boss.bad_call") && e.Contains("unknown enemy 999")));
        }

        /// T27b (SPEC-v2 §6.3): at least two extra spells per element, sold as spell sets (one row, the buyer's own version).
        [Test] public void EveryElementHasTwoExtraSpellsInSets()
        {
            var c = Registry.Build();
            Assert.GreaterOrEqual(c.SpellSets.Count, 2);
            foreach (var set in c.SpellSets.Values)
                foreach (var e in new[] { Element.Fire, Element.Water, Element.Earth, Element.Air })
                    Assert.AreEqual(e, c.Spell(set.SpellFor(c, e)).Element, $"{set.Key} has a {e} spell");
        }

        [Test] public void HighlandSpellSetIsBoughtEquippedAndCast([Values(Element.Fire, Element.Water, Element.Earth, Element.Air)] Element element)
        {
            var c = Registry.Build();
            var ch = CharacterState.Fresh(c); ch.Gold = 1000;
            ushort highland = c.Arena.Shop, set = 961;
            Assert.AreEqual(Reject.None, Shop.Buy(c, ch, highland, set, c.Arena.Altar, c.Arena.Altar, false, element));
            ushort spell = c.SpellSets[set].SpellFor(c, element);
            Assert.Contains(spell, ch.Spells);
            Assert.AreEqual(spell, ch.SpellSlots[0], "a bought spell goes into the first empty E/R slot");
            Assert.AreEqual(Reject.AlreadyOwned, Shop.Buy(c, ch, highland, set, c.Arena.Altar, c.Arena.Altar, false, element));

            var sim = new CombatSim(c, new[] { element, element }, 7, 100, null, new[] { ch, CharacterState.Fresh(c) });
            sim.Players[0].Pos = sim.Boss.Pos + new System.Numerics.Vector2(0, -6f);
            Hold(sim, 0, spell, sim.Boss.Pos, 1);
            Run(sim, 3 * SimConstants.TickRate);
            Assert.Less(sim.Boss.Hp, sim.Boss.MaxHp, $"{c.Spell(spell).Key} lands");
        }

        /// T41: the Tundra altar sells its own spell set (AC-S3); each element gets its own version and it lands.
        [Test] public void TundraSpellSetIsBoughtAtItsAltarAndCast([Values(Element.Fire, Element.Water, Element.Earth, Element.Air)] Element element)
        {
            var c = Registry.Build();
            var map = c.Maps.Values.Single(m => m.Key == "map.tundra");
            var ch = CharacterState.Fresh(c); ch.Gold = 1000;
            ushort set = 963;
            Assert.AreEqual(Reject.None, Shop.Buy(c, ch, map.Shop, set, map.Altar, map.Altar, false, element));
            ushort spell = c.SpellSets[set].SpellFor(c, element);
            Assert.Contains(spell, ch.Spells);
            Assert.AreNotEqual(Reject.None, Shop.Buy(c, CharacterState.Fresh(c), c.Arena.Shop, set, c.Arena.Altar, c.Arena.Altar, false, element), "not sold at another altar");

            var sim = new CombatSim(c, new[] { element, element }, 7, 100, null, new[] { ch, CharacterState.Fresh(c) });
            sim.Players[0].Pos = sim.Boss.Pos + new System.Numerics.Vector2(0, -6f);
            Hold(sim, 0, spell, sim.Boss.Pos, 1);
            Run(sim, 3 * SimConstants.TickRate);
            Assert.Less(sim.Boss.Hp, sim.Boss.MaxHp, $"{c.Spell(spell).Key} lands");
        }

        /// T43: the Volcano altar sells two spell sets found nowhere else (AC-S3); each lands for every element.
        [Test] public void VolcanoSpellSetsAreBoughtAtItsAltarAndCast([Values((ushort)964, (ushort)965)] ushort set,
                                                                      [Values(Element.Fire, Element.Water, Element.Earth, Element.Air)] Element element)
        {
            var c = Registry.Build();
            var map = c.Maps.Values.Single(m => m.Key == "map.volcano");
            var ch = CharacterState.Fresh(c); ch.Gold = 1000;
            Assert.AreEqual(Reject.None, Shop.Buy(c, ch, map.Shop, set, map.Altar, map.Altar, false, element));
            ushort spell = c.SpellSets[set].SpellFor(c, element);
            Assert.Contains(spell, ch.Spells);
            var tundra = c.Maps.Values.Single(m => m.Key == "map.tundra");
            Assert.AreNotEqual(Reject.None, Shop.Buy(c, CharacterState.Fresh(c), tundra.Shop, set, tundra.Altar, tundra.Altar, false, element), "not sold at another altar");

            var sim = new CombatSim(c, new[] { element, element }, 7, 100, null, new[] { ch, CharacterState.Fresh(c) });
            sim.Players[0].Pos = sim.Boss.Pos + new System.Numerics.Vector2(0, -6f);
            Hold(sim, 0, spell, sim.Boss.Pos, 1);
            Run(sim, 3 * SimConstants.TickRate);
            Assert.Less(sim.Boss.Hp, sim.Boss.MaxHp, $"{c.Spell(spell).Key} lands");
        }

        [Test] public void EveryTelegraphRespectsReadabilityFloor()
        {
            var c = Registry.Build();
            foreach (var a in c.Attacks.Values) Assert.GreaterOrEqual(a.Telegraph, c.Boss.MinTelegraph, a.Key);
        }

        [Test] public void HashIsDeterministicAndSensitive()
        {
            uint a = Registry.Build().ComputeHash(), b = Registry.Build().ComputeHash();
            Assert.AreEqual(a, b);
            var bolt = Registry.Build().Spell(101);
            var was = bolt.Damage;
            bolt.Damage += 1;
            try { Assert.AreNotEqual(a, Registry.Build().ComputeHash()); }
            finally { bolt.Damage = was; }   // the asset's own def (TheHashCheckLeavesTheAssetsAsItFoundThem)
        }

        /// Build hands out the assets' own defs: a change to one stays for every later test in the run (the golden replays
        /// were recorded with the Fire bolt a point stronger than the game's until T57).
        [Test] public void TheHashCheckLeavesTheAssetsAsItFoundThem()
        {
            uint before = Registry.Build().ComputeHash();
            HashIsDeterministicAndSensitive();
            Assert.AreEqual(before, Registry.Build().ComputeHash());
        }

        [Test] public void BuildDoesNotMutateAssets()
        {
            Registry.Build();
            Assert.AreEqual(0, Registry.Boss.Def.Phases[0].Attacks.Length, "attack ids are filled on a copy");
        }

        [Test] public void ValidatorCatchesDuplicateIdsAndBrokenReferences()
        {
            var copy = Object.Instantiate(Registry);
            var dup = Object.Instantiate(copy.Spells[0]); dup.Def = new SpellDef { Id = copy.Spells[1].Def.Id, Key = "dup", Family = SpellFamily.Projectile };
            copy.Spells.Add(dup);
            copy.RetiredIds.Add(101);
            var errors = ContentValidator.Validate(copy);
            Assert.IsTrue(errors.Any(e => e.Contains("Duplicate id")));
            Assert.IsTrue(errors.Any(e => e.Contains("retired")));
            Assert.IsTrue(errors.Any(e => e.Contains("dup: projectile needs")));
        }

        /// A new spell variant is added purely as data: one SpellAsset plus pointing an element slot at it.
        [Test] public void SpellVariantCanBeAddedWithDataOnly()
        {
            var heavy = AssetDatabase.LoadAssetAtPath<SpellAsset>("Assets/_Project/Tests/Data/fire.ember_bolt_heavy.asset");
            Assert.IsNotNull(heavy);
            var registry = Object.Instantiate(Registry);
            var fire = Object.Instantiate(registry.Elements.First(e => e.Def.Element == Element.Fire));
            fire.Def = new ElementDef { Element = Element.Fire, Key = "fire", PrimarySpell = heavy.Def.Id, SecondarySpell = fire.Def.SecondarySpell };
            registry.Elements[registry.Elements.FindIndex(e => e.Def.Element == Element.Fire)] = fire;
            registry.Spells.Add(heavy);
            Assert.IsEmpty(ContentValidator.Validate(registry));

            var sim = new CombatSim(registry.Build(), Element.Fire, Element.Water, 1, 0);
            sim.Players[0].Pos = new Vector2(0, -3);
            sim.SetInput(0, new InputIntent { Seq = 1, Aim = sim.Boss.Pos });                    // press baseline
            sim.SetInput(0, new InputIntent { Seq = 2, Aim = sim.Boss.Pos, HeldSpell = heavy.Def.Id, CastPresses = 1 });
            sim.Step();
            var p = sim.Projectiles.Single();
            Assert.AreEqual(50f, p.Energy); Assert.AreEqual(0.5f, p.Radius); Assert.AreEqual(100 - 20, (int)sim.Players[0].Mana);
            for (int i = 0; i < 30; i++) sim.Step();
            Assert.That(1800 - sim.Boss.Hp, Is.InRange(40, 43), "40 impact damage (fire resist 1.0) plus burn");
        }
    }
}
