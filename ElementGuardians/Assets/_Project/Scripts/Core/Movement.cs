using System;
using System.Collections.Generic;
using System.Numerics;

namespace EG.Core
{
    public static class Movement
    {
        /// One step through everything that blocks (T75, AC-F3): the arena's pillars and rim or the level's shapes, the
        /// boss's body, the rune wall once the arena is sealed (not for NPCs), every prop still standing, and for players a
        /// glacier wall. The sim's Walk and the client's prediction (T76) both call this, so the two paths agree to the bit.
        public static Vector2 StepWorld(Vector2 pos, Vector2 velocity, float dt, float radius, bool npc, ArenaDef arena, MapDef map,
            bool sealedArena, Vector2 bossPos, float bossRadius, List<Prop> props, List<Wall> walls)
        {
            Vector2 p;
            if (map == null) p = Step(pos, velocity, dt, radius, arena, bossPos, bossRadius);
            else
            {
                p = Step(pos, velocity, dt, radius, map, npc);
                if (bossRadius > 0f) p = PushOut(p, radius, bossPos, bossRadius);   // 0: the boss stepping itself
                if (sealedArena && !npc) p = ClampInside(p, map.ArenaRadius - radius);   // the rune wall closes behind the party
            }
            foreach (var pr in props) if (!pr.Dead) p = PushOut(p, radius, pr.Pos, pr.Radius);
            if (!npc) foreach (var w in walls) if (!w.Dead && w.Team == Team.Boss) p = PushOffSegment(p, radius + w.HalfThickness, w.A, w.B, pos);   // a glacier wall
            return p;
        }

        /// Moves a circle on the combat plane and resolves pillars, the boss body and the arena rim.
        /// Players never collide with each other (co-op: no body blocking).
        public static Vector2 Step(Vector2 pos, Vector2 velocity, float dt, float radius, ArenaDef arena, Vector2 bossPos, float bossRadius)
        {
            Vector2 p = pos + velocity * dt;
            foreach (var pillar in arena.Pillars) p = PushOut(p, radius, pillar.Center, pillar.Radius);
            if (bossRadius > 0f) p = PushOut(p, radius, bossPos, bossRadius);
            return ClampInside(p, arena.Radius - radius);
        }

        /// The same move on a level map (SPEC-v2 §6.1): rocks and walls push out, the walkable polygon holds you in
        /// (sliding along its edge), and for NPCs the boss arena ring is a wall from either side (SPEC-v2 §13.2).
        public static Vector2 Step(Vector2 pos, Vector2 velocity, float dt, float radius, MapDef map, bool npc)
        {
            Vector2 p = pos + velocity * dt;
            for (int pass = 0; pass < 2; pass++)   // two passes settle a corner between two shapes
            {
                foreach (var c in map.Circles) p = PushOut(p, radius, c.Center, c.Radius);
                foreach (var w in map.Walls) p = PushOffSegment(p, radius + w.Thickness * 0.5f, w.A, w.B, pos);
                p = KeepInside(p, radius, map.Boundary, pos);
                if (npc && map.ArenaRadius > 0f)
                {
                    bool wasInside = Vector2.Distance(pos, map.ArenaCenter) < map.ArenaRadius;
                    Vector2 d = p - map.ArenaCenter; float len = d.Length();
                    Vector2 n = len > 1e-5f ? d / len : Geo.SafeNormalize(pos - map.ArenaCenter, new Vector2(0f, -1f));
                    if (!wasInside && len < map.ArenaRadius + radius) p = map.ArenaCenter + n * (map.ArenaRadius + radius);
                    else if (wasInside && len > map.ArenaRadius - radius) p = map.ArenaCenter + n * (map.ArenaRadius - radius);
                }
            }
            return p;
        }

        internal static Vector2 PushOffSegment(Vector2 p, float clearance, Vector2 a, Vector2 b, Vector2 from)
        {
            Vector2 c = Geo.ClosestOnSegment(a, b, p, out _);
            Vector2 d = p - c; float len = d.Length();
            if (len >= clearance) return p;
            Vector2 n = len > 1e-5f ? d / len : Geo.SafeNormalize(from - c, new Vector2(0f, -1f));
            return c + n * clearance;
        }

        /// Pulls a point back inside the walkable polygon, at least `radius` from every edge.
        static Vector2 KeepInside(Vector2 p, float radius, Vector2[] poly, Vector2 from)
        {
            if (poly.Length < 3) return p;
            if (!Geo.InsidePolygon(poly, p))
            {
                // Outside: the nearest point on the boundary, then step in along that edge's inward side.
                float best = float.MaxValue; Vector2 at = p, edgeA = poly[0], edgeB = poly[1];
                for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                {
                    Vector2 c = Geo.ClosestOnSegment(poly[j], poly[i], p, out _);
                    float d = Vector2.DistanceSquared(c, p);
                    if (d < best) { best = d; at = c; edgeA = poly[j]; edgeB = poly[i]; }
                }
                p = at + Inward(poly, edgeA, edgeB) * radius;
            }
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                Vector2 c = Geo.ClosestOnSegment(poly[j], poly[i], p, out _);
                if (Vector2.Distance(c, p) < radius) p = c + Inward(poly, poly[j], poly[i]) * radius;
            }
            return p;
        }

        /// The unit normal of edge a→b that points into the polygon.
        static Vector2 Inward(Vector2[] poly, Vector2 a, Vector2 b)
        {
            float area = 0f;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++) area += poly[j].X * poly[i].Y - poly[i].X * poly[j].Y;
            Vector2 e = Geo.SafeNormalize(b - a, new Vector2(1f, 0f));
            return area > 0f ? new Vector2(-e.Y, e.X) : new Vector2(e.Y, -e.X);   // counter-clockwise: left side is inside
        }

        public static Vector2 ClampInside(Vector2 p, float maxRadius)
        {
            float len = p.Length();
            return len > maxRadius ? p * (maxRadius / len) : p;
        }

        internal static Vector2 PushOut(Vector2 p, float r, Vector2 center, float centerRadius)
        {
            Vector2 d = p - center;
            float min = r + centerRadius;
            float len = d.Length();
            if (len >= min) return p;
            Vector2 n = len > 1e-5f ? d / len : new Vector2(0f, -1f);
            return center + n * min;
        }
    }
}
