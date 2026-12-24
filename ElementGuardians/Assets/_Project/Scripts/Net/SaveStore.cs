using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using EG.Core;
using UnityEngine;

namespace EG.Net
{
    /// The campaign save on the server (SPEC-v2 Assumption 5): saves/<name>.json per player. The name comes from the
    /// client, so it is the security boundary (plan §3.8): only ^[A-Za-z0-9_-]{1,16}$, no Windows device names, and
    /// the final path must still lie inside saves/. A missing or corrupt file means a fresh character, never a crash.
    public sealed class SaveStore
    {
        static readonly Regex NameRule = new(@"\A[A-Za-z0-9_-]{1,16}\z");   // \z: "$" would accept a trailing newline
        static readonly Regex DeviceName = new(@"\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\z", RegexOptions.IgnoreCase);
        readonly string _dir;

        public SaveStore(string root) { _dir = Path.GetFullPath(Path.Combine(root, "saves")); }

        public static bool IsValidName(string name) => name != null && NameRule.IsMatch(name) && !DeviceName.IsMatch(name);

        public string PathFor(string name)
        {
            if (!IsValidName(name)) throw new ArgumentException($"invalid save name '{name}'");
            var path = Path.GetFullPath(Path.Combine(_dir, name + ".json"));
            if (!path.StartsWith(_dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"save path escapes saves/: '{name}'");   // defence in depth; the name rule already prevents it
            return path;
        }

        /// Writes through a temp file and a swap, so a crash mid-write never leaves a half file behind.
        public void Save(string name, CharacterState ch, List<CounterMemory> memory)
        {
            var path = PathFor(name);
            Directory.CreateDirectory(_dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(SaveData.From(ch, memory), true));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        /// The saved character, or null (no save yet, or one that cannot be read). Ids no longer in the content are dropped.
        public CharacterState Load(string name, Content c, out List<CounterMemory> memory)
        {
            memory = null;
            var d = Read(PathFor(name));
            if (d == null) return null;
            memory = d.counters != null && d.counters.Count > 0 ? d.counters : null;
            return d.ToCharacter(c);
        }

        /// What the menu shows of a save before the game starts (T6): null when there is none to continue, which
        /// includes a name that is no save name (it is still being typed).
        public (int level, int biomes)? Summary(string name)
        {
            var d = IsValidName(name) ? Read(PathFor(name)) : null;
            if (d == null) return null;
            return (Math.Max(1, d.level), Math.Max(1, d.unlockedBiomes));
        }

        /// "New game": the save is set aside as <name>.json.bak (an older backup gives way), so the server finds none
        /// and starts a fresh character. False when there was no save.
        public bool Retire(string name)
        {
            if (!IsValidName(name)) return false;
            var path = PathFor(name);
            if (!File.Exists(path)) return false;
            File.Delete(path + ".bak");
            File.Move(path, path + ".bak");
            return true;
        }

        static SaveData Read(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var d = JsonUtility.FromJson<SaveData>(File.ReadAllText(path));
                return d != null && d.version == SaveData.Version ? d : null;
            }
            catch (Exception e)   // cut off, not JSON, or held by somebody else
            {
                Debug.LogWarning($"Unreadable save '{path}': {e.Message}");
                return null;
            }
        }

        [Serializable]
        sealed class SaveData
        {
            public const int Version = 1;
            public int version = Version;
            public int level = 1, xp, gold, statPoints, phoenix, healthPotions, manaPotions, unlockedBiomes = 1, talisman;
            public int[] stats = new int[5], weapons = Array.Empty<int>(), loadout = new int[3], spells = Array.Empty<int>(), spellSlots = new int[2];
            public int[] openedChests = Array.Empty<int>();
            public float[] profile = Array.Empty<float>(); public int profileBattles;   // T28, added: older saves load a zero profile
            public List<CounterMemory> counters = new();

            public static SaveData From(CharacterState ch, List<CounterMemory> memory) => new()
            {
                level = ch.Level, xp = ch.Xp, gold = ch.Gold, statPoints = ch.StatPoints, phoenix = ch.Phoenix,
                healthPotions = ch.HealthPotions, manaPotions = ch.ManaPotions, unlockedBiomes = ch.UnlockedBiomes, talisman = ch.Talisman,
                stats = (int[])ch.Stats.Clone(),
                weapons = ch.Weapons.ConvertAll(x => (int)x).ToArray(), loadout = Array.ConvertAll(ch.Loadout, x => (int)x),
                spells = ch.Spells.ConvertAll(x => (int)x).ToArray(), spellSlots = Array.ConvertAll(ch.SpellSlots, x => (int)x),
                openedChests = new List<int>(ch.OpenedChests).ToArray(),
                profile = (float[])ch.Profile.Clone(), profileBattles = ch.ProfileBattles,
                counters = memory ?? new List<CounterMemory>(),
            };

            public CharacterState ToCharacter(Content c)
            {
                var ch = new CharacterState
                {
                    Level = Math.Max(1, level), Xp = Math.Max(0, xp), Gold = Math.Max(0, gold), StatPoints = Math.Max(0, statPoints),
                    Phoenix = Math.Max(0, phoenix), HealthPotions = Math.Max(0, healthPotions), ManaPotions = Math.Max(0, manaPotions),
                    UnlockedBiomes = Math.Max(1, unlockedBiomes), ProfileBattles = Math.Max(0, profileBattles),
                    Talisman = c.Talisman((ushort)talisman) != null ? (ushort)talisman : (ushort)0,
                };
                for (int i = 0; stats != null && i < ch.Stats.Length && i < stats.Length; i++) ch.Stats[i] = Math.Max(0, stats[i]);
                foreach (var w in weapons ?? Array.Empty<int>()) if (c.Weapon((ushort)w) != null) ch.Weapons.Add((ushort)w);
                foreach (var s in spells ?? Array.Empty<int>()) if (c.Spell((ushort)s) != null) ch.Spells.Add((ushort)s);
                for (int i = 0; loadout != null && i < ch.Loadout.Length && i < loadout.Length; i++)
                    if (ch.Weapons.Contains((ushort)loadout[i])) ch.Loadout[i] = (ushort)loadout[i];
                for (int i = 0; spellSlots != null && i < ch.SpellSlots.Length && i < spellSlots.Length; i++)
                    if (ch.Spells.Contains((ushort)spellSlots[i])) ch.SpellSlots[i] = (ushort)spellSlots[i];
                foreach (var k in openedChests ?? Array.Empty<int>()) ch.OpenedChests.Add(k);
                for (int i = 0; profile != null && i < ch.Profile.Length && i < profile.Length; i++) ch.Profile[i] = Math.Clamp(profile[i], 0f, 1f);
                return ch;
            }
        }
    }
}
