using System.IO;
using System.Linq;
using EG.Client;
using EG.Core;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// T94 (SPEC-v4 §4.1): an enemy's colour is its element's, from one place (Hostile).
    public class HostileColorTests
    {
        static float Hue(Color c) { Color.RGBToHSV(c, out float h, out _, out _); return h * 360f; }
        static float HueGap(Color a, Color b) { float d = Mathf.Abs(Hue(a) - Hue(b)) % 360f; return Mathf.Min(d, 360f - d); }

        /// AC-RK1: every attack of the five bosses (their own and the shared counters) in every phase is of that phase's
        /// element, and every NPC's thing of the NPC's; drawn within 15° of the element's hue (no element: Arcane).
        [Test] public void EveryEnemyThingIsInItsElementsTone()
        {
            var registry = EG.Data.ContentRegistry.Load();
            var c = registry.Build();
            Color Expected(Element e) => registry.ColorOf(e is Element.None ? Element.Arcane : e);
            int attacks = 0;
            Assert.AreEqual(5, c.Bosses.Count, "the five bosses");
            foreach (var boss in c.Bosses.Values)
                for (int p = 0; p < boss.Phases.Length; p++)
                    foreach (var attack in boss.Phases[p].Attacks.Concat(c.Counters))
                    {
                        var element = Hostile.ElementOf(c, boss, p + 1, Actor.Boss, attack);
                        Assert.AreEqual(boss.Phases[p].Element, element, $"{boss.Key} phase {p + 1}, attack {attack}: its phase's element");
                        var drawn = Hostile.Of(registry.ColorOf, element);
                        Assert.LessOrEqual(HueGap(drawn, Expected(element)), 15f, $"{boss.Key} phase {p + 1}, attack {attack}");
                        attacks++;
                    }
            var archetypes = new System.Collections.Generic.HashSet<Archetype>();
            foreach (var npc in registry.Enemies)
            {
                var element = Hostile.ElementOf(c, null, 0, Actor.Enemy(7), npc.Def.Id);
                Assert.AreEqual(npc.Def.Element, element, npc.Def.Key);
                Assert.LessOrEqual(HueGap(Hostile.Of(registry.ColorOf, element), Expected(element)), 15f, npc.Def.Key);
                archetypes.Add(npc.Def.Archetype);
            }
            TestContext.WriteLine($"{attacks} boss attacks by phase, {registry.Enemies.Count} NPCs");
            Assert.Greater(attacks, 40);
            Assert.AreEqual(3, archetypes.Count, "every NPC archetype");
        }

        /// The Magma Titan changes element with its phase (Earth → Fire): so does the colour of what it throws.
        [Test] public void APhaseChangeChangesTheColour()
        {
            var registry = EG.Data.ContentRegistry.Load();
            var c = registry.Build();
            var titan = c.Bosses.Values.Single(b => b.Key == "boss.magma_titan");
            Color At(int phase) => Hostile.Of(registry.ColorOf, Hostile.ElementOf(c, titan, phase, Actor.Boss, titan.Phases[phase - 1].Attacks[0]));
            Assert.Greater(HueGap(At(1), At(2)), 10f, "Earth, then Fire");
        }

        // ---------- T96 (AC-RK4): the danger edge against each level's floor ----------

        /// Each level's arena floor and the biome's ground around it: the median colour (sRGB) of the last image of a tour
        /// (`capture.py t96-arena-N --campaign --level N --tour 5`, its stop at the arena's south gate), read by
        /// `capture.py --floor t96-arena-N_04.png`; measured 2026-12-08, 1920x1080, the build of 9cdd5d6 (T95).
        /// A golden: measure again when a floor's look changes.
        static readonly (string map, Color32 arena, Color32 ground)[] Floors =
        {
            ("map.highland", new Color32(108, 102, 83, 255), new Color32(89, 112, 33, 255)),
            ("map.forest", new Color32(45, 66, 29, 255), new Color32(43, 72, 10, 255)),
            ("map.desert", new Color32(117, 92, 62, 255), new Color32(199, 141, 59, 255)),
            ("map.tundra", new Color32(104, 118, 132, 255), new Color32(203, 212, 226, 255)),
            ("map.volcano", new Color32(54, 34, 25, 255), new Color32(74, 57, 50, 255)),
        };

        static float Linear(float v) => v <= 0.04045f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
        static float RelativeLuminance(Color c) => 0.2126f * Linear(Mathf.Clamp01(c.r)) + 0.7152f * Linear(Mathf.Clamp01(c.g)) + 0.0722f * Linear(Mathf.Clamp01(c.b));
        static float Contrast(float a, float b) => (Mathf.Max(a, b) + 0.05f) / (Mathf.Min(a, b) + 0.05f);

        /// AC-RK4: on every level's arena floor and on the ground around it, one of the danger edge's two tones stands out
        /// at least 3:1 (WCAG relative luminance) in each element its boss fights in: the bright edge in the element's enemy
        /// tone, or the dark outline as it is laid over that floor.
        [Test] public void TheDangerEdgeReadsOnEveryLevelsFloor()
        {
            var registry = EG.Data.ContentRegistry.Load();
            var c = registry.Build();
            var bosses = new System.Collections.Generic.HashSet<string>();
            foreach (var (key, arena, ground) in Floors)
            {
                var map = c.Maps.Values.Single(m => m.Key == key);
                var boss = c.BossOf(map.Boss);
                bosses.Add(boss.Key);
                foreach (var element in boss.Phases.Select(p => p.Element).Distinct())
                {
                    var bright = Hostile.Of(registry.ColorOf, element);
                    var dark = DangerEdge.DarkOf(bright);
                    foreach (var (floor, where) in new[] { ((Color)arena, "arena floor"), ((Color)ground, "ground") })
                    {
                        float under = RelativeLuminance(floor);
                        float edge = Contrast(RelativeLuminance(bright), under);
                        float outline = Contrast(dark.a * RelativeLuminance(dark) + (1f - dark.a) * under, under);   // blended in linear light
                        TestContext.WriteLine($"{key} {boss.Key} {element} on its {where}: bright {edge:0.0}:1, dark {outline:0.0}:1");
                        Assert.GreaterOrEqual(Mathf.Max(edge, outline), 3f, $"{key} ({boss.Key}, {element}) on its {where}");
                    }
                }
            }
            Assert.AreEqual(5, bosses.Count, "the five levels' five bosses");
        }

        /// T96 (SPEC-v4 §4.1): the dodge hint names the danger signature, not a colour.
        [Test] public void TheDodgeHintNamesTheSignatureNotAColour()
        {
            var (_, tr, en) = EG.Client.Ui.Strings.All.Single(s => s.key == "hint.dash");
            Assert.AreEqual("Kenarı parlayan işaretler tehlikedir: {0} ile kaçın.", tr);
            Assert.AreEqual("Markings with a glowing edge are danger: dodge with {0}.", en);
        }

        /// AC-RK2: the danger magenta is gone and no client source holds a colour of its own for enemies: Hostile is the source.
        [Test] public void NoClientSourceHoldsADangerColourOfItsOwn()
        {
            var files = Directory.GetFiles("Assets/_Project/Scripts/Client", "*.cs", SearchOption.AllDirectories);
            Assert.Greater(files.Length, 20);
            foreach (var f in files)
            {
                var text = File.ReadAllText(f);
                Assert.IsFalse(text.Contains("DangerColor"), f + ": DangerColor");
                Assert.IsFalse(text.Contains("0.95f, 0.28f, 0.85f"), f + ": the old magenta");
            }
            foreach (var user in new[] { "SpellViews.cs", "SpellShapes.cs", "WorldView.cs", "BossView.cs", "Ui/Hud.cs" })   // SpellShapes is handed it
                Assert.IsTrue(File.ReadAllText("Assets/_Project/Scripts/Client/" + user).IndexOf("hostile", System.StringComparison.OrdinalIgnoreCase) >= 0, user + " colours its enemies by Hostile");
        }
    }
}
