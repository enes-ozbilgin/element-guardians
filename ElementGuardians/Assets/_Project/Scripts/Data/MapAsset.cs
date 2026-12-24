using System;
using EG.Core;
using UnityEngine;
using V2 = System.Numerics.Vector2;

namespace EG.Data
{
    [Serializable] public struct WallData { public Vector2 A, B; public float Thickness; }
    [Serializable] public struct ZoneData { public ZoneKind Kind; public Vector2 Center; public float Radius; public ushort[] Enemies; }
    [Serializable] public struct PropPlace { public PropAsset Prop; public Vector2 Pos; }
    [Serializable] public struct ChestPlace { public ChestAsset Chest; public Vector2 Pos; }

    /// A level, baked from its scene by MapBaker (T30); edit the scene and bake again rather than this asset.
    /// Positions are on the combat plane: x = world x, y = world z.
    [CreateAssetMenu(menuName = "EG/Map")]
    public sealed class MapAsset : ScriptableObject
    {
        public const int ChestsPerMap = 100;

        public ushort Id; public string Key;
        public Vector2[] Boundary = Array.Empty<Vector2>();
        public Vector3[] Circles = Array.Empty<Vector3>();   // x, z, radius
        public WallData[] Walls = Array.Empty<WallData>();
        public Vector2 ArenaCenter; public float ArenaRadius;
        [Tooltip("This level's NPCs and boss: HP and damage dealt times these (SPEC-v2 §6.2: ×1.25 and ×1.08 a biome).")]
        public float HpScale = 1f, DamageScale = 1f;
        public Vector2[] Waypoints = Array.Empty<Vector2>();
        public Vector2Int[] Links = Array.Empty<Vector2Int>();
        public Vector2[] Spawns = Array.Empty<Vector2>();
        public Vector2[] MainPath = Array.Empty<Vector2>();
        public ZoneData[] Zones = Array.Empty<ZoneData>();
        [Tooltip("An encounter's group appears when a player comes this near its centre (m): off every screen (SPEC-v4 §3.1, AC-DG1).")]
        public float SpawnDistance = 26f;
        public PropPlace[] Props = Array.Empty<PropPlace>();
        public ChestPlace[] Chests = Array.Empty<ChestPlace>();
        public Vector2 Altar; public ShopAsset Shop;
        public Vector2 Gate;
        [Tooltip("The scene the client loads for this level's look (the server never loads it).")]
        public string Scene;
        public BiomeAsset Biome;   // its light and palette
        public BossAsset Boss;     // who waits in the arena

        /// A chest's save key, unique across the campaign (AC-T1).
        // note: keyed by hierarchy order, so reordering a map's chests re-keys them; a per-marker id if maps change after release
        public static int ChestKey(ushort mapId, int index) => mapId * ChestsPerMap + index + 1;

        public MapDef ToCore()
        {
            static V2 V(Vector2 v) => new(v.x, v.y);
            var chests = new Placement[Chests.Length];
            for (int i = 0; i < chests.Length; i++)
                chests[i] = new Placement(Chests[i].Chest != null ? Chests[i].Chest.Def.Id : (ushort)0, V(Chests[i].Pos), ChestKey(Id, i));
            return new MapDef
            {
                Id = Id, Key = Key,
                Boundary = Array.ConvertAll(Boundary, V),
                Circles = Array.ConvertAll(Circles, c => new Pillar(new V2(c.x, c.y), c.z)),
                Walls = Array.ConvertAll(Walls, w => new WallSeg(V(w.A), V(w.B), w.Thickness)),
                ArenaCenter = V(ArenaCenter), ArenaRadius = ArenaRadius, HpScale = HpScale, DamageScale = DamageScale,
                Waypoints = Array.ConvertAll(Waypoints, V),
                Links = Array.ConvertAll(Links, l => new Link(l.x, l.y)),
                Spawns = Array.ConvertAll(Spawns, V),
                MainPath = Array.ConvertAll(MainPath, V),
                Zones = Array.ConvertAll(Zones, z => new Zone(z.Kind, V(z.Center), z.Radius, z.Enemies)), SpawnDistance = SpawnDistance,
                Props = Array.ConvertAll(Props, p => new Placement(p.Prop != null ? p.Prop.Def.Id : (ushort)0, V(p.Pos))),
                Chests = chests,
                Altar = V(Altar), Shop = Shop != null ? Shop.Def.Id : (ushort)0,
                Gate = V(Gate),
                Boss = Boss != null ? Boss.Def.Id : (ushort)0,
            };
        }
    }
}
