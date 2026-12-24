using EG.Core;
using UnityEngine;

namespace EG.Client
{
    /// Weapon looks (SPEC-v2 §3): carved rune-stone sword, floating grimoire, and the melee slash/lunge marks.
    /// Everything is procedural, in the same stone language as the arena; the rune glow takes the caster's element colour.
    public static class WeaponViews
    {
        static readonly Color Stone = new(0.5f, 0.49f, 0.52f), StoneDark = new(0.3f, 0.29f, 0.32f), Leather = new(0.28f, 0.2f, 0.16f);
        static Mesh _sword, _swordRunes, _book, _bookRunes, _staff, _staffCrystal;

        /// Right-hand sword. Pivot at the grip, blade along local +Y, about 1.15 m long.
        public static GameObject Sword(Transform parent, Color rune)
        {
            var go = Shapes.Spawn("Sword", _sword ??= BuildSword(), Vfx.Mat("M_Stone"), parent);
            var glow = Shapes.Spawn("Runes", _swordRunes ??= BuildSwordRunes(), Vfx.Mat("M_RuneGlow"), go.transform, shadows: false);
            Vfx.SetColor(glow.GetComponent<MeshRenderer>(), rune * 1.8f);
            return go;
        }

        /// Rune staff: carved stone shaft with a glowing crystal head. Pivot at the grip, shaft along local +Y.
        public static GameObject Staff(Transform parent, Color rune)
        {
            var go = Shapes.Spawn("Staff", _staff ??= BuildStaff(), Vfx.Mat("M_Stone"), parent);
            var glow = Shapes.Spawn("Crystal", _staffCrystal ??= BuildStaffCrystal(), Vfx.Mat("M_RuneGlow"), go.transform, shadows: false);
            Vfx.SetColor(glow.GetComponent<MeshRenderer>(), rune * 1.8f);
            return go;
        }

        /// Grimoire that floats beside the caster's off hand.
        public static GameObject Book(Transform parent, Color rune)
        {
            var go = Shapes.Spawn("Book", _book ??= BuildBook(), Vfx.Mat("M_StoneDark"), parent);
            var glow = Shapes.Spawn("Runes", _bookRunes ??= BuildBookRunes(), Vfx.Mat("M_RuneGlow"), go.transform, shadows: false);
            Vfx.SetColor(glow.GetComponent<MeshRenderer>(), rune * 1.2f);
            return go;
        }

        /// Flat ring sector on the ground (y = 0), centred on +Z: exactly the server's melee sector (reach, arc).
        public static Mesh SlashSector(float reach, float arcDeg, int steps = 16)
        {
            const float inner = 0.35f;
            var mb = new MeshBuilder();
            float half = arcDeg * 0.5f * Mathf.Deg2Rad;
            for (int i = 0; i < steps; i++)
            {
                float a0 = Mathf.Lerp(-half, half, i / (float)steps), a1 = Mathf.Lerp(-half, half, (i + 1) / (float)steps);
                Vector3 P(float a, float r) => new(Mathf.Sin(a) * r, 0f, Mathf.Cos(a) * r);
                mb.QuadOut(P(a0, inner), P(a0, reach), P(a1, reach), P(a1, inner), Vector3.up, Color.white);
            }
            var m = mb.Build("SlashSector");
            m.uv = new Vector2[m.vertexCount];
            for (int i = 0; i < m.uv.Length; i++) m.uv[i] = new Vector2(0.5f, 0.5f);   // solid centre of the decal texture
            return m;
        }

        /// Ground mark for a melee cast, fading in 0.25 s. Lunges draw a streak along the dash instead of a sector.
        public static void Slash(Transform root, SpellDef s, Vector2 at, Vector2 dir, Color c)
        {
            var from = new Vector3(at.x, 0.04f, at.y);
            var forward = new Vector3(dir.x, 0f, dir.y);
            MeshRenderer r;
            if (s.Lunge > 0f)
            {
                r = Vfx.StripRenderer("Lunge", root, Vfx.Mat("M_DecalAdd"));
                Vfx.Strip(r.transform, from, from + forward.normalized * s.Lunge, s.Range * 2f);
            }
            else
            {
                var go = Shapes.Spawn("Slash", SlashSector(s.Range, s.ArcDeg), Vfx.Mat("M_DecalAdd"), root, shadows: false);
                go.transform.SetPositionAndRotation(from, forward.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(forward) : Quaternion.identity);
                r = go.GetComponent<MeshRenderer>();
            }
            r.gameObject.AddComponent<Fade>().Begin(r, c * 1.6f, 0.3f);
        }

        // ---------- meshes ----------

        static Mesh BuildSword()
        {
            var mb = new MeshBuilder();
            Shapes.Lathe(mb, new Vector3(0f, -0.13f, 0f), new[] { new Vector2(0.01f, 0f), new Vector2(0.045f, 0.02f), new Vector2(0.04f, 0.06f), new Vector2(0.022f, 0.075f) }, 6, StoneDark);
            Shapes.Lathe(mb, new Vector3(0f, -0.06f, 0f), new[] { new Vector2(0.024f, 0f), new Vector2(0.021f, 0.1f), new Vector2(0.024f, 0.2f) }, 6, Leather);
            Shapes.Rock(mb, new Vector3(0f, 0.165f, 0f), new Vector3(0.17f, 0.035f, 0.045f), 11, 0.012f, StoneDark);   // Rock sizes are radii
            // Blade: diamond cross-section tapering to a point, slightly waisted like a carved leaf blade.
            float[] ys = { 0.19f, 0.4f, 0.65f, 0.85f, 0.98f };
            float[] ws = { 0.07f, 0.08f, 0.072f, 0.052f, 0.026f };   // exaggerated so it reads from the top-down camera
            const float tipY = 1.1f, thick = 0.024f;
            Vector3[] Ring(int i) => new[] { new Vector3(ws[i], ys[i], 0f), new Vector3(0f, ys[i], thick), new Vector3(-ws[i], ys[i], 0f), new Vector3(0f, ys[i], -thick) };
            for (int i = 0; i + 1 < ys.Length; i++)
            {
                var a = Ring(i); var b = Ring(i + 1);
                for (int k = 0; k < 4; k++)
                {
                    int n = (k + 1) % 4;
                    var outward = (a[k] + a[n]) * 0.5f; outward.y = 0f;
                    mb.QuadOut(a[k], b[k], b[n], a[n], outward, Stone);
                }
            }
            var last = Ring(ys.Length - 1); var tip = new Vector3(0f, tipY, 0f);
            for (int k = 0; k < 4; k++) { var o = (last[k] + last[(k + 1) % 4]) * 0.5f; o.y = 0.3f; mb.TriOut(last[k], tip, last[(k + 1) % 4], o, Stone); }
            return mb.Build("RuneSword");
        }

        static Mesh BuildSwordRunes()
        {
            // A carved channel down both faces of the blade, glowing in the element's colour.
            var mb = new MeshBuilder();
            for (int side = -1; side <= 1; side += 2)
            {
                float z = side * 0.0245f;
                mb.QuadOut(new Vector3(-0.016f, 0.26f, z), new Vector3(-0.011f, 0.88f, z), new Vector3(0.011f, 0.88f, z), new Vector3(0.016f, 0.26f, z), new Vector3(0f, 0f, side), Color.white);
            }
            return mb.Build("RuneSwordGlow");
        }

        static Mesh BuildStaff()
        {
            var mb = new MeshBuilder();
            Shapes.Lathe(mb, new Vector3(0f, -0.45f, 0f), new[] { new Vector2(0.01f, 0f), new Vector2(0.035f, 0.04f), new Vector2(0.03f, 0.6f),
                new Vector2(0.034f, 1.1f), new Vector2(0.06f, 1.2f), new Vector2(0.07f, 1.32f), new Vector2(0.04f, 1.36f) }, 6, StoneDark);
            return mb.Build("RuneStaff");
        }

        static Mesh BuildStaffCrystal()
        {
            var mb = new MeshBuilder();
            Shapes.Crystal(mb, new Vector3(0f, 1.08f, 0f), 0.07f, 0.26f, Color.white, Quaternion.identity);
            return mb.Build("RuneStaffCrystal");
        }

        static Mesh BuildBook()
        {
            var mb = new MeshBuilder();
            Shapes.Rock(mb, new Vector3(0f, 0f, 0.026f), new Vector3(0.14f, 0.18f, 0.012f), 21, 0.004f, StoneDark);    // covers (radii)
            Shapes.Rock(mb, new Vector3(0f, 0f, -0.026f), new Vector3(0.14f, 0.18f, 0.012f), 22, 0.004f, StoneDark);
            Shapes.Rock(mb, new Vector3(0.008f, 0f, 0f), new Vector3(0.13f, 0.17f, 0.024f), 23, 0.002f, new Color(0.55f, 0.5f, 0.42f));   // pages
            return mb.Build("Grimoire");
        }

        static Mesh BuildBookRunes()
        {
            var mb = new MeshBuilder();
            const float z = 0.037f;
            mb.QuadOut(new Vector3(0f, -0.1f, z), new Vector3(-0.045f, 0f, z), new Vector3(0f, 0.1f, z), new Vector3(0.045f, 0f, z), Vector3.forward, Color.white);   // rune diamond
            return mb.Build("GrimoireGlow");
        }

        /// Fades a renderer's colour to black (additive decals) and destroys it.
        sealed class Fade : MonoBehaviour
        {
            MeshRenderer _r; Color _c; float _life, _t;
            public void Begin(MeshRenderer r, Color c, float life) { _r = r; _c = c; _life = life; Vfx.SetColor(r, c); }
            void Update()
            {
                _t += Time.deltaTime;
                Vfx.SetColor(_r, _c * Mathf.Clamp01(1f - _t / _life));
                if (_t >= _life) Destroy(gameObject);
            }
        }
    }
}
