using System;

namespace EG.Core
{
    public enum Stat : byte { Strength = 0, Magic = 1, Vitality = 2, Agility = 3, Luck = 4 }

    /// The XP curve and what each stat point does (SPEC-v2 §5.3).
    [Serializable]
    public sealed class ProgressionDef
    {
        public float XpBase = 100f, XpExponent = 1.5f;
        public int LevelCap = 30, PointsPerLevel = 2, HpPerLevel = 5;
        public float StrengthMelee = 0.03f, MagicPower = 0.03f, VitalityHp = 8f;
        public float AgilityCooldown = 0.01f, CooldownCutCap = 0.3f, AgilitySpeed = 0.005f;
        public float LuckCrit = 0.01f, CritMultiplier = 1.5f, LuckGold = 0.02f;
    }

    /// What a player carries between battles and levels (plan §3.3). The sim reads it through DerivedStats.
    public sealed partial class CharacterState
    {
        public int Level = 1, Xp, Gold, StatPoints;
        public int UnlockedBiomes = 1;   // campaign progress (T32 opens the next one)
        public int Phoenix;   // Phoenix Runes carried (at most the rune item's StackLimit); spent on death
        public readonly int[] Stats = new int[5];   // index = (int)Stat
        public int this[Stat s] => Stats[(int)s];

        /// The campaign profile (SPEC-v3 §6.1): how this player fought the bosses of biomes 1–4, an exponential average of
        /// each fight's behaviour (melee share, distance to the boss, projectile share, beam share, dash rate; each in [0, 1]).
        /// Zero before the first; the final boss's model reads it.
        public const int ProfileDim = 5; public const float ProfileRate = 0.5f;
        public readonly float[] Profile = new float[ProfileDim];
        public int ProfileBattles;

        public void FoldProfile(float[] battle)
        {
            for (int i = 0; i < ProfileDim && i < battle.Length; i++)
                Profile[i] = ProfileBattles == 0 ? battle[i] : Profile[i] + (battle[i] - Profile[i]) * ProfileRate;
            ProfileBattles++;
        }

        /// Gold paid to this character (loot, chests, kills), apart from what it spent: a level's result says what it
        /// earned (T45). Not saved; a team wipe takes back what it lost (MatchMachine).
        public int GoldEarned;
        public void EarnGold(int amount) { Gold += amount; GoldEarned += amount; }

        /// All the XP behind `level` and `xp`, counted from level 1: XP across level-ups as one number (T45).
        public static int TotalXp(ProgressionDef d, int level, int xp)
        {
            int total = xp;
            for (int l = 1; l < level; l++) total += XpToNext(d, l);
            return total;
        }

        public static int XpToNext(ProgressionDef d, int level) => (int)MathF.Round(d.XpBase * MathF.Pow(level, d.XpExponent));

        /// Adds XP and levels up as often as it covers; returns the levels gained. XP stops counting at the cap.
        public int AddXp(ProgressionDef d, int amount)
        {
            if (amount <= 0 || Level >= d.LevelCap) return 0;
            Xp += amount;
            int gained = 0;
            while (Level < d.LevelCap && Xp >= XpToNext(d, Level))
            {
                Xp -= XpToNext(d, Level);
                Level++; StatPoints += d.PointsPerLevel; gained++;
            }
            if (Level >= d.LevelCap) Xp = 0;
            return gained;
        }

        /// The stat allocation intent, validated on the server (AC-P2). No respec.
        public Reject Allocate(byte stat, int points)
        {
            if (stat > (byte)Stat.Luck) return Reject.UnknownStat;
            if (points <= 0) return Reject.BadAmount;
            if (points > StatPoints) return Reject.NoStatPoints;
            Stats[stat] += points; StatPoints -= points;
            return Reject.None;
        }
    }

    /// Multipliers the sim reads, from the element's role, the level and the stats. Recomputed when they change.
    public sealed class DerivedStats
    {
        public int MaxHp;
        public float Melee = 1f, Spell = 1f, Cooldown = 1f, Speed = 1f, Crit, Gold = 1f;
        public Element Resist; public float ResistCut;   // the worn talisman's: this share off that element's damage

        /// `talisman`: the one worn (SPEC-v2 §13.4), if any.
        public static DerivedStats Of(ElementDef role, CharacterState c, ProgressionDef d, TalismanDef talisman = null) => new()
        {
            MaxHp = (int)role.MaxHp + d.HpPerLevel * (c.Level - 1) + (int)(d.VitalityHp * c[Stat.Vitality]) + (talisman?.MaxHp ?? 0),
            Melee = 1f + d.StrengthMelee * c[Stat.Strength],
            Spell = 1f + d.MagicPower * c[Stat.Magic] + (talisman?.Spell ?? 0f),
            Cooldown = 1f - MathF.Min(d.CooldownCutCap, d.AgilityCooldown * c[Stat.Agility]),
            Speed = 1f + d.AgilitySpeed * c[Stat.Agility] + (talisman?.Speed ?? 0f),
            Crit = d.LuckCrit * c[Stat.Luck],
            Gold = 1f + d.LuckGold * c[Stat.Luck],
            Resist = talisman?.Resist ?? Element.None, ResistCut = talisman?.ResistCut ?? 0f,
        };
    }
}
