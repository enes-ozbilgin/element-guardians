using System;
using System.Collections.Generic;
using System.Numerics;

namespace EG.Core
{
    /// A wall segment with a thickness (m).
    public readonly struct WallSeg
    {
        public readonly Vector2 A, B; public readonly float Thickness;
        public WallSeg(Vector2 a, Vector2 b, float thickness) { A = a; B = b; Thickness = thickness; }
    }

    public enum ZoneKind : byte { Encounter = 0, Checkpoint = 1 }

    /// A circular area of a level (SPEC-v2 §13.1): an encounter, whose NPC group appears round its centre (half its
    /// radius out) when a player comes within the map's SpawnDistance, or a checkpoint, reached by walking in.
    public readonly struct Zone
    {
        public readonly ZoneKind Kind; public readonly Vector2 Center; public readonly float Radius;
        public readonly ushort[] Enemies;   // EnemyDef ids of an encounter's group
        public Zone(ZoneKind kind, Vector2 center, float radius, ushort[] enemies = null)
        {
            Kind = kind; Center = center; Radius = radius; Enemies = enemies ?? Array.Empty<ushort>();
        }
    }

    /// A breakable prop or a chest put on the map. Def: its PropDef / ChestDef id. Key: a chest's save key (0 for props).
    public readonly struct Placement
    {
        public readonly ushort Def; public readonly Vector2 Pos; public readonly int Key;
        public Placement(ushort def, Vector2 pos, int key = 0) { Def = def; Pos = pos; Key = key; }
    }

    /// An undirected edge of the waypoint graph.
    public readonly struct Link
    {
        public readonly int A, B;
        public Link(int a, int b) { A = a; B = b; }
    }

    /// A level's collision and navigation (SPEC-v2 §6.1, §13.1): the walkable polygon, rocks and walls, the boss arena
    /// ring and the waypoint graph. Baked from the scene by MapBaker (T30); the server reads only this, never the scene.
    /// The arena sits at the origin, so inside it every v1 arena rule (boss position, spawns, summon points) holds as is.
    public sealed class MapDef
    {
        public const int MaxWaypoints = 200;

        public ushort Id; public string Key;
        public Vector2[] Boundary = Array.Empty<Vector2>();   // walkable inside, either winding
        public Pillar[] Circles = Array.Empty<Pillar>();
        public WallSeg[] Walls = Array.Empty<WallSeg>();
        public Vector2 ArenaCenter; public float ArenaRadius;  // 0: no arena. The ring is a wall for NPCs only (SPEC-v2 §13.2)
        public Vector2[] Waypoints = Array.Empty<Vector2>();
        public Link[] Links = Array.Empty<Link>();
        public Vector2[] Spawns = Array.Empty<Vector2>();
        public Vector2[] MainPath = Array.Empty<Vector2>();   // start to arena gate, in order (camera, AI ally)
        public Zone[] Zones = Array.Empty<Zone>();
        /// How near a player comes to an encounter's centre when its group appears (SPEC-v4 §3.1): far enough that no
        /// living player's screen shows it (AC-DG1). Those this near a spawn appear on the level's first tick.
        public float SpawnDistance = 26f;
        public Placement[] Props = Array.Empty<Placement>();
        public Placement[] Chests = Array.Empty<Placement>();
        public Vector2 Altar; public ushort Shop;   // the Market Altar and the shop it is
        public float HpScale = 1f, DamageScale = 1f;  // this level's NPCs and boss: HP and damage dealt times these (SPEC-v2 §6.2: ×1.25, ×1.08 a biome)
        public Vector2 Gate;                        // the boss arena's gate
        public ushort Boss;                         // the arena's boss (BossDef id; 0: the content's default)

        /// A* over the waypoint graph from the waypoint nearest `from` to the one nearest `to`; the result ends at `to`.
        /// Empty when no route exists.
        public List<Vector2> FindPath(Vector2 from, Vector2 to)
        {
            if (Waypoints.Length > MaxWaypoints) throw new ArgumentException($"{Waypoints.Length} waypoints, at most {MaxWaypoints}");
            var path = new List<Vector2>();
            int start = Nearest(from), goal = Nearest(to);
            if (start < 0 || goal < 0) return path;

            int n = Waypoints.Length;
            var next = new List<int>[n];
            for (int i = 0; i < n; i++) next[i] = new List<int>();
            foreach (var l in Links) { next[l.A].Add(l.B); next[l.B].Add(l.A); }
            var cost = new float[n]; var came = new int[n]; var closed = new bool[n];
            for (int i = 0; i < n; i++) { cost[i] = float.MaxValue; came[i] = -1; }
            cost[start] = 0f;
            var open = new List<int> { start };
            while (open.Count > 0)
            {
                // note: linear scan for the best open node; fine at <= 200 nodes, a heap if maps ever grow
                int best = 0;
                for (int i = 1; i < open.Count; i++)
                    if (cost[open[i]] + Vector2.Distance(Waypoints[open[i]], Waypoints[goal]) < cost[open[best]] + Vector2.Distance(Waypoints[open[best]], Waypoints[goal])) best = i;
                int cur = open[best]; open.RemoveAt(best);
                if (cur == goal) break;
                closed[cur] = true;
                foreach (int nb in next[cur])
                {
                    if (closed[nb]) continue;
                    float c = cost[cur] + Vector2.Distance(Waypoints[cur], Waypoints[nb]);
                    if (c >= cost[nb]) continue;
                    cost[nb] = c; came[nb] = cur;
                    if (!open.Contains(nb)) open.Add(nb);
                }
            }
            if (cost[goal] == float.MaxValue) return path;
            for (int i = goal; i >= 0; i = came[i]) path.Add(Waypoints[i]);
            path.Reverse();
            path.Add(to);
            return path;
        }

        int Nearest(Vector2 p)
        {
            int best = -1; float bestD = float.MaxValue;
            for (int i = 0; i < Waypoints.Length; i++)
            {
                float d = Vector2.DistanceSquared(Waypoints[i], p);
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }
    }
}
