using System.Collections.Generic;
using UnityEngine;

namespace EG.Client
{
    /// Procedural mesh builders for stone-and-rune art direction (arena tiles, guardian fragments, spell shapes).
    public sealed class MeshBuilder
    {
        public readonly List<Vector3> V = new();
        public readonly List<Vector3> N = new();
        public readonly List<Vector2> UV = new();
        public readonly List<Color> C = new();
        public readonly List<int> T = new();
        /// Builders whose natural vertex order winds counter-clockwise (seen from outside) set this.
        public bool Flip;

        /// Flat-shaded triangle (own vertices) — faceted stone look. Front face = clockwise seen from the viewer.
        public void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            if (Flip) (b, c) = (c, b);
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            int i = V.Count;
            V.Add(a); V.Add(b); V.Add(c);
            N.Add(n); N.Add(n); N.Add(n);
            UV.Add(new Vector2(a.x + a.y, a.z + a.y)); UV.Add(new Vector2(b.x + b.y, b.z + b.y)); UV.Add(new Vector2(c.x + c.y, c.z + c.y));
            C.Add(col); C.Add(col); C.Add(col);
            T.Add(i); T.Add(i + 1); T.Add(i + 2);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col) { Tri(a, b, c, col); Tri(a, c, d, col); }

        /// Winding chosen from an outward direction instead of vertex order (caps, irregular faces).
        public void TriOut(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color col)
        {
            bool saved = Flip; Flip = false;
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f) Tri(a, c, b, col); else Tri(a, b, c, col);
            Flip = saved;
        }

        public void QuadOut(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Color col) { TriOut(a, b, c, outward, col); TriOut(a, c, d, outward, col); }

        public Mesh Build(string name)
        {
            var m = new Mesh { name = name, indexFormat = V.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.SetVertices(V); m.SetNormals(N); m.SetUVs(0, UV); m.SetColors(C); m.SetTriangles(T, 0);
            m.RecalculateBounds(); m.RecalculateTangents();
            return m;
        }
    }

    public static class Shapes
    {
        /// Irregular faceted rock: icosphere with seeded radial noise, flattened by `squash`.
        public static void Rock(MeshBuilder mb, Vector3 center, Vector3 size, int seed, float jag, Color col, Quaternion rot = default)
        {
            if (rot == default) rot = Quaternion.identity;
            var rng = new System.Random(seed);
            Ico(out var verts, out var faces, 1);
            var displaced = new Vector3[verts.Count];
            for (int i = 0; i < verts.Count; i++)
            {
                float k = 1f + ((float)rng.NextDouble() - 0.5f) * 2f * jag;
                // Plane cuts make chiselled facets instead of a blob.
                Vector3 v = verts[i] * k;
                v = new Vector3(Mathf.Clamp(v.x, -0.82f, 0.82f), Mathf.Clamp(v.y, -0.78f, 0.9f), Mathf.Clamp(v.z, -0.85f, 0.85f));
                displaced[i] = center + rot * Vector3.Scale(v, size);
            }
            foreach (var f in faces)
            {
                float shade = 0.9f + (float)rng.NextDouble() * 0.2f;
                mb.Tri(displaced[f.x], displaced[f.y], displaced[f.z], col * shade);
            }
        }

        /// Elongated faceted crystal (octahedron with a bevel ring).
        public static void Crystal(MeshBuilder mb, Vector3 center, float radius, float height, Color col, Quaternion rot, int sides = 6)
        {
            Vector3 top = center + rot * Vector3.up * height * 0.5f, bottom = center - rot * Vector3.up * height * 0.5f;
            var ring = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                ring[i] = center + rot * new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            }
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                mb.Tri(top, ring[j], ring[i], col);
                mb.Tri(bottom, ring[i], ring[j], col * 0.8f);
            }
        }

        /// Annular sector tile with a bevelled top (carved floor stone). Angles in radians around +Y, 0 = +Z.
        public static void Tile(MeshBuilder mb, float r0, float r1, float a0, float a1, float y, float h, float bevel, Color top, Color side, int steps = 4)
        {
            bool flip = mb.Flip; mb.Flip = !flip;
            Vector3 P(float r, float a, float yy) => new(Mathf.Sin(a) * r, yy, Mathf.Cos(a) * r);
            float ra0 = r0 + bevel, ra1 = r1 - bevel;
            float da = bevel / Mathf.Max(0.5f, (r0 + r1) * 0.5f);
            float b0 = a0 + da, b1 = a1 - da;
            for (int s = 0; s < steps; s++)
            {
                float t0 = s / (float)steps, t1 = (s + 1) / (float)steps;
                float aa = Mathf.Lerp(a0, a1, t0), ab = Mathf.Lerp(a0, a1, t1);
                float ia = Mathf.Lerp(b0, b1, t0), ib = Mathf.Lerp(b0, b1, t1);
                // top (inset)
                mb.Quad(P(ra0, ia, y + h), P(ra0, ib, y + h), P(ra1, ib, y + h), P(ra1, ia, y + h), top);
                // bevel ring
                mb.Quad(P(r1, aa, y + h - bevel), P(ra1, ia, y + h), P(ra1, ib, y + h), P(r1, ab, y + h - bevel), side * 1.05f);
                mb.Quad(P(r0, ab, y + h - bevel), P(ra0, ib, y + h), P(ra0, ia, y + h), P(r0, aa, y + h - bevel), side * 1.05f);
                // outer and inner walls
                mb.Quad(P(r1, aa, y), P(r1, aa, y + h - bevel), P(r1, ab, y + h - bevel), P(r1, ab, y), side);
                mb.Quad(P(r0, ab, y), P(r0, ab, y + h - bevel), P(r0, aa, y + h - bevel), P(r0, aa, y), side);
            }
            // end caps (walls at a0 and a1 plus their bevel strips), oriented along the angular direction
            Vector3 out0 = -new Vector3(Mathf.Cos(a0), 0f, -Mathf.Sin(a0)), out1 = new Vector3(Mathf.Cos(a1), 0f, -Mathf.Sin(a1));
            mb.QuadOut(P(r0, a0, y), P(r0, a0, y + h - bevel), P(r1, a0, y + h - bevel), P(r1, a0, y), out0, side);
            mb.QuadOut(P(r0, a0, y + h - bevel), P(ra0, b0, y + h), P(ra1, b0, y + h), P(r1, a0, y + h - bevel), out0 + Vector3.up, side * 1.05f);
            mb.QuadOut(P(r0, a1, y), P(r0, a1, y + h - bevel), P(r1, a1, y + h - bevel), P(r1, a1, y), out1, side);
            mb.QuadOut(P(r0, a1, y + h - bevel), P(ra0, b1, y + h), P(ra1, b1, y + h), P(r1, a1, y + h - bevel), out1 + Vector3.up, side * 1.05f);
            mb.Flip = flip;
        }

        /// Surface of revolution from a (radius, height) profile. Smooth-ish via many segments; flat shaded facets.
        public static void Lathe(MeshBuilder mb, Vector3 origin, IList<Vector2> profile, int segments, Color col, float twist = 0f, float wobble = 0f, int seed = 0)
        {
            bool flip = mb.Flip; mb.Flip = !flip;
            var rng = new System.Random(seed);
            var noise = new float[segments];
            for (int i = 0; i < segments; i++) noise[i] = 1f + ((float)rng.NextDouble() - 0.5f) * wobble;
            Vector3 P(int i, int k)
            {
                float a = (i % segments) * Mathf.PI * 2f / segments + twist * profile[k].y;
                float r = profile[k].x * noise[i % segments];
                return origin + new Vector3(Mathf.Sin(a) * r, profile[k].y, Mathf.Cos(a) * r);
            }
            for (int k = 0; k < profile.Count - 1; k++)
                for (int i = 0; i < segments; i++)
                    mb.Quad(P(i, k), P(i, k + 1), P(i + 1, k + 1), P(i + 1, k), col);
            mb.Flip = flip;
        }

        /// Broken torus arc (rune ring segment) lying in the local XZ plane.
        public static void Arc(MeshBuilder mb, Transform space, float radius, float thickness, float width, float a0, float a1, Color col, int steps = 10)
        {
            bool flip = mb.Flip; mb.Flip = !flip;
            for (int s = 0; s < steps; s++)
            {
                float t0 = Mathf.Lerp(a0, a1, s / (float)steps), t1 = Mathf.Lerp(a0, a1, (s + 1) / (float)steps);
                Vector3 Pt(float a, float dr, float dy) => new(Mathf.Sin(a) * (radius + dr), dy, Mathf.Cos(a) * (radius + dr));
                float hw = width * 0.5f, ht = thickness * 0.5f;
                mb.Quad(Pt(t0, -hw, ht), Pt(t1, -hw, ht), Pt(t1, hw, ht), Pt(t0, hw, ht), col);          // top
                mb.Quad(Pt(t0, hw, -ht), Pt(t1, hw, -ht), Pt(t1, -hw, -ht), Pt(t0, -hw, -ht), col * 0.7f); // bottom
                mb.Quad(Pt(t0, hw, ht), Pt(t1, hw, ht), Pt(t1, hw, -ht), Pt(t0, hw, -ht), col * 0.9f);    // outer
                mb.Quad(Pt(t0, -hw, -ht), Pt(t1, -hw, -ht), Pt(t1, -hw, ht), Pt(t0, -hw, ht), col * 0.85f); // inner
            }
            Vector3 E(float a, float dr, float dy) => new(Mathf.Sin(a) * (radius + dr), dy, Mathf.Cos(a) * (radius + dr));
            float w = width * 0.5f, th = thickness * 0.5f;
            Vector3 cap0 = -new Vector3(Mathf.Cos(a0), 0f, -Mathf.Sin(a0)), cap1 = new Vector3(Mathf.Cos(a1), 0f, -Mathf.Sin(a1));
            mb.QuadOut(E(a0, -w, -th), E(a0, -w, th), E(a0, w, th), E(a0, w, -th), cap0, col * 0.8f);
            mb.QuadOut(E(a1, w, -th), E(a1, w, th), E(a1, -w, th), E(a1, -w, -th), cap1, col * 0.8f);
            mb.Flip = flip;
        }

        public static void Ico(out List<Vector3> verts, out List<Vector3Int> faces, int subdivisions)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            verts = new List<Vector3>
            {
                new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0), new(0, -1, t), new(0, 1, t),
                new(0, -1, -t), new(0, 1, -t), new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1),
            };
            for (int i = 0; i < verts.Count; i++) verts[i] = verts[i].normalized;
            faces = new List<Vector3Int>
            {
                new(0, 11, 5), new(0, 5, 1), new(0, 1, 7), new(0, 7, 10), new(0, 10, 11), new(1, 5, 9), new(5, 11, 4), new(11, 10, 2),
                new(10, 7, 6), new(7, 1, 8), new(3, 9, 4), new(3, 4, 2), new(3, 2, 6), new(3, 6, 8), new(3, 8, 9), new(4, 9, 5),
                new(2, 4, 11), new(6, 2, 10), new(8, 6, 7), new(9, 8, 1),
            };
            for (int s = 0; s < subdivisions; s++)
            {
                var cache = new Dictionary<long, int>();
                var vs = verts;
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (cache.TryGetValue(key, out int m)) return m;
                    vs.Add(((vs[a] + vs[b]) * 0.5f).normalized);
                    return cache[key] = vs.Count - 1;
                }
                var next = new List<Vector3Int>();
                foreach (var f in faces)
                {
                    int a = Mid(f.x, f.y), b = Mid(f.y, f.z), c = Mid(f.z, f.x);
                    next.Add(new Vector3Int(f.x, a, c)); next.Add(new Vector3Int(f.y, b, a));
                    next.Add(new Vector3Int(f.z, c, b)); next.Add(new Vector3Int(a, b, c));
                }
                faces = next;
            }
        }

        public static GameObject Spawn(string name, Mesh mesh, Material mat, Transform parent, bool shadows = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }
    }
}
