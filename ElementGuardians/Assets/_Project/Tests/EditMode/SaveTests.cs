using System.IO;
using System.Linq;
using EG.AI;
using EG.Core;
using EG.Net;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T28 (SPEC-v2 Assumption 5, plan §3.8): the campaign save on the server, and the name that becomes its file.
    public class SaveTests
    {
        string _root;
        SaveStore _store;

        [SetUp] public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "eg-save-tests-" + System.Guid.NewGuid().ToString("N"));
            _store = new SaveStore(_root);
        }

        [TearDown] public void TearDown() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        [Test] public void OnlySafeNamesBecomeFiles()
        {
            foreach (var bad in new[] { "../x", "..\\x", "", null, "a b", "Enes/1", "aaaaaaaaaaaaaaaaa", "ağaç", "x.json", "CON:", "CON", "nul", "Com1", "abc\n" })
                Assert.IsFalse(SaveStore.IsValidName(bad), bad ?? "null");
            foreach (var good in new[] { "Enes_01", "oyuncu-7", "A", "aaaaaaaaaaaaaaaa" })
                Assert.IsTrue(SaveStore.IsValidName(good), good);
            Assert.Throws<System.ArgumentException>(() => _store.PathFor("../escape"));
            var path = Path.GetFullPath(_store.PathFor("Enes_01"));
            StringAssert.StartsWith(Path.GetFullPath(Path.Combine(_root, "saves")) + Path.DirectorySeparatorChar, path);
        }

        [Test] public void CharacterRoundTripsThroughTheFile()
        {
            var c = WithCounters(Build());
            c.Add(new WeaponDef { Id = 704, Key = "sword.t1", Kind = WeaponKind.Sword });
            c.Add(new SpellDef { Id = 121, Key = "fire.fireball", Element = Element.Fire, Family = SpellFamily.Projectile });
            c.Add(new TalismanDef { Id = 981, Key = "talisman.swift", Speed = 0.05f });
            var ch = CharacterState.Fresh(c); ch.Talisman = 981;
            ch.Level = 4; ch.Xp = 77; ch.Gold = 321; ch.StatPoints = 3; ch.Stats[(int)Stat.Luck] = 5; ch.Stats[(int)Stat.Vitality] = 2;
            ch.HealthPotions = 2; ch.ManaPotions = 1; ch.Phoenix = 1;
            ch.Weapons.Add(704); ch.Loadout[1] = 704; ch.Spells.Add(121); ch.SpellSlots[0] = 121; ch.UnlockedBiomes = 3; ch.OpenedChests.Add(101); ch.OpenedChests.Add(305);
            _store.Save("Enes_01", ch, null);
            var back = _store.Load("Enes_01", c, out var memory);
            Assert.IsNull(memory);
            Assert.AreEqual(4, back.Level); Assert.AreEqual(77, back.Xp); Assert.AreEqual(321, back.Gold); Assert.AreEqual(3, back.StatPoints);
            CollectionAssert.AreEqual(ch.Stats, back.Stats);
            Assert.AreEqual(2, back.HealthPotions); Assert.AreEqual(1, back.ManaPotions); Assert.AreEqual(1, back.Phoenix);
            CollectionAssert.AreEqual(ch.Weapons, back.Weapons); CollectionAssert.AreEqual(ch.Loadout, back.Loadout);
            CollectionAssert.AreEqual(ch.Spells, back.Spells); CollectionAssert.AreEqual(ch.SpellSlots, back.SpellSlots);
            Assert.AreEqual(3, back.UnlockedBiomes); Assert.AreEqual(981, back.Talisman, "the talisman worn (T47)");
            CollectionAssert.AreEquivalent(new[] { 101, 305 }, back.OpenedChests, "opened chests stay open (AC-T1)");

            c.Weapons.Remove(704);   // content changed since the save: unknown ids are dropped, not trusted
            back = _store.Load("Enes_01", c, out _);
            Assert.IsFalse(back.Weapons.Contains(704)); Assert.AreEqual(0, back.Loadout[1]);
            c.Talismans.Remove(981);
            Assert.AreEqual(0, _store.Load("Enes_01", c, out _).Talisman);
        }

        /// T28: the campaign profile is an added field; a save written before it loads with a zero profile.
        [Test] public void TheCampaignProfileTravelsAndAnOldSaveLoadsWithZeros()
        {
            var c = Build();
            var ch = CharacterState.Fresh(c);
            ch.FoldProfile(new[] { 0.5f, 0.25f, 0.75f, 0f, 1f });
            _store.Save("Enes_01", ch, null);
            var back = _store.Load("Enes_01", c, out _);
            CollectionAssert.AreEqual(ch.Profile, back.Profile);
            Assert.AreEqual(1, back.ProfileBattles);

            var old = File.ReadAllText(_store.PathFor("Enes_01"));
            int at = old.IndexOf("\"profile\"");
            Assert.Greater(at, 0, "the field is written");
            File.WriteAllText(_store.PathFor("Enes_01"), "{ \"version\": 1, \"level\": 3, \"unlockedBiomes\": 2 }");
            back = _store.Load("Enes_01", c, out _);
            Assert.IsNotNull(back, "the version is the same: the field is added, not changed");
            Assert.AreEqual(3, back.Level);
            CollectionAssert.AreEqual(new float[CharacterState.ProfileDim], back.Profile);
            Assert.AreEqual(0, back.ProfileBattles);
        }

        [Test] public void NoFileOrABrokenFileMeansAFreshStart()
        {
            var c = Build();
            Assert.IsNull(_store.Load("nobody", c, out _));
            Directory.CreateDirectory(Path.GetDirectoryName(_store.PathFor("broken")));
            File.WriteAllText(_store.PathFor("broken"), "{ this is not json");
            Assert.IsNull(_store.Load("broken", c, out _), "a corrupt save is reported and replaced, never fatal");
        }

        /// AC-L6: the shared counters' learning travels to the next boss; that boss's own arms start from nothing.
        [Test] public void SharedCountersCarryOverAndOwnArmsStartFresh()
        {
            var c1 = WithCounters(Build()); c1.Boss.Policy = BossPolicy.LinUcb;
            var first = new BossBrain(c1, 1);
            var x = new float[] { 0.9f, 0.1f, 0f, 0f, 0.2f, 0.3f, 1f, 1f };
            for (int arm = 0; arm < first.Arms.Length; arm++) first.Bandit.Update(arm, x, 0.8f);
            _store.Save("Enes_01", CharacterState.Fresh(c1), first.ExportCounters());
            _store.Load("Enes_01", c1, out var memory);

            var c2 = WithCounters(Build()); c2.Boss.Policy = BossPolicy.LinUcb;
            c2.Boss.Phases = new[] { new BossPhaseDef { Attacks = new[] { CoreBeam } }, new BossPhaseDef { Attacks = new[] { CoreBeam }, AtFraction = 0.5f } };
            var next = new BossBrain(c2, 1);
            next.ImportCounters(memory);
            var fresh = new BossBrain(c2, 1);
            for (int arm = 0; arm < next.Arms.Length; arm++)
            {
                double got = next.Bandit.Score(arm, x);
                if (next.IsCounter[arm])
                    Assert.AreEqual(first.Bandit.Score(System.Array.IndexOf(first.Arms, next.Arms[arm]), x), got, 1e-9, $"counter {next.Arms[arm]} carried over");
                else Assert.AreEqual(fresh.Bandit.Score(arm, x), got, 1e-9, $"own arm {next.Arms[arm]} starts fresh");
            }
        }

        [Test] public void MatchMachineLoadsAndHandsBackTheMemory()
        {
            var c = WithCounters(Build()); c.Boss.Policy = BossPolicy.LinUcb; c.Boss.FirstAttackDelay = 1000f;
            var m = new MatchMachine(c, 1);
            m.Join(); m.Join();
            var ch = CharacterState.Fresh(c); ch.Level = 6;
            var donor = new BossBrain(c, 1);
            donor.Bandit.Update(System.Array.IndexOf(donor.Arms, Quake), new float[8], 1f);
            m.LoadCharacter(0, ch, donor.ExportCounters());
            Assert.AreSame(ch, m.Characters[0]);
            m.Tick(1); m.SelectElement(0, Element.Fire); m.SelectElement(1, Element.Fire); m.SetReady(0, true); m.SetReady(1, true);
            uint t = 1;
            while (m.State != MatchState.InBattle) m.Tick(++t);
            Assert.AreEqual(6, m.Sim.Players[0].Character.Level);
            var probe = new float[] { 0, 0, 0, 0, 0, 0, 1, 1 };
            int quake = System.Array.IndexOf(m.Sim.Brain.Arms, Quake);
            Assert.AreEqual(donor.Bandit.Score(System.Array.IndexOf(donor.Arms, Quake), probe), ((BossBrain)m.Sim.Brain).Bandit.Score(quake, probe), 1e-9);
            Assert.IsTrue(m.BossMemory.Any(a => a.attack == Quake));
        }

        // ---------- T6: the summary the menu shows, and "new game" ----------

        [Test] public void TheSummaryTellsLevelAndOpenedBiomes()
        {
            var c = Build();
            var ch = CharacterState.Fresh(c); ch.Level = 4; ch.UnlockedBiomes = 3;
            _store.Save("Enes_01", ch, null);
            Assert.AreEqual((4, 3), _store.Summary("Enes_01"));
        }

        [TestCase("")]                                   // an empty file
        [TestCase("{ \"version\": 1, \"level\": ")]      // cut off mid-write
        [TestCase("not json at all")]
        [TestCase("{ \"version\": 99, \"level\": 7 }")]  // a save from some other version
        public void ASaveThatCannotBeReadHasNoSummary(string text)
        {
            Directory.CreateDirectory(Path.Combine(_root, "saves"));
            File.WriteAllText(_store.PathFor("Enes_01"), text);
            Assert.IsNull(_store.Summary("Enes_01"));
        }

        [Test] public void NoSaveHasNoSummary() => Assert.IsNull(_store.Summary("Enes_01"));

        /// The name is still being typed on the main menu: a bad one is no save, not an exception.
        [TestCase(null)]
        [TestCase("")]
        [TestCase("../x")]
        [TestCase("ağaç")]
        public void ANameThatIsNoSaveNameHasNoSummary(string name)
        {
            Assert.IsNull(_store.Summary(name));
            Assert.IsFalse(_store.Retire(name));
        }

        [Test] public void NewGameSetsTheSaveAsideAndTheNextLoadIsFresh()
        {
            var c = Build();
            var ch = CharacterState.Fresh(c); ch.Level = 4;
            _store.Save("Enes_01", ch, null);
            string path = _store.PathFor("Enes_01"), was = File.ReadAllText(path);

            Assert.IsTrue(_store.Retire("Enes_01"));
            Assert.IsNull(_store.Load("Enes_01", c, out _), "the server finds no save: a fresh character");
            Assert.IsNull(_store.Summary("Enes_01"));
            Assert.AreEqual(was, File.ReadAllText(path + ".bak"), "the old save is kept, not deleted");
        }

        [Test] public void ASecondNewGameReplacesTheOlderBackup()
        {
            var c = Build();
            var ch = CharacterState.Fresh(c); ch.Level = 4;
            _store.Save("Enes_01", ch, null);
            _store.Retire("Enes_01");
            ch.Level = 9;
            _store.Save("Enes_01", ch, null);
            Assert.IsTrue(_store.Retire("Enes_01"));
            StringAssert.Contains("\"level\": 9", File.ReadAllText(_store.PathFor("Enes_01") + ".bak"));
        }

        [Test] public void NewGameWithoutASaveDoesNothing()
        {
            Assert.IsFalse(_store.Retire("Enes_01"));
            Assert.IsFalse(Directory.Exists(Path.Combine(_root, "saves")));
        }
    }
}
