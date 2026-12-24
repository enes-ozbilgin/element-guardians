using System;
using EG.Core;
using UnityEngine;

namespace EG.Data
{
    public enum MarkerKind { Boundary, Obstacle, Arena, Spawn, Waypoint, MainPath, Zone, Prop, Chest, Altar, Gate }

    /// Tells MapBaker what a scene object is (SPEC-v2 §13.1). Boundary and MainPath: the child transforms, in order.
    /// Obstacle: every sphere and capsule collider on it and below it. Arena and Zone: a circle of Radius around it.
    /// Spawn, Waypoint, Prop, Chest, Altar, Gate: its position (spawns and chests in hierarchy order).
    /// The Arena marker must sit at the world origin: inside the ring the v1 arena rules apply unchanged.
    public sealed class MapMarker : MonoBehaviour
    {
        public MarkerKind Kind;
        public float Radius = 5f;
        public ZoneKind Zone;
        public EnemyAsset[] Enemies = Array.Empty<EnemyAsset>();   // Zone (encounter): the group that appears when a player walks in
        public MapMarker[] Links = Array.Empty<MapMarker>();   // Waypoint: its neighbours (one side is enough)
        public PropAsset Prop;
        public ChestAsset Chest;
        public ShopAsset Shop;                                 // Altar
    }
}
