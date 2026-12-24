using EG.Core;
using EG.Data;
using EG.Net;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EG.Client
{
    /// The world's light (T58): the key light, ambient light, fog and post-processing, all from one profile: the biome of
    /// the level that is up, else the arena's own.
    public static class Lighting
    {
        /// The arena's profile (the v1 test bed, the lobby, the menu): night under a dark sky, the look it always had. Its
        /// sun angles, fog distances and post-processing are BiomeAsset's defaults.
        public static BiomeAsset Arena => _arena != null ? _arena : _arena = ArenaProfile();
        static BiomeAsset _arena;

        public static void Setup(Transform root)
        {
            var sunGo = new GameObject("KeyLight");
            sunGo.transform.SetParent(root, false);
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.75f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;

            var volumeGo = new GameObject("PostFX");
            volumeGo.transform.SetParent(root, false);
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.Add<Bloom>(true).scatter.Override(0.6f);
            profile.Add<Tonemapping>(true).mode.Override(TonemappingMode.ACES);
            profile.Add<Vignette>(true).smoothness.Override(0.5f);
            profile.Add<ColorAdjustments>(true);
            profile.Add<SplitToning>(true);
            volume.sharedProfile = profile;
            Apply(root, Arena);
        }

        /// Puts `profile` on the light and the post-processing that Setup made under `root`.
        public static void Apply(Transform root, BiomeAsset profile)
        {
            profile.ApplyLighting(root.Find("KeyLight").GetComponent<Light>());
            var fx = root.Find("PostFX").GetComponent<Volume>().sharedProfile;
            if (fx.TryGet(out Bloom bloom)) { bloom.intensity.Override(profile.Bloom); bloom.threshold.Override(profile.BloomThreshold); }
            if (fx.TryGet(out Vignette vignette)) vignette.intensity.Override(profile.Vignette);
            if (fx.TryGet(out ColorAdjustments grade))
            {
                grade.postExposure.Override(profile.Exposure); grade.contrast.Override(profile.Contrast);
                grade.saturation.Override(profile.Saturation); grade.colorFilter.Override(profile.Filter);
            }
            if (fx.TryGet(out SplitToning split)) { split.shadows.Override(profile.ShadowTint); split.highlights.Override(profile.HighlightTint); }
            EventLog.Begin("look", 0).Add("profile", profile.name).End();
        }

        static BiomeAsset ArenaProfile()
        {
            var a = ScriptableObject.CreateInstance<BiomeAsset>();
            a.name = "Arena";
            a.hideFlags = HideFlags.DontUnloadUnusedAsset;   // as long as the game runs
            a.Sun = new Color(0.86f, 0.9f, 1f); a.SunIntensity = 1.25f;
            a.AmbientSky = new Color(0.30f, 0.33f, 0.42f); a.AmbientEquator = new Color(0.20f, 0.18f, 0.20f); a.AmbientGround = new Color(0.08f, 0.07f, 0.07f);
            a.Fog = new Color(0.035f, 0.04f, 0.055f);
            return a;
        }
    }

    /// Rune-carved stone arena, generated deterministically. Collision shapes (arena rim, pillars, boss plinth)
    /// are drawn at exactly the radii the server uses, so what blocks visually is what blocks in play.
    public static class ArenaView
    {
        public static readonly Color RuneColor = new(0.35f, 0.75f, 0.85f);

        public static void Create(Transform parent, Content c, ContentRegistry registry)
        {
            var root = new GameObject("Arena").transform;
            root.SetParent(parent, false);
            var stone = Vfx.Mat("M_Stone");
            float R = c.Arena.Radius;

            // Floor: concentric carved tiles, tops at y = 0 (the combat plane).
            var floor = new MeshBuilder();
            var rng = new System.Random(11);
            float[] radii = { 0f, 3.2f, 6.2f, 8.9f, 9.7f, R + 0.6f };
            int[] counts = { 6, 12, 20, 0, 30 };
            for (int ring = 0; ring < counts.Length; ring++)
            {
                if (counts[ring] == 0) continue;
                float offset = (float)rng.NextDouble();
                for (int i = 0; i < counts[ring]; i++)
                {
                    float a0 = (i + offset) / counts[ring] * Mathf.PI * 2f, a1 = (i + 1 + offset) / counts[ring] * Mathf.PI * 2f;
                    float shade = 0.78f + (float)rng.NextDouble() * 0.22f;
                    float h = 0.25f + (float)rng.NextDouble() * 0.02f;
                    var top = new Color(shade, shade * 0.97f, shade * 0.93f);
                    Shapes.Tile(floor, radii[ring] + 0.04f, radii[ring + 1] - 0.04f, a0 + 0.006f, a1 - 0.006f, -h, h, 0.06f, top, top * 0.62f, ring == 0 ? 3 : 4);
                }
            }
            Shapes.Spawn("Floor", floor.Build("ArenaFloor"), stone, root);
            var grout = Vfx.Ground("Grout", Vfx.Disc, Vfx.Mat("M_StoneDark"), root, R + 0.7f, -0.2f);
            grout.shadowCastingMode = ShadowCastingMode.Off; grout.receiveShadows = true;

            // Inlaid rune channel between the third and outer rings, and around the boss plinth.
            RuneRing(root, 8.95f, 9.65f, -0.04f, 10, 0.9f);

            // Boss plinth: where the boss starts, as wide as its body. The arena's, not the boss's: a walking boss (the Magma
            // Titan, T102) leaves it, and it stays (T104).
            var bp = NetConvert(c.Arena.BossPosition);
            var plinth = new MeshBuilder();
            for (int i = 0; i < 8; i++)
            {
                float a0 = i / 8f * Mathf.PI * 2f, a1 = (i + 1) / 8f * Mathf.PI * 2f;
                Shapes.Tile(plinth, 0.02f, c.Boss.BodyRadius, a0 + 0.01f, a1 - 0.01f, 0f, 0.28f, 0.07f, new Color(0.62f, 0.6f, 0.62f), new Color(0.4f, 0.38f, 0.42f), 3);
            }
            var plinthGo = Shapes.Spawn("BossPlinth", plinth.Build("Plinth"), stone, root);
            plinthGo.transform.position = bp;
            var plinthRunes = RuneRing(root, c.Boss.BodyRadius + 0.02f, c.Boss.BodyRadius + 0.32f, 0.01f, 6, 0.6f);
            plinthRunes.transform.position = bp + Vector3.up * 0.01f;

            // Rim: low wall toward the camera (never hides a character), taller crenellated wall at the back.
            var rim = new MeshBuilder();
            int blocks = 44;
            for (int i = 0; i < blocks; i++)
            {
                float a0 = i / (float)blocks * Mathf.PI * 2f, a1 = (i + 1) / (float)blocks * Mathf.PI * 2f;
                float mid = (a0 + a1) * 0.5f;
                float north = Mathf.Cos(mid);                      // +1 at the back (far from camera)
                float h = north > 0.25f ? (i % 2 == 0 ? 1.25f : 0.95f) : 0.28f;
                float shade = 0.7f + (float)rng.NextDouble() * 0.2f;
                Shapes.Tile(rim, R + 0.6f, R + 1.5f, a0 + 0.01f, a1 - 0.01f, -0.3f, h + 0.3f, 0.08f, new Color(shade, shade, shade * 0.95f), new Color(shade, shade, shade) * 0.6f, 2);
            }
            Shapes.Spawn("Rim", rim.Build("Rim"), stone, root);

            foreach (var pillar in c.Arena.Pillars) Pillar(root, new Vector3(pillar.Center.X, 0f, pillar.Center.Y), pillar.Radius, stone);

            // Beyond the rim: dark void with a few distant ruined columns at the back (nothing between camera and arena).
            var ruins = new MeshBuilder();
            for (int i = 0; i < 5; i++)
            {
                float x = -14f + i * 7f + (float)rng.NextDouble() * 2f;
                float height = 5f + (float)rng.NextDouble() * 5f;
                Shapes.Lathe(ruins, new Vector3(x, -6f, 22f + (float)rng.NextDouble() * 4f),
                    new[] { new Vector2(1.3f, 0f), new Vector2(1.0f, 0.6f), new Vector2(0.85f, height), new Vector2(0.5f, height + 0.4f) }, 7, new Color(0.35f, 0.36f, 0.42f), 0.02f, 0.15f, 200 + i);
            }
            Shapes.Spawn("Ruins", ruins.Build("Ruins"), stone, root);
        }

        static Vector3 NetConvert(System.Numerics.Vector2 v) => new(v.X, 0f, v.Y);

        static GameObject RuneRing(Transform root, float r0, float r1, float y, float tiling, float intensity)
        {
            var go = new GameObject("RuneRing");
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(0f, y, 0f);
            var mb = new Mesh { name = "RuneRing" };
            int seg = 128;
            var v = new Vector3[(seg + 1) * 2]; var uv = new Vector2[v.Length]; var t = new int[seg * 6];
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                v[i * 2] = d * r0; v[i * 2 + 1] = d * r1;
                uv[i * 2] = new Vector2(i / (float)seg * tiling, 0f); uv[i * 2 + 1] = new Vector2(i / (float)seg * tiling, 1f);
                if (i == seg) break;
                int k = i * 2, j = i * 6;
                t[j] = k; t[j + 1] = k + 1; t[j + 2] = k + 3; t[j + 3] = k; t[j + 4] = k + 3; t[j + 5] = k + 2;
            }
            mb.vertices = v; mb.uv = uv; mb.triangles = t; mb.RecalculateNormals(); mb.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mb;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = Vfx.Mat("M_Rune");
            r.shadowCastingMode = ShadowCastingMode.Off;
            var block = new MaterialPropertyBlock();
            block.SetColor("_EmissionColor", RuneColor * intensity);
            r.SetPropertyBlock(block);
            return go;
        }

        static void Pillar(Transform root, Vector3 at, float radius, Material stone)
        {
            var mb = new MeshBuilder();
            var col = new Color(0.72f, 0.7f, 0.7f);
            float r = radius;
            Shapes.Lathe(mb, Vector3.zero, new[]
            {
                new Vector2(r * 1.35f, -0.3f), new Vector2(r * 1.35f, 0.25f), new Vector2(r * 1.15f, 0.45f), new Vector2(r * 1.0f, 0.55f),
                new Vector2(r * 0.92f, 3.9f), new Vector2(r * 1.05f, 4.0f), new Vector2(r * 1.3f, 4.35f), new Vector2(r * 1.3f, 4.6f),
                new Vector2(r * 0.9f, 4.7f), new Vector2(r * 0.6f, 4.95f), new Vector2(r * 0.95f, 5.2f), new Vector2(0.01f, 5.2f),
            }, 8, col);
            var go = Shapes.Spawn("Pillar", mb.Build("Pillar"), stone, root);
            go.transform.position = at;
            var band = RuneRing(go.transform, r * 0.93f, r * 0.95f, 0f, 3, 1.2f);
            band.transform.localPosition = new Vector3(0f, 2.2f, 0f);
            band.transform.localScale = new Vector3(1f, 1f, 1f);
            band.GetComponent<MeshFilter>().sharedMesh = VerticalBand(r * 0.94f, 0.5f);

            go.AddComponent<Occluder>();

            // Brazier fire on top: warm light that models the characters from behind.
            var fire = new GameObject("Brazier");
            fire.transform.SetParent(go.transform, false);
            fire.transform.localPosition = new Vector3(0f, 5.35f, 0f);
            Vfx.Glow(fire.transform, new Color(1f, 0.55f, 0.2f), 1.6f, 1.6f);
            var ps = Vfx.Trail(fire.transform, new Color(1f, 0.5f, 0.15f), 30f, 0.35f, 0.9f, 1.2f);
            var shape = ps.shape; shape.radius = 0.25f;
            var light = fire.AddComponent<Light>();
            light.type = LightType.Point; light.color = new Color(1f, 0.58f, 0.3f); light.range = 11f; light.intensity = 2.2f;
            fire.AddComponent<Flicker>();
        }

        /// Cylinder band with rune UVs wrapped around a pillar shaft.
        static Mesh VerticalBand(float radius, float height)
        {
            int seg = 32;
            var m = new Mesh { name = "RuneBand" };
            var v = new Vector3[(seg + 1) * 2]; var uv = new Vector2[v.Length]; var t = new int[seg * 6];
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Sin(a) * radius, 0f, Mathf.Cos(a) * radius);
                v[i * 2] = d; v[i * 2 + 1] = d + Vector3.up * height;
                uv[i * 2] = new Vector2(i / (float)seg * 3f, 0f); uv[i * 2 + 1] = new Vector2(i / (float)seg * 3f, 1f);
                if (i == seg) break;
                int k = i * 2, j = i * 6;
                t[j] = k; t[j + 1] = k + 3; t[j + 2] = k + 1; t[j + 3] = k; t[j + 4] = k + 2; t[j + 5] = k + 3;
            }
            m.vertices = v; m.uv = uv; m.triangles = t; m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
    }

    public sealed class Flicker : MonoBehaviour
    {
        Light _light; float _base, _seed;
        void Start() { _light = GetComponent<Light>(); _base = _light.intensity; _seed = Random.value * 10f; }
        void Update() => _light.intensity = _base * (0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 6f, _seed));
    }
}
