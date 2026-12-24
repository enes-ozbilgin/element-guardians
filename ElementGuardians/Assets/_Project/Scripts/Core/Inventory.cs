using System;
using System.Collections.Generic;

namespace EG.Core
{
    public enum ItemKind : byte { HealthPotion = 0, ManaPotion = 1, Phoenix = 2 }

    /// A consumable (SPEC-v2 §6.3). Amount: share of max health or mana a potion restores.
    [Serializable]
    public sealed class ItemDef
    {
        public ushort Id; public string Key; public ItemKind Kind;
        public float Amount; public int StackLimit = 5;
    }

    /// A talisman (SPEC-v2 §13.4, Should): worn in the one talisman slot, a passive bonus. Buying another replaces it.
    /// Speed and Spell add to the derived multipliers, MaxHp to max health; ResistCut takes that share off Resist damage.
    [Serializable]
    public sealed class TalismanDef
    {
        public ushort Id; public string Key, Name;
        public float Speed, Spell; public int MaxHp;
        public Element Resist; public float ResistCut;
    }

    /// What a player owns and carries (SPEC-v2 §3.2): weapons, three weapon slots, extra element spells, the E/R
    /// spell slots, potions and the Phoenix Rune. Changed only through server-validated intents.
    public sealed partial class CharacterState
    {
        public readonly List<ushort> Weapons = new();
        public readonly ushort[] Loadout = new ushort[3];
        public readonly List<ushort> Spells = new();
        public readonly ushort[] SpellSlots = new ushort[2];   // E, R
        public int HealthPotions, ManaPotions;
        public ushort Talisman;                              // the one talisman worn (0: none)
        public readonly HashSet<int> OpenedChests = new();   // chest keys, kept in the save (AC-T1)

        /// A new character: owns and holds the start loadout.
        public static CharacterState Fresh(Content c)
        {
            var ch = new CharacterState();
            for (int i = 0; i < ch.Loadout.Length && i < c.Player.StartLoadout.Length; i++)
            {
                ushort w = c.Player.StartLoadout[i];
                ch.Loadout[i] = w;
                if (w != 0 && !ch.Weapons.Contains(w)) ch.Weapons.Add(w);
            }
            return ch;
        }

        public void Add(ItemKind kind) { if (kind == ItemKind.HealthPotion) HealthPotions++; else if (kind == ItemKind.ManaPotion) ManaPotions++; else Phoenix++; }

        public int Count(ItemKind kind) => kind switch { ItemKind.HealthPotion => HealthPotions, ItemKind.ManaPotion => ManaPotions, _ => Phoenix };

        /// Puts an owned weapon (or 0: nothing) into weapon slot 0..2.
        public Reject EquipWeapon(Content c, int slot, ushort weaponId)
        {
            if (slot < 0 || slot >= Loadout.Length) return Reject.BadSlot;
            if (weaponId != 0 && (c.Weapon(weaponId) == null || !Weapons.Contains(weaponId))) return Reject.NotOwned;
            Loadout[slot] = weaponId;
            return Reject.None;
        }

        /// Puts an owned spell of the player's element (or 0) into spell slot 0 (E) or 1 (R).
        public Reject EquipSpell(Content c, Element element, int slot, ushort spellId)
        {
            if (slot < 0 || slot >= SpellSlots.Length) return Reject.BadSlot;
            if (spellId != 0)
            {
                var s = c.Spell(spellId);
                if (s == null || !Spells.Contains(spellId)) return Reject.NotOwned;
                if (s.Element != element) return Reject.WrongElement;
            }
            SpellSlots[slot] = spellId;
            return Reject.None;
        }
    }
}
