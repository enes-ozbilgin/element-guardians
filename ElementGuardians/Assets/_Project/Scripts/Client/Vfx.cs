using System.Collections.Generic;
using UnityEngine;

namespace EG.Client
{
    /// Runtime visual building blocks. Materials come from Resources/Materials so their shaders ship in builds.
    public static class Vfx
    {
        static readonly Dictionary<string, Material> Cache = new();
        static Mesh _quad, _disc, _ring;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");

        public static Material Mat(string name)
        {
            if (Cache.TryGetValue(name, out var m)) return m;
            m = Resources.Load<Material>("Materials/" + name);
            if (m == null) Debug.LogError($"Missing material Resources/Materials/{name}");
            Cache[name] = m;
            return m;
        }

        public static void SetColor(Renderer r, Color c, float emission = 0f)
        {
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetColor(BaseColor, c);
            if (emission > 0f) block.SetColor(EmissionColor, c * emission);
            r.SetPropertyBlock(block);
        }

        public static Mesh Quad => _quad ??= BuildQuad();
        public static Mesh Disc => _disc ??= BuildRing(0f, 1f, 64);
        public static Mesh Ring => _ring ??= BuildRing(0.86f, 1f, 96);

        static readonly Dictionary<int, Mesh> Fans = new();

        /// A fan on XZ of radius 1 round +Z, `halfAngle` (rad) to each side, its point at the origin (a swing's arc). An even
        /// number of spokes, so one points straight ahead: its tip. Scale to size.
        public static Mesh Fan(float halfAngle)
        {
            int key = Mathf.RoundToInt(halfAngle * Mathf.Rad2Deg * 10f);
            if (Fans.TryGetValue(key, out var m) && m != null) return m;
            int n = 2 * Mathf.Max(1, Mathf.CeilToInt(halfAngle * Mathf.Rad2Deg / 10f));
            var v = new Vector3[n + 2]; var tris = new int[n * 3];
            for (int i = 0; i <= n; i++) { float a = halfAngle * (2f * i / n - 1f); v[i + 1] = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)); }
            for (int i = 0; i < n; i++) { tris[i * 3] = 0; tris[i * 3 + 1] = i + 1; tris[i * 3 + 2] = i + 2; }
            m = new Mesh { name = "EG_Fan", vertices = v, triangles = tris };
            m.RecalculateNormals(); m.RecalculateBounds();
            return Fans[key] = m;
        }

        /// Flat mesh lying on the ground (XZ), slightly above y=0 to avoid z-fighting.
        public static MeshRenderer Ground(string name, Mesh mesh, Material mat, Transform parent, float radius, float y = 0.02f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, y, 0f);
            go.transform.localScale = new Vector3(radius, 1f, radius);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        /// Camera-facing additive glow.
        public static MeshRenderer Glow(Transform parent, Color c, float size, float intensity = 1f)
        {
            var go = new GameObject("Glow");
            go.transform.SetParent(parent, false);
            go.transform.localScale = Vector3.one * size;
            go.AddComponent<MeshFilter>().sharedMesh = Quad;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = Mat("M_Glow");
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            SetColor(r, c * intensity);
            go.AddComponent<Billboard>();
            return r;
        }

        /// A quad stretched between two points on a plane at height y (beams, telegraph lines).
        public static void Strip(Transform t, Vector3 a, Vector3 b, float width)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            t.position = (a + b) * 0.5f;
            t.rotation = len > 1e-4f ? Quaternion.LookRotation(d / len, Vector3.up) * Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity;
            t.localScale = new Vector3(width, Mathf.Max(len, 1e-3f), 1f);
        }

        public static MeshRenderer StripRenderer(string name, Transform parent, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = Quad;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        public static ParticleSystem Burst(Vector3 at, Color color, int count, float speed, float size, float life = 0.5f)
        {
            var go = new GameObject("Burst");
            go.transform.position = at;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 0.2f; main.loop = false; main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.5f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed); main.startSize = new ParticleSystem.MinMaxCurve(size * 0.5f, size);
            main.startColor = color; main.simulationSpace = ParticleSystemSimulationSpace.World; main.gravityModifier = 0.6f;
            main.stopAction = ParticleSystemStopAction.Destroy; main.maxParticles = count;
            var emission = ps.emission; emission.rateOverTime = 0; emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.15f;
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(new Gradient
            {
                colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(color, 0.3f) },
                alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) },
            });
            var sizeOverLife = ps.sizeOverLifetime; sizeOverLife.enabled = true; sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 1, 1, 0));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Mat("M_Particle");
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }

        /// Continuous emitter that follows a transform (projectile trails, beam sparks).
        public static ParticleSystem Trail(Transform parent, Color color, float rate, float size, float life, float speed = 0.3f)
        {
            var go = new GameObject("Trail");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.startLifetime = life; main.startSpeed = new ParticleSystem.MinMaxCurve(0f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.5f, size); main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 400;
            var emission = ps.emission; emission.rateOverTime = rate;
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.08f;
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(new Gradient
            {
                colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(color, 0.25f) },
                alphaKeys = new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) },
            });
            var sizeOverLife = ps.sizeOverLifetime; sizeOverLife.enabled = true; sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 1, 1, 0.1f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Mat("M_Particle");
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }

        /// Motes in the air over the view (BiomeAsset.Fall, T58): `rate` a second, falling `fall` m/s, `size` m across. They
        /// live 6 s and are born in a box up to 9 m over the ground, as deep as their fall leaves unfilled: falling ash from
        /// a thin layer up high, pollen that hardly falls all through the air. `blinks` (T62): each flashes three times in its
        /// life instead of glowing steadily (fireflies). `wind` (T64): m/s sideways (+x); they are born upwind by half the way
        /// it carries them in their life, so they cross the view (the Desert's blown sand; 0.45 the old drift). Blown fast
        /// (over 1 m/s), each is drawn as a streak along its motion: round grains vanished on the bright sand. `flakes` (T66):
        /// drawn over what is behind them (M_Flake), not added to it: white added to bright snow vanished.
        public static ParticleSystem Fall(Color color, float rate, float fall, float size, bool blinks = false, float wind = 0.45f, bool flakes = false)
        {
            var go = new GameObject("Fall");
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.startLifetime = 6f; main.startSpeed = 0f; main.prewarm = true;
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.55f, size * 1.45f); main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = Mathf.CeilToInt(rate * 6f) + 50;   // all a rate's 6 s lives
            var emission = ps.emission; emission.rateOverTime = rate;
            float depth = Mathf.Max(0.5f, 9f - fall * 6f);
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(40f, depth, 30f); shape.position = new Vector3(-wind * 3f, 0.25f - depth * 0.5f, 0f);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(wind - 0.25f, wind + 0.25f); vel.y = new ParticleSystem.MinMaxCurve(-fall - 0.3f, -fall + 0.3f); vel.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(new Gradient
            {
                colorKeys = new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                alphaKeys = blinks
                    ? new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(color.a, 0.12f), new GradientAlphaKey(color.a * 0.06f, 0.3f), new GradientAlphaKey(color.a, 0.45f),
                              new GradientAlphaKey(color.a * 0.06f, 0.62f), new GradientAlphaKey(color.a, 0.78f), new GradientAlphaKey(0f, 1f) }
                    : new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(color.a, 0.15f), new GradientAlphaKey(color.a, 0.8f), new GradientAlphaKey(0f, 1f) },
            });
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Mat(flakes ? "M_Flake" : "M_Particle");
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (wind > 1f) { r.renderMode = ParticleSystemRenderMode.Stretch; r.lengthScale = 1f; r.velocityScale = 0.2f; }   // 0.2 s of its motion long: 0.7 m at 3.5 m/s
            go.AddComponent<FollowView>();
            ps.Play();
            return ps;
        }

        // ---------- T69 (SPEC-v3 §9.3): hits, a level gained, a purchase, loot taken in ----------

        public static readonly Color Gold = new(1f, 0.8f, 0.3f), NeutralHit = new(1f, 0.9f, 0.75f);   // a hit of no element (the boss's, the lava's): never the danger magenta
        static readonly Color Spent = new(0.6f, 0.58f, 0.56f);   // what a weak hit's colour fades to
        static ParticleSystem _hits;

        /// One shared system for every hit's sparks and flash: emitted into, not an object a hit (forty NPCs trade blows, AC-V5).
        public static ParticleSystem HitSystem => _hits != null ? _hits : _hits = BuildHitSystem();

        static ParticleSystem BuildHitSystem()
        {
            var go = new GameObject("HitSparks");
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.45f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 5.5f); main.gravityModifier = 0.7f;
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 1500;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.12f;
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(new Gradient
            {
                colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) },
            });
            var size = ps.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 1, 1, 0));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Mat("M_Particle");
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }

        /// Sparks at `at` and, `flash` metres across, one short flash (none at 0): a hit, a purchase, loot taken in.
        public static void Pop(Vector3 at, Color color, int count, float size, float flash)
        {
            var ps = HitSystem;
            ps.Emit(new ParticleSystem.EmitParams { position = at, applyShapeToPosition = true, startColor = color, startSize = size }, count);
            if (flash > 0f) ps.Emit(new ParticleSystem.EmitParams { position = at, velocity = Vector3.zero, startColor = color, startSize = flash, startLifetime = 0.15f }, 1);
        }

        /// A hit's sparks in its element's colour. A strong hit (the affinity matrix) bursts hotter with a wide flash; a weak one
        /// only puffs, its colour faded to grey.
        public static void Hit(Vector3 at, Color element, bool strong, bool weak)
        {
            if (weak) Pop(at, Color.Lerp(element, Spent, 0.75f), 5, 0.07f, 0f);
            else if (strong) Pop(at, Color.Lerp(element, Color.white, 0.3f), 30, 0.2f, 2.4f);
            else Pop(at, element, 12, 0.12f, 0.9f);
        }

        /// A level gained: a ring of gold sparks at the player's feet climbing for a second, and a flash.
        public static ParticleSystem LevelUp(Vector3 feet)
        {
            var go = new GameObject("LevelUp");
            go.transform.position = feet;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 0.5f; main.loop = false; main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.3f);
            main.startSpeed = 0f; main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.22f); main.startColor = Gold;
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.stopAction = ParticleSystemStopAction.Destroy; main.maxParticles = 80;
            var emission = ps.emission; emission.rateOverTime = 0;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 40), new ParticleSystem.Burst(0.25f, 30) });
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Circle; shape.radius = 0.7f; shape.radiusThickness = 0f;
            shape.rotation = new Vector3(90f, 0f, 0f);   // round the feet, on the ground
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f); vel.y = new ParticleSystem.MinMaxCurve(1.8f, 3.2f); vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(new Gradient
            {
                colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) },
            });
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Mat("M_Particle");
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            Pop(feet + Vector3.up, Gold, 16, 0.14f, 2.2f);
            return ps;
        }

        /// A purchase at the market: gold pops round the buyer.
        public static void Purchase(Vector3 at) => Pop(at, Gold, 24, 0.16f, 1.6f);

        /// Embers (BiomeAsset.Embers, T68): sparks that rise from the ground, glow (light added) and flicker out, small and slow.
        public static ParticleSystem Embers(Color color, float rate) => Fall(color, rate, -0.8f, 0.22f, blinks: true);   // T68: smaller sparks were lost (the fireflies' 0.2)

        /// Light shafts through a canopy (BiomeAsset.Shafts, T62): long soft streaks along the sun's direction `sun`, a few at
        /// a time round the view, 7 m up (the lowest end stays over the ground: no hard cut where a streak meets it), each
        /// fading in and out over 9 s. Stretched billboards: a particle is drawn long along its motion, so it drifts very
        /// slowly along the sun. A sun behind the camera foreshortens them: the Forest's comes from the side (T62).
        public static ParticleSystem Shafts(Color color, Vector3 sun)
        {
            var go = new GameObject("Shafts");
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.startLifetime = 9f; main.startSpeed = 0f; main.prewarm = true;
            main.startSize = new ParticleSystem.MinMaxCurve(0.7f, 1.3f); main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 60;
            var emission = ps.emission; emission.rateOverTime = 2.4f;
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(34f, 1f, 26f); shape.position = new Vector3(0f, -2f, 0f);
            var drift = sun.normalized * 0.05f;
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = drift.x; vel.y = drift.y; vel.z = drift.z;
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(new Gradient
            {
                colorKeys = new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                alphaKeys = new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(color.a, 0.3f), new GradientAlphaKey(color.a, 0.7f), new GradientAlphaKey(0f, 1f) },
            });
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch; r.lengthScale = 10f; r.velocityScale = 0f;
            r.sharedMaterial = Mat("M_Particle");
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.AddComponent<FollowView>();
            ps.Play();
            return ps;
        }

        /// Keeps an emitter 9 m over the point of the ground at the centre of the camera's view.
        sealed class FollowView : MonoBehaviour
        {
            void LateUpdate()
            {
                var cam = Camera.main;
                if (cam == null) return;
                var p = cam.transform.position; var f = cam.transform.forward;
                transform.position = (f.y < -0.05f ? p + f * (-p.y / f.y) : new Vector3(p.x, 0f, p.z)) + Vector3.up * 9f;
            }
        }

        static Mesh BuildQuad()
        {
            var m = new Mesh { name = "EG_Quad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        /// Ring/disc on XZ with radius 1 (scale to size). UV.x = angle, UV.y = radial 0..1 across the band.
        public static Mesh BuildRing(float inner, float outer, int segments)
        {
            var m = new Mesh { name = inner <= 0f ? "EG_Disc" : "EG_Ring" };
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tris = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                v.Add(dir * inner); uv.Add(new Vector2(i / (float)segments, 0f));
                v.Add(dir * outer); uv.Add(new Vector2(i / (float)segments, 1f));
                if (i == segments) break;
                int k = i * 2;
                tris.AddRange(new[] { k, k + 1, k + 3, k, k + 3, k + 2 });
            }
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
    }

    /// SPEC-v4 §4.1, T95: the danger signature, on every ground mark of an enemy's attack and nothing else. Danger reads by
    /// it, not by a colour: a dark outline laid over the ground under the bright edge (it shows on snow and sand, the
    /// bright edge on basalt and dark earth), and the bright edge pulsing fast. A player's area has a soft edge and a slow
    /// pulse. On a ring or a disc the outline runs round its outside; on a strip (a line, a wall's mark) all round it.
    public sealed class DangerEdge : MonoBehaviour
    {
        public const float Rate = 20f;   // the pulse, as a danger area's (rad/s)
        public const float Outline = 0.25f;   // m of dark outside the bright edge (0.12 drowned in the edge's bloom on the pale ice)
        public const float DarkAlpha = 1f;   // the outline hides the floor under it (T96: at 0.85 and 12 % of the element it read
                                             // only 2.3:1 on the desert arena's mid-tone stone; AC-RK4)

        /// The outline's colour for an edge in `c`: nearly black, a hint of the element.
        public static Color DarkOf(Color c) { var dark = Color.Lerp(Color.black, c, 0.06f); dark.a = DarkAlpha; return dark; }

        public MeshRenderer Dark { get; private set; }
        public Color Colour { get; private set; }
        MeshRenderer _bright;
        bool _strip;

        /// Gives `bright` (a ground ring, disc or strip, already placed and sized) the signature, in `c`.
        public static DangerEdge Mark(MeshRenderer bright, Color c)
        {
            var edge = bright.gameObject.AddComponent<DangerEdge>();
            edge._bright = bright; edge.Colour = c;
            var mesh = bright.GetComponent<MeshFilter>().sharedMesh;
            edge._strip = mesh == Vfx.Quad;
            var go = new GameObject("DangerDark");
            go.transform.SetParent(bright.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            edge.Dark = go.AddComponent<MeshRenderer>();
            edge.Dark.sharedMaterial = Vfx.Mat("M_Decal");
            edge.Dark.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            edge.Dark.receiveShadows = false;
            edge.Dark.sortingOrder = bright.sortingOrder - 1;   // under the bright edge
            Vfx.SetColor(edge.Dark, DarkOf(c));
            edge.Fit();
            Vfx.SetColor(bright, c);
            return edge;
        }

        /// The bright edge's colour at `time` (s): the fast pulse.
        public Color ColourAt(float time) => Colour * (1f + 0.2f * Mathf.Sin(time * Rate));

        /// The outline a constant width outside the edge as it grows, sweeps or is resized.
        void Fit()
        {
            var s = _bright.transform.lossyScale;
            Dark.transform.localScale = _strip
                ? new Vector3(1f + 2f * Outline / Mathf.Max(s.x, 1e-3f), 1f + 2f * Outline / Mathf.Max(s.y, 1e-3f), 1f)
                : new Vector3(1f + Outline / Mathf.Max(s.x, 1e-3f), 1f, 1f + Outline / Mathf.Max(s.z, 1e-3f));
        }

        void LateUpdate()
        {
            Fit();
            Dark.enabled = _bright.enabled;   // a shock ring hides until it fires
            Vfx.SetColor(_bright, ColourAt(Time.time));
        }
    }

    /// SPEC-v4 §5.1 (T98): a melee NPC's swing or a charger's charge while it winds up. The ground its strike covers (the
    /// server's CombatSim.NpcStrikeShape: the lunge or the charge, body wide, then the arc at its end) with the danger
    /// signature, filling from the NPC toward its tip like a loading bar: full at the strike's tick (the windup's T1) by the
    /// server's clock the world is drawn at (WorldView.RenderTime), gone a moment later.
    public sealed class StrikeBar : MonoBehaviour
    {
        const float Y = 0.045f;      // m over the ground
        const float Dim = 0.6f;      // the unfilled bar: its element at this strength over the dark outline
        const float Linger = 0.1f;   // s it stays full once the strike has landed
        public float Start { get; private set; }   // s of server time: the windup's tick
        public float End { get; private set; }     // and its T1, when the strike lands
        /// The share of the windup gone (0..1): the bar is filled this share of the way from the NPC to its tip.
        public float Filled { get; private set; }
        /// m across at its widest (AC-YB1: a bar is at least 1 m, a ranged NPC's line at most 0.3).
        public float Width { get; private set; }
        float _length, _reach, _width;
        MeshRenderer _pathFill, _arcFill;

        /// The bar of strike `s` in `c` (Hostile), for a windup from `start` to `end` (s of server time).
        public static StrikeBar Draw(Transform parent, EG.Core.NpcStrike s, Color c, float start, float end)
        {
            var go = new GameObject("StrikeBar");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(new Vector3(s.From.X, 0f, s.From.Y), Quaternion.LookRotation(new Vector3(s.Dir.X, 0f, s.Dir.Y)));
            var bar = go.AddComponent<StrikeBar>();
            bar.Start = start; bar.End = end; bar._length = s.Length; bar._reach = s.Reach; bar._width = 2f * s.HalfWidth;
            bar.Width = Mathf.Max(s.Length > 0f ? bar._width : 0f, 2f * s.Reach * Mathf.Sin(Mathf.Min(s.HalfAngle, 0.5f * Mathf.PI)));
            var fill = Color.Lerp(c, Color.white, 0.4f); fill.a = 0.9f;
            if (s.Length > 0f)   // the lunge or the charge: a strip, outlined all round
            {
                var path = Vfx.Ground("Path", Vfx.Quad, Vfx.Mat("M_DecalAdd"), go.transform, 1f, Y);
                Lay(path.transform, s.Length, bar._width);
                DangerEdge.Mark(path, c * Dim);
                bar._pathFill = Vfx.Ground("PathFill", Vfx.Quad, Vfx.Mat("M_Decal"), go.transform, 1f, Y);
                Vfx.SetColor(bar._pathFill, fill);
            }
            var fan = Vfx.Fan(s.HalfAngle);
            var arc = Vfx.Ground("Arc", fan, Vfx.Mat("M_DecalAdd"), go.transform, s.Reach, Y);
            arc.transform.localPosition = new Vector3(0f, Y, s.Length);
            DangerEdge.Mark(arc, c * Dim);   // outlined round its rim
            if (s.HalfAngle < 0.5f * Mathf.PI - 1e-3f)   // a narrower arc's straight sides are edges too: their outline
                for (int side = -1; side <= 1; side += 2)
                {
                    float a = side * s.HalfAngle;
                    var apex = new Vector3(0f, Y, s.Length) + new Vector3(Mathf.Cos(a), 0f, -Mathf.Sin(a)) * (side * DangerEdge.Outline * 0.5f);
                    var tip = apex + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * (s.Reach + DangerEdge.Outline);
                    var outline = Vfx.StripRenderer("ArcSide", go.transform, Vfx.Mat("M_Decal"));
                    Vfx.Strip(outline.transform, go.transform.TransformPoint(apex), go.transform.TransformPoint(tip), DangerEdge.Outline);
                    outline.sortingOrder = -1;   // with the other outlines, under the bar
                    Vfx.SetColor(outline, DangerEdge.DarkOf(c * Dim));
                }
            bar._arcFill = Vfx.Ground("ArcFill", fan, Vfx.Mat("M_Decal"), go.transform, 0f, Y);
            bar._arcFill.transform.localPosition = new Vector3(0f, Y, s.Length);
            Vfx.SetColor(bar._arcFill, fill);
            bar.Show(start);
            return bar;
        }

        /// The bar at server time `now`: filled the share of its windup gone, from the NPC toward its tip (down the lunge or
        /// the charge, then the arc out from its end).
        public void Show(float now)
        {
            Filled = End > Start ? Mathf.Clamp01((now - Start) / (End - Start)) : 1f;
            float front = Filled * (_length + _reach), along = Mathf.Min(front, _length), round = Mathf.Clamp(front - _length, 0f, _reach);
            if (_pathFill != null) { _pathFill.enabled = along > 0f; Lay(_pathFill.transform, along, _width); }
            _arcFill.enabled = round > 0f;
            _arcFill.transform.localScale = new Vector3(round, 1f, round);
        }

        /// A quad on the ground down the strike from the NPC, `length` long and `width` wide.
        static void Lay(Transform t, float length, float width)
        {
            t.localPosition = new Vector3(0f, Y, length * 0.5f);
            t.localRotation = Quaternion.Euler(90f, 0f, 0f);   // the quad's Y down the strike
            t.localScale = new Vector3(width, Mathf.Max(length, 1e-4f), 1f);
        }

        void Update()
        {
            var w = ClientApp.Instance?.World;
            if (w == null) return;
            Show(w.RenderTime);
            if (w.RenderTime >= End + Linger) Destroy(gameObject);
        }
    }

    public sealed class Billboard : MonoBehaviour
    {
        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam != null) transform.rotation = cam.transform.rotation;
        }
    }

    /// Gold and XP orbs from a killed NPC (SPEC-v2 §5.2): they hang in the air for 0.5 s, then fly to the living
    /// players. Visual only: the server has already paid every living player when the kill event arrives.
    public sealed class LootOrb : MonoBehaviour
    {
        public static readonly Color GoldColor = new(1f, 0.78f, 0.25f), XpColor = new(0.45f, 0.85f, 1f);
        Transform _target; Vector3 _vel; float _age; Color _color;

        public static void Drop(Transform root, Vector3 at, int gold, int xp)
        {
            foreach (var a in EG.Net.PlayerAvatar.All)
            {
                if (!a.Alive.Value) continue;
                for (int i = 0; i < Mathf.Min(3, (gold + 4) / 5); i++) Spawn(root, at, a.transform, GoldColor);
                for (int i = 0; i < Mathf.Min(3, (xp + 4) / 5); i++) Spawn(root, at, a.transform, XpColor);
            }
        }

        static void Spawn(Transform root, Vector3 at, Transform target, Color c)
        {
            var go = new GameObject("LootOrb");
            go.transform.SetParent(root, false);
            go.transform.position = at + Vector3.up * 0.8f;
            Vfx.Glow(go.transform, c, 0.45f, 1.6f);
            var orb = go.AddComponent<LootOrb>();
            orb._target = target; orb._color = c;
            orb._vel = new Vector3(Random.Range(-2f, 2f), Random.Range(2f, 3.5f), Random.Range(-2f, 2f));
        }

        void Update()
        {
            _age += Time.deltaTime;
            if (_target == null || _age > 3f) { Destroy(gameObject); return; }
            if (_age < 0.5f) { transform.position += _vel * Time.deltaTime; _vel *= 0.9f; return; }   // pop out, hang
            Vector3 goal = _target.position + Vector3.up * 1f;
            transform.position = Vector3.MoveTowards(transform.position, goal, (8f + _age * 10f) * Time.deltaTime);
            if ((transform.position - goal).sqrMagnitude < 0.04f) { Vfx.Pop(goal, _color, 8, 0.1f, 0.6f); Destroy(gameObject); }   // T69: taken in
        }
    }
}
