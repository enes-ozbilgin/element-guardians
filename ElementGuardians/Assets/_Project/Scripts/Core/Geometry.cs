using System;
using System.Numerics;

namespace EG.Core
{
    /// 2D math on the combat plane (world XZ mapped to X,Y).
    public static class Geo
    {
        public static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        public static bool IsFinite(Vector2 v) => IsFinite(v.X) && IsFinite(v.Y);

        public static Vector2 Dir(float angleRad) => new((float)Math.Sin(angleRad), (float)Math.Cos(angleRad)); // 0 = +Z
        public static float Angle(Vector2 dir) => (float)Math.Atan2(dir.X, dir.Y);
        public const float Deg2Rad = (float)(Math.PI / 180.0);

        public static Vector2 SafeNormalize(Vector2 v, Vector2 fallback)
        {
            float len = v.Length();
            return len > 1e-5f ? v / len : fallback;
        }

        /// Earliest t in [0,1] where a point moving d0 -> d0 + dv comes within radius of the origin, or -1.
        public static float SweepToOrigin(Vector2 d0, Vector2 dv, float radius)
        {
            float c = Vector2.Dot(d0, d0) - radius * radius;
            if (c <= 0f) return 0f;                     // already overlapping
            float a = Vector2.Dot(dv, dv);
            if (a < 1e-9f) return -1f;
            float b = 2f * Vector2.Dot(d0, dv);
            float disc = b * b - 4f * a * c;
            if (disc < 0f) return -1f;
            float t = (-b - (float)Math.Sqrt(disc)) / (2f * a);
            return t >= 0f && t <= 1f ? t : -1f;
        }

        /// Circle moving p0 -> p1 against a static circle.
        public static float SweepCircle(Vector2 p0, Vector2 p1, float r, Vector2 center, float centerRadius)
            => SweepToOrigin(p0 - center, p1 - p0, r + centerRadius);

        /// Two circles both moving during the same tick.
        public static float SweepCircles(Vector2 a0, Vector2 a1, float ra, Vector2 b0, Vector2 b1, float rb)
            => SweepToOrigin(a0 - b0, (a1 - a0) - (b1 - b0), ra + rb);

        public static Vector2 ClosestOnSegment(Vector2 a, Vector2 b, Vector2 p, out float t)
        {
            Vector2 ab = b - a;
            float len2 = Vector2.Dot(ab, ab);
            t = len2 < 1e-9f ? 0f : Math.Clamp(Vector2.Dot(p - a, ab) / len2, 0f, 1f);
            return a + ab * t;
        }

        /// Even-odd test; the polygon may wind either way.
        public static bool InsidePolygon(Vector2[] poly, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                    inside = !inside;
            return inside;
        }

        public static float DistanceToSegment(Vector2 a, Vector2 b, Vector2 p) => Vector2.Distance(ClosestOnSegment(a, b, p, out _), p);

        /// Proper segment intersection; t along a0->a1, u along b0->b1.
        public static bool SegmentsIntersect(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1, out float t, out float u)
        {
            Vector2 r = a1 - a0, s = b1 - b0;
            float denom = Cross(r, s);
            t = u = 0f;
            if (Math.Abs(denom) < 1e-9f) return false;  // parallel: treated as no contact
            Vector2 qp = b0 - a0;
            t = Cross(qp, s) / denom;
            u = Cross(qp, r) / denom;
            return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
        }

        /// Smallest t in [0,1] along a0->a1 where the segment enters a circle, or -1.
        public static float SegmentCircleEnter(Vector2 a0, Vector2 a1, Vector2 center, float radius)
        {
            if (Vector2.DistanceSquared(a0, center) <= radius * radius) return 0f;
            return SweepToOrigin(a0 - center, a1 - a0, radius);
        }

        /// Closest approach between two segments (used for projectile path vs wall).
        public static float SegmentSegmentDistance(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1, out float tA)
        {
            if (SegmentsIntersect(a0, a1, b0, b1, out tA, out _)) return 0f;
            ClosestOnSegment(a0, a1, b0, out float t0);
            ClosestOnSegment(a0, a1, b1, out float t1);
            float[] d = { DistanceToSegment(b0, b1, a0), DistanceToSegment(b0, b1, a1), DistanceToSegment(a0, a1, b0), DistanceToSegment(a0, a1, b1) };
            float[] t = { 0f, 1f, t0, t1 };
            int best = 0;
            for (int i = 1; i < 4; i++) if (d[i] < d[best]) best = i;
            tA = t[best];
            return d[best];
        }

        /// Contact between two beams with width. Crossing beams meet at the intersection; beams aimed at each
        /// other (near-collinear, the common case) meet at the middle of their overlap. t is along a, u along b.
        public static bool BeamContact(Vector2 a0, Vector2 a1, float widthA, Vector2 b0, Vector2 b1, float widthB,
            out float t, out float u, out Vector2 point)
        {
            if (SegmentsIntersect(a0, a1, b0, b1, out t, out u)) { point = Vector2.Lerp(a0, a1, t); return true; }
            point = default;
            if (SegmentSegmentDistance(a0, a1, b0, b1, out _) > (widthA + widthB) * 0.5f) return false;
            ClosestOnSegment(a0, a1, b0, out float tb0);
            ClosestOnSegment(a0, a1, b1, out float tb1);
            t = (Math.Min(tb0, tb1) + Math.Max(tb0, tb1)) * 0.5f;
            point = Vector2.Lerp(a0, a1, t);
            ClosestOnSegment(b0, b1, point, out u);
            return true;
        }

        static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

        /// Ray from camera (origin, direction; 3D, Y up) onto the y = planeY combat plane. False if parallel or behind.
        public static bool RayToPlane(Vector3 origin, Vector3 dir, float planeY, out Vector2 hit)
        {
            hit = default;
            if (Math.Abs(dir.Y) < 1e-6f) return false;
            float t = (planeY - origin.Y) / dir.Y;
            if (t < 0f) return false;
            Vector3 p = origin + dir * t;
            hit = new Vector2(p.X, p.Z);
            return true;
        }
    }
}
