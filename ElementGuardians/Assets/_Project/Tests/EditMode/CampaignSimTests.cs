using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using EG.AI;
using EG.Core;
using NUnit.Framework;

namespace EG.Tests
{
    /// T20 (SPEC-v3 §4.3, plan §3.6): the AI player leads the level (chest › market › arena), the AI ally follows,
    /// and CampaignSim plays it out with no network.
    public class CampaignSimTests
    {
        static readonly Element[] Pair = { Element.Fire, Element.Water };

        static (Content c, MapDef map) Highland()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            return (c, new Campaign(c).Levels[0]);
        }

        [Test] public void TheLeaderAndItsAllyBeatTheHighlandsBossAtFullHealth()
        {
            var (c, map) = Highland();
            Assert.AreEqual("map.highland", map.Key);
            var r = CampaignSim.Level(c, map, Pair, seed: 1);
            TestContext.WriteLine(r.Summary);
            Assert.AreEqual(Outcome.Victory, r.Outcome, r.Summary);
            Assert.AreEqual((int)System.MathF.Round(c.BossOf(map.Boss).MaxHp * map.HpScale), r.Sim.Boss.MaxHp, "the boss had its full health");
            Assert.IsTrue(r.Sim.Chests.Any(ch => ch.Opened), "the leader opened the chest on its way");
            Assert.GreaterOrEqual(r.Sim.CheckpointsReached, 1, "it passed the Market Altar");
            Assert.IsNotEmpty(r.Decisions, "the boss's decisions come back");
        }

        [Test] public void TheSameSeedPlaysTheSameRun()
        {
            var (c, map) = Highland();
            var a = CampaignSim.Level(c, map, Pair, seed: 1);
            var b = CampaignSim.Level(EG.Data.ContentRegistry.Load().Build(), map, Pair, seed: 1);
            Assert.AreEqual(a.Outcome, b.Outcome);
            Assert.AreEqual(a.Ticks, b.Ticks);
            CollectionAssert.AreEqual(a.Decisions.Select(d => (d.Tick, d.Attack, d.Reward)).ToList(), b.Decisions.Select(d => (d.Tick, d.Attack, d.Reward)).ToList());
        }

        [Test] public void TheBossOnlyRunStartsSealedInTheArena()
        {
            var (c, map) = Highland();
            var r = CampaignSim.Boss(c, map, Pair, seed: 2, maxSeconds: 5f);
            Assert.IsTrue(r.Sim.BattleStarted, "the party starts inside the ring");
            Assert.AreEqual(5 * SimConstants.TickRate, (int)r.Ticks);
            Assert.AreEqual(Outcome.None, r.Outcome, "out of time, nobody won");
        }

        /// The leader in a short boss fight: which weapon it holds and which spell family it fires.
        static (HashSet<WeaponKind> weapons, HashSet<SpellFamily> fired) Fight(PlayStyle style, float seconds)
        {
            var (c, map) = Highland();
            var sim = new CombatSim(c, Pair, 1, 100, map: map, respawn: CampaignSim.InsideTheArena(map));
            var leader = new AllyBrain(0) { Leader = true, Style = style };
            var ally = new AllyBrain(1);
            var weapons = new HashSet<WeaponKind>(); var fired = new HashSet<SpellFamily>();
            for (int t = 0; t < seconds * SimConstants.TickRate && sim.Outcome == Outcome.None; t++)
            {
                var it = leader.Think(sim);
                sim.SetInput(0, it); sim.SetInput(1, ally.Think(sim));
                sim.Step();
                if (sim.Players[0].Weapon != null && sim.Tick > 100 + SimConstants.TickRate) weapons.Add(sim.Players[0].Weapon.Kind);
                if (c.Spell(it.HeldSpell) is { } s && it.Aim == sim.Boss.Pos) fired.Add(s.Family);
            }
            return (weapons, fired);
        }

        [Test] public void EachStyleFightsWithItsWeapon()
        {
            var melee = Fight(PlayStyle.Melee, 8f);
            CollectionAssert.AreEquivalent(new[] { WeaponKind.Sword }, melee.weapons, "melee: the sword");
            CollectionAssert.Contains(melee.fired, SpellFamily.Melee);
            var ranged = Fight(PlayStyle.Ranged, 8f);
            CollectionAssert.AreEquivalent(new[] { WeaponKind.Book }, ranged.weapons, "ranged: the book");
            CollectionAssert.Contains(ranged.fired, SpellFamily.Projectile);
            var beam = Fight(PlayStyle.Beam, 8f);
            CollectionAssert.AreEquivalent(new[] { WeaponKind.Book }, beam.weapons);
            CollectionAssert.Contains(beam.fired, SpellFamily.Beam, "Fire's beam is the book's second spell");
            var mixed = Fight(PlayStyle.Mixed, 45f);
            CollectionAssert.IsSupersetOf(mixed.weapons, new[] { WeaponKind.Sword, WeaponKind.Book }, "mixed: both in turn");
        }

        /// At the Market Altar the leader takes a better weapon of its style's kind, puts it in hand, then stocks potions.
        [Test] public void AtTheAltarTheLeaderBuysAndEquipsABetterWeaponThenPotions()
        {
            var (c, map) = Highland();
            var mine = CharacterState.Fresh(c); mine.Gold = 200;
            var sim = new CombatSim(c, Pair, 1, 100, characters: new[] { mine, CharacterState.Fresh(c) }, map: map, respawn: map.Altar + new Vector2(0f, -4f));   // on the way in: since T51 the market house stands north of the altar point
            var leader = new AllyBrain(0) { Leader = true, Style = PlayStyle.Ranged };
            for (int t = 0; t < 12 * SimConstants.TickRate; t++) { sim.SetInput(0, leader.Think(sim)); sim.Step(); }
            var bookT2 = c.Weapons.Values.Single(w => w.Kind == WeaponKind.Book && w.Tier == 2);
            CollectionAssert.Contains(mine.Weapons, bookT2.Id, "bought the Highland's book");
            Assert.AreEqual(bookT2.Id, mine.Loadout[0], "into the book's slot");
            Assert.AreEqual(bookT2.Id, sim.Players[0].Weapon.Id, "and in hand");
            Assert.AreEqual(3, mine.HealthPotions, "then potions up to three");
        }

        /// T91 (AC-DG1, AC-DG3): as the leader and its ally walk a level, each encounter's NPCs appear off every living
        /// player's screen, and every encounter on the way appears and is cleared. Seed 1 a biome; the Slow test below
        /// holds all twenty seeds to the same.
        [Test] public void EncountersAppearOffScreenAndAreCleared([ValueSource(typeof(LevelMapTests), nameof(LevelMapTests.Biomes))] string biome)
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = LevelMapTests.Map(biome);
            var watch = new SpawnWatch(map, NpcSizes());
            var r = CampaignSim.Level(c, map, Pair, seed: 1, characters: new[] { LevelBotTests.Arrived(c, biome), LevelBotTests.Arrived(c, biome) }, watch: watch.After);
            TestContext.WriteLine($"{r.Summary}; {watch.Summary}");
            Assert.IsTrue(r.Sim.BattleStarted, "the party walked the whole level: " + r.Summary);
            Assert.IsEmpty(watch.OnScreen, $"AC-DG1: {watch.OnScreen.Count} times an NPC appeared on a screen, e.g. " + string.Join("; ", watch.OnScreen.Take(3)));
            Assert.AreEqual(watch.Encounters, watch.Appeared, "AC-DG3: every encounter appeared, " + watch.Summary);
            Assert.AreEqual(watch.Encounters, watch.Cleared, "AC-DG3: and was cleared, " + watch.Summary);
        }

        /// AC-DG1 for any way through a level, not only the bots' (SPEC-v4 §3.1, B2): wherever a living player can stand as
        /// an encounter appears, the camera there, held by the map's edge or not, shows none of its group. That is every
        /// walkable spot reached from a spawn without coming nearer its centre than SpawnDistance less a dash's tick (the
        /// step that brings somebody in); walls and rocks are let through, which only adds spots. An encounter that near a
        /// spawn appears with the level instead.
        [Test] public void NoSpotOfALevelSeesAnEncounterAppear([ValueSource(typeof(LevelMapTests), nameof(LevelMapTests.Biomes))] string biome)
        {
            const float Cell = 0.5f;
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = LevelMapTests.Map(biome);
            var sizes = NpcSizes();
            var (min, max) = Box(map);
            var sim = new CombatSim(c, Pair, 1, 100, map: map);   // each group where the sim puts it: a player at each encounter in turn
            var spawns = new List<SimEvent>();
            foreach (var zone in map.Zones) { sim.Players[0].Pos = zone.Center; sim.Step(); spawns.AddRange(sim.Events.Where(e => e.Type == EvType.EnemySpawn)); }
            float near = map.SpawnDistance - CombatSim.DashSpeed(c.Player, 0f) * SimConstants.Dt;
            int nx = (int)((max.x - min.x) / Cell) + 1, nz = (int)((max.y - min.y) / Cell) + 1;
            Vector2 At(int i, int j) => new(min.x + i * Cell, min.y + j * Cell);
            var seen = new List<string>();
            int encounters = 0, spots = 0;
            foreach (var zone in map.Zones)
            {
                if (zone.Kind != ZoneKind.Encounter || map.Spawns.Any(s => Vector2.Distance(s, zone.Center) <= map.SpawnDistance)) continue;
                encounters++;
                var group = spawns.Where(e => Vector2.Distance(e.P, zone.Center) <= zone.Radius).ToList();
                Assert.AreEqual(zone.Enemies.Length, group.Count, $"the encounter at {zone.Center}: its whole group");
                var reached = new bool[nx, nz];
                var open = new Queue<(int i, int j)>();
                foreach (var s in map.Spawns) open.Enqueue(((int)System.MathF.Round((s.X - min.x) / Cell), (int)System.MathF.Round((s.Y - min.y) / Cell)));
                while (open.Count > 0)
                {
                    var (i, j) = open.Dequeue();
                    if (i < 0 || j < 0 || i >= nx || j >= nz || reached[i, j]) continue;
                    var p = At(i, j);
                    if (Vector2.Distance(p, zone.Center) < near || !Geo.InsidePolygon(map.Boundary, p)) continue;
                    reached[i, j] = true; spots++;
                    foreach (var e in group)
                        foreach (float aspect in SpawnWatch.Aspects)
                            if (Seen(p, min, max, aspect, e.P, sizes[e.Def].reach, sizes[e.Def].height)) seen.Add($"NPC {e.Def} at {e.P} from {p} ({aspect:0.00})");
                    open.Enqueue((i + 1, j)); open.Enqueue((i - 1, j)); open.Enqueue((i, j + 1)); open.Enqueue((i, j - 1));
                }
            }
            TestContext.WriteLine($"{biome}: {encounters} encounters after the first tick, {spots} spots");
            Assert.Greater(encounters, 0, "some encounter appears after the first tick");
            Assert.Greater(spots, 1000 * encounters, "the spots run from the spawn up to each encounter");
            Assert.IsEmpty(seen, $"{seen.Count} sightings, e.g. " + string.Join("; ", seen.Take(3)));
        }

        /// Seen is the game camera's own view: CameraRig's real camera, put where Focus puts it, shows some corner of a
        /// box NPC (0.6 m out, 2.2 m tall) exactly where Seen says so, on a grid all round the view, in 16:9 and 16:10.
        [Test] public void TheScreenTestIsTheGameCamerasOwn()
        {
            var cam = EG.Client.CameraRig.Create();
            try
            {
                var player = new Vector2(3f, -40f);
                UnityEngine.Vector2 min = new(-30f, -70f), max = new(40f, 0f);   // the view stays inside: Focus is the player
                const float reach = 0.6f, height = 2.2f;
                foreach (float aspect in SpawnWatch.Aspects)
                {
                    cam.aspect = aspect;
                    var f = EG.Client.CameraRig.Focus(new UnityEngine.Vector2(player.X, player.Y), min, max, aspect);
                    cam.transform.position = new UnityEngine.Vector3(f.x, 0f, f.y) - cam.transform.forward * EG.Client.CameraRig.Distance;
                    int seen = 0, wrong = 0;
                    for (float dx = -20f; dx <= 20f; dx += 0.5f)
                        for (float dz = -20f; dz <= 20f; dz += 0.5f)
                        {
                            var at = player + new Vector2(dx, dz);
                            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
                            foreach (float cx in new[] { -reach, reach })
                                foreach (float cz in new[] { -reach, reach })
                                    foreach (float cy in new[] { 0f, height })
                                    {
                                        var v = cam.WorldToViewportPoint(new UnityEngine.Vector3(at.X + cx, cy, at.Y + cz));
                                        x0 = System.Math.Min(x0, v.x); x1 = System.Math.Max(x1, v.x); y0 = System.Math.Min(y0, v.y); y1 = System.Math.Max(y1, v.y);
                                    }
                            bool shown = x0 < 1f && x1 > 0f && y0 < 1f && y1 > 0f, said = Seen(player, min, max, aspect, at, reach, height);
                            if (said) seen++;
                            if (said != shown) wrong++;
                        }
                    TestContext.WriteLine($"{aspect:0.00}: {seen} spots seen");
                    Assert.AreEqual(0, wrong, $"{aspect:0.00}: spots Seen gets wrong");
                    Assert.That(seen, Is.InRange(1500, 5000), "the grid runs past every edge of the view");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(cam.gameObject); }
        }

        /// Whether any of an NPC standing at `at` (reaching `reach` out from its centre, `height` tall) is on the screen of
        /// a player at `player` (plan-v4 §3.1): CameraRig's camera, orthographic and pitched, centred by Focus within the
        /// map's bounding box. Across the screen is x; up it, a ground point's z times sin(pitch) and a height times cos(pitch).
        static bool Seen(Vector2 player, UnityEngine.Vector2 min, UnityEngine.Vector2 max, float aspect, Vector2 at, float reach, float height)
        {
            var f = EG.Client.CameraRig.Focus(new UnityEngine.Vector2(player.X, player.Y), min, max, aspect);
            float pitch = EG.Client.CameraRig.Pitch * UnityEngine.Mathf.Deg2Rad, half = EG.Client.CameraRig.OrthoSize;
            float dx = at.X - f.x, dz = at.Y - f.y;
            return System.Math.Abs(dx) - reach < half * aspect
                && (dz - reach) * System.MathF.Sin(pitch) < half                                           // its near foot under the top edge
                && (dz + reach) * System.MathF.Sin(pitch) + height * System.MathF.Cos(pitch) > -half;      // its top over the bottom edge
        }

        /// The map's bounding box: CameraRig frames its view inside it.
        static (UnityEngine.Vector2 min, UnityEngine.Vector2 max) Box(MapDef map)
        {
            UnityEngine.Vector2 min = new(float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue);
            foreach (var p in map.Boundary) { min = UnityEngine.Vector2.Min(min, new(p.X, p.Y)); max = UnityEngine.Vector2.Max(max, new(p.X, p.Y)); }
            return (min, max);
        }

        /// Each NPC as the client draws it (WorldView): its kit model at ModelScale, how far that reaches out from its
        /// centre (its body radius at least) and how high it goes with the element gem floating 0.4 m over it (ElementMark).
        static Dictionary<ushort, (float reach, float height)> NpcSizes()
        {
            var sizes = new Dictionary<ushort, (float, float)>();
            foreach (var a in EG.Data.ContentRegistry.Load().Enemies)
            {
                if (a.Model == null) continue;   // the v1 arena's rune NPCs (carved stone): no level has them, a lookup would throw
                var model = UnityEngine.Object.Instantiate(a.Model);
                try
                {
                    var b = new UnityEngine.Bounds(UnityEngine.Vector3.zero, UnityEngine.Vector3.zero);
                    foreach (var r in model.GetComponentsInChildren<UnityEngine.Renderer>()) b.Encapsulate(r.bounds);
                    float reach = new Vector2(System.Math.Max(-b.min.x, b.max.x), System.Math.Max(-b.min.z, b.max.z)).Length() * a.ModelScale;
                    sizes[a.Def.Id] = (System.Math.Max(reach, a.Def.Radius), System.Math.Max(b.max.y * a.ModelScale, 1.5f) + 0.4f + 0.21f);
                }
                finally { UnityEngine.Object.DestroyImmediate(model); }
            }
            return sizes;
        }

        /// One level run seen through every living player's camera (AC-DG1) with its encounters counted (AC-DG3).
        sealed class SpawnWatch
        {
            public static readonly float[] Aspects = { 16f / 9f, 16f / 10f };
            readonly MapDef _map;
            readonly Dictionary<ushort, (float reach, float height)> _sizes;
            readonly UnityEngine.Vector2 _min, _max;
            readonly Dictionary<int, int> _zoneOf = new();   // an encounter's NPC (its actor) → the encounter
            readonly int[] _appeared, _died;                  // NPCs, by encounter
            uint _first;
            /// AC-DG1: each time an NPC appeared on a living player's screen after the level's first tick.
            public readonly List<string> OnScreen = new();

            public SpawnWatch(MapDef map, Dictionary<ushort, (float, float)> sizes)
            {
                _map = map; _sizes = sizes; (_min, _max) = Box(map);
                _appeared = new int[map.Zones.Length]; _died = new int[map.Zones.Length];
            }

            public int Encounters => _map.Zones.Count(z => z.Kind == ZoneKind.Encounter);
            /// The encounters whose whole group appeared, and those whose whole group died.
            public int Appeared => Whole(_appeared);
            public int Cleared => Whole(_died);
            int Whole(int[] n) => Enumerable.Range(0, n.Length).Count(z => _map.Zones[z].Kind == ZoneKind.Encounter && n[z] == _map.Zones[z].Enemies.Length);
            public string Summary => $"{OnScreen.Count} on a screen; {Encounters} encounters, {Appeared} appeared, {Cleared} cleared";

            public void After(CombatSim sim)
            {
                if (_first == 0) _first = sim.Tick;
                foreach (var e in sim.Events)
                {
                    if (e.Type == EvType.Death && _zoneOf.TryGetValue(e.A, out int fell)) _died[fell]++;
                    if (e.Type != EvType.EnemySpawn) continue;
                    var npc = sim.Enemies.Find(x => x.Id == Actor.EnemyId(e.A));
                    if (npc?.Summoned ?? sim.BattleStarted) continue;   // the boss's (one gone the tick it came was in the arena)
                    int z = Encounter(e.P); _zoneOf[e.A] = z; _appeared[z]++;
                    if (sim.Tick == _first) continue;                   // loaded with the level
                    var (reach, height) = _sizes[e.Def];
                    foreach (var p in sim.Players)
                        foreach (float aspect in Aspects)
                            if (p.Alive && Seen(p.Pos, _min, _max, aspect, e.P, reach, height))
                                OnScreen.Add($"tick {sim.Tick}: NPC {e.Def} at {e.P} on slot {p.Slot}'s {aspect:0.00} screen from {p.Pos}");
                }
            }

            int Encounter(Vector2 at)   // the nearest centre: encounters lie tens of metres apart, their groups 4 m round them
            {
                int best = -1;
                for (int z = 0; z < _map.Zones.Length; z++)
                    if (_map.Zones[z].Kind == ZoneKind.Encounter && (best < 0 || Vector2.Distance(at, _map.Zones[z].Center) < Vector2.Distance(at, _map.Zones[best].Center))) best = z;
                return best;
            }
        }

        /// AC-B6 (T21): the AI player and its ally, the solo mode with nobody at the keys, beat every biome's boss at full
        /// health in at least 10 of 20 seeds, one attempt each, the party at the biome's tier. AC-R5 (T80), the balance
        /// report: the last biome is won no more often than the first, and the Magma Titan, deciding by its trained model,
        /// is beaten less often than the same boss picking at random (the learning boss is the harder one). T91: the same
        /// level runs hold AC-DG1 and AC-DG3 (SpawnWatch); T99 (AC-YB11) counts the NPCs' hits on the players before the arena
        /// seals and times the boss fight from the seal; T101 (AC-BK3) sums what the boss's minions heal it. Writes Build/Reports/campaign-sim.md. Slow (minutes):
        /// Tools/run-tests.sh EditMode Slow.
        [Test, Category("Slow")] public void EveryBiomeIsBeatenInAtLeastHalfOfTwentySeeds()
        {
            var report = new System.Text.StringBuilder()
                .AppendLine("# CampaignSim: kampanya tamamlanabilirliği ve denge (AC-B6, AC-R5, AC-DG1, AC-DG3)").AppendLine()
                .AppendLine($"Üretildi: {System.DateTime.Now:yyyy-MM-dd HH:mm}, `Tools/run-tests.sh EditMode Slow` (`CampaignSimTests`).").AppendLine()
                .AppendLine("Lider AI oyuncu (Ateş, `ranged`) ve AI müttefik (Su); tam canlı boss; seed 1–20, her seed tek deneme (takım yenilgisi ya da 900 s koşuyu bitirir). Parti biyomun kademesinde başlar (`LevelBotTests.Arrived`: biyom başına 4 seviye). Yanardağ iki kez: Magma Titanı eğitilmiş modelle (`model`, oyundaki) ve aynı boss rastgele seçimle (`random`).").AppendLine()
                .AppendLine("Ekranda doğan (AC-DG1): level'ın ilk tick'inden sonra bir NPC'nin canlı bir oyuncunun ekranında (16:9 ya da 16:10) belirdiği her an. Karşılaşma (AC-DG3): arenaya varan koşularda grubu tam doğan ve tam ölen karşılaşmalar.").AppendLine()
                .AppendLine("NPC'lerden alınan hasar (AC-YB11): arena mühürlenmeden önce iki oyuncunun NPC vuruşlarıyla kaybettiği can, koşu başına ortalama. Boss savaşı: arenanın mühürlendiği tick'ten zafere. Minyonlardan alınan can (AC-BK3): Kök Muhafızı'nın fidanlarının boss'a bastığı can, koşu başına ortalama.").AppendLine()
                .AppendLine("| Biyom | Boss seçimi | Zafer | Ortanca zafer süresi | Level'da yenilgi | Boss'ta yenilgi | Süre sonu | Zafer dışı koşularda kalan boss canı (ort.) | Ekranda doğan | Karşılaşma: doğdu / temizlendi | NPC'lerden alınan hasar (ort.) | Ortanca boss savaşı süresi | Boss'un minyonlarından aldığı can (ort.) |")
                .AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            var below = new List<string>();
            var sizes = NpcSizes();
            var onScreen = new List<string>(); var skipped = new List<string>();
            int Biome(int b, BossPolicy? policy = null)
            {
                string biome = LevelMapTests.Biomes[b];
                int wins = 0, levelLosses = 0, bossLosses = 0, timeouts = 0, seen = 0, encounters = 0, appeared = 0, cleared = 0, npcHurt = 0; float hpLeft = 0f, minionHeal = 0f;
                var times = new List<float>(); var fights = new List<float>();
                string how = null;
                for (int seed = 1; seed <= 20; seed++)
                {
                    var c = EG.Data.ContentRegistry.Load().Build();
                    var map = new Campaign(c).Levels[b];
                    Assert.AreEqual("map." + biome.ToLowerInvariant(), map.Key);
                    if (policy != null) c.BossOf(map.Boss).Policy = policy.Value;   // a copy: the asset stays as it is
                    how = c.BossOf(map.Boss).Policy.ToString();
                    var watch = new SpawnWatch(map, sizes);
                    uint sealedAt = 0;
                    var r = CampaignSim.Level(c, map, Pair, seed, characters: new[] { LevelBotTests.Arrived(c, biome), LevelBotTests.Arrived(c, biome) }, watch: sim =>
                    {
                        watch.After(sim);
                        if (sealedAt == 0 && sim.BattleStarted) sealedAt = sim.Tick;
                        if (sealedAt == 0) foreach (var e in sim.Events) if (e.Type == EvType.Damage && e.A >= 0 && e.B < Actor.Boss) npcHurt += (int)e.F1;   // AC-YB11: an NPC's hit on a player
                        foreach (var e in sim.Events) if (e.Type == EvType.Heal && e.A == Actor.Boss) minionHeal += e.F1;   // AC-BK3: a sapling mends the boss
                    });
                    TestContext.WriteLine($"{biome} {how} seed {seed}: {r.Summary}; {watch.Summary}");
                    seen += watch.OnScreen.Count;
                    onScreen.AddRange(watch.OnScreen.Select(s => $"{biome} seed {seed} {s}"));
                    if (r.Sim.BattleStarted)
                    {
                        encounters += watch.Encounters; appeared += watch.Appeared; cleared += watch.Cleared;
                        if (watch.Appeared != watch.Encounters || watch.Cleared != watch.Encounters) skipped.Add($"{biome} seed {seed}: {watch.Summary}");
                    }
                    if (r.Outcome == Outcome.Victory) { wins++; times.Add(r.Seconds); fights.Add((r.Sim.Tick - sealedAt) * SimConstants.Dt); continue; }
                    if (r.Outcome == Outcome.None) timeouts++; else if (r.Sim.BattleStarted) bossLosses++; else levelLosses++;
                    hpLeft += r.Sim.Boss.Hp / (float)r.Sim.Boss.MaxHp;
                }
                times.Sort(); fights.Sort();
                string median = times.Count == 0 ? "–" : $"{times[times.Count / 2]:0} s", fight = fights.Count == 0 ? "–" : $"{fights[fights.Count / 2]:0} s";
                string left = wins == 20 ? "–" : $"%{100f * hpLeft / (20 - wins):0}";
                report.AppendLine($"| {biome} | `{how.ToLowerInvariant()}` | {wins}/20 | {median} | {levelLosses} | {bossLosses} | {timeouts} | {left} | {seen} | {appeared}/{encounters} / {cleared}/{encounters} | {npcHurt / 20f:0} | {fight} | {minionHeal / 20f:0} |");
                if (wins < 10 && policy == null) below.Add($"{biome} {wins}/20");
                return wins;
            }
            var won = new int[LevelMapTests.Biomes.Length];
            for (int b = 0; b < won.Length; b++) won[b] = Biome(b);
            int last = won.Length - 1, random = Biome(last, BossPolicy.Random);

            // The boss fight alone (CampaignSim.Boss), the party at the tier it arrives with and no level behind it: in the
            // level the party gains XP and gear on the way and wins either way, so this is where the two pickers differ.
            report.AppendLine().AppendLine("Yalnız boss savaşı (`CampaignSim.Boss`): parti Yanardağ kademesinde, level'ın XP'si ve eşyası olmadan; seed 1–20, 600 s.").AppendLine()
                .AppendLine("| Boss seçimi | Zafer | Ortalama zafer süresi | Takım yenilgisi | Süre sonu | Yenilgilerde kalan boss canı (ort.) |")
                .AppendLine("|---|---|---|---|---|---|");
            int Fight(BossPolicy policy)
            {
                int wins = 0, timeouts = 0; float secs = 0f, hpLeft = 0f;
                for (int seed = 1; seed <= 20; seed++)
                {
                    var c = EG.Data.ContentRegistry.Load().Build();
                    var map = new Campaign(c).Levels[last];
                    c.BossOf(map.Boss).Policy = policy;
                    var r = CampaignSim.Boss(c, map, Pair, seed, characters: new[] { LevelBotTests.Arrived(c, LevelMapTests.Biomes[last]), LevelBotTests.Arrived(c, LevelMapTests.Biomes[last]) });
                    TestContext.WriteLine($"boss fight {policy} seed {seed}: {r.Summary}");
                    if (r.Outcome == Outcome.Victory) { wins++; secs += r.Seconds; continue; }
                    if (r.Outcome == Outcome.None) timeouts++;
                    hpLeft += r.Sim.Boss.Hp / (float)r.Sim.Boss.MaxHp;
                }
                report.AppendLine($"| `{policy.ToString().ToLowerInvariant()}` | {wins}/20 | {(wins > 0 ? $"{secs / wins:0} s" : "–")} | {20 - wins - timeouts} | {timeouts} | {(wins < 20 ? $"%{100f * hpLeft / (20 - wins):0}" : "–")} |");
                return wins;
            }
            int fightModel = Fight(BossPolicy.Model), fightRandom = Fight(BossPolicy.Random);
            var path = System.IO.Path.Combine(UnityEngine.Application.dataPath, "..", "..", "Build", "Reports", "campaign-sim.md");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllText(path, report.ToString());
            TestContext.WriteLine(report.ToString());
            Assert.IsEmpty(onScreen, $"AC-DG1: {onScreen.Count} times an NPC appeared on a screen, e.g. " + string.Join("; ", onScreen.Take(5)));
            Assert.IsEmpty(skipped, "AC-DG3: an encounter did not appear or was not cleared: " + string.Join("; ", skipped));
            Assert.IsEmpty(below, "AC-B6, under 10/20: " + string.Join(", ", below));
            Assert.LessOrEqual(won[last], won[0], "AC-R5: the last biome is won no more often than the first");
            Assert.Less(fightModel, fightRandom, "the boss fight alone: the model is beaten less often than random picks");
            Assert.Less(won[last], random, "AC-R5: the Magma Titan's model is beaten less often than its random picks (the level runs)");
        }

        /// -autoplay (T20): AI players take every slot, the first leads, and the match runs with nobody at the keys.
        [Test] public void AutoplayFillsEverySlotAndPlaysTheFirstLevel()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var m = new MatchMachine(c, 3) { Campaign = new Campaign(c) };
            m.StartAutoplay(PlayStyle.Ranged);
            Assert.IsTrue(m.Slots.All(s => s.Connected && s.Ally && s.Ready));
            Assert.AreEqual(m.Slots.Length, m.Notes.Count(n => n.note == MatchNote.Joined && n.code == 1), "the server gives each an avatar");
            Assert.AreEqual(Element.Fire, m.Slots[0].Element); Assert.AreEqual(Element.Water, m.Slots[1].Element);
            uint t = 0;
            while (m.State != MatchState.InBattle && t < 1000) m.Tick(++t);
            Assert.AreEqual(MatchState.InBattle, m.State);
            Assert.AreEqual(0, m.Level, "the furthest open level");
            Assert.AreEqual(2, m.Allies.Count);
            Assert.IsTrue(((AllyBrain)m.Allies[0].brain).Leader); Assert.IsFalse(((AllyBrain)m.Allies[1].brain).Leader);
            var start = m.Sim.Players[0].Pos;
            for (int i = 0; i < 10 * SimConstants.TickRate; i++) m.Tick(++t);
            Assert.Greater(Vector2.Distance(start, m.Sim.Players[0].Pos), 5f, "the leader walks the level on its own");
        }
    }
}
