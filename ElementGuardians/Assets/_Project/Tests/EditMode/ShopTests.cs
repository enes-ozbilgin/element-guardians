using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// inventory-shop (SPEC-v2 §3.2, §6.3): what a player owns, what they can put in their hands, and potions.
    public class InventoryTests
    {
        const ushort Book = 701, Sword = 704, Slash = 601, Lunge = 602, Fireball = 111, Torrent = 211;
        const ushort HealthPotion = 901, ManaPotion = 902, PhoenixRune = 903;

        internal static Content Shop()
        {
            var c = Build();
            c.Add(new SpellDef { Id = Slash, Key = "sword.combo", Family = SpellFamily.Melee, Range = 1.8f, ArcDeg = 100, Damage = 10 });
            c.Add(new SpellDef { Id = Lunge, Key = "sword.lunge", Family = SpellFamily.Melee, Range = 1f, ArcDeg = 60, Damage = 12, Lunge = 3f });
            c.Add(new WeaponDef { Id = Book, Key = "book.t1", Kind = WeaponKind.Book });
            c.Add(new WeaponDef { Id = Sword, Key = "sword.t1", Kind = WeaponKind.Sword, LeftSpell = Slash, RightSpell = Lunge });
            c.Add(new SpellDef { Id = Fireball, Key = "fire.fireball", Element = Element.Fire, Family = SpellFamily.Projectile, ManaCost = 10, Cooldown = 2f,
                Speed = 14, Radius = 0.4f, Range = 14, Damage = 30, Energy = 40 });
            c.Add(new SpellDef { Id = Torrent, Key = "water.torrent", Element = Element.Water, Family = SpellFamily.Projectile, ManaCost = 10, Cooldown = 2f,
                Speed = 12, Radius = 0.4f, Range = 14, Damage = 20, Energy = 40 });
            c.Add(new ItemDef { Id = HealthPotion, Key = "item.health_potion", Kind = ItemKind.HealthPotion, Amount = 0.4f, StackLimit = 5 });
            c.Add(new ItemDef { Id = ManaPotion, Key = "item.mana_potion", Kind = ItemKind.ManaPotion, Amount = 0.5f, StackLimit = 5 });
            c.Add(new ItemDef { Id = PhoenixRune, Key = "item.phoenix_rune", Kind = ItemKind.Phoenix, StackLimit = 1 });
            c.Player.StartLoadout = new ushort[] { Book, 0, 0 };
            c.Add(new ShopDef { Id = 951, Key = "shop.common", Common = true, Entries = new[] {
                new ShopEntry { Id = HealthPotion, Price = 20 }, new ShopEntry { Id = ManaPotion, Price = 15 }, new ShopEntry { Id = PhoenixRune, Price = 120 } } });
            c.Add(new ShopDef { Id = 952, Key = "shop.highland", Entries = new[] { new ShopEntry { Id = Sword, Price = 60 }, new ShopEntry { Id = Fireball, Price = 80 } } });
            c.Add(new ShopDef { Id = 953, Key = "shop.forest", Entries = new[] { new ShopEntry { Id = Torrent, Price = 80 }, new ShopEntry { Id = Book, Price = 30 } } });
            return c;
        }

        /// T47 (SPEC-v2 §13.4, Should): talismans, one slot, a passive bonus.
        const ushort Swift = 981, Ember = 985;
        static readonly TalismanDef SwiftDef = new() { Id = Swift, Key = "talisman.swift", Name = "Rüzgâr Tılsımı", Speed = 0.05f };
        static readonly TalismanDef EmberDef = new() { Id = Ember, Key = "talisman.ember", Name = "Kor Tılsımı", MaxHp = 20, Resist = Element.Fire, ResistCut = 0.15f };

        [Test] public void ATalismanTakesTheOneSlotAndAnotherReplacesIt()
        {
            var c = Shop(); c.Add(SwiftDef); c.Add(EmberDef);
            c.Shop(952).Entries = c.Shop(952).Entries.Concat(new[] { new ShopEntry { Id = Swift, Price = 100 }, new ShopEntry { Id = Ember, Price = 120 } }).ToArray();
            var ch = CharacterState.Fresh(c); ch.Gold = 500;
            Reject Buy(ushort id) => EG.Core.Shop.Buy(c, ch, 952, id, Vector2.Zero, Vector2.Zero, false, Element.Fire);
            Assert.AreEqual(Reject.None, Buy(Swift));
            Assert.AreEqual(Swift, ch.Talisman); Assert.AreEqual(400, ch.Gold);
            Assert.AreEqual(Reject.AlreadyOwned, Buy(Swift)); Assert.AreEqual(400, ch.Gold, "nothing paid");
            Assert.AreEqual(Reject.None, Buy(Ember));
            Assert.AreEqual(Ember, ch.Talisman, "the new one replaces the old");
        }

        [Test] public void AWornTalismansBonusReachesTheSim()
        {
            var c = BossLavaTests.Magma(); c.Add(SwiftDef); c.Add(EmberDef);
            var bare = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100);
            var chars = new[] { new CharacterState { Talisman = Swift }, new CharacterState { Talisman = Ember } };
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100, null, chars);
            Assert.AreEqual(bare.Players[0].Stats.Speed * 1.05f, sim.Players[0].Stats.Speed, 1e-4f, "+5 % speed");
            Assert.AreEqual(bare.Players[1].MaxHp + 20, sim.Players[1].MaxHp, "+20 HP");
            // Phase 3's lava burns (Fire) both standing at the rim: the Ember wearer takes 15 % less.
            sim.Boss.Hp = (int)(sim.Boss.MaxHp * 0.66f) - 1; BossLavaTests.Quiet(sim, 1.2f);
            sim.Boss.Hp = (int)(sim.Boss.MaxHp * 0.33f) - 1; BossLavaTests.Quiet(sim, 1.2f);
            foreach (var p in sim.Players) { p.Pos = new Vector2(0f, -10.5f); p.Hp = p.MaxHp; }
            BossLavaTests.Quiet(sim, 4f);
            int lost0 = sim.Players[0].MaxHp - sim.Players[0].Hp, lost1 = sim.Players[1].MaxHp - sim.Players[1].Hp;
            Assert.Greater(lost0, 0);
            Assert.AreEqual(lost0 * 0.85f, lost1, 1.01f, "15 % off the fire");
        }

        [Test] public void EveryBiomeAltarSellsOneTalismanOfItsOwn()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var seen = new System.Collections.Generic.HashSet<ushort>();
            foreach (var biome in LevelMapTests.Biomes)
            {
                var own = c.Shop(LevelMapTests.Map(biome).Shop).Entries.Where(e => c.Talisman(e.Id) != null).ToList();
                Assert.AreEqual(1, own.Count, biome);
                Assert.IsTrue(seen.Add(own[0].Id), $"{biome}: a talisman of its own");
            }
        }

        /// SPEC-v2 §13.4: every market sells the weapon tiers opened so far; T54 (AC-K1): Sword T2, which the shop-ui scenario
        /// buys through the window, is in the common stock (T47 gave its Highland place to the talisman, AC-S3: 2-3 of a
        /// biome's own), so the arena test bed's market sells it too.
        [Test] public void EveryWeaponAboveTheFirstTierIsSoldInSomeMarket()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var sold = c.Shops.Values.SelectMany(shop => shop.Entries).Select(e => e.Id).ToHashSet();
            foreach (var w in c.Weapons.Values.Where(w => w.Tier > 1)) Assert.IsTrue(sold.Contains(w.Id), $"{w.Key} is sold nowhere");
            CollectionAssert.Contains(EG.Core.Shop.Stock(c, c.Arena.Shop).Select(e => e.Id).ToList(), (ushort)705, "the arena's market: Sword T2");
        }

        [Test] public void FreshCharacterOwnsTheStartLoadout()
        {
            var ch = CharacterState.Fresh(Shop());
            CollectionAssert.AreEqual(new ushort[] { Book, 0, 0 }, ch.Loadout);
            CollectionAssert.AreEqual(new[] { Book }, ch.Weapons);
        }

        [Test] public void OnlyOwnedWeaponsGoIntoTheLoadout()
        {
            var c = Shop(); var ch = CharacterState.Fresh(c);
            Assert.AreEqual(Reject.NotOwned, ch.EquipWeapon(c, 1, Sword));
            ch.Weapons.Add(Sword);
            Assert.AreEqual(Reject.BadSlot, ch.EquipWeapon(c, 3, Sword));
            Assert.AreEqual(Reject.None, ch.EquipWeapon(c, 1, Sword));
            Assert.AreEqual(Sword, ch.Loadout[1]);
            Assert.AreEqual(Reject.None, ch.EquipWeapon(c, 1, 0), "emptying a slot is fine");
        }

        [Test] public void OnlyOwnedSpellsOfYourElementGoIntoTheSpellSlots()
        {
            var c = Shop(); var ch = CharacterState.Fresh(c);
            Assert.AreEqual(Reject.NotOwned, ch.EquipSpell(c, Element.Fire, 0, Fireball));
            ch.Spells.Add(Fireball); ch.Spells.Add(Torrent);
            Assert.AreEqual(Reject.WrongElement, ch.EquipSpell(c, Element.Fire, 0, Torrent));
            Assert.AreEqual(Reject.BadSlot, ch.EquipSpell(c, Element.Fire, 2, Fireball));
            Assert.AreEqual(Reject.None, ch.EquipSpell(c, Element.Fire, 1, Fireball));
            Assert.AreEqual(Fireball, ch.SpellSlots[1]);
        }

        [Test] public void PotionHealsWaterTooAndRunsOut()   // AC-R1 (potion part)
        {
            var c = Shop();
            var chars = new[] { CharacterState.Fresh(c), CharacterState.Fresh(c) };
            chars[1].HealthPotions = 1;
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, null, chars);
            var water = sim.Players[1];
            water.Hp = 20;
            Assert.AreEqual(Reject.None, sim.UseItem(1, ItemKind.HealthPotion));
            Assert.AreEqual(20 + (int)System.MathF.Round(water.MaxHp * 0.4f), water.Hp, "potions ignore Water's no-self-heal rule");
            Assert.AreEqual(0, chars[1].HealthPotions);
            Assert.AreEqual(Reject.NoItem, sim.UseItem(1, ItemKind.HealthPotion));
            Assert.AreEqual(Reject.NoItem, sim.UseItem(1, ItemKind.Phoenix), "the rune is passive");
        }

        [Test] public void ManaPotionRestoresHalfTheBar()
        {
            var c = Shop();
            var chars = new[] { CharacterState.Fresh(c), CharacterState.Fresh(c) };
            chars[0].ManaPotions = 2;
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100, null, chars);
            sim.Players[0].Mana = 10;
            Assert.AreEqual(Reject.None, sim.UseItem(0, ItemKind.ManaPotion));
            Assert.AreEqual(60f, sim.Players[0].Mana, 1e-4f);
            Assert.AreEqual(1, chars[0].ManaPotions);
            sim.Players[0].Hp = 0; sim.Step();
            Assert.AreEqual(Reject.Dead, sim.UseItem(0, ItemKind.ManaPotion));
        }

        [Test] public void SpellSlotCastsWithItsOwnCooldown()
        {
            var c = Shop();
            var ch = CharacterState.Fresh(c); ch.Spells.Add(Fireball); ch.EquipSpell(c, Element.Fire, 0, Fireball);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100, null, new[] { ch, CharacterState.Fresh(c) });
            sim.Players[0].Pos = new Vector2(0, -4);
            Hold(sim, 0, Fireball, sim.Boss.Pos, 1);
            Run(sim, 2);
            Assert.IsTrue(sim.Events.Any(e => e.Type == EvType.Cast && e.Def == Fireball) || sim.Projectiles.Any(p => p.Def == Fireball), "E slot spell cast");
            Run(sim, 20);
            Assert.Less(sim.Boss.Hp, sim.Boss.MaxHp);
        }

        [Test] public void EquippingInBattleReachesTheSim()
        {
            var c = Shop();
            var ch = CharacterState.Fresh(c); ch.Weapons.Add(Sword);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100, null, new[] { ch, CharacterState.Fresh(c) });
            Assert.AreEqual(Reject.None, ch.EquipWeapon(c, 1, Sword));
            sim.RefreshLoadout(0);
            Assert.AreEqual(Sword, sim.Players[0].Loadout[1]);
            ch.Spells.Add(Fireball); ch.EquipSpell(c, Element.Fire, 1, Fireball);
            sim.RefreshLoadout(0);
            Assert.AreEqual(Fireball, sim.Players[0].Spells[3]);
        }
    }

    /// The Market Altar (SPEC-v2 §6.3, AC-S1, AC-S3): every purchase is checked on the server.
    public class ShopTests
    {
        const ushort Sword = 704, Fireball = 111, Torrent = 211, HealthPotion = 901, PhoenixRune = 903, Highland = 952;
        static readonly Vector2 Altar = new(0, -9);

        static (Content c, CharacterState ch) Ready(int gold = 500)
        {
            var c = InventoryTests.Shop();
            var ch = CharacterState.Fresh(c); ch.Gold = gold;
            return (c, ch);
        }

        static Reject Buy(Content c, CharacterState ch, ushort id, Vector2? at = null, bool enemyNear = false, Element e = Element.Fire) =>
            Shop.Buy(c, ch, Highland, id, at ?? Altar + new Vector2(1, 0), Altar, enemyNear, e);

        [Test] public void BuyingSpendsGoldAndGivesTheThing()
        {
            var (c, ch) = Ready(200);
            Assert.AreEqual(Reject.None, Buy(c, ch, HealthPotion));
            Assert.AreEqual(180, ch.Gold); Assert.AreEqual(1, ch.HealthPotions);
            Assert.AreEqual(Reject.None, Buy(c, ch, Sword));
            Assert.Contains(Sword, ch.Weapons); Assert.AreEqual(120, ch.Gold);
            Assert.AreEqual(Reject.None, Buy(c, ch, Fireball));
            Assert.Contains(Fireball, ch.Spells); Assert.AreEqual(40, ch.Gold);
        }

        [Test] public void EveryRejectReasonHolds()   // AC-S1
        {
            var (c, ch) = Ready(50);
            Assert.AreEqual(Reject.TooFar, Buy(c, ch, HealthPotion, Altar + new Vector2(3.5f, 0)));
            Assert.AreEqual(Reject.EnemiesNear, Buy(c, ch, HealthPotion, enemyNear: true));
            Assert.AreEqual(Reject.NoGold, Buy(c, ch, PhoenixRune));
            ch.Gold = 10_000; ch.HealthPotions = 5;
            Assert.AreEqual(Reject.StackFull, Buy(c, ch, HealthPotion));
            ch.Phoenix = 1;
            Assert.AreEqual(Reject.StackFull, Buy(c, ch, PhoenixRune));
            ch.Weapons.Add(Sword);
            Assert.AreEqual(Reject.AlreadyOwned, Buy(c, ch, Sword));
            Assert.AreEqual(Reject.WrongElement, Buy(c, ch, Fireball, e: Element.Water), "spells of another element are not sold to you");
            Assert.AreEqual(10_000, ch.Gold, "nothing was paid for a refused purchase");
        }

        [Test] public void AnotherBiomesItemIsNotForSale()   // AC-S3
        {
            var (c, ch) = Ready();
            Assert.AreEqual(Reject.NotForSale, Buy(c, ch, Torrent, e: Element.Water));
            Assert.AreEqual(Reject.NotForSale, Buy(c, ch, 9999));
            CollectionAssert.AreEquivalent(new ushort[] { HealthPotion, 902, PhoenixRune, Sword, Fireball }, Shop.Stock(c, Highland).Select(x => x.Id));
        }

        [Test] public void BuyingInBattleUsesThePlayersPlaceAndTheEnemies()
        {
            var c = InventoryTests.Shop();
            c.Arena.Altar = Altar; c.Arena.Shop = Highland;
            var chars = new[] { CharacterState.Fresh(c), CharacterState.Fresh(c) };
            chars[0].Gold = 100;
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100, null, chars);
            sim.Players[0].Pos = Altar + new Vector2(0, 1);
            Assert.AreEqual(Reject.None, sim.Buy(0, HealthPotion));
            sim.SpawnEnemy(Altar + new Vector2(4, 0), 30, 0.5f);
            Assert.AreEqual(Reject.EnemiesNear, sim.Buy(0, HealthPotion));
            Assert.AreEqual(1, chars[0].HealthPotions);
        }

        // ---------- T49 (AC-K4): a higher tier takes the slot of the lower one of its kind ----------

        const ushort Book = 701, Sword2 = 705, Staff = 707;

        /// The test altar also sells a T2 sword and a staff.
        static (Content c, CharacterState ch) Tiers()
        {
            var (c, ch) = Ready(1000);
            c.Add(new WeaponDef { Id = Sword2, Key = "sword.t2", Kind = WeaponKind.Sword, Tier = 2, LeftSpell = 601, RightSpell = 602 });
            c.Add(new WeaponDef { Id = Staff, Key = "staff.t1", Kind = WeaponKind.Staff });
            c.Shop(Highland).Entries = c.Shop(Highland).Entries.Concat(new[] { new ShopEntry { Id = Sword2, Price = 150 }, new ShopEntry { Id = Staff, Price = 60 } }).ToArray();
            return (c, ch);
        }

        [Test] public void AHigherSwordTakesTheSlotOfTheLowerOne()
        {
            var (c, ch) = Tiers();
            ch.Weapons.AddRange(new[] { Sword, Staff });
            ch.Loadout[1] = Sword; ch.Loadout[2] = Staff;
            Assert.AreEqual(Reject.None, Buy(c, ch, Sword2));
            CollectionAssert.AreEqual(new[] { Book, Sword2, Staff }, ch.Loadout, "the T1 sword's slot, the others as they were");
            CollectionAssert.IsSubsetOf(new[] { Sword, Sword2 }, ch.Weapons, "the T1 sword is still owned");
        }

        [Test] public void AWeaponWhoseKindIsNotInHandIsOnlyOwned()
        {
            var (c, ch) = Tiers();
            ch.Weapons.Add(Sword);   // owned, not in a slot
            Assert.AreEqual(Reject.None, Buy(c, ch, Sword2));
            CollectionAssert.AreEqual(new[] { Book, (ushort)0, (ushort)0 }, ch.Loadout);
            Assert.Contains(Sword2, ch.Weapons);
            Assert.AreEqual(Reject.None, Buy(c, ch, Staff));
            CollectionAssert.AreEqual(new[] { Book, (ushort)0, (ushort)0 }, ch.Loadout, "a new kind waits in the inventory");
        }

        [Test] public void ALowerTierLeavesAHigherOneInItsSlot()
        {
            var (c, ch) = Tiers();
            ch.Weapons.Add(Sword2); ch.Loadout[1] = Sword2;
            Assert.AreEqual(Reject.None, Buy(c, ch, Sword));
            CollectionAssert.AreEqual(new[] { Book, Sword2, (ushort)0 }, ch.Loadout);
        }

        [Test] public void TheSwordInHandIsTheNewOneAtOnce()
        {
            var (c, _) = Tiers();
            c.Arena.Altar = Altar; c.Arena.Shop = Highland;
            var chars = new[] { CharacterState.Fresh(c), CharacterState.Fresh(c) };
            chars[0].Gold = 500; chars[0].Weapons.Add(Sword); chars[0].Loadout[1] = Sword;
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100, null, chars);
            sim.Players[0].Pos = Altar + new Vector2(0, 1);
            sim.Equip(0, Sword); sim.Players[0].ActiveSlot = 1;   // the T1 sword in hand
            Assert.AreEqual(Reject.None, sim.Buy(0, Sword2));
            Assert.AreEqual(Sword2, sim.Players[0].Loadout[1]);
            Assert.AreEqual(Sword2, sim.Players[0].Weapon.Id, "the sim hands over the new sword");
        }
    }

    /// T27: what the market panel can tell before the server answers, and how it words every answer.
    public class ShopViewTests
    {
        [Test] public void RowsGreyOutWhatTheClientCanAlreadySee()
        {
            var c = InventoryTests.Shop();
            var view = new EG.Net.CharacterView { Gold = 25, HealthPotions = 5, Weapon1 = 704 };
            Assert.AreEqual(Reject.StackFull, EG.Client.ShopHints.Hint(c, view, Element.Fire, new ShopEntry { Id = 901, Price = 20 }));
            Assert.AreEqual(Reject.NoGold, EG.Client.ShopHints.Hint(c, view, Element.Fire, new ShopEntry { Id = 903, Price = 120 }));
            Assert.AreEqual(Reject.AlreadyOwned, EG.Client.ShopHints.Hint(c, view, Element.Fire, new ShopEntry { Id = 704, Price = 10 }), "a weapon in a slot is owned");
            Assert.AreEqual(Reject.WrongElement, EG.Client.ShopHints.Hint(c, view, Element.Fire, new ShopEntry { Id = 211, Price = 10 }));
            Assert.AreEqual(Reject.None, EG.Client.ShopHints.Hint(c, view, Element.Fire, new ShopEntry { Id = 902, Price = 15 }));
        }

        [Test] public void EveryPurchaseAnswerHasWords()
        {
            foreach (var r in new[] { Reject.None, Reject.NotForSale, Reject.TooFar, Reject.EnemiesNear, Reject.NoGold, Reject.StackFull,
                                      Reject.AlreadyOwned, Reject.WrongElement, Reject.Dead, Reject.WrongState })
                Assert.IsFalse(string.IsNullOrEmpty(EG.Client.ShopHints.Message(r)), r.ToString());
            Assert.AreEqual(EG.Client.ShopHints.Kind.Weapon, EG.Client.ShopHints.Category(InventoryTests.Shop(), 704));
        }
    }
}

namespace EG.Tests
{
    using System.Collections.Generic;
    using System.Linq;
    using EG.Client;
    using EG.Client.Ui;
    using EG.Core;
    using EG.Net;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    /// T52 (AC-K7): everything a market sells, as its window shows it: its icon, its name and its description in both
    /// languages, and its effect worked out from the data. A spell set shows as the buyer's element's spell.
    public class ShopTextTests
    {
        [TearDown] public void Turkish() => Strings.Current = Strings.Lang.Tr;

        [Test] public void EverythingForSaleHasAnIconANameADescriptionAndAnEffect()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var art = Resources.Load<UiArt>(UiArt.Resource);
            int seen = 0;
            foreach (var shop in c.Shops.Values)
                foreach (var entry in shop.Entries)
                    foreach (var element in new[] { Element.Fire, Element.Water, Element.Earth, Element.Air })
                    {
                        ushort id = ShopScreen.Shown(c, entry.Id, element);
                        Assert.IsNotNull(art.Icon(ShopScreen.Icon(c, id)), $"{entry.Id} ({element}): icon {ShopScreen.Icon(c, id)}");
                        foreach (var lang in new[] { Strings.Lang.Tr, Strings.Lang.En })
                        {
                            Strings.Current = lang;
                            string name = ShopScreen.Name(c, id), description = ShopScreen.Description(c, id), effect = ShopScreen.Effect(c, id);
                            Assert.IsFalse(string.IsNullOrWhiteSpace(name) || name.Contains('.'), $"{lang} {id}: name [{name}]");
                            Assert.IsFalse(string.IsNullOrWhiteSpace(description) || description.StartsWith("desc."), $"{lang} {id}: description [{description}]");
                            Assert.IsFalse(string.IsNullOrWhiteSpace(effect) || effect.Contains("fx."), $"{lang} {id}: effect [{effect}]");
                        }
                        seen++;
                    }
            Assert.Greater(seen, 60, "every shop, every element");
        }
    }

    /// T52 (AC-K2, SPEC-v3 §8.2): the market's window. Only E opens it, at the counter with no enemy near; E, Esc, leaving
    /// the 3 m, falling or the battle's end close it. E goes to the market first, then a chest, then the spell on the key.
    /// Its tabs sort the stock; a row says what it is and why it cannot be bought; the focused one is compared with what
    /// the player holds; a click buys it, and only what can be bought goes to the server.
    public class ShopScreenTests
    {
        const ushort Highland = 952, BookT1 = 701, BookT2 = 702, SwordT2 = 705, Health = 901, Mana = 902, Phoenix = 903, Set = 961, Wind = 981;
        Transform _root;
        System.Action<UiKit.Cue> _sound;
        Content _c;
        readonly List<ushort> _bought = new();

        [SetUp] public void SetUp()
        {
            _sound = UiKit.Sound;
            UiKit.Sound = _ => { };
            _c = EG.Data.ContentRegistry.Load().Build();
            _root = UiKit.Root(null, "Shop", 0);
            _bought.Clear();
        }

        [TearDown] public void TearDown()
        {
            UiKit.Sound = _sound;
            Object.DestroyImmediate(_root.gameObject);
        }

        ShopScreen Screen() => new(_root, _c, id => _bought.Add(id));

        static CharacterView Me(int gold) => new() { Gold = gold, Weapon0 = BookT1, Weapon1 = 704, Weapon2 = 707, HealthPotions = 1 };

        static string Part(ShopScreen s, ushort id, string part) => s.Rows.Single(r => r.Id == id).Button.transform.Find(part).GetComponent<TMP_Text>().text;

        [Test] public void ApproachingAloneDoesNotOpenItEOpensItAndLeavingClosesIt()
        {
            Assert.IsFalse(ShopScreen.NextOpen(open: false, interact: false, inReach: true, enemiesNear: false, canShop: true), "standing at the counter");
            Assert.IsTrue(ShopScreen.NextOpen(false, true, true, false, true), "E at the counter");
            Assert.IsFalse(ShopScreen.NextOpen(false, true, true, true, true), "not with an enemy near");
            Assert.IsFalse(ShopScreen.NextOpen(false, true, false, false, true), "not out of reach");
            Assert.IsTrue(ShopScreen.NextOpen(true, false, true, false, true), "it stays open");
            Assert.IsFalse(ShopScreen.NextOpen(true, true, true, false, true), "E closes it");
            Assert.IsFalse(ShopScreen.NextOpen(true, false, false, false, true), "leaving the 3 m closes it");
            Assert.IsFalse(ShopScreen.NextOpen(true, false, true, false, false), "falling or the battle's end closes it");
        }

        [Test] public void TheEKeyGoesToTheMarketThenTheChestThenTheSpell()
        {
            Assert.AreEqual(LocalInput.Use.Market, LocalInput.Interact(market: true, chest: true));
            Assert.AreEqual(LocalInput.Use.Chest, LocalInput.Interact(market: false, chest: true));
            Assert.AreEqual(LocalInput.Use.Spell, LocalInput.Interact(market: false, chest: false));
        }

        [Test] public void TheStockGoesIntoItsTabsAndEveryRowSaysWhatItIs()
        {
            var s = Screen();
            s.Open(Highland, Me(130), Element.Fire);
            Assert.IsTrue(s.IsOpen);
            var tabs = s.Rows.ToLookup(r => r.Tab, r => r.Id);
            CollectionAssert.AreEquivalent(new[] { BookT2, SwordT2 }, tabs[ShopScreen.Tab.Weapons]);
            CollectionAssert.AreEquivalent(new[] { Set }, tabs[ShopScreen.Tab.Spells]);
            CollectionAssert.AreEquivalent(new[] { Health, Mana }, tabs[ShopScreen.Tab.Potions]);
            CollectionAssert.AreEquivalent(new[] { Phoenix, Wind }, tabs[ShopScreen.Tab.Special]);
            StringAssert.Contains(Strings.Name("fire.fireball"), Part(s, Set, "Name"), "a spell set shows the buyer's own spell");
            StringAssert.Contains("110", Part(s, BookT2, "Price"));
            Assert.AreEqual(Strings.T("shop.status.buyable"), Part(s, BookT2, "Status"));
            s.Show(Me(100), Element.Fire);
            Assert.AreEqual(Strings.T("shop.status.no_gold"), Part(s, BookT2, "Status"));
            s.Show(new CharacterView { Gold = 500, Weapon0 = BookT2, Talisman = Wind }, Element.Fire);
            Assert.AreEqual(Strings.T("shop.status.equipped"), Part(s, BookT2, "Status"));
            Assert.AreEqual(Strings.T("shop.status.equipped"), Part(s, Wind, "Status"));
        }

        [Test] public void ARowBuysWhatItSellsAndOnlyWhatCanBeBought()
        {
            var s = Screen();
            s.Open(Highland, Me(130), Element.Fire);
            s.Rows.Single(r => r.Id == BookT2).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { BookT2 }, _bought, "the stock's own id goes to the server");
            s.Show(Me(10), Element.Fire);
            s.Rows.Single(r => r.Id == Phoenix).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { BookT2 }, _bought, "too dear: nothing is sent");
            StringAssert.Contains(ShopHints.Message(Reject.NoGold), s.Message.text, "and the window says why");
            s.Answer(Reject.None);
            Assert.AreEqual(ShopHints.Message(Reject.None), s.Message.text, "the server's answer");
        }

        [Test] public void TheSelectedItemIsComparedWithWhatYouHold()
        {
            var s = Screen();
            s.Open(Highland, Me(130), Element.Fire);
            s.Select(BookT2);
            StringAssert.Contains(Strings.Name("book.t1"), s.Compare.text, "the book in hand");
            StringAssert.Contains(ShopScreen.Effect(_c, BookT1), s.Compare.text);
            StringAssert.Contains(ShopScreen.Effect(_c, BookT2), s.Detail.text);
            s.Select(Wind);
            StringAssert.Contains(Strings.T("shop.compare.no_talisman"), s.Compare.text);
        }

        [Test] public void ATabShowsItsOwnFirstRowInDetail()
        {
            var s = Screen();
            s.Open(Highland, Me(130), Element.Fire);
            ushort firstWeapon = s.Rows.First(r => r.Tab == ShopScreen.Tab.Weapons).Id;
            Assert.AreEqual(ShopScreen.Effect(_c, firstWeapon), s.Detail.text, "it opens on the weapons");
            Assert.AreEqual(Strings.Upper(ShopScreen.Name(_c, firstWeapon)), s.Scope.GetComponentsInChildren<TMP_Text>().Select(t => t.text)
                .First(t => t == Strings.Upper(ShopScreen.Name(_c, firstWeapon))), "and names its first row");
            s.ShowTab(ShopScreen.Tab.Special);
            Assert.AreEqual(ShopScreen.Effect(_c, Phoenix), s.Detail.text, "the special tab: the phoenix rune first");
            s.ShowTab(ShopScreen.Tab.Weapons);
            Assert.AreEqual(ShopScreen.Effect(_c, firstWeapon), s.Detail.text);
        }

        /// T110 (SPEC-v4 §9.1, §9.2): every icon sits in a carved slot; a weapon's tier is the slot's rim (bronze, silver,
        /// gold), nothing else has one: in the rows and beside the list.
        [Test] public void AWeaponsTierIsTheRimOfItsIcon()
        {
            CollectionAssert.AllItemsAreUnique(new[] { 1, 2, 3 }.Select(UiKit.TierColor).ToList(), "three tiers, three rims");
            var s = Screen();
            s.Open(Highland, Me(130), Element.Fire);
            foreach (var row in s.Rows) Rim(row.Button.transform.Find("Item"), _c.Weapon(row.Id)?.Tier ?? 0, $"row {row.Id}");
            var detail = s.Scope.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Detail").GetComponentsInChildren<Transform>(true).Single(t => t.name == "Item");
            Canvas.ForceUpdateCanvases();   // laid out as on screen
            var box = ((RectTransform)detail).rect;
            Assert.AreEqual(box.width, box.height, 1f, "the slot beside the list keeps its square (T110's image: stretched tall)");
            s.Select(BookT2);
            Rim(detail, 2, "the detail of a second tier book");
            s.Select(Health);
            Rim(detail, 0, "the detail of a potion");
        }

        internal static void Rim(Transform item, int tier, string what)
        {
            Assert.IsNotNull(item, what + ": an icon in a slot");
            Assert.AreEqual(UiKit.Art.Part("slot"), item.Find("Frame").GetComponent<Image>().sprite, what + ": the carved slot");
            var rim = item.Find("Rim").GetComponent<Image>();
            Assert.AreEqual(UiKit.Art.Part("rim"), rim.sprite, what + ": the rim's art");
            Assert.AreEqual(tier > 0, rim.gameObject.activeSelf, what + ": a rim on a weapon only");
            if (tier > 0) Assert.AreEqual(UiKit.TierColor(tier), rim.color, what + ": the tier's colour");
        }

        [Test] public void ItIsTitledLikeTheLogo()
        {
            var s = Screen();
            s.Open(Highland, Me(130), Element.Fire);
            CollectionAssert.AreEqual(new[] { Strings.Upper(Strings.T("shop.title")) },
                s.Scope.GetComponentsInChildren<TMP_Text>().Where(t => t.fontSharedMaterial == UiKit.Art.Logo).Select(t => t.text).ToList());
        }

        [Test] public void EscClosesIt()
        {
            var s = Screen();
            s.Open(Highland, Me(130), Element.Fire);
            Assert.AreEqual(ShopScreen.Tab.Weapons, s.Rows.OrderBy(r => r.Tab).First().Tab, "it opens on the first tab that sells something");
            s.Rows.Single(r => r.Id == BookT2).Button.GetComponent<Widget>().OnCancel(new BaseEventData(null));
            Assert.IsFalse(s.IsOpen);
        }
    }
}

namespace EG.Tests
{
    using System.Collections.Generic;
    using System.Linq;
    using EG.Client;
    using EG.Client.Ui;
    using EG.Core;
    using EG.Net;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;

    /// T53: the server sends what a player owns (weapons, then spells) for the inventory screen, and only when it changes:
    /// an array SyncVar goes out again on every assignment.
    public class OwnedListTests
    {
        [Test] public void TheOwnedListIsAssignedOnlyWhenItChanges()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var ch = CharacterState.Fresh(c);
            ushort[] sent = System.Array.Empty<ushort>();
            int assigned = 0;
            void Ticks(int n)
            {
                for (int tick = 0; tick < n; tick++)
                    if (PlayerAvatar.OwnedUpdate(sent, ch) is { } next) { sent = next; assigned++; }
            }
            Ticks(100);
            Assert.AreEqual(1, assigned, "100 ticks: one assignment");
            CollectionAssert.AreEqual(ch.Weapons, sent);
            ch.Weapons.Add(705); ch.Spells.Add(121);
            Ticks(100);
            Assert.AreEqual(2, assigned, "a purchase: one more");
            CollectionAssert.AreEqual(ch.Weapons.Concat(ch.Spells), sent, "weapons, then spells");
        }
    }

    /// T53 (SPEC-v3 §8.3, AC-K7): the inventory. I opens and closes it anywhere in a level, Esc closes it too, and so does
    /// leaving the level. On the left what the character has on: the weapon slots, E and R, the talisman, potions, the
    /// Phoenix Rune, gold. On the right, in two tabs, the weapons it owns and the spells of its element, each with a button
    /// for every slot it can go in (the one it is in lit). A button sends the equip intent; an item already in another
    /// slot changes places with the one it replaces, so nothing is held twice.
    public class InventoryScreenTests
    {
        const ushort BookT1 = 701, BookT2 = 702, SwordT1 = 704, StaffT1 = 707, Fireball = 121, TidalWave = 221, Wind = 981;
        static readonly ushort[] Owned = { BookT1, SwordT1, StaffT1, BookT2, Fireball, TidalWave };
        Transform _root;
        System.Action<UiKit.Cue> _sound;
        Content _c;
        readonly List<(int slot, ushort id)> _weapons = new(), _spells = new();

        [SetUp] public void SetUp()
        {
            _sound = UiKit.Sound;
            UiKit.Sound = _ => { };
            _c = EG.Data.ContentRegistry.Load().Build();
            _root = UiKit.Root(null, "Inventory", 0);
            _weapons.Clear(); _spells.Clear();
        }

        [TearDown] public void TearDown()
        {
            UiKit.Sound = _sound;
            Strings.Current = Strings.Lang.Tr;
            Object.DestroyImmediate(_root.gameObject);
        }

        InventoryScreen Opened()
        {
            var s = new InventoryScreen(_root, _c, (slot, id) => _weapons.Add((slot, id)), (slot, id) => _spells.Add((slot, id)));
            s.Open(Me(), Owned, Element.Fire, new GameSettings().Controls);
            return s;
        }

        static CharacterView Me() => new()
        {
            Gold = 55, Weapon0 = BookT1, Weapon1 = SwordT1, Weapon2 = StaffT1, SpellE = Fireball, Talisman = Wind,
            HealthPotions = 2, ManaPotions = 1, Phoenix = 1,
        };

        static InventoryScreen.Row Row(InventoryScreen s, ushort id) => s.Rows.Single(r => r.Id == id);

        /// AC-K7: every weapon, every spell a market sells (a set's for every element), every talisman and item.
        [Test] public void EverythingYouCanOwnHasAnIconANameAndADescription()
        {
            var art = Resources.Load<UiArt>(UiArt.Resource);
            var all = _c.Weapons.Keys.Concat(_c.SpellSets.Values.SelectMany(set => set.Spells))
                .Concat(_c.Shops.Values.SelectMany(shop => shop.Entries).Select(e => e.Id).Where(id => _c.Spell(id) != null))
                .Concat(_c.Talismans.Keys).Concat(_c.Items.Keys).Distinct().ToList();
            Assert.Greater(all.Count, 35);
            foreach (var id in all)
            {
                Assert.IsNotNull(art.Icon(ShopScreen.Icon(_c, id)), $"{id}: icon {ShopScreen.Icon(_c, id)}");
                foreach (var lang in new[] { Strings.Lang.Tr, Strings.Lang.En })
                {
                    Strings.Current = lang;
                    string name = ShopScreen.Name(_c, id), description = ShopScreen.Description(_c, id);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(name) || name.Contains('.'), $"{lang} {id}: name [{name}]");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(description) || description.StartsWith("desc."), $"{lang} {id}: description [{description}]");
                }
            }
        }

        [Test] public void IOpensAndClosesItAnywhereInALevel()
        {
            Assert.AreEqual(UnityEngine.InputSystem.Key.I, new GameSettings().Controls[Controls.Act.Inventory], "the key");
            Assert.IsTrue(InventoryScreen.NextOpen(open: false, toggle: true, inLevel: true), "I opens it");
            Assert.IsFalse(InventoryScreen.NextOpen(false, false, true));
            Assert.IsTrue(InventoryScreen.NextOpen(true, false, true), "it stays open");
            Assert.IsFalse(InventoryScreen.NextOpen(true, true, true), "I again closes it");
            Assert.IsFalse(InventoryScreen.NextOpen(true, false, false), "leaving the level closes it");
            Assert.IsFalse(InventoryScreen.NextOpen(false, true, false), "not outside a level");
        }

        [Test] public void TheSlotsShowWhatIsOnAndTheTabsWhatIsOwned()
        {
            var s = Opened();
            Assert.IsTrue(s.IsOpen);
            var worn = s.Worn.GetComponentsInChildren<TMP_Text>().Select(t => t.text).ToList();
            foreach (var key in new[] { "book.t1", "sword.t1", "staff.t1", "fire.fireball" }) CollectionAssert.Contains(worn, Strings.Name(key));
            CollectionAssert.Contains(worn, Strings.T("shop.compare.empty"), "nothing on R");
            CollectionAssert.Contains(worn, Strings.T("inv.with", Strings.Name("talisman.wind"), ShopHints.TalismanBonus(_c.Talisman(Wind))));
            CollectionAssert.Contains(worn, Strings.T("inv.count", Strings.Name("item.health_potion"), 2));
            CollectionAssert.Contains(worn, Strings.T("inv.count", Strings.Name("item.mana_potion"), 1));
            CollectionAssert.Contains(worn, Strings.T("inv.count", Strings.Name("item.phoenix_rune"), 1));
            CollectionAssert.Contains(worn, Strings.T("hud.gold", 55));
            var tabs = s.Rows.ToLookup(r => r.Tab, r => r.Id);
            CollectionAssert.AreEqual(new[] { BookT1, SwordT1, StaffT1, BookT2 }, tabs[InventoryScreen.Tab.Weapons], "owned weapons, as owned");
            CollectionAssert.AreEqual(new[] { Fireball }, tabs[InventoryScreen.Tab.Spells], "the spells of the element only");
            Assert.AreEqual(3, Row(s, BookT2).Slots.Length, "three weapon slots");
            Assert.AreEqual(2, Row(s, Fireball).Slots.Length, "E and R");
            Assert.AreEqual(UiKit.Art.TabOn, Row(s, SwordT1).Slots[1].image.sprite, "the slot it is in is lit");
            Assert.AreEqual(UiKit.Art.Tab, Row(s, SwordT1).Slots[0].image.sprite);
            StringAssert.Contains(ShopScreen.Description(_c, BookT1), s.Detail.text, "the first row described");
            s.ShowTab(InventoryScreen.Tab.Spells);
            StringAssert.Contains(ShopScreen.Description(_c, Fireball), s.Detail.text, "a tab: its first row");
        }

        [Test] public void ASlotButtonEquipsAndAnItemInAnotherSlotChangesPlaces()
        {
            var s = Opened();
            Row(s, BookT2).Slots[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { (0, BookT2) }, _weapons, "into slot 1");
            _weapons.Clear();
            Row(s, SwordT1).Slots[2].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { (2, SwordT1), (1, StaffT1) }, _weapons, "the sword to slot 3, the staff it replaces to the sword's");
            _weapons.Clear();
            Row(s, SwordT1).Slots[1].onClick.Invoke();
            CollectionAssert.IsEmpty(_weapons, "where it already is: nothing");
            Row(s, Fireball).Slots[1].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { (1, Fireball), (0, (ushort)0) }, _spells, "E to R: E is left empty");
        }

        /// T110: the rows' icons and the worn weapons' too, each in a carved slot whose rim is the weapon's tier.
        [Test] public void AWeaponsTierIsTheRimOfItsIcon()
        {
            var s = Opened();
            foreach (var row in s.Rows) ShopScreenTests.Rim(row.Slots[0].transform.parent.Find("Item"), _c.Weapon(row.Id)?.Tier ?? 0, $"row {row.Id}");
            var lines = s.Worn.Cast<Transform>().Where(t => t.name == "Line").ToList();
            for (int i = 0; i < 3; i++) ShopScreenTests.Rim(lines[i].Find("Item"), 1, $"weapon slot {i + 1}");
            ShopScreenTests.Rim(lines[3].Find("Item"), 0, "the spell on E");
            CollectionAssert.AreEqual(new[] { 1, 1, 1, 2 }, s.Rows.Where(r => r.Tab == InventoryScreen.Tab.Weapons).Select(r => _c.Weapon(r.Id).Tier).ToList());
        }

        [Test] public void ItIsTitledLikeTheLogo()
        {
            var s = Opened();
            CollectionAssert.AreEqual(new[] { Strings.Upper(Strings.T("inv.title")) },
                s.Scope.GetComponentsInChildren<TMP_Text>().Where(t => t.fontSharedMaterial == UiKit.Art.Logo).Select(t => t.text).ToList());
        }

        [Test] public void EscClosesIt()
        {
            var s = Opened();
            Row(s, BookT1).Slots[0].GetComponent<Widget>().OnCancel(new BaseEventData(null));
            Assert.IsFalse(s.IsOpen);
        }
    }
}
