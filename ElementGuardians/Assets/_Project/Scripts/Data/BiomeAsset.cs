using UnityEngine;

namespace EG.Data
{
    /// A biome's palette and profile (SPEC-v2 §6.2, SPEC-v3 §9.2): the kit's materials are built from it (EG/Run Project
    /// Setup), and a level puts its light, fog, colour grading and motes on the world while it is up (T58). The colours'
    /// defaults are the Windswept Highland: weathered grey stone, meadow green, mint-turquoise runes. The profile's defaults
    /// (sun angles, fog distances, post-processing) are the arena's look, the one every level had before T58.
    [CreateAssetMenu(menuName = "EG/Biome")]
    public sealed class BiomeAsset : ScriptableObject
    {
        public string Key = "biome.highland";
        [Tooltip("Emissive glyphs. Keep at least 40 degrees of hue from the boss's magenta danger colour (AC-V10).")]
        public Color Rune = new(0.35f, 1f, 0.82f);
        public float RuneIntensity = 3.2f;
        public Color Stone = new(0.86f, 0.87f, 0.84f), Moss = new(0.5f, 0.62f, 0.37f), Bark = new(0.34f, 0.26f, 0.2f),
                     Leaf = new(0.34f, 0.5f, 0.3f), Wood = new(0.46f, 0.32f, 0.2f), Metal = new(0.66f, 0.52f, 0.32f);
        [Tooltip("Self-lit kit parts (mushroom lamps): the same 40 degree rule as the runes.")]
        public Color Glow = new(0.35f, 1f, 0.82f);
        public Color AmbientSky = new(0.62f, 0.7f, 0.76f), AmbientEquator = new(0.46f, 0.52f, 0.48f), AmbientGround = new(0.22f, 0.24f, 0.2f);
        public Color Fog = new(0.6f, 0.7f, 0.72f);
        public Color Sun = new(1f, 0.95f, 0.84f);
        public float SunIntensity = 1.45f;
        [Tooltip("The key light's height over the horizon and its turn about the vertical, in degrees.")]
        public Vector2 SunAngles = new(58f, -32f);
        [Tooltip("Linear fog, metres from the camera: where it begins and where it is whole. The ground in view lies 33-53 m away.")]
        public float FogStart = 42f, FogEnd = 70f;
        [Tooltip("Colour grading: post exposure (EV), contrast and saturation (-100..100).")]
        public float Exposure = 0.35f, Contrast = 12f, Saturation = -6f;
        [Tooltip("Colour grading's filter: multiplies the whole picture (white: none).")]
        public Color Filter = Color.white;
        [Tooltip("Split toning: what the dark and the bright parts of the picture lean to (grey: neither).")]
        public Color ShadowTint = Color.grey, HighlightTint = Color.grey;
        public float Bloom = 0.9f, BloomThreshold = 1.05f, Vignette = 0.28f;
        [Tooltip("Motes in the air over a level in this biome (the Volcano's ash, the Highland's pollen). Alpha 0: none.")]
        public Color Fall;
        [Tooltip("Motes born each second, how fast they fall (m/s) and how big they are (m).")]
        public float FallRate = 110f, FallSpeed = 1.5f, FallSize = 0.11f;
        [Tooltip("The motes blink, several times each (fireflies).")]
        public bool FallBlinks;
        [Tooltip("How fast the wind carries the motes sideways, m/s (the Desert's blown sand; 0.45: a drift).")]
        public float FallWind = 0.45f;
        [Tooltip("The motes are flakes drawn over what is behind them, not light added to it (the Tundra's snow over bright snow).")]
        public bool FallFlakes;
        [Tooltip("Embers rising from the ground, glowing and flickering out (the Volcano's, T68), and how many are born each second. Alpha 0: none.")]
        public Color Embers;
        public float EmberRate = 50f;
        [Tooltip("Light shafts along the sun's direction, drawn over the view (the Forest's, through its canopy). Alpha 0: none.")]
        public Color Shafts;

        /// Ambient light, fog and (when given) the key light for a level in this biome.
        public void ApplyLighting(Light sun = null)
        {
            if (sun != null)
            {
                sun.color = Sun; sun.intensity = SunIntensity;
                sun.transform.rotation = Quaternion.Euler(SunAngles.x, SunAngles.y, 0f);
            }
            RenderSettings.ambientSkyColor = AmbientSky;
            RenderSettings.ambientEquatorColor = AmbientEquator;
            RenderSettings.ambientGroundColor = AmbientGround;
            RenderSettings.fogColor = Fog;
            RenderSettings.fogStartDistance = FogStart; RenderSettings.fogEndDistance = FogEnd;
        }
    }
}
