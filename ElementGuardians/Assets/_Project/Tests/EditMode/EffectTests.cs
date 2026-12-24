using System.Linq;
using EG.Client;
using EG.Core;
using EG.Data;
using EG.Net;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// T69 (SPEC-v3 §9.3, AC-V5): a hit sparks in its element's colour; a strong hit (the affinity matrix) bursts and
    /// flashes, a weak one only puffs, dull. A level gained rises in gold round the player; a purchase and the loot taken in
    /// pop. Every hit shares one particle system (forty NPCs trade blows: AC-V5's frame budget). None of it is the boss's
    /// danger magenta (AC-V10).
    public class EffectTests
    {
        static readonly Color Fire = new(1f, 0.42f, 0.12f);

        [TearDown] public void TearDown()   // the shared system goes with the test; the next effect makes it again
        {
            var go = GameObject.Find("HitSparks");
            if (go != null) Object.DestroyImmediate(go);
        }

        /// The sparks one effect leaves in the shared system.
        static ParticleSystem.Particle[] After(System.Action effect)
        {
            var ps = Vfx.HitSystem;
            ps.Clear();
            effect();
            var parts = new ParticleSystem.Particle[ps.particleCount];
            ps.GetParticles(parts);
            return parts;
        }

        static float Hue(Color c) { Color.RGBToHSV(c, out float h, out _, out _); return h * 360f; }
        static float Saturation(Color c) { Color.RGBToHSV(c, out _, out float s, out _); return s; }

        [Test] public void AHitSparksInItsElementsColour()
        {
            var parts = After(() => Vfx.Hit(Vector3.zero, Fire, strong: false, weak: false));
            Assert.GreaterOrEqual(parts.Length, 8, "sparks");
            foreach (var p in parts) Assert.Less(Mathf.Abs(Hue(p.startColor) - Hue(Fire)), 3f, "the fire's colour");
        }

        [Test] public void StrongHitsBurstAndFlashWeakOnesOnlyPuff()
        {
            var normal = After(() => Vfx.Hit(Vector3.zero, Fire, strong: false, weak: false));
            var strong = After(() => Vfx.Hit(Vector3.zero, Fire, strong: true, weak: false));
            var weak = After(() => Vfx.Hit(Vector3.zero, Fire, strong: false, weak: true));
            Assert.Greater(strong.Length, normal.Length, "more sparks");
            Assert.Greater(normal.Length, weak.Length, "fewer sparks");
            Assert.Greater(strong.Max(p => p.startSize), 2f * normal.Max(p => p.startSize), "a strong hit flashes");
            Assert.Less(weak.Max(p => p.startSize), 0.3f, "a weak one does not");
            Assert.Less(weak.Average(p => Saturation(p.startColor)), 0.5f * normal.Average(p => Saturation(p.startColor)), "a weak hit is dull");
        }

        [Test] public void ALevelGainedRisesInGold()
        {
            var up = Vfx.LevelUp(Vector3.zero);
            Assert.IsNotNull(up, "the level-up's own rising sparks");
            try
            {
                Assert.That(Hue(up.main.startColor.color), Is.InRange(35f, 55f), "gold");
                Assert.Greater(up.velocityOverLifetime.y.constantMin, 0.5f, "they rise");
                var bursts = new ParticleSystem.Burst[up.emission.burstCount];
                up.emission.GetBursts(bursts);
                Assert.GreaterOrEqual(bursts.Sum(b => b.count.constant), 40f, "a column of them");
            }
            finally { Object.DestroyImmediate(up.gameObject); }
        }

        [Test] public void APurchasePopsInGold()
        {
            var parts = After(() => Vfx.Purchase(Vector3.zero));
            Assert.GreaterOrEqual(parts.Length, 12);
            Assert.That(Hue(parts[0].startColor), Is.InRange(35f, 55f), "gold");
        }

        /// AC-V10 as AC-RK7 says (T95; was NoEffectIsTheBossMagenta): danger is the signature, not a colour, and no player's or
        /// scenery's effect carries it: a level gained, the air's motes, embers and light shafts, a player's wall and area.
        [Test] public void NoEffectCarriesTheDangerSignature()
        {
            var made = new System.Collections.Generic.List<GameObject>
            {
                Vfx.LevelUp(Vector3.zero).gameObject, Vfx.Fall(Color.white, 10f, 1f, 0.1f).gameObject, Vfx.Embers(Vfx.Gold, 5f).gameObject,
                Vfx.Shafts(Color.white, Vector3.down).gameObject, WallShape.Build(null, Vector3.zero, Vector3.right * 3f, Color.yellow),
            };
            Vfx.Hit(Vector3.zero, Fire, strong: true, weak: false);
            made.Add(Vfx.HitSystem.gameObject);
            var w = World(out var app);
            try
            {
                var spell = w.Content.Spells.Values.First(s => s.Family == SpellFamily.Area);
                w.Spells.Handle(new NetEvent { Type = (byte)EvType.AreaSpawn, A = 0, Id = 900, Def = spell.Id, P = Vector2.zero, F1 = 3f, T1 = 0, T2 = 100 });
                made.Add(w.transform.Find("Spells/Zone900").gameObject);
                foreach (var go in made) Assert.IsEmpty(go.GetComponentsInChildren<DangerEdge>(true), go.name);
            }
            finally { foreach (var go in made) if (go != null && go.transform.root != w.transform) Object.DestroyImmediate(go); Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }

        // ---------- T95 (SPEC-v4 §4.1, AC-RK3): the danger signature ----------

        /// A WorldView as the client builds it, without a match or a scene: its content, its boss and its spells.
        static WorldView World(out ClientApp app)
        {
            var registry = ContentRegistry.Load();
            app = new GameObject("App").AddComponent<ClientApp>();
            Set(app, "Registry", registry);
            var w = new GameObject("World").AddComponent<WorldView>();
            Set(w, "App", app);
            Set(w, "Content", registry.Build());
            Set(w, "Boss", BossView.Create(w.transform, w.Content));
            Set(w, "Spells", new SpellViews(w));
            return w;
        }

        static void Set(object o, string property, object value) => o.GetType().GetProperty(property).SetValue(o, value);

        static float Luminance(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        /// AC-RK3: every ground mark of an enemy's attack (every boss attack's telegraph in every phase, the counters' bands and
        /// chevrons and shock, a danger area, a shock ring, each NPC archetype's windup strip) carries the two-tone edge: a dark
        /// outline under it, wider, drawn first, and the bright edge over it pulsing fast. A player's area does not.
        [Test] public void EveryEnemyGroundMarkCarriesTheDangerSignature()
        {
            var w = World(out var app);
            try
            {
                var c = w.Content;
                var attacks = c.Bosses.Values.SelectMany(b => b.Phases).SelectMany(p => p.Attacks).Concat(c.Counters).Distinct().ToList();
                foreach (var id in attacks)
                    w.Spells.Handle(new NetEvent { Type = (byte)EvType.BossAttack, Code = (byte)AttackStage.Telegraph, Def = id, A = 0, B = 1,
                                                   P = new Vector2(2f, -6f), V = new Vector2(-3f, -5f), Tick = 10, T1 = 40 });
                var area = attacks.First(id => c.Attack(id).Emitters[0].Pattern == PatternKind.Circles);
                w.Spells.Handle(new NetEvent { Type = (byte)EvType.AreaSpawn, A = Actor.Boss, Id = 901, Def = area, P = new Vector2(1f, -4f), F1 = 2.5f, T1 = 0, T2 = 100 });
                w.Spells.Handle(new NetEvent { Type = (byte)EvType.RingSpawn, Id = 902, P = Vector2.zero, F1 = 6f, F2 = 1f, Tick = 10 });
                var spell = c.Spells.Values.First(s => s.Family == SpellFamily.Area);
                w.Spells.Handle(new NetEvent { Type = (byte)EvType.AreaSpawn, A = 0, Id = 900, Def = spell.Id, P = Vector2.zero, F1 = 3f, T1 = 0, T2 = 100 });
                int npcId = 3;
                foreach (var archetype in new[] { Archetype.Melee, Archetype.Ranged, Archetype.Charger })
                    WindupMark(w, Actor.Enemy(npcId++), c.Enemies.Values.First(e => e.Archetype == archetype && e.Damage > 0f), 10, 30);

                int marks = 0;
                foreach (var r in w.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var m = r.sharedMaterial != null ? r.sharedMaterial.name : "";
                    if (m != "M_Line" && m != "M_DecalAdd") continue;   // a bright edge or line; fills, bodies and funnels are not edges
                    string path = string.Join("/", r.GetComponentsInParent<Transform>(true).Select(t => t.name).Reverse());
                    if (path.Contains("Guardian") || path.Contains("MirrorCage") || path.Contains("PrismCrystals")) continue;   // the boss's body and its states
                    var edge = r.GetComponent<DangerEdge>();
                    if (path.Contains("Zone900")) { Assert.IsNull(edge, path + ": a player's area"); continue; }
                    Assert.IsNotNull(edge, path + ": an enemy's ground mark carries the signature");
                    marks++;
                    var dark = edge.Dark;
                    Assert.AreEqual("M_Decal", dark.sharedMaterial.name, path + ": the outline is laid over the ground, not added to it");
                    var block = new MaterialPropertyBlock(); dark.GetPropertyBlock(block);
                    var darkColour = block.GetColor("_BaseColor");
                    Assert.Less(Luminance(darkColour), 0.25f * Luminance(edge.Colour), path + ": dark outline");
                    Assert.GreaterOrEqual(darkColour.a, 0.7f, path + ": an outline that hides the ground under it");
                    Assert.Less(dark.sortingOrder, r.sortingOrder, path + ": drawn under the bright edge");
                    Assert.AreEqual(r.transform, dark.transform.parent, path + ": the outline goes with its edge");
                    Assert.Greater(dark.transform.localScale.x, 1f, path + ": wider than the bright edge");
                    Assert.Greater(Mathf.Abs(Luminance(edge.ColourAt(0f)) - Luminance(edge.ColourAt(0.5f * Mathf.PI / DangerEdge.Rate))), 0.1f * Luminance(edge.Colour), path + ": a pulse");
                }
                TestContext.WriteLine($"{attacks.Count} boss attacks, {marks} enemy marks");
                Assert.Greater(marks, attacks.Count, "the marks of every attack, the areas and the NPCs");
                Assert.AreEqual(20f, DangerEdge.Rate, "the fast pulse kept (SPEC-v4 §4.1)");
            }
            finally
            {
                Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject);
                foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None)) if (ps.name == "Burst") Object.DestroyImmediate(ps.gameObject);   // a danger area's burst
            }
        }

        /// T96 (SPEC-v4 §4.1, the rule AC-RK5 looks at): an enemy's projectile is a dark core in its element's bright halo, with a
        /// bright rim; a player's is a bright core. Each element's player projectile against an enemy's of that element's colour.
        [Test] public void AnEnemyProjectileIsADarkCoreInABrightHalo()
        {
            var w = World(out var app);
            try
            {
                var c = w.Content;
                var attack = c.Bosses.Values.First().Phases[0].Attacks[0];
                var spells = c.Spells.Values.Where(s => s.Family == SpellFamily.Projectile).GroupBy(s => s.Element).Select(g => g.First()).ToList();
                Assert.GreaterOrEqual(spells.Count, 3, "a player projectile of each element");
                ushort id = 910;
                foreach (var spell in spells)
                {
                    ushort mine = id++, theirs = id++;
                    w.Spells.Handle(new NetEvent { Type = (byte)EvType.ProjSpawn, A = 0, Id = mine, Def = spell.Id, V = new Vector2(0f, 5f), F1 = 0.3f, F2 = 10f, Code = (byte)Team.Players });
                    w.Spells.Handle(new NetEvent { Type = (byte)EvType.ProjSpawn, A = Actor.Boss, Id = theirs, Def = attack, V = new Vector2(0f, 5f), F1 = 0.3f, F2 = 10f, Code = (byte)Team.Boss });
                    (Color core, Color emission, Color rim, Color halo) Look(ushort p)
                    {
                        var go = w.transform.Find($"Spells/Proj{p}");
                        var block = new MaterialPropertyBlock();
                        go.Find("Shape").GetComponent<MeshRenderer>().GetPropertyBlock(block);
                        var glow = new MaterialPropertyBlock();
                        go.Find("Glow").GetComponent<MeshRenderer>().GetPropertyBlock(glow);
                        return (block.GetColor("_BaseColor"), block.GetColor("_EmissionColor"), block.GetColor("_RimColor"), glow.GetColor("_BaseColor"));
                    }
                    var enemy = Look(theirs); var player = Look(mine);
                    string what = $"{spell.Key} ({spell.Element})";
                    Assert.Less(Luminance(enemy.core), 0.25f * Luminance(enemy.halo), what + ": an enemy's core is dark");
                    Assert.Less(Luminance(enemy.emission), 0.25f * Luminance(enemy.halo), what + ": and does not glow");
                    Assert.GreaterOrEqual(Luminance(enemy.rim), Luminance(enemy.halo), what + ": a bright rim round it");
                    Assert.GreaterOrEqual(Luminance(enemy.halo), Luminance(w.BossHostile), what + ": a halo as bright as the element's tone");
                    if (spell.Element != Element.Earth)   // the rock is stone-coloured, its own look
                        Assert.Greater(Luminance(player.core), 0.5f, what + ": a player's core is bright");
                    Assert.Greater(Luminance(player.core), 2f * Luminance(enemy.core), what + ": the two tell apart");
                }
            }
            finally { Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }

        // ---------- T98 (SPEC-v4 §5.1, AC-YB1, AC-YB2): a windup's mark ----------

        static readonly System.Reflection.MethodInfo HandleEnemy = typeof(WorldView).GetMethod("HandleEnemy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        static readonly System.Reflection.MethodInfo OnEnemies = typeof(WorldView).GetMethod("OnEnemies", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        static readonly System.Reflection.MethodInfo ClearEnemies = typeof(WorldView).GetMethod("ClearEnemies", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        static readonly System.Reflection.MethodInfo DrawVines = typeof(WorldView).GetMethod("DrawVines", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        static readonly System.Text.RegularExpressions.Regex DestroyInEditMode = new("Destroy may not be called from edit mode");

        /// The NPC `def` (actor `actor`) winds up at (4, 4), aimed down -z, from tick `tick` to `t1`: what the client drew
        /// for it (null for nothing). A ranged NPC's line goes on a timer (edit mode cannot destroy it: that error is expected).
        static Transform WindupMark(WorldView w, int actor, EnemyDef def, uint tick = 100, uint t1 = 118)
        {
            var had = new System.Collections.Generic.HashSet<Transform>(w.transform.Cast<Transform>());
            if (def.Archetype == Archetype.Ranged && def.Damage > 0f) UnityEngine.TestTools.LogAssert.Expect(LogType.Error, DestroyInEditMode);
            HandleEnemy.Invoke(w, new object[] { new NetEvent { Type = (byte)EvType.NpcWindup, A = actor, Def = def.Id, P = new Vector2(4f, 4f), V = new Vector2(0f, -1f), Tick = tick, T1 = t1 }, false });
            return w.transform.Cast<Transform>().SingleOrDefault(t => !had.Contains(t));
        }

        /// The world box round the parts of `mark` that `which` picks and that are showing.
        static Bounds Box(Transform mark, System.Func<MeshRenderer, bool> which)
        {
            var parts = mark.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && which(r)).ToList();
            Assert.IsNotEmpty(parts, mark.name);
            var box = parts[0].bounds;
            foreach (var r in parts.Skip(1)) box.Encapsulate(r.bounds);
            return box;
        }

        static bool Bright(MeshRenderer r) => r.sharedMaterial.name is "M_Line" or "M_DecalAdd";
        static bool Filling(MeshRenderer r) => r.name.EndsWith("Fill");

        /// AC-YB1: a ranged NPC's windup is a thin line (at most 0.3 m wide); a melee NPC's and a charger's is a bar at least
        /// 1 m wide: the ground its strike covers, the very shape the server hits by (CombatSim.NpcStrikeShape), from the NPC
        /// to the strike's tip and as wide as it. Every NPC of the content; a harmless one (the Root Guardian's sapling) marks
        /// nothing, as the AI reads no danger in it (Danger).
        [Test] public void AShotIsALineASwingOrAChargeABar()
        {
            var w = World(out var app);
            try
            {
                int id = 1, lines = 0, bars = 0;
                foreach (var npc in w.Content.Enemies.Values)
                {
                    var mark = WindupMark(w, Actor.Enemy(id++), npc);
                    if (npc.Damage <= 0f) { Assert.IsNull(mark, npc.Key + ": a harmless swing is no danger"); continue; }
                    var box = Box(mark, Bright);
                    if (npc.Archetype == Archetype.Ranged)
                    {
                        lines++;
                        Assert.LessOrEqual(box.size.x, 0.3f, npc.Key + ": a thin line");
                        Assert.IsNull(mark.GetComponent<StrikeBar>(), npc.Key);
                        continue;
                    }
                    bars++;
                    Assert.IsNotNull(mark.GetComponent<StrikeBar>(), npc.Key);
                    var s = CombatSim.NpcStrikeShape(npc, new System.Numerics.Vector2(4f, 4f), new System.Numerics.Vector2(0f, -1f));
                    float wide = Mathf.Max(2f * s.HalfWidth, 2f * s.Reach * Mathf.Sin(Mathf.Min(s.HalfAngle, 0.5f * Mathf.PI)));
                    Assert.GreaterOrEqual(box.size.x, 1f, npc.Key + ": a bar");
                    Assert.AreEqual(wide, box.size.x, 0.01f, npc.Key + ": as wide as its strike");
                    Assert.AreEqual(4f, box.max.z, 0.01f, npc.Key + ": from the NPC");
                    Assert.AreEqual(s.Length + s.Reach, box.size.z, 0.01f, npc.Key + ": to its strike's tip");
                }
                Assert.Greater(lines, 0); Assert.Greater(bars, 0);
            }
            finally { Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }

        /// AC-YB2: the bar's filled part is the share of the windup gone (by the server's clock the world is drawn at), from
        /// the NPC toward the strike's tip; it is full at the windup's T1, the tick the strike lands
        /// (EnemyTests.TheStrikeLandsAtItsWindupsEndEvenWhenPushed), and not a tick before. A swing's and a charge's.
        [Test] public void TheBarFillsAsTheWindupGoesAndIsFullAtTheStrike()
        {
            var w = World(out var app);
            try
            {
                int id = 1;
                foreach (var arch in new[] { Archetype.Melee, Archetype.Charger })
                {
                    var npc = w.Content.Enemies.Values.First(e => e.Archetype == arch && e.Damage > 0f);
                    var bar = WindupMark(w, Actor.Enemy(id++), npc, 100, 118).GetComponent<StrikeBar>();
                    var s = CombatSim.NpcStrikeShape(npc, new System.Numerics.Vector2(4f, 4f), new System.Numerics.Vector2(0f, -1f));
                    float start = 100 * SimConstants.Dt, end = 118 * SimConstants.Dt, depth = s.Length + s.Reach;
                    Assert.AreEqual(end, bar.End, 1e-6f, npc.Key + ": it ends at the windup's T1");
                    foreach (float share in new[] { 0.1f, 0.3f, 0.5f, 0.7f, 0.9f, 1f })
                    {
                        bar.Show(start + share * (end - start));
                        string at = $"{npc.Key} at {share:P0} of its windup";
                        Assert.AreEqual(share, bar.Filled, 1e-4f, at);
                        var filled = Box(bar.transform, Filling);
                        Assert.AreEqual(4f, filled.max.z, 0.01f, at + ": filled from the NPC");
                        Assert.AreEqual(share * depth, 4f - filled.min.z, 0.01f, at + ": this far toward its tip");
                    }
                    bar.Show(start - 0.5f);
                    Assert.AreEqual(0f, bar.Filled, npc.Key + ": the world is drawn before the windup began");
                    Assert.IsFalse(bar.GetComponentsInChildren<MeshRenderer>().Any(r => r.enabled && Filling(r)), npc.Key + ": nothing filled");
                    bar.Show(end - SimConstants.Dt);
                    Assert.Less(bar.Filled, 1f, npc.Key + ": not full a tick early");
                    bar.Show(end);
                    Assert.AreEqual(1f, bar.Filled, npc.Key + ": full at its T1");
                }
            }
            finally { Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }

        // ---------- T100 (SPEC-v4 §5.1, Should): a boss's area marks fill too ----------

        /// A boss's area mark fills like an NPC's bar: out from its centre, the filled share is the share of the telegraph gone
        /// (by the server's clock the world is drawn at, from the attack's tick), full when the emitter fires and not a tick
        /// before. Every circle, spike line, meteor and lightning cluster and wind cone of every boss, and a shove's band (a
        /// burrow's from as the boss goes under, T112: only then is it known where it comes up).
        [Test] public void ABossAreaMarkFillsAsItsTelegraphGoes()
        {
            var w = World(out var app);
            try
            {
                var c = w.Content;
                bool Area(EmitterDef em) => em.Pattern is PatternKind.Circles or PatternKind.Spikes or PatternKind.Lightning or PatternKind.Gust
                                            || em.Pattern == PatternKind.Shove && em.Push >= 0f;   // a pull hits who is outside: no fill
                var attacks = new[] { c.Boss }.Concat(c.Bosses.Values).SelectMany(b => b.Phases).SelectMany(p => p.Attacks).Concat(c.Counters)
                    .Distinct().Select(c.Attack).Where(a => a.Emitters.Any(Area))
                    .OrderBy(a => !CombatSim.Burrows(a)).ToList();   // burrows first: going under clears the telegraphs drawn so far, which edit mode may not Destroy
                float start = 100 * SimConstants.Dt, t1 = 130 * SimConstants.Dt;
                foreach (var a in attacks)
                {
                    bool burrow = CombatSim.Burrows(a);
                    var before = w.GetComponentsInChildren<FillOverTime>(true).ToList();
                    w.Spells.Handle(new NetEvent { Type = (byte)EvType.BossAttack, Code = (byte)(burrow ? AttackStage.Active : AttackStage.Telegraph), Def = a.Id, A = 0, B = 1,
                                                   P = new Vector2(2f, -6f), V = new Vector2(-3f, -5f), Tick = burrow ? 130u : 100u, T1 = 130,
                                                   F1 = c.Arena.BossPosition.X, F2 = c.Arena.BossPosition.Y });   // the boss at its spawn (T103)
                    var fills = w.GetComponentsInChildren<FillOverTime>(true).Except(before).ToList();
                    Assert.IsNotEmpty(fills, a.Key + ": its area marks fill");
                    var fires = a.Emitters.Where(Area).Select(em => t1 + em.Delay).ToList();
                    if (a.Emitters.All(em => em.Pattern == PatternKind.Gust && em.StartAngleDeg == 0f))   // the cone opens toward its target
                    {
                        var toAim = new Vector3(2f - c.Arena.BossPosition.X, 0f, -6f - c.Arena.BossPosition.Y).normalized;
                        Assert.Greater(Vector3.Dot(fills[0].Fill.forward, toAim), 0.999f, a.Key + ": toward its target");
                    }
                    foreach (var f in fills)
                    {
                        Assert.AreEqual(burrow ? t1 : start, f.Start, 1e-5f, a.Key + (burrow ? ": from the tick it goes under" : ": from the attack's tick"));
                        Assert.IsTrue(fires.Any(x => Mathf.Abs(x - f.End) < 1e-4f), $"{a.Key}: full when an emitter fires, not at {f.End}");
                        foreach (float share in new[] { 0.1f, 0.5f, 0.9f, 1f })
                        {
                            f.Show(f.Start + share * (f.End - f.Start));
                            Assert.AreEqual(share, f.Filled, 1e-4f, $"{a.Key} at {share:P0}");
                            Assert.AreEqual(share * f.Radius, f.Fill.localScale.x, 1e-3f, $"{a.Key} at {share:P0}: this far out");
                        }
                        f.Show(f.Start - 0.5f);
                        Assert.IsFalse(f.Fill.GetComponent<MeshRenderer>().enabled, a.Key + ": nothing filled before the telegraph");
                        f.Show(f.End - SimConstants.Dt);
                        Assert.Less(f.Filled, 1f, a.Key + ": not full a tick early");
                    }
                }
                Assert.IsTrue(attacks.Any(a => a.Emitters.Any(em => em.Pattern == PatternKind.Gust)), "the wind cone is among them");
            }
            finally { Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }

        /// T103 (AC-BM5's "difference 0"): a boss's telegraph is drawn from where its event says the boss stands (F1, F2),
        /// not from its spawn. Every mark of every boss's attacks and of the counters, drawn for a boss that walked off by d
        /// with its targets moved alike, is the mark drawn at the spawn moved by d (to float rounding), turned and sized
        /// alike; a summon's circles stay by the rim, where the server puts the minions.
        [Test] public void ABossMarkIsDrawnFromWhereItsEventSaysTheBossStands()
        {
            var w = World(out var app);
            try
            {
                var c = w.Content;
                var spawn = new Vector2(c.Arena.BossPosition.X, c.Arena.BossPosition.Y);
                var d = new Vector2(3.5f, -2.25f);
                System.Collections.Generic.List<Transform> Marks(BossAttackDef a, Vector2 boss)
                {
                    var before = new System.Collections.Generic.HashSet<Transform>(w.GetComponentsInChildren<Transform>(true));
                    w.Spells.Handle(new NetEvent { Type = (byte)EvType.BossAttack, Code = (byte)AttackStage.Telegraph, Def = a.Id, A = 0, B = 1,
                                                   P = boss + new Vector2(2f, -8f), V = boss + new Vector2(-3f, -7f), F1 = boss.x, F2 = boss.y, Tick = 100, T1 = 130 });
                    return w.GetComponentsInChildren<Transform>(true).Where(t => !before.Contains(t)).ToList();
                }
                var attacks = new[] { c.Boss }.Concat(c.Bosses.Values).SelectMany(b => b.Phases).SelectMany(p => p.Attacks).Concat(c.Counters)
                    .Distinct().Select(c.Attack).ToList();
                int rooted = 0;
                foreach (var a in attacks)
                {
                    var home = Marks(a, spawn);
                    var moved = Marks(a, spawn + d);
                    Assert.AreEqual(home.Count, moved.Count, a.Key);   // a burrow draws nothing
                    bool summon = a.Emitters.All(em => em.Pattern == PatternKind.Summon);
                    var shift = summon ? Vector3.zero : new Vector3(d.x, 0f, d.y);
                    for (int i = 0; i < home.Count; i++)
                    {
                        string at = $"{a.Key}: {moved[i].name}";
                        Assert.Less((moved[i].position - home[i].position - shift).magnitude, 1e-4f, at + " is drawn from where the boss stands");
                        Assert.Less(Quaternion.Angle(moved[i].rotation, home[i].rotation), 0.01f, at + " turned alike");
                        Assert.Less((moved[i].lossyScale - home[i].lossyScale).magnitude, 1e-4f, at + " sized alike");
                    }
                    if (home.Count > 0 && a.Emitters.Any(em => em.Pattern is not (PatternKind.Circles or PatternKind.Lightning or PatternKind.Summon or PatternKind.Burrow))) rooted++;
                }
                Assert.Greater(rooted, 10, "the attacks drawn from the boss itself are among them");
            }
            finally { Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }

        /// T112 (SPEC-v4 §7.1, AC-BM2's exception): a burrow's telegraph marks nothing where the Sphinx stands (where it comes
        /// up is not yet known); as it goes under, the active stage's event says where (F1, F2): its burst's band and shock are
        /// drawn there, and the ring of sand its body will come up through, as wide as its body.
        [Test] public void ABurrowsBurstIsMarkedWhereItComesUp()
        {
            var w = World(out var app);
            try
            {
                var stand = new Vector2(0f, 2f); var exit = new Vector2(-3f, -6.5f);
                Transform[] Drawn(AttackStage stage, Vector2 boss, uint tick)
                {
                    var before = new System.Collections.Generic.HashSet<Transform>(w.GetComponentsInChildren<Transform>(true));
                    w.Spells.Handle(new NetEvent { Type = (byte)EvType.BossAttack, Code = (byte)stage, Def = 1053, A = 1, B = 0,
                                                   P = new Vector2(-2f, -4f), V = new Vector2(5f, 3f), F1 = boss.x, F2 = boss.y, Tick = tick, T1 = 124 });
                    return w.GetComponentsInChildren<Transform>(true).Where(t => !before.Contains(t)).ToArray();
                }
                Assert.IsEmpty(Drawn(AttackStage.Telegraph, stand, 100), "nothing where it stands");
                var marks = Drawn(AttackStage.Active, exit, 124);
                var at = new Vector3(exit.x, 0f, exit.y);
                Assert.Less(Vector3.Distance(marks.Single(t => t.name == "ShoveMark").position, at), 1e-4f, "its burst's band where it comes up");
                var shock = marks.Single(t => t.name == "Shock");
                Assert.Less(Vector3.Distance(new Vector3(shock.position.x, 0f, shock.position.z), at), 1e-4f, "its shock there");
                var mound = marks.Single(t => t.name == "Mound");
                Assert.Less(Vector3.Distance(new Vector3(mound.position.x, 0f, mound.position.z), at), 1e-4f, "the sand it comes up through");
                Assert.AreEqual(w.BossRules.BodyRadius, mound.lossyScale.x, 1e-4f, "as wide as its body");
            }
            finally { Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }

        /// T104 (SPEC-v4 §7.1): the boss's snapshot (Id 0) is where the own character's prediction meets the boss's body;
        /// a new sim puts the boss back at its spawn, for the prediction and the view.
        [Test] public void TheBossSnapshotIsWhereThePredictionMeetsTheBoss()
        {
            var w = World(out var app);
            Set(w, "Prediction", new Prediction(w.Content));
            try
            {
                var spawn = w.Content.Arena.BossPosition;
                OnEnemies.Invoke(w, new object[] { new[] { new EnemySnap { Id = 0, Pos = new Vector2(3f, -4f) } }, 100u });
                Assert.AreEqual(new System.Numerics.Vector2(3f, -4f), w.Prediction.BossPos, "where the snapshot has it");
                ClearEnemies.Invoke(w, null);   // a new sim (the lobby, the countdown)
                Assert.AreEqual(spawn, w.Prediction.BossPos, "a new sim: at its spawn");
                Assert.AreEqual(new Vector3(spawn.X, 0f, spawn.Y), w.Boss.transform.position, "drawn there too");
            }
            finally { Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }

        /// T104 (SPEC-v4 §7.1): a healing minion's vine reaches the boss wherever the boss is drawn, every frame.
        [Test] public void AHealingVineReachesTheBossWhereverItIsDrawn()
        {
            var w = World(out var app);
            try
            {
                var sapling = w.Content.Enemies.Values.First(e => e.HealBoss > 0f);
                var from = new Vector3(-5f, 0f, 1f);
                HandleEnemy.Invoke(w, new object[] { new NetEvent { Type = (byte)EvType.EnemySpawn, A = Actor.Enemy(7), Def = sapling.Id,
                                                                    P = new Vector2(from.x, from.z), F1 = sapling.Radius, F2 = 50f, Tick = 100 }, false });
                var vine = w.GetComponentsInChildren<Transform>(true).Single(t => t.name == "HealVine");
                foreach (var boss in new[] { new Vector3(3f, 0f, -4f), new Vector3(-1f, 0f, 6f) })
                {
                    w.Boss.transform.position = boss;   // where the boss is drawn this frame
                    DrawVines.Invoke(w, null);          // what every frame does
                    Vector3 a = from + Vector3.up * 0.3f, b = boss + Vector3.up * 0.3f;
                    Assert.Less((vine.position - (a + b) * 0.5f).magnitude, 1e-4f, $"from the sapling to the boss at {boss}");
                    Assert.AreEqual(Vector3.Distance(a, b), vine.lossyScale.y, 1e-4f, $"all the way to the boss at {boss}");
                }
            }
            finally { Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }

        /// A bar goes with its NPC: a dead NPC strikes nobody, and its bar must not fill on (the bar's end is a Destroy,
        /// which edit mode refuses with an error: that error is the evidence).
        [Test] public void ABarGoesWithItsNpc()
        {
            var w = World(out var app);
            try
            {
                var brute = w.Content.Enemies.Values.First(e => e.Archetype == Archetype.Melee && e.Damage > 0f);
                Assert.IsNotNull(WindupMark(w, Actor.Enemy(5), brute).GetComponent<StrikeBar>());
                UnityEngine.TestTools.LogAssert.Expect(LogType.Error, DestroyInEditMode);
                HandleEnemy.Invoke(w, new object[] { new NetEvent { Type = (byte)EvType.Death, A = Actor.Enemy(5), Code = 0 }, false });
                HandleEnemy.Invoke(w, new object[] { new NetEvent { Type = (byte)EvType.Death, A = Actor.Enemy(5), Code = 0 }, false });   // once only
            }
            finally { Object.DestroyImmediate(w.gameObject); Object.DestroyImmediate(app.gameObject); }
        }
    }
}
