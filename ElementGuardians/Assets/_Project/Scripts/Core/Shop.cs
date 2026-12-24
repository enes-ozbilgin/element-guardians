using System;
using System.Collections.Generic;
using System.Numerics;

namespace EG.Core
{
    /// One thing a shop sells: a weapon, spell or item id (ids are unique across the content) and its price.
    [Serializable]
    public struct ShopEntry { public ushort Id; public int Price; }

    /// A Market Altar's stock (SPEC-v2 §6.3, §13.4). The one Common shop is sold at every altar; a biome's shop adds
    /// its own 2-3 things.
    [Serializable]
    public sealed class ShopDef
    {
        public ushort Id; public string Key; public bool Common;
        public ShopEntry[] Entries = Array.Empty<ShopEntry>();
    }

    /// One shop row that sells each element its own spell (SPEC-v2 §13.4, user decision 2026-10-01): one spell per element.
    [Serializable]
    public sealed class SpellSetDef
    {
        public ushort Id; public string Key;
        public ushort[] Spells = Array.Empty<ushort>();

        /// This set's spell for `element`, or 0 when it has none.
        public ushort SpellFor(Content c, Element element)
        {
            foreach (var id in Spells) if (c.Spell(id)?.Element == element) return id;
            return 0;
        }
    }

    public static class Shop
    {
        public const float AltarReach = 3f, EnemyClearance = 8f;

        /// What the altar of `shopId` sells: the common stock, then the biome's own. A foreach over it allocates nothing
        /// (a struct walked in place, not an iterator): the AI player shops every second at the altar (AC-B5).
        public static StockWalk Stock(Content c, ushort shopId) => new(c, shopId);

        public struct StockWalk : IEnumerable<ShopEntry>, IEnumerator<ShopEntry>
        {
            Dictionary<ushort, ShopDef>.ValueCollection.Enumerator _shops;   // the common ones; then
            ShopDef _own;                                                     // the biome's own, null once walked
            ShopEntry[] _entries;
            int _next;

            public StockWalk(Content c, ushort shopId)
            {
                _shops = c.Shops.Values.GetEnumerator();
                _own = c.Shop(shopId) is { Common: false } own ? own : null;
                _entries = Array.Empty<ShopEntry>(); _next = 0;
            }

            public ShopEntry Current => _entries[_next - 1];

            public bool MoveNext()
            {
                while (_next >= _entries.Length)
                {
                    if (_shops.MoveNext()) { if (_shops.Current.Common) { _entries = _shops.Current.Entries; _next = 0; } continue; }
                    if (_own == null) return false;
                    _entries = _own.Entries; _next = 0; _own = null;
                }
                _next++;
                return true;
            }

            public StockWalk GetEnumerator() => this;
            IEnumerator<ShopEntry> IEnumerable<ShopEntry>.GetEnumerator() => this;
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this;
            object System.Collections.IEnumerator.Current => Current;
            void System.Collections.IEnumerator.Reset() => throw new NotSupportedException();
            public void Dispose() { }
        }

        /// The purchase intent (AC-S1, AC-S3). Nothing is paid unless every check passes.
        public static Reject Buy(Content c, CharacterState ch, ushort shopId, ushort id, Vector2 at, Vector2 altar, bool enemyNear, Element element)
        {
            ShopEntry? entry = null;
            foreach (var e in Stock(c, shopId)) if (e.Id == id) { entry = e; break; }
            if (entry == null) return Reject.NotForSale;
            if (Vector2.Distance(at, altar) > AltarReach) return Reject.TooFar;
            if (enemyNear) return Reject.EnemiesNear;

            var r = CanTake(c, ch, ref id, element);
            if (r != Reject.None) return r;
            if (ch.Gold < entry.Value.Price) return Reject.NoGold;

            ch.Gold -= entry.Value.Price;
            Take(c, ch, id);
            if (c.Weapon(id) is { } bought) Upgrade(c, ch, bought);
            return Reject.None;
        }

        /// T49 (AC-K4, SPEC-v3 §8): a weapon bought takes the slot of the lowest tier of its kind in the loadout, when that
        /// one is lower; the other slots stay as they were. Nothing of its kind in a slot: it is only owned.
        static void Upgrade(Content c, CharacterState ch, WeaponDef bought)
        {
            int at = -1;
            for (int i = 0; i < ch.Loadout.Length; i++)
                if (c.Weapon(ch.Loadout[i]) is { } w && w.Kind == bought.Kind && w.Tier < bought.Tier
                    && (at < 0 || w.Tier < c.Weapon(ch.Loadout[at]).Tier)) at = i;
            if (at >= 0) ch.Loadout[at] = bought.Id;
        }

        /// A chest's item (SPEC-v2 §13.4): what the altar would hand over, free. False when the character cannot take it.
        public static bool Give(Content c, CharacterState ch, ushort id, Element element)
        {
            if (CanTake(c, ch, ref id, element) != Reject.None) return false;
            Take(c, ch, id);
            return true;
        }

        /// Turns a spell set into the element's own spell, then checks the character has room for it and does not own it.
        static Reject CanTake(Content c, CharacterState ch, ref ushort id, Element element)
        {
            var set = c.SpellSet(id);
            if (set != null) { id = set.SpellFor(c, element); if (id == 0) return Reject.WrongElement; }
            if (c.Talisman(id) != null) return ch.Talisman == id ? Reject.AlreadyOwned : Reject.None;   // another one replaces it
            var item = c.Item(id);
            if (item != null) return ch.Count(item.Kind) >= item.StackLimit ? Reject.StackFull : Reject.None;
            if (c.Weapon(id) != null) return ch.Weapons.Contains(id) ? Reject.AlreadyOwned : Reject.None;
            var spell = c.Spell(id);
            if (spell == null) return Reject.NotForSale;
            if (spell.Element != element) return Reject.WrongElement;
            return ch.Spells.Contains(id) ? Reject.AlreadyOwned : Reject.None;
        }

        static void Take(Content c, CharacterState ch, ushort id)
        {
            var item = c.Item(id);
            if (c.Talisman(id) != null) ch.Talisman = id;
            else if (item != null) ch.Add(item.Kind);
            else if (c.Weapon(id) != null) ch.Weapons.Add(id);
            else
            {
                ch.Spells.Add(id);
                int free = Array.IndexOf(ch.SpellSlots, (ushort)0);   // no spell screen yet: the first empty E/R slot takes it
                if (free >= 0) ch.SpellSlots[free] = id;
            }
        }
    }
}
