using System.Linq;
using EG.Client;
using EG.Data;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EG.Tests
{
    /// T58 (SPEC-v3 §9.2): a level puts its biome's profile on the world (the key light, ambient light, fog, colour grading,
    /// bloom and vignette); leaving it puts the arena's back, the look the game always had there.
    public class LightingTests
    {
        GameObject _root;
        (bool fog, FogMode mode, Color fogColor, float start, float end, AmbientMode ambient, Color sky, Color equator, Color ground) _before;

        [SetUp] public void SetUp()
        {
            _before = (RenderSettings.fog, RenderSettings.fogMode, RenderSettings.fogColor, RenderSettings.fogStartDistance, RenderSettings.fogEndDistance,
                       RenderSettings.ambientMode, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor);
            _root = new GameObject("World");
            Lighting.Setup(_root.transform);
        }

        [TearDown] public void TearDown()   // the editor's scene gets its own light back
        {
            Object.DestroyImmediate(_root.GetComponentInChildren<Volume>().sharedProfile);
            Object.DestroyImmediate(_root);
            (RenderSettings.fog, RenderSettings.fogMode, RenderSettings.fogColor, RenderSettings.fogStartDistance, RenderSettings.fogEndDistance,
             RenderSettings.ambientMode, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor) = _before;
        }

        Light Sun => _root.GetComponentInChildren<Light>();
        T Fx<T>() where T : VolumeComponent => _root.GetComponentInChildren<Volume>().sharedProfile.TryGet(out T c) ? c : null;

        /// Every value a profile sets, as one line (equal lines: the same look).
        string Look()
        {
            var (sun, bloom, vignette, grade, split) = (Sun, Fx<Bloom>(), Fx<Vignette>(), Fx<ColorAdjustments>(), Fx<SplitToning>());
            return $"sun {sun.transform.rotation.eulerAngles} {sun.color} {sun.intensity}; ambient {RenderSettings.ambientSkyColor} {RenderSettings.ambientEquatorColor} {RenderSettings.ambientGroundColor}; " +
                   $"fog {RenderSettings.fogColor} {RenderSettings.fogStartDistance}-{RenderSettings.fogEndDistance}; bloom {bloom.intensity.value} over {bloom.threshold.value}; " +
                   $"vignette {vignette.intensity.value}; grade {grade.postExposure.value} {grade.contrast.value} {grade.saturation.value} {grade.colorFilter.value}; " +
                   $"split {split.shadows.value} {split.highlights.value}";
        }

        /// The refactor's guard: the arena's look is the one Lighting.Setup always made.
        [Test] public void TheArenaKeepsTheLookItAlwaysHad()
        {
            Assert.Less(Quaternion.Angle(Sun.transform.rotation, Quaternion.Euler(58f, -32f, 0f)), 0.01f, "the sun");
            Assert.AreEqual((new Color(0.86f, 0.9f, 1f), 1.25f, LightShadows.Soft), (Sun.color, Sun.intensity, Sun.shadows));
            Assert.AreEqual((AmbientMode.Trilight, new Color(0.30f, 0.33f, 0.42f), new Color(0.20f, 0.18f, 0.20f), new Color(0.08f, 0.07f, 0.07f)),
                            (RenderSettings.ambientMode, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor));
            Assert.AreEqual((true, FogMode.Linear, new Color(0.035f, 0.04f, 0.055f), 42f, 70f),
                            (RenderSettings.fog, RenderSettings.fogMode, RenderSettings.fogColor, RenderSettings.fogStartDistance, RenderSettings.fogEndDistance));
            Assert.AreEqual((0.9f, 1.05f, 0.6f), (Fx<Bloom>().intensity.value, Fx<Bloom>().threshold.value, Fx<Bloom>().scatter.value));
            Assert.AreEqual(TonemappingMode.ACES, Fx<Tonemapping>().mode.value);
            Assert.AreEqual((0.28f, 0.5f), (Fx<Vignette>().intensity.value, Fx<Vignette>().smoothness.value));
            Assert.AreEqual((0.35f, 12f, -6f, Color.white), (Fx<ColorAdjustments>().postExposure.value, Fx<ColorAdjustments>().contrast.value, Fx<ColorAdjustments>().saturation.value, Fx<ColorAdjustments>().colorFilter.value));
            Assert.AreEqual((Color.grey, Color.grey), (Fx<SplitToning>().shadows.value, Fx<SplitToning>().highlights.value), "no split toning");
        }

        static BiomeAsset Biome(string name) => UnityEditor.AssetDatabase.LoadAssetAtPath<BiomeAsset>($"Assets/_Project/Data/Biomes/{name}.asset");

        [TestCase("Highland")]
        [TestCase("Forest")]   // T62
        [TestCase("Desert")]   // T64
        [TestCase("Tundra")]   // T66
        [TestCase("Volcano")]   // T68
        public void ALevelPutsItsBiomeOnTheWorldAndLeavingPutsTheArenaBack(string biome)
        {
            var highland = Biome(biome);
            string arena = Look();

            Lighting.Apply(_root.transform, highland);
            Assert.Less(Quaternion.Angle(Sun.transform.rotation, Quaternion.Euler(highland.SunAngles.x, highland.SunAngles.y, 0f)), 0.01f, "the sun stands where the biome has it");
            Assert.AreEqual((highland.Sun, highland.SunIntensity), (Sun.color, Sun.intensity));
            Assert.AreEqual((highland.AmbientSky, highland.AmbientEquator, highland.AmbientGround), (RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor));
            Assert.AreEqual((highland.Fog, highland.FogStart, highland.FogEnd), (RenderSettings.fogColor, RenderSettings.fogStartDistance, RenderSettings.fogEndDistance));
            Assert.AreEqual((highland.Bloom, highland.BloomThreshold, highland.Vignette), (Fx<Bloom>().intensity.value, Fx<Bloom>().threshold.value, Fx<Vignette>().intensity.value));
            Assert.AreEqual((highland.Exposure, highland.Contrast, highland.Saturation, highland.Filter),
                            (Fx<ColorAdjustments>().postExposure.value, Fx<ColorAdjustments>().contrast.value, Fx<ColorAdjustments>().saturation.value, Fx<ColorAdjustments>().colorFilter.value));
            Assert.AreEqual((highland.ShadowTint, highland.HighlightTint), (Fx<SplitToning>().shadows.value, Fx<SplitToning>().highlights.value));
            Assert.AreNotEqual(arena, Look(), $"the {biome} has a look of its own");

            Lighting.Apply(_root.transform, Lighting.Arena);
            Assert.AreEqual(arena, Look(), "out of the level: the arena's look, every value of it");
        }
        /// T62: the Forest's light shafts are long soft streaks along its sun's direction, drawn additively round the view.
        [Test] public void LightShaftsLeanWithTheSun()
        {
            var forest = Biome("Forest");
            Assert.Greater(forest.Shafts.a, 0f, "the Forest has its shafts");
            var sun = Quaternion.Euler(forest.SunAngles.x, forest.SunAngles.y, 0f) * Vector3.forward;
            var shafts = Vfx.Shafts(forest.Shafts, sun);
            try
            {
                Assert.AreEqual(ParticleSystemRenderMode.Stretch, shafts.GetComponent<ParticleSystemRenderer>().renderMode, "streaks, not dots");
                var vel = shafts.velocityOverLifetime;
                Assert.Less(Vector3.Angle(new Vector3(vel.x.constant, vel.y.constant, vel.z.constant), sun), 1f, "stretched along the sun");
            }
            finally { Object.DestroyImmediate(shafts.gameObject); }
        }

        /// T64: the Desert's motes are sand the wind drives across the view, fast and low over the ground, where the
        /// Highland's pollen drifts (the old 0.2-0.7 m/s, BiomeAsset.FallWind's default).
        [Test] public void TheDesertsSandBlowsAcrossTheView()
        {
            var desert = Biome("Desert");
            Assert.Greater(desert.Fall.a, 0f, "the Desert has its drifting sand");
            Assert.GreaterOrEqual(desert.FallWind, 2.5f, "blown, not drifting");
            var sand = Vfx.Fall(desert.Fall, desert.FallRate, desert.FallSpeed, desert.FallSize, desert.FallBlinks, desert.FallWind);
            var pollen = Vfx.Fall(Color.white, 30f, 0.12f, 0.2f);
            try
            {
                var (x, y) = (sand.velocityOverLifetime.x, sand.velocityOverLifetime.y);
                Assert.That((x.constantMin + x.constantMax) * 0.5f, Is.EqualTo(desert.FallWind).Within(0.01f), "carried at the wind's speed");
                Assert.Greater((x.constantMin + x.constantMax) * 0.5f, 4f * Mathf.Abs((y.constantMin + y.constantMax) * 0.5f), "sideways, not down");
                var p = pollen.velocityOverLifetime.x;
                Assert.That(p.constantMin, Is.EqualTo(0.2f).Within(1e-4f), "the others drift as they always did");
                Assert.That(p.constantMax, Is.EqualTo(0.7f).Within(1e-4f));
                // Blown fast, a grain blurs into a streak along the wind: dots of sand vanished on the bright ground. The slow
                // ones stay round.
                var (sr, pr) = (sand.GetComponent<ParticleSystemRenderer>(), pollen.GetComponent<ParticleSystemRenderer>());
                Assert.AreEqual(ParticleSystemRenderMode.Stretch, sr.renderMode, "blown sand streaks");
                Assert.Greater(sr.velocityScale * desert.FallWind, 3f * desert.FallSize, "a streak several grains long");
                Assert.AreEqual(ParticleSystemRenderMode.Billboard, pr.renderMode, "the others stay round");
            }
            finally { Object.DestroyImmediate(sand.gameObject); Object.DestroyImmediate(pollen.gameObject); }
        }

        /// T66: the Tundra's light is cold and soft: a bluish sun and haze, blue shadows, the sky filling them more than under
        /// the Desert's hard sun, less contrast.
        [Test] public void TheTundrasLightIsColdAndSoft()
        {
            var (tundra, desert) = (Biome("Tundra"), Biome("Desert"));
            Assert.Greater(tundra.Sun.b, tundra.Sun.r, "a cold sun");
            Assert.Greater(tundra.Fog.b, tundra.Fog.r, "a cold haze");
            Assert.Greater(tundra.ShadowTint.b, tundra.ShadowTint.r + 0.1f, "blue shadows");
            float Fill(BiomeAsset b) => b.AmbientSky.grayscale / (b.Sun.grayscale * b.SunIntensity);
            Assert.Greater(Fill(tundra), 1.25f * Fill(desert), "the sky fills its shadows");
            Assert.Less(tundra.Contrast, desert.Contrast, "soft");
        }

        /// T66: the Tundra's motes are snow: pale flakes that fall (the fireflies hang, the Desert's sand blows flat), drifting
        /// on the wind slowly enough to stay round flakes, not streaks. Drawn over what is behind them, not added to it: a white
        /// flake added to bright snow vanished. The other motes still glow.
        [Test] public void TheTundrasSnowFallsAndDriftsOnTheWind()
        {
            var tundra = Biome("Tundra");
            Assert.Greater(tundra.Fall.a, 0f, "the Tundra has its snowfall");
            Assert.Greater(Mathf.Min(tundra.Fall.r, tundra.Fall.g, tundra.Fall.b), 0.6f, "pale flakes");
            Assert.That(tundra.FallSpeed, Is.InRange(0.5f, 1.5f), "falling, neither hanging nor rain");
            Assert.That(tundra.FallWind, Is.InRange(0.3f, 1f), "drifting on the wind");
            Assert.IsTrue(tundra.FallFlakes, "flakes, drawn over the ground");
            var snow = Vfx.Fall(tundra.Fall, tundra.FallRate, tundra.FallSpeed, tundra.FallSize, tundra.FallBlinks, tundra.FallWind, tundra.FallFlakes);
            var pollen = Vfx.Fall(Color.white, 30f, 0.12f, 0.2f);
            try
            {
                var r = snow.GetComponent<ParticleSystemRenderer>();
                Assert.AreEqual(ParticleSystemRenderMode.Billboard, r.renderMode, "round flakes");
                Assert.AreEqual((float)BlendMode.OneMinusSrcAlpha, r.sharedMaterial.GetFloat("_DstBlend"), "blended over the ground");
                Assert.AreEqual((float)BlendMode.One, pollen.GetComponent<ParticleSystemRenderer>().sharedMaterial.GetFloat("_DstBlend"), "the others glow");
            }
            finally { Object.DestroyImmediate(snow.gameObject); Object.DestroyImmediate(pollen.gameObject); }
        }

        /// T68: the Volcano's light is dark and comes from its embers: the weakest sun and the dimmest sky of the five, the
        /// lava's orange light from below (the ambient's ground) brighter than the sky's, warm highlights, bloom for the glow.
        [Test] public void TheVolcanosLightIsDarkAndEmberLit()
        {
            var volcano = Biome("Volcano");
            foreach (var other in new[] { "Highland", "Forest", "Desert", "Tundra" }.Select(Biome))
            {
                Assert.Less(volcano.Sun.grayscale * volcano.SunIntensity, other.Sun.grayscale * other.SunIntensity, $"a weaker sun than the {other.name}'s");
                Assert.Less(volcano.AmbientSky.grayscale, other.AmbientSky.grayscale, $"a dimmer sky than the {other.name}'s");
            }
            Assert.Greater(volcano.AmbientGround.r, volcano.AmbientSky.r, "lit from below by the lava more than by the sky");
            Assert.Greater(volcano.AmbientGround.r, 2f * volcano.AmbientGround.b, "in the lava's orange");
            Assert.Greater(volcano.HighlightTint.r, volcano.HighlightTint.b + 0.1f, "warm highlights");
            Assert.GreaterOrEqual(volcano.Bloom, 1f, "the cracks and the embers glow");
        }

        /// T68: the Volcano's motes are ash and embers: grey flakes that fall and drift, drawn over what is behind them (as the
        /// Tundra's snow); and orange embers that rise from the ground, glowing (added light) and flickering out.
        [Test] public void TheVolcanosAshFallsAndItsEmbersRise()
        {
            var volcano = Biome("Volcano");
            Color.RGBToHSV(volcano.Fall, out _, out float saturation, out _);
            Assert.Greater(volcano.Fall.a, 0f, "ash in the air");
            Assert.Less(saturation, 0.15f, "grey ash");
            Assert.That(volcano.FallSpeed, Is.InRange(0.3f, 1.5f), "falling, drifting");
            Assert.IsTrue(volcano.FallFlakes, "flakes, drawn over the ground");
            Assert.Greater(volcano.Embers.a, 0f, "embers in the air");
            Color.RGBToHSV(volcano.Embers, out float hue, out _, out _);
            Assert.That(hue * 360f, Is.InRange(10f, 45f), "orange");
            var embers = Vfx.Embers(volcano.Embers, volcano.EmberRate);
            try
            {
                var y = embers.velocityOverLifetime.y;
                Assert.Greater((y.constantMin + y.constantMax) * 0.5f, 0.3f, "they rise");
                Assert.AreEqual((float)BlendMode.One, embers.GetComponent<ParticleSystemRenderer>().sharedMaterial.GetFloat("_DstBlend"), "they glow");
                var alpha = embers.colorOverLifetime.color.gradient;
                int peaks = 0;
                for (float t = 0.02f; t < 1f; t += 0.02f)
                    if (alpha.Evaluate(t).a > alpha.Evaluate(t - 0.02f).a && alpha.Evaluate(t).a >= alpha.Evaluate(t + 0.02f).a && alpha.Evaluate(t).a > volcano.Embers.a * 0.8f) peaks++;
                Assert.GreaterOrEqual(peaks, 3, "they flicker");
            }
            finally { Object.DestroyImmediate(embers.gameObject); }
        }

        /// T62: the Forest's motes are fireflies: they hang in the air and blink, each several times in its life.
        [Test] public void FirefliesHangInTheAirAndBlink()
        {
            var forest = Biome("Forest");
            Assert.Greater(forest.Fall.a, 0f);
            Assert.IsTrue(forest.FallBlinks);
            Assert.Less(forest.FallSpeed, 0.3f, "hanging, not falling");
            var motes = Vfx.Fall(forest.Fall, forest.FallRate, forest.FallSpeed, forest.FallSize, forest.FallBlinks);
            try
            {
                var alpha = motes.colorOverLifetime.color.gradient;
                int peaks = 0;
                for (float t = 0.02f; t < 1f; t += 0.02f)
                    if (alpha.Evaluate(t).a > alpha.Evaluate(t - 0.02f).a && alpha.Evaluate(t).a >= alpha.Evaluate(t + 0.02f).a && alpha.Evaluate(t).a > forest.Fall.a * 0.8f) peaks++;
                Assert.GreaterOrEqual(peaks, 3, "it blinks");
            }
            finally { Object.DestroyImmediate(motes.gameObject); }
        }
    }

    /// T68 (SPEC-v3 §9.1): the Magma Titan's lava, creeping in from the arena's rim in its third phase, is the Volcano's lava
    /// surface: its creeping front crusting over, molten behind it (the heat in the vertex alpha, as the kit's).
    public class LavaRingTests
    {
        [Test] public void TheTitansLavaIsTheVolcanosLava()
        {
            var arena = new GameObject("Arena").transform;
            try
            {
                var lava = BossView.LavaRing(arena);
                Assert.AreEqual("EG/Surface", lava.sharedMaterial.shader.name);
                Assert.IsTrue(lava.sharedMaterial.IsKeywordEnabled("_LAVA"), "the surface's lava side");
                var mesh = lava.GetComponent<MeshFilter>().sharedMesh;
                var (v, c) = (mesh.vertices, mesh.colors);
                Assert.AreEqual(v.Length, c.Length, "its heat in every vertex");
                float inner = v.Min(p => p.magnitude);
                var front = Enumerable.Range(0, v.Length).Where(i => v[i].magnitude < inner + 1e-3f).Average(i => c[i].a);
                var behind = Enumerable.Range(0, v.Length).Where(i => v[i].magnitude > inner + 1e-3f).Average(i => c[i].a);
                Assert.Less(front, behind, "its front crusting over");
                Assert.Greater(behind, 0.9f, "molten behind it");
            }
            finally { Object.DestroyImmediate(arena.gameObject); }
        }
    }
}
