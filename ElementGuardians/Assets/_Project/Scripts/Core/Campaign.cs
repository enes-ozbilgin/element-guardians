using System;
using System.Collections.Generic;

namespace EG.Core
{
    /// The campaign's levels in biome order (SPEC-v2 §6.2): the content's maps, by id.
    public sealed class Campaign
    {
        public readonly MapDef[] Levels;

        public Campaign(Content c)
        {
            var maps = new List<MapDef>(c.Maps.Values);
            maps.Sort((a, b) => a.Id.CompareTo(b.Id));
            Levels = maps.ToArray();
        }

        /// How many biomes the party may enter: the furthest any of them has opened, so a friend can bring you along.
        public int Open(IEnumerable<CharacterState> party)
        {
            int n = 1;
            foreach (var ch in party) n = Math.Max(n, ch.UnlockedBiomes);
            return Math.Min(n, Levels.Length);
        }

        /// A level's element (SPEC-v3 §5.2): the one most of its encounter NPCs and boss phases have; None for the arena (null).
        public static Element ElementOf(Content c, MapDef map)
        {
            if (map == null) return Element.None;
            var count = new Dictionary<Element, int>();
            void Add(Element e) { if (e != Element.None) count[e] = count.TryGetValue(e, out var n) ? n + 1 : 1; }
            foreach (var z in map.Zones) if (z.Enemies != null) foreach (var id in z.Enemies) Add(c.Enemy(id)?.Element ?? Element.None);
            if (map.Boss != 0) foreach (var p in c.BossOf(map.Boss).Phases) Add(p.Element);
            Element best = Element.None; int top = 0;
            foreach (var kv in count) if (kv.Value > top || (kv.Value == top && kv.Key < best)) { best = kv.Key; top = kv.Value; }
            return best;
        }
    }
}
