using EG.Client;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// Every generated triangle must face outward (front = clockwise in Unity). An inverted mesh is culled from the
    /// camera side and shows its dark interior — the bug that made the first arena capture look black.
    public class ShapeWindingTests
    {
        static float OutwardRatio(MeshBuilder mb, System.Func<Vector3, Vector3> insidePoint)
        {
            int ok = 0, total = 0;
            for (int i = 0; i < mb.T.Count; i += 3)
            {
                Vector3 a = mb.V[mb.T[i]], b = mb.V[mb.T[i + 1]], c = mb.V[mb.T[i + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-10f) continue;
                Vector3 center = (a + b + c) / 3f;
                total++;
                if (Vector3.Dot(n, center - insidePoint(center)) > 0f) ok++;
            }
            return total == 0 ? 0f : ok / (float)total;
        }

        [Test] public void FloorTileFacesOutward()
        {
            var mb = new MeshBuilder();
            Shapes.Tile(mb, 3f, 6f, 0.2f, 0.9f, -0.25f, 0.25f, 0.06f, Color.white, Color.gray);
            Vector3 centroid = Vector3.zero; foreach (var v in mb.V) centroid += v; centroid /= mb.V.Count;
            Assert.AreEqual(1f, OutwardRatio(mb, _ => centroid), 1e-6f);
            // The top must face the camera (up).
            int up = 0;
            for (int i = 0; i < mb.T.Count; i += 3)
            {
                Vector3 a = mb.V[mb.T[i]], b = mb.V[mb.T[i + 1]], c = mb.V[mb.T[i + 2]];
                if (Mathf.Abs(a.y) < 1e-4f && Mathf.Abs(b.y) < 1e-4f && Mathf.Abs(c.y) < 1e-4f && Vector3.Cross(b - a, c - a).y > 0f) up++;
            }
            Assert.Greater(up, 0);
        }

        [Test] public void PillarFacesOutward()
        {
            var mb = new MeshBuilder();
            Shapes.Lathe(mb, Vector3.zero, new[] { new Vector2(1f, 0f), new Vector2(0.8f, 1f), new Vector2(0.8f, 4f), new Vector2(0.01f, 4.2f) }, 8, Color.white);
            Assert.Greater(OutwardRatio(mb, p => new Vector3(0f, p.y, 0f)), 0.98f);
        }

        [Test] public void RuneArcFacesOutward()
        {
            var mb = new MeshBuilder();
            Shapes.Arc(mb, null, 1.6f, 0.1f, 0.16f, 0.3f, 1.4f, Color.white);
            // Inside point: the arc centreline at the triangle's angle, kept strictly inside the arc so caps get a direction.
            Assert.AreEqual(1f, OutwardRatio(mb, p =>
            {
                float a = Mathf.Clamp(Mathf.Atan2(p.x, p.z), 0.3f + 0.02f, 1.4f - 0.02f);
                return new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * 1.6f;
            }), 1e-6f);
        }

        [Test] public void RockAndCrystalFaceOutward()
        {
            var mb = new MeshBuilder();
            Shapes.Rock(mb, Vector3.zero, Vector3.one, 3, 0.2f, Color.white);
            Assert.Greater(OutwardRatio(mb, _ => Vector3.zero), 0.98f);
            var cb = new MeshBuilder();
            Shapes.Crystal(cb, Vector3.zero, 0.4f, 1.2f, Color.white, Quaternion.identity);
            Assert.AreEqual(1f, OutwardRatio(cb, _ => Vector3.zero), 1e-6f);
        }
    }
}
