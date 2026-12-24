using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// progression (SPEC-v2 §5.2): loot from killed NPCs (AC-E1).
    public class LootTests
    {
        static readonly EnemyDef Brute = new() { Id = 801, Key = "npc.brute", Archetype = Archetype.Melee, MaxHp = 40, Gold = 5, Xp = 10, Aggro = 0.1f };

        static CombatSim Party()
        {
            var c = Build(); c.Add(Brute);
            return Sim(content: c);
        }

        static void Kill(CombatSim sim, Enemy e) { e.Hp = 0; sim.Step(); }

        [Test] public void KillPaysEveryLivingPlayerInFullWithOneEvent()
        {
            var sim = Party();
            var e = sim.SpawnEnemy(Brute, new Vector2(6, -2));
            Kill(sim, e);
            foreach (var p in sim.Players) { Assert.AreEqual(5, p.Character.Gold); Assert.AreEqual(10, p.Character.Xp); }
            var death = sim.Events.Single(x => x.Type == EvType.Death && x.A == Actor.Enemy(e.Id));
            Assert.AreEqual(0, death.Code); Assert.AreEqual(Brute.Id, death.Def);
            Assert.AreEqual(5f, death.F1); Assert.AreEqual(10f, death.F2);
            sim.Step();
            Assert.IsFalse(sim.Events.Any(x => x.Type == EvType.Death), "paid once");
            Assert.AreEqual(5, sim.Players[0].Character.Gold);
        }

        [Test] public void DeadPlayersGetNothing()
        {
            var sim = Party();
            sim.Players[1].Hp = 0; sim.Step();
            Kill(sim, sim.SpawnEnemy(Brute, new Vector2(6, -2)));
            Assert.AreEqual(5, sim.Players[0].Character.Gold);
            Assert.AreEqual(0, sim.Players[1].Character.Gold); Assert.AreEqual(0, sim.Players[1].Character.Xp);
        }

        [Test] public void SummonedNpcGivesXpButNoGold()   // SPEC-v2 §13.2
        {
            var sim = Party();
            var e = sim.SpawnEnemy(Brute, new Vector2(6, -2)); e.Summoned = true;
            Kill(sim, e);
            Assert.AreEqual(0, sim.Players[0].Character.Gold); Assert.AreEqual(10, sim.Players[0].Character.Xp);
            Assert.AreEqual(0f, sim.Events.Single(x => x.Type == EvType.Death).F1);
        }

        [Test] public void ScriptedDummiesCarryNoLoot()
        {
            var sim = Party();
            Kill(sim, sim.SpawnEnemy(new Vector2(6, -2), 50, 0.5f));
            Assert.AreEqual(0, sim.Players[0].Character.Gold); Assert.AreEqual(0, sim.Players[0].Character.Xp);
        }
    }

    /// progression (SPEC-v2 §5.3): XP curve, level cap, stat points and what the five stats do (AC-P2).
    public class ProgressionRulesTests
    {
        static readonly ProgressionDef D = new();

        [Test] public void XpCurveIsHundredTimesLevelToTheOnePointFive()
        {
            Assert.AreEqual(100, CharacterState.XpToNext(D, 1));
            Assert.AreEqual(283, CharacterState.XpToNext(D, 2));
            var c = new CharacterState();
            Assert.AreEqual(1, c.AddXp(D, 150));
            Assert.AreEqual(2, c.Level); Assert.AreEqual(50, c.Xp); Assert.AreEqual(2, c.StatPoints);
            Assert.AreEqual(2, c.AddXp(D, 283 - 50 + 520));   // through level 3 (283) and level 4 (520)
            Assert.AreEqual(4, c.Level); Assert.AreEqual(6, c.StatPoints);
        }

        [Test] public void LevelStopsAtThirty()
        {
            var c = new CharacterState();
            c.AddXp(D, 10_000_000);
            Assert.AreEqual(30, c.Level); Assert.AreEqual(58, c.StatPoints); Assert.AreEqual(0, c.Xp);
            Assert.AreEqual(0, c.AddXp(D, 5000));
        }

        [Test] public void BadAllocationsAreRejected()   // AC-P2
        {
            var c = new CharacterState();
            Assert.AreEqual(Reject.NoStatPoints, c.Allocate((byte)Stat.Vitality, 1), "no points yet");
            c.AddXp(D, 100);
            Assert.AreEqual(Reject.UnknownStat, c.Allocate(9, 1));
            Assert.AreEqual(Reject.BadAmount, c.Allocate((byte)Stat.Vitality, -1));
            Assert.AreEqual(Reject.BadAmount, c.Allocate((byte)Stat.Vitality, 0));
            Assert.AreEqual(Reject.NoStatPoints, c.Allocate((byte)Stat.Vitality, 3));
            Assert.AreEqual(Reject.None, c.Allocate((byte)Stat.Vitality, 2));
            Assert.AreEqual(2, c[Stat.Vitality]); Assert.AreEqual(0, c.StatPoints);
        }

        [Test] public void StatsDeriveFromTheSpecTable()
        {
            var fire = new ElementDef { Element = Element.Fire, MaxHp = 70 };
            var c = new CharacterState { Level = 3 };
            c.Stats[(int)Stat.Strength] = 10; c.Stats[(int)Stat.Magic] = 5; c.Stats[(int)Stat.Vitality] = 2;
            c.Stats[(int)Stat.Agility] = 40; c.Stats[(int)Stat.Luck] = 7;
            var s = DerivedStats.Of(fire, c, D);
            Assert.AreEqual(70 + 2 * 5 + 2 * 8, s.MaxHp);
            Assert.AreEqual(1.30f, s.Melee, 1e-5f); Assert.AreEqual(1.15f, s.Spell, 1e-5f);
            Assert.AreEqual(0.70f, s.Cooldown, 1e-5f, "agility cooldown cut is capped at 30 %");
            Assert.AreEqual(1.20f, s.Speed, 1e-5f);
            Assert.AreEqual(0.07f, s.Crit, 1e-5f); Assert.AreEqual(1.14f, s.Gold, 1e-5f);
        }

        static readonly EnemyDef Rich = new() { Id = 801, Key = "npc.rich", Archetype = Archetype.Melee, MaxHp = 10, Gold = 100, Xp = 150, Aggro = 0.1f };

        [Test] public void KillThatLevelsYouUpRaisesHealthMidBattle()
        {
            var c = Build(); c.Add(Rich);
            var sim = Sim(content: c);
            int maxBefore = sim.Players[0].MaxHp, hpBefore = sim.Players[0].Hp;
            var e = sim.SpawnEnemy(Rich, new Vector2(6, -2)); e.Hp = 0; sim.Step();
            var p = sim.Players[0];
            Assert.AreEqual(2, p.Character.Level);
            Assert.AreEqual(maxBefore + 5, p.MaxHp); Assert.AreEqual(hpBefore + 5, p.Hp);
            var up = sim.Events.Single(x => x.Type == EvType.LevelUp && x.A == 0);
            Assert.AreEqual(2, up.Code);
        }

        [Test] public void LuckAddsGoldAndAllocationReachesTheSim()
        {
            var c = Build(); c.Add(Rich);
            var chars = new[] { new CharacterState { StatPoints = 4 }, new CharacterState() };
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Fire }, 7, 100, null, chars);
            Assert.AreSame(chars[0], sim.Players[0].Character);
            Assert.AreEqual(Reject.None, chars[0].Allocate((byte)Stat.Luck, 4));
            sim.RefreshStats(0);
            var e = sim.SpawnEnemy(Rich, new Vector2(6, -2)); e.Hp = 0; sim.Step();
            Assert.AreEqual(108, chars[0].Gold, "4 luck = +8 % gold");
            Assert.AreEqual(100, chars[1].Gold);
        }

        [Test] public void StrengthHitsHarderWithTheSwordOnly()
        {
            const ushort Slash = 601, Sword = 704;
            Content Arena() {
                var c = Build();
                c.Add(new SpellDef { Id = Slash, Key = "sword.combo", Element = Element.None, Family = SpellFamily.Melee, Cooldown = 0.3f, Range = 1.8f, ArcDeg = 100, Damage = 10, ComboSteps = 1 });
                c.Add(new WeaponDef { Id = Sword, Key = "sword.t1", Kind = WeaponKind.Sword, LeftSpell = Slash, RightSpell = Slash });
                return c;
            }
            int Swing(int strength, int magic)
            {
                var ch = new CharacterState(); ch.Stats[(int)Stat.Strength] = strength; ch.Stats[(int)Stat.Magic] = magic;
                var sim = new CombatSim(Arena(), new[] { Element.Air, Element.Air }, 7, 100, null, new[] { ch, new CharacterState() });
                sim.Equip(0, Sword);
                sim.Players[0].Pos = sim.Boss.Pos + new Vector2(0, -(sim.Boss.Radius + 0.8f));
                Hold(sim, 0, Slash, sim.Boss.Pos, 1); Run(sim, 3);
                return sim.Boss.MaxHp - sim.Boss.Hp;
            }
            int plain = Swing(0, 0);
            Assert.AreEqual((int)(plain * 1.3f), Swing(10, 0), 1, "strength: +3 % melee per point");
            Assert.AreEqual(plain, Swing(0, 10), "magic does not touch melee");
        }

        /// T45: XP a level brought, across level-ups: the XP behind a character from level 1, as a single count.
        [Test] public void TotalXpCountsEveryLevelBelow()
        {
            Assert.AreEqual(0, CharacterState.TotalXp(D, 1, 0));
            Assert.AreEqual(CharacterState.XpToNext(D, 1) + 5, CharacterState.TotalXp(D, 2, 5));
            var c = new CharacterState();
            int before = CharacterState.TotalXp(D, c.Level, c.Xp);
            c.AddXp(D, CharacterState.XpToNext(D, 1) + CharacterState.XpToNext(D, 2) + 7);
            Assert.AreEqual(3, c.Level);
            Assert.AreEqual(CharacterState.XpToNext(D, 1) + CharacterState.XpToNext(D, 2) + 7, CharacterState.TotalXp(D, c.Level, c.Xp) - before);
        }

        /// T45: gold earned is counted apart from gold spent (the altar), so a level's result can say what it paid.
        [Test] public void EarnedGoldIsCountedApartFromSpending()
        {
            var c = new CharacterState();
            c.EarnGold(30);
            c.Gold -= 20;   // bought something
            c.EarnGold(5);
            Assert.AreEqual((15, 35), (c.Gold, c.GoldEarned));
        }
    }

    /// T22: what the client shows and drafts before the server says yes.
    public class StatScreenTests
    {
        static readonly ProgressionDef D = new();

        [Test] public void ViewMirrorsTheCharacter()
        {
            var c = new CharacterState { Level = 3, Xp = 40, Gold = 77, StatPoints = 2 };
            c.Stats[(int)Stat.Luck] = 5;
            var v = EG.Net.CharacterView.Of(c, D);
            Assert.AreEqual(3, v.Level); Assert.AreEqual(40, v.Xp); Assert.AreEqual(520, v.XpToNext);
            Assert.AreEqual(77, v.Gold); Assert.AreEqual(2, v.StatPoints); Assert.AreEqual(5, v.Stat(Stat.Luck));
            Assert.AreEqual(v, EG.Net.CharacterView.Of(c, D), "value equality: the SyncVar only resends on change");
        }

        [Test] public void DraftNeverSpendsMoreThanThePoints()
        {
            var d = new EG.Client.StatDraft();
            Assert.IsTrue(d.Add(Stat.Vitality, 2)); Assert.IsTrue(d.Add(Stat.Luck, 2));
            Assert.IsFalse(d.Add(Stat.Luck, 2), "only 2 points");
            Assert.IsFalse(d.Remove(Stat.Magic));
            Assert.IsTrue(d.Remove(Stat.Luck)); Assert.AreEqual(1, d.Spent);
        }

        [Test] public void PreviewShowsTheValuesAfterTheDraft()
        {
            var role = new ElementDef { Element = Element.Earth, MaxHp = 160 };
            var c = new CharacterState { Level = 2, StatPoints = 2 };
            var view = EG.Net.CharacterView.Of(c, D);
            var d = new EG.Client.StatDraft();
            d.Add(Stat.Vitality, 2); d.Add(Stat.Vitality, 2);
            var before = DerivedStats.Of(role, d.Preview(view, false), D);
            var after = DerivedStats.Of(role, d.Preview(view, true), D);
            Assert.AreEqual(165, before.MaxHp); Assert.AreEqual(181, after.MaxHp);
            Assert.AreEqual(0, c[Stat.Vitality], "the real character is untouched until the server agrees");
        }

        [Test] public void GrantXpLevelsUpThroughTheSim()
        {
            var sim = Sim();
            sim.GrantXp(0, 150);
            Assert.AreEqual(2, sim.Players[0].Character.Level);
            sim.Step();
            Assert.AreEqual(1, sim.Events.Count(x => x.Type == EvType.LevelUp && x.A == 0), "announced on the next step, like any between-steps spawn");
        }
    }

    /// T23 (SPEC-v2 §5.4): the Phoenix Rune and what a team defeat costs (AC-S2).
    public class DeathTests
    {
        static void Down(CombatSim sim, int slot) { sim.Players[slot].Hp = 0; sim.Step(); }

        [Test] public void PhoenixRuneBringsYouBackOnce()   // AC-S2
        {
            var chars = new[] { new CharacterState { Phoenix = 1 }, new CharacterState() };
            var sim = new CombatSim(Build(), new[] { Element.Fire, Element.Fire }, 7, 100, null, chars);
            var p = sim.Players[0];
            Down(sim, 0);
            Assert.IsFalse(p.Alive); Assert.AreEqual(0, chars[0].Phoenix, "spent on death");
            RunSilent(sim, SimConstants.TickRate - 1);
            Assert.IsFalse(p.Alive, "down for a second");
            sim.Step();
            Assert.IsTrue(p.Alive);
            Assert.AreEqual((int)System.MathF.Round(p.MaxHp * 0.3f), p.Hp);
            Assert.IsTrue(sim.Events.Any(x => x.Type == EvType.Revive && x.A == 0));
            Assert.IsTrue(p.IsInvulnerable(sim.Tick + 2 * SimConstants.TickRate - 1)); Assert.IsFalse(p.IsInvulnerable(sim.Tick + 2 * SimConstants.TickRate));
            RunSilent(sim, 2 * SimConstants.TickRate);
            Down(sim, 0);
            RunSilent(sim, 2 * SimConstants.TickRate);
            Assert.IsFalse(p.Alive, "no second rune: stays down");
        }

        [Test] public void AWipeWithARuneBurningIsNotADefeat()
        {
            var chars = new[] { new CharacterState { Phoenix = 1 }, new CharacterState() };
            var sim = new CombatSim(Build(), new[] { Element.Fire, Element.Fire }, 7, 100, null, chars);
            sim.Players[0].Hp = 0; sim.Players[1].Hp = 0; sim.Step();
            Assert.AreEqual(Outcome.None, sim.Outcome, "one player is coming back");
            RunSilent(sim, SimConstants.TickRate + 1);
            Assert.IsTrue(sim.Players[0].Alive); Assert.AreEqual(Outcome.None, sim.Outcome);
        }

        /// T47 (SPEC-v2 §5.4, Should): a teammate standing by the fallen one for 3 s lifts it with 30 % HP.
        [Test] public void ATeammateStandingByForThreeSecondsRevives()
        {
            var sim = new CombatSim(Build(), new[] { Element.Fire, Element.Fire }, 7, 100);
            var (down, by) = (sim.Players[0], sim.Players[1]);
            by.Pos = down.Pos + new Vector2(1f, 0f);
            Down(sim, 0);
            RunSilent(sim, 3 * SimConstants.TickRate - 1);
            Assert.IsFalse(down.Alive, "not yet");
            sim.Step();
            Assert.IsTrue(down.Alive);
            Assert.AreEqual((int)System.MathF.Round(down.MaxHp * 0.3f), down.Hp);
            Assert.IsTrue(sim.Events.Any(x => x.Type == EvType.Revive && x.A == 0 && x.Code == 1), "a teammate's revive (Code 1), not the rune's");
        }

        [Test] public void NobodyNearbyNoRevive()
        {
            var sim = new CombatSim(Build(), new[] { Element.Fire, Element.Fire }, 7, 100);
            sim.Players[1].Pos = sim.Players[0].Pos + new Vector2(4f, 0f);
            Down(sim, 0);
            RunSilent(sim, 5 * SimConstants.TickRate);
            Assert.IsFalse(sim.Players[0].Alive);
        }

        [Test] public void DamageToTheRescuerStartsTheCountAgain()
        {
            var sim = new CombatSim(Build(), new[] { Element.Fire, Element.Fire }, 7, 100);
            var (down, by) = (sim.Players[0], sim.Players[1]);
            by.Pos = down.Pos + new Vector2(1f, 0f);
            Down(sim, 0);
            sim.StartAttack(Slam);   // the only target left: lands on the rescuer
            uint hurt = 0;
            for (int i = 0; i < 6 * SimConstants.TickRate && down.Alive == false; i++)
            {
                sim.Step();
                if (hurt == 0 && sim.Events.Any(x => x.Type == EvType.Damage && x.A == 1)) hurt = sim.Tick;
            }
            Assert.Greater(hurt, 0u, "the slam hit the rescuer");
            Assert.IsTrue(down.Alive);
            Assert.GreaterOrEqual(sim.Tick - hurt, 3u * SimConstants.TickRate, "3 s counted again from the hit");
        }

        static MatchMachine InBattle(out uint t)
        {
            var m = new MatchMachine(Build(), 1);
            m.Join(); m.Join(); m.Tick(1);
            m.SelectElement(0, Element.Fire); m.SelectElement(1, Element.Fire);
            m.SetReady(0, true); m.SetReady(1, true);
            t = 1;
            while (m.State != MatchState.InBattle) m.Tick(++t);
            return m;
        }

        [Test] public void TeamDefeatKeepsXpButLosesTheGoldSinceTheCheckpoint()
        {
            var m = InBattle(out uint t);
            var c = m.Characters[0];
            c.Gold = 40; m.Checkpoint();   // carried in (the battle start is a checkpoint; so is the altar, T32)
            m.Tick(++t);
            m.Sim.GrantXp(0, 150); c.Gold += 25;
            foreach (var p in m.Sim.Players) p.Hp = 0;
            m.Tick(++t);
            Assert.AreEqual(MatchState.Results, m.State); Assert.AreEqual(Outcome.Defeat, m.LastOutcome);
            Assert.AreEqual(40, c.Gold, "gold since the checkpoint is lost");
            Assert.AreEqual(2, c.Level, "XP and level stay");
        }

        [Test] public void VictoryKeepsTheGold()
        {
            var m = InBattle(out uint t);
            m.Characters[0].Gold += 25;
            m.Sim.Boss.Hp = 0; m.Tick(++t);
            Assert.AreEqual(Outcome.Victory, m.LastOutcome);
            Assert.AreEqual(25, m.Characters[0].Gold);
        }
    }
}
