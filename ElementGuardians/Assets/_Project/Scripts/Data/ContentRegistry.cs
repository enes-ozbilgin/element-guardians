using System;
using System.Collections.Generic;
using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [Serializable]
    public sealed class ArenaData
    {
        public float Radius = 11f;
        public Vector3[] Pillars = Array.Empty<Vector3>();   // x, z, radius
        public Vector2[] Spawns = { new(-3f, -6f), new(3f, -6f) };
        public Vector2 BossPosition = new(0f, 2f);
        public Vector2 Altar = new(0f, -9f);

        public ArenaDef ToCore()
        {
            var pillars = new Pillar[Pillars.Length];
            for (int i = 0; i < Pillars.Length; i++) pillars[i] = new Pillar(new System.Numerics.Vector2(Pillars[i].x, Pillars[i].y), Pillars[i].z);
            var spawns = new System.Numerics.Vector2[Spawns.Length];
            for (int i = 0; i < Spawns.Length; i++) spawns[i] = new System.Numerics.Vector2(Spawns[i].x, Spawns[i].y);
            return new ArenaDef { Radius = Radius, Pillars = pillars, Spawns = spawns, BossPosition = new System.Numerics.Vector2(BossPosition.x, BossPosition.y),
                Altar = new System.Numerics.Vector2(Altar.x, Altar.y) };
        }
    }

    /// Root of all game data. Loaded identically by server and clients; its hash is the compatibility check.
    [CreateAssetMenu(menuName = "EG/Content Registry")]
    public sealed class ContentRegistry : ScriptableObject
    {
        public const string ResourcePath = "ContentRegistry";

        public PlayerStatsDef Player = new();
        public ProgressionDef Progression = new();
        public ArenaData Arena = new();
        [Tooltip("SPEC-v4 §5.2: a swing's, a charge's and a boss's area attack's telegraph from the ground it marks.")]
        public TelegraphRules Telegraphs = new();
        public BossAsset Boss;
        [Tooltip("Attacker × defender element multipliers (SPEC-v3 §5.1).")]
        public AffinityAsset Affinity;
        [Tooltip("Counter attacks every boss shares (SPEC-v2 §4.3).")]
        public List<BossAttackAsset> Counters = new();
        public List<ElementAsset> Elements = new();
        public List<SpellAsset> Spells = new();
        public List<StatusAsset> Statuses = new();
        public List<WeaponAsset> Weapons = new();
        public List<EnemyAsset> Enemies = new();
        public List<ItemAsset> Items = new();
        public List<TalismanAsset> Talismans = new();
        public List<ShopAsset> Shops = new();
        public List<SpellSetAsset> SpellSets = new();
        [Tooltip("Levels baked from their scenes by EG/Bake Map. Their props and chests join the content from here.")]
        public List<MapAsset> Maps = new();
        [Tooltip("The arena test bed's altar sells this shop (the campaign takes its shop from the map).")]
        public ShopAsset ArenaShop;
        [Tooltip("Ids that were used by removed content and must never be reused.")]
        public List<ushort> RetiredIds = new();

        public static ContentRegistry Load() => Resources.Load<ContentRegistry>(ResourcePath);

        public Content Build()
        {
            var c = new Content { Player = Player, Arena = Arena.ToCore(), Progression = Progression };
            foreach (var s in Statuses) c.Add(s.Def);
            foreach (var s in Spells) c.Add(s.Def);
            foreach (var e in Elements) c.Add(e.Def);
            foreach (var w in Weapons) c.Add(w.Def);
            foreach (var a in Counters) c.Add(a.Def);
            foreach (var e in Enemies) c.Add(Timed(e.Def));
            foreach (var i in Items) c.Add(i.Def);
            foreach (var t in Talismans) c.Add(t.Def);
            foreach (var s in Shops) c.Add(s.Def);
            foreach (var s in SpellSets) c.Add(s.Def);
            foreach (var m in Maps)
            {
                foreach (var p in m.Props) if (p.Prop != null && c.Prop(p.Prop.Def.Id) == null) c.Add(p.Prop.Def);
                foreach (var ch in m.Chests) if (ch.Chest != null && c.Chest(ch.Chest.Def.Id) == null) c.Add(ch.Chest.Def);
                c.Add(m.ToCore());
            }
            if (Affinity != null) c.Affinity = Affinity.Def;
            c.Arena.Shop = ArenaShop != null ? ArenaShop.Def.Id : (ushort)0;
            c.Counters = Ids(Counters);
            if (Boss != null) c.Boss = BossOf(Boss, c);
            foreach (var m in Maps)
                if (m.Boss != null && !c.Bosses.ContainsKey(m.Boss.Def.Id)) c.Add(BossOf(m.Boss, c));
            return c;
        }

        /// A copy of the boss's rules with its attack lists as ids (the asset is never mutated); its attacks join the content.
        BossDef BossOf(BossAsset asset, Content c)
        {
            var def = JsonUtility.FromJson<BossDef>(JsonUtility.ToJson(asset.Def));
            for (int i = 0; i < asset.Phases.Count; i++)
            {
                foreach (var a in asset.Phases[i].Attacks) if (!c.Attacks.ContainsKey(a.Def.Id)) c.Add(Timed(a.Def, def.BodyRadius));
                def.Phases[i].Attacks = Ids(asset.Phases[i].Attacks);
            }
            return def;
        }

        /// SPEC-v4 §5.2 (T99): a swing's or a charge's windup and a boss's own area attack's telegraph by the ground they mark
        /// (Telegraphs), on a copy; the rest as they are. The counters every boss shares join first, so they stay their own.
        EnemyDef Timed(EnemyDef d)
        {
            float w = Telegraphs.Windup(d);
            if (w == d.Windup) return d;
            var copy = JsonUtility.FromJson<EnemyDef>(JsonUtility.ToJson(d));
            copy.Windup = w;
            return copy;
        }

        BossAttackDef Timed(BossAttackDef d, float bodyRadius)
        {
            float t = Telegraphs.Telegraph(d, bodyRadius);
            if (t == d.Telegraph) return d;
            var copy = JsonUtility.FromJson<BossAttackDef>(JsonUtility.ToJson(d));
            copy.Telegraph = t;
            return copy;
        }

        /// The boss asset behind a BossDef id (0: the arena's), for its model.
        public BossAsset BossAssetOf(ushort id)
        {
            if (id != 0) foreach (var m in Maps) if (m.Boss != null && m.Boss.Def.Id == id) return m.Boss;
            return Boss;
        }

        public Color ColorOf(Element e)
        {
            foreach (var el in Elements) if (el.Def.Element == e) return el.Color;
            return new Color(0.75f, 0.55f, 1f);   // arcane (boss)
        }

        static ushort[] Ids(List<BossAttackAsset> list)
        {
            var ids = new ushort[list.Count];
            for (int i = 0; i < list.Count; i++) ids[i] = list[i].Def.Id;
            return ids;
        }
    }
}
