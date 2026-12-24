using System.Collections.Generic;
using EG.Core;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// Visuals for server-owned spell entities. Positions derive from authoritative spawn data and the render
    /// time, so every client shows the same thing; nothing here predicts or applies gameplay.
    public sealed class SpellViews
    {
        const float SpellHeight = 0.9f;      // visual height only; hits are resolved on the y = 0 plane

        sealed class Proj { public GameObject Go; public Vector2 P; public Vector2 V; public float SpawnTime, Energy, InitialEnergy; public ParticleSystem Trail; public Color Color; }
        sealed class Beam { public MeshRenderer Core, Halo; public Transform Flare; public Vector3 A, B, TA, TB; public float Width; public Color Color; public float Scale; public float LastSeen; }
        sealed class Zone { public GameObject Go; public MeshRenderer Fill, Edge; public float Start, End; public bool Danger; public Vector3 From, Vel; }
        sealed class RingFx { public MeshRenderer R; public Vector3 C; public float Speed, Width, Start, StartRadius; }
        sealed class Tele { public GameObject Go; public float Until; }

        readonly WorldView _w;
        readonly Transform _root;
        readonly Dictionary<uint, Proj> _proj = new();
        readonly Dictionary<uint, Beam> _beams = new();
        readonly Dictionary<uint, Zone> _zones = new();
        readonly Dictionary<uint, GameObject> _walls = new();
        readonly List<RingFx> _rings = new();
        readonly List<Tele> _tele = new();
        readonly List<GameObject> _fx = new();   // counter marks and states: self-timed, they outlive the telegraph

        public SpellViews(WorldView w) { _w = w; _root = new GameObject("Spells").transform; _root.SetParent(w.Root, false); }

        public void ClearAll()
        {
            foreach (var p in _proj.Values) Object.Destroy(p.Go);
            foreach (var b in _beams.Values) { Object.Destroy(b.Core.gameObject); Object.Destroy(b.Halo.gameObject); Object.Destroy(b.Flare.gameObject); }
            foreach (var z in _zones.Values) Object.Destroy(z.Go);
            foreach (var g in _walls.Values) Object.Destroy(g);
            foreach (var r in _rings) Object.Destroy(r.R.gameObject);
            foreach (var t in _tele) Object.Destroy(t.Go);
            ClearCounters();
            _proj.Clear(); _beams.Clear(); _zones.Clear(); _walls.Clear(); _rings.Clear(); _tele.Clear();
        }

        public void Handle(in NetEvent e)
        {
            switch (e.Kind)
            {
                case EvType.ProjSpawn: SpawnProjectile(e); break;
                case EvType.ProjEnergy: if (_proj.TryGetValue(e.Id, out var pe)) pe.Energy = e.F1; break;
                case EvType.ProjEnd: EndProjectile(e); break;
                case EvType.Clash: ClashFlash(e); break;
                case EvType.AreaSpawn: SpawnZone(e); break;
                case EvType.AreaEnd: if (_zones.Remove(e.Id, out var z)) FadeOut(z.Go, 0.3f); break;
                case EvType.WallSpawn: SpawnWall(e); break;
                case EvType.WallEnd: if (_walls.Remove(e.Id, out var wall)) { Vfx.Burst(wall.transform.position + Vector3.up * 0.6f, wall.name == "Glacier" ? new Color(0.75f, 0.9f, 1f) : new Color(0.7f, 0.6f, 0.45f), 40, 4f, 0.25f, 0.8f); Object.Destroy(wall); } break;
                case EvType.RingSpawn: SpawnRing(e); break;
                case EvType.BossAttack: Telegraph(e); break;
                case EvType.Phase: foreach (var r in _rings) Object.Destroy(r.R.gameObject); _rings.Clear(); ClearTelegraphs(); ClearCounters(); break;
                case EvType.BeamEnd: if (_beams.Remove(e.Id, out var b)) DestroyBeam(b); break;
                case EvType.Result: ClearAll(); break;
            }
        }

        // ---------- projectiles ----------

        void SpawnProjectile(in NetEvent e)
        {
            bool boss = e.Code == (byte)Team.Boss;
            var spell = _w.Content.Spell(e.Def);
            Color c = boss ? _w.HostileOf(e.A, e.Def) : _w.ColorOf(spell.Element);
            var go = new GameObject($"Proj{e.Id}");
            go.transform.SetParent(_root, false);
            float r = e.F1;
            var shape = ProjectileShapes.Build(go.transform, boss ? Element.Arcane : spell.Element, r, c, hostile: boss);
            Vfx.Glow(go.transform, c, r * 5f, boss ? 1.4f : 1.1f);   // an enemy's: a dark core in a brighter halo (T96)
            var trail = Vfx.Trail(go.transform, c, boss ? 25f : 45f, r * 1.6f, 0.35f);
            _proj[e.Id] = new Proj { Go = go, P = e.P, V = e.V, SpawnTime = e.Tick * SimConstants.Dt, Energy = e.F2, InitialEnergy = e.F2, Trail = trail, Color = c };
            go.transform.position = NetConvert.ToWorld(e.P, SpellHeight);
            go.transform.rotation = Quaternion.LookRotation(NetConvert.ToWorld(e.V.normalized));
        }

        void EndProjectile(in NetEvent e)
        {
            if (!_proj.Remove(e.Id, out var p)) return;
            var at = NetConvert.ToWorld(e.P, SpellHeight);
            var reason = (EndReason)e.Code;
            if (reason != EndReason.Range && reason != EndReason.Cancelled)
                Vfx.Burst(at, p.Color, reason == EndReason.Hit ? 26 : 16, 5f, 0.18f);
            if (p.Trail != null) { p.Trail.transform.SetParent(null, true); var main = p.Trail.main; main.stopAction = ParticleSystemStopAction.Destroy; p.Trail.Stop(); }
            Object.Destroy(p.Go);
        }

        // ---------- clashes ----------

        void ClashFlash(in NetEvent e)
        {
            var at = NetConvert.ToWorld(e.P, SpellHeight);
            Vfx.Burst(at, new Color(1f, 0.95f, 0.8f), e.Code == 0 ? 36 : 20, 7f, 0.22f, 0.6f);
            var flash = new GameObject("ClashFlash"); flash.transform.position = at;
            Vfx.Glow(flash.transform, new Color(1f, 0.95f, 0.85f), 2.8f, 1.6f);
            Object.Destroy(flash, 0.18f);
            Camera.main?.GetComponent<CameraRig>()?.Shake(0.08f);
        }

        // ---------- beams ----------

        public void SetBeams(BeamView[] views)
        {
            float now = Time.unscaledTime;
            foreach (var v in views)
            {
                if (!_beams.TryGetValue(v.Id, out var b))
                {
                    b = new Beam
                    {
                        Core = Vfx.StripRenderer($"Beam{v.Id}", _root, Vfx.Mat("M_Beam")),
                        Halo = Vfx.StripRenderer($"BeamHalo{v.Id}", _root, Vfx.Mat("M_Beam")),
                        Color = Actor.IsEnemy(v.Owner) ? _w.HostileOf(v.Owner, v.Def) : _w.ColorOfSpell(v.Def, v.Owner),
                    };
                    var flareGo = new GameObject("BeamFlare"); flareGo.transform.SetParent(_root, false);
                    Vfx.Glow(flareGo.transform, b.Color, 1.6f, 1.4f);
                    b.Flare = flareGo.transform;
                    b.A = NetConvert.ToWorld(v.Start, SpellHeight); b.B = NetConvert.ToWorld(v.End, SpellHeight);
                    _beams[v.Id] = b;
                }
                b.TA = NetConvert.ToWorld(v.Start, SpellHeight); b.TB = NetConvert.ToWorld(v.End, SpellHeight);
                b.Width = v.Width; b.Scale = v.Scale; b.LastSeen = now;
            }
            RemoveStaleBeams();
        }

        /// Beam frames stop arriving when a beam ends or the match does; anything not refreshed for 0.25 s goes.
        void RemoveStaleBeams()
        {
            float now = Time.unscaledTime;
            var stale = new List<uint>();
            foreach (var kv in _beams) if (now - kv.Value.LastSeen > 0.25f) stale.Add(kv.Key);
            foreach (var id in stale) { DestroyBeam(_beams[id]); _beams.Remove(id); }
        }

        void DestroyBeam(Beam b) { Object.Destroy(b.Core.gameObject); Object.Destroy(b.Halo.gameObject); Object.Destroy(b.Flare.gameObject); }

        // ---------- zones, walls, rings ----------

        void SpawnZone(in NetEvent e)
        {
            bool danger = Actor.IsEnemy(e.A);
            var spell = _w.Content.Spell(e.Def);
            Color c = danger ? _w.HostileOf(e.A, e.Def) : _w.ColorOf(spell.Element);
            var go = new GameObject($"Zone{e.Id}");
            go.transform.SetParent(_root, false);
            go.transform.position = NetConvert.ToWorld(e.P);
            var fill = Vfx.Ground("Fill", Vfx.Disc, Vfx.Mat("M_Decal"), go.transform, e.F1, 0.03f);
            var edge = Vfx.Ground("Edge", Vfx.Ring, Vfx.Mat("M_DecalAdd"), go.transform, e.F1, 0.035f);
            Vfx.SetColor(fill, new Color(c.r, c.g, c.b, danger ? 0.55f : 0.28f));
            if (danger) DangerEdge.Mark(edge, c * 1.4f);   // T95: the signature; a player's area keeps a soft edge
            else Vfx.SetColor(edge, c * 1.4f);
            if (danger) { Vfx.Burst(go.transform.position + Vector3.up * 0.2f, c, 50, 7f, 0.3f, 0.7f); Camera.main?.GetComponent<CameraRig>()?.Shake(0.22f); }
            else Vfx.Trail(go.transform, c, 18f, 0.25f, 1.2f, 1.2f).transform.localScale = Vector3.one * e.F1;
            var vel = new Vector3(e.V.x, 0f, e.V.y);
            if (vel.sqrMagnitude > 1e-4f) Twister(go.transform, e.F1, c);   // a moving danger area is a tornado
            var attack = danger ? _w.Content.Attack(e.Def) : null;
            if (attack != null && attack.Emitters[0].Pattern == PatternKind.Spikes) RootSpikes(go.transform, e.F1, (int)e.Id);
            else if (attack != null && attack.Emitters[0].Pulse > 0f)   // a lingering spore cloud
                Vfx.Trail(go.transform, new Color(c.r, c.g, c.b, 0.6f), 16f, 0.55f, 2.2f, 0.25f).transform.localScale = Vector3.one * e.F1;
            _zones[e.Id] = new Zone { Go = go, Fill = fill, Edge = edge, Start = e.T1 * SimConstants.Dt, End = e.T2 * SimConstants.Dt, Danger = danger,
                                      From = go.transform.position, Vel = vel };
        }

        /// Thorny roots bursting out of a root-spike circle.
        static void RootSpikes(Transform parent, float radius, int seed)
        {
            var mb = new MeshBuilder();
            var rng = new System.Random(seed);
            for (int i = 0; i < 5; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, d = (float)rng.NextDouble() * radius * 0.6f, h = 1f + (float)rng.NextDouble() * 0.9f;
                var tilt = Quaternion.Euler((float)rng.NextDouble() * 36f - 18f, 0f, (float)rng.NextDouble() * 36f - 18f);
                Shapes.Crystal(mb, new Vector3(Mathf.Sin(a) * d, h * 0.3f, Mathf.Cos(a) * d), 0.12f + radius * 0.1f, h, new Color(0.45f, 0.34f, 0.24f), tilt, 5);
            }
            Shapes.Spawn("RootSpikes", mb.Build("RootSpikes"), Vfx.Mat("M_Forest_Bark"), parent);
        }

        /// A spinning funnel of wind over a tornado's ground mark.
        static void Twister(Transform parent, float radius, Color c)
        {
            var mb = new MeshBuilder();
            Shapes.Lathe(mb, Vector3.zero, new[] { new Vector2(radius * 0.25f, 0f), new Vector2(radius * 0.45f, 1f), new Vector2(radius * 0.8f, 2.2f), new Vector2(radius * 1.1f, 3.2f) },
                10, Color.white, 2.5f, 0.15f, 9);
            var go = Shapes.Spawn("Twister", mb.Build("Twister"), Vfx.Mat("M_Beam"), parent, false);
            Vfx.SetColor(go.GetComponent<MeshRenderer>(), c * 0.7f);
            go.AddComponent<SpinY>().Speed = 540f;
        }

        void SpawnWall(in NetEvent e)
        {
            bool ice = e.A == Actor.Boss;   // the Frost Giant's glacier wall
            var go = WallShape.Build(_root, NetConvert.ToWorld(e.P), NetConvert.ToWorld(e.V), ice ? _w.BossHostile : _w.ColorOf(Element.Earth), ice);
            Vfx.Burst(go.transform.position, new Color(0.6f, 0.5f, 0.35f), 30, 3f, 0.3f, 0.7f);
            _walls[e.Id] = go;
        }

        void SpawnRing(in NetEvent e)
        {
            var r = Vfx.Ground($"Shock{e.Id}", Vfx.Ring, Vfx.Mat("M_DecalAdd"), _root, 1f, 0.05f);
            DangerEdge.Mark(r, _w.BossHostile * 1.6f);
            _rings.Add(new RingFx { R = r, C = NetConvert.ToWorld(e.P), Speed = e.F1, Width = e.F2, Start = e.Tick * SimConstants.Dt, StartRadius = _w.BossRules.BodyRadius });
            Camera.main?.GetComponent<CameraRig>()?.Shake(0.15f);
        }

        // ---------- boss telegraphs (danger shown before it happens) ----------

        void ClearTelegraphs() { foreach (var t in _tele) Object.Destroy(t.Go); _tele.Clear(); }

        /// A phase transition cancels the boss's counters on the server; their marks go with them.
        void ClearCounters() { foreach (var g in _fx) if (g != null) Object.Destroy(g); _fx.Clear(); }

        void Telegraph(in NetEvent e)
        {
            var stage = (AttackStage)e.Code;
            if (stage != AttackStage.Telegraph)
            {
                if (stage != AttackStage.Active) return;
                ClearTelegraphs();
                if (_w.Content.Attack(e.Def) is { } burrow && CombatSim.Burrows(burrow)) BurrowMarks(e, burrow);
                return;
            }
            var def = _w.Content.Attack(e.Def);
            if (def == null) return;
            float start = e.Tick * SimConstants.Dt, until = e.T1 * SimConstants.Dt;   // T100: area marks fill from start to the strike
            if (_w.Boss.InSandstorm)   // the sandstorm hides the shape of what is coming: one mark on the locked target
            {
                TeleCircle(e.P, 1.2f, start, until);
                return;
            }
            var bossPos = new Vector2(e.F1, e.F2);   // where the boss stands (T103): it walks between its attacks
            foreach (var em in def.Emitters)
            {
                Vector2 aimPoint = em.Aim == AimMode.Secondary ? e.V : e.P;
                float baseAngle = em.Aim == AimMode.Fixed ? 0f : Mathf.Atan2(aimPoint.x - bossPos.x, aimPoint.y - bossPos.y);
                baseAngle += em.StartAngleDeg * Mathf.Deg2Rad;
                switch (em.Pattern)
                {
                    case PatternKind.Fan:
                        for (int i = 0; i < em.Count; i++)
                        {
                            float off = em.Count <= 1 ? 0f : (i / (float)(em.Count - 1) - 0.5f) * em.SpreadDeg * Mathf.Deg2Rad;
                            TeleLine(bossPos, baseAngle + off, 9f, 0.18f, until + em.Delay);
                        }
                        break;
                    case PatternKind.Ring:
                        for (int i = 0; i < em.Count; i++) TeleLine(bossPos, baseAngle + i * Mathf.PI * 2f / em.Count, 4f, 0.14f, until + em.Delay);
                        break;
                    case PatternKind.Beam:
                        TeleLine(bossPos, baseAngle, em.Length, 0.22f, until, 1.4f);
                        if (em.RotateDegPerSec != 0f) TeleArc(bossPos, baseAngle, em.RotateDegPerSec * em.Duration * Mathf.Deg2Rad, 6f, until);
                        break;
                    case PatternKind.Circles:
                        TeleCircle(e.P, em.Radius, start, until);
                        if (e.A != e.B) TeleCircle(e.V, em.Radius, start, until);
                        break;
                    case PatternKind.ExpandingRing:
                        TelePulse(bossPos, until);
                        break;
                    case PatternKind.Shove:
                        if (!CombatSim.Burrows(def)) ShoveMarks(em, bossPos, start, until + em.Delay);   // a burrow's burst: where it comes up (BurrowMarks)
                        break;
                    case PatternKind.Mirror:
                        _fx.Add(CounterMarks.Mirror(_root, NetConvert.ToWorld(bossPos), _w.BossRules.BodyRadius, until + em.Delay, until + em.Delay + em.Duration));
                        break;
                    case PatternKind.Summon:
                        foreach (var at in CombatSim.SummonPoints(em, _w.Content.Arena))
                            TeleCircle(new Vector2(at.X, at.Y), 0.8f, start, until + em.Delay);
                        break;
                    case PatternKind.Tornado:   // each funnel's path, from the boss's edge for as far as it will travel
                        for (int i = 0; i < em.Count; i++)
                        {
                            float off = em.Count <= 1 ? 0f : (i / (float)(em.Count - 1) - 0.5f) * em.SpreadDeg * Mathf.Deg2Rad;
                            TeleLine(bossPos, baseAngle + off, em.Speed * em.Duration, em.Radius * 1.6f, until + em.Delay, 0.8f);
                        }
                        break;
                    case PatternKind.Spikes:   // the line of circles the roots will burst through
                        foreach (var at in CombatSim.SpikePoints(em, new System.Numerics.Vector2(bossPos.x, bossPos.y), _w.BossRules.BodyRadius, new System.Numerics.Vector2(aimPoint.x, aimPoint.y)))
                            TeleCircle(new Vector2(at.X, at.Y), em.Radius, start, until + em.Delay);
                        break;
                    case PatternKind.Lightning:
                        foreach (var at in CombatSim.LightningPoints(em, new System.Numerics.Vector2(e.P.x, e.P.y), new System.Numerics.Vector2(e.V.x, e.V.y), e.A != e.B))
                            TeleCircle(new Vector2(at.X, at.Y), em.Radius, start, until + em.Delay);
                        break;
                    case PatternKind.Gust:   // the cone's edges and its reach
                    {
                        float half = em.SpreadDeg * 0.5f * Mathf.Deg2Rad, reach = em.Radius;
                        TeleLine(bossPos, baseAngle - half, reach, 0.14f, until + em.Delay);
                        TeleLine(bossPos, baseAngle + half, reach, 0.14f, until + em.Delay);
                        TeleArc(bossPos, baseAngle - half, half * 2f, _w.BossRules.BodyRadius + reach, until + em.Delay);
                        TeleCone(bossPos, baseAngle, half, _w.BossRules.BodyRadius + reach, start, until + em.Delay);
                        break;
                    }
                    case PatternKind.Wall:   // where the glacier will rise
                    {
                        var (a, b) = CombatSim.GlacierWall(em, new System.Numerics.Vector2(bossPos.x, bossPos.y), new System.Numerics.Vector2(aimPoint.x, aimPoint.y));
                        var r = Vfx.StripRenderer("TeleWall", _root, Vfx.Mat("M_Line"));
                        Vfx.Strip(r.transform, NetConvert.ToWorld(new Vector2(a.X, a.Y), 0.04f), NetConvert.ToWorld(new Vector2(b.X, b.Y), 0.04f), 0.7f);
                        DangerEdge.Mark(r, _w.BossHostile * 1.2f);
                        _tele.Add(new Tele { Go = r.gameObject, Until = until + em.Delay });
                        break;
                    }
                    case PatternKind.Prism:
                        _fx.Add(CounterMarks.Prism(_root, NetConvert.ToWorld(bossPos), _w.BossRules.BodyRadius, until + em.Delay, until + em.Delay + em.Duration));
                        break;
                }
            }
        }

        /// A shove's band round `at` (its edge from CombatSim.ShoveBand) with chevrons, filling from `start`, and its shock at `fire`.
        void ShoveMarks(EmitterDef em, Vector2 at, float start, float fire)
        {
            float body = _w.BossRules.BodyRadius, arena = _w.Content.Arena.Radius;
            var (inner, outer) = CombatSim.ShoveBand(em, body);
            float edge = em.Push < 0f ? inner : Mathf.Min(outer, arena);
            _fx.Add(CounterMarks.Shove(_root, em, NetConvert.ToWorld(at), body, arena, start, fire, fire + 0.15f, _w.BossHostile));
            _fx.Add(CounterMarks.Shock(_root, NetConvert.ToWorld(at), em.Push < 0f ? edge : body, em.Push < 0f ? body : edge, fire, _w.BossHostile));
        }

        /// T112 (SPEC-v4 §7.1): as the boss goes under, the active stage's event says where it comes up (F1, F2). There: the sand
        /// its body comes up through, as wide as its body (it is there already: players walk round it), and its burst's marks,
        /// filling until it bursts; in the sandstorm, one mark.
        void BurrowMarks(in NetEvent e, BossAttackDef def)
        {
            var exit = new Vector2(e.F1, e.F2);
            float start = e.Tick * SimConstants.Dt;
            foreach (var em in def.Emitters)
            {
                float at = e.T1 * SimConstants.Dt + em.Delay;
                if (em.Pattern == PatternKind.Burrow)
                {
                    var mound = Vfx.Ground("Mound", Vfx.Ring, Vfx.Mat("M_Decal"), _root, _w.BossRules.BodyRadius, 0.03f);
                    mound.transform.position = NetConvert.ToWorld(exit, 0.03f);
                    Vfx.SetColor(mound, new Color(0.85f, 0.7f, 0.45f, 0.85f));
                    mound.gameObject.AddComponent<CounterLife>().Init(at + em.Duration, at + em.Duration + 0.15f, false);
                    _fx.Add(mound.gameObject);
                }
                else if (em.Pattern == PatternKind.Shove)
                {
                    if (_w.Boss.InSandstorm) TeleCircle(exit, 1.2f, start, at);
                    else ShoveMarks(em, exit, start, at);
                }
            }
        }

        void TeleLine(Vector2 from, float angle, float length, float width, float until, float intensity = 1f)
        {
            var dir = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            var r = Vfx.StripRenderer("TeleLine", _root, Vfx.Mat("M_Line"));
            Vector2 start = from + dir * _w.BossRules.BodyRadius;
            Vfx.Strip(r.transform, NetConvert.ToWorld(start, 0.04f), NetConvert.ToWorld(start + dir * length, 0.04f), width);
            DangerEdge.Mark(r, _w.BossHostile * intensity);
            _tele.Add(new Tele { Go = r.gameObject, Until = until });
        }

        void TeleArc(Vector2 center, float from, float sweep, float radius, float until)
        {
            int steps = Mathf.Max(3, Mathf.CeilToInt(Mathf.Abs(sweep) / 0.12f));
            for (int i = 0; i < steps; i++)
            {
                float a = from + sweep * (i + 0.5f) / steps;
                var dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                var dot = new GameObject("TeleArc"); dot.transform.SetParent(_root, false);
                dot.transform.position = NetConvert.ToWorld(center + dir * radius, 0.05f);
                var r = Vfx.Ground("Dot", Vfx.Disc, Vfx.Mat("M_DecalAdd"), dot.transform, 0.12f, 0f);
                DangerEdge.Mark(r, _w.BossHostile);
                _tele.Add(new Tele { Go = dot, Until = until });
            }
        }

        void TeleCircle(Vector2 at, float radius, float start, float until)
        {
            var go = new GameObject("TeleCircle"); go.transform.SetParent(_root, false);
            go.transform.position = NetConvert.ToWorld(at);
            var edge = Vfx.Ground("Edge", Vfx.Ring, Vfx.Mat("M_DecalAdd"), go.transform, radius, 0.04f);
            var c = _w.BossHostile;
            DangerEdge.Mark(edge, c * 1.3f);
            var fill = Vfx.Ground("Fill", Vfx.Disc, Vfx.Mat("M_Decal"), go.transform, 0.01f, 0.035f);
            Vfx.SetColor(fill, FillOverTime.Colour(c));
            go.AddComponent<FillOverTime>().Init(fill, radius, start, until);
            _tele.Add(new Tele { Go = go, Until = until + 0.05f });
        }

        /// The gust's cone filling out from the boss's centre to its reach (T100), under its edges.
        void TeleCone(Vector2 center, float angle, float half, float radius, float start, float until)
        {
            var go = new GameObject("TeleCone"); go.transform.SetParent(_root, false);
            go.transform.SetPositionAndRotation(NetConvert.ToWorld(center), Quaternion.Euler(0f, angle * Mathf.Rad2Deg, 0f));
            var fill = Vfx.Ground("Fill", Vfx.Fan(half), Vfx.Mat("M_Decal"), go.transform, 0.01f, 0.035f);
            Vfx.SetColor(fill, FillOverTime.Colour(_w.BossHostile));
            go.AddComponent<FillOverTime>().Init(fill, radius, start, until);
            _tele.Add(new Tele { Go = go, Until = until + 0.05f });
        }

        void TelePulse(Vector2 center, float until)
        {
            var go = new GameObject("TelePulse"); go.transform.SetParent(_root, false);
            go.transform.position = NetConvert.ToWorld(center);
            var ring = Vfx.Ground("Ring", Vfx.Ring, Vfx.Mat("M_DecalAdd"), go.transform, 3f, 0.05f);
            DangerEdge.Mark(ring, _w.BossHostile * 1.5f);
            go.AddComponent<PulseScale>();
            _tele.Add(new Tele { Go = go, Until = until });
        }

        // ---------- per frame ----------

        public void Update(float renderTime)
        {
            RemoveStaleBeams();
            foreach (var p in _proj.Values)
            {
                float t = Mathf.Max(0f, renderTime - p.SpawnTime);
                p.Go.transform.position = NetConvert.ToWorld(p.P + p.V * t, SpellHeight);
                float size = Mathf.Lerp(0.45f, 1f, p.InitialEnergy > 0f ? p.Energy / p.InitialEnergy : 1f);
                p.Go.transform.localScale = Vector3.one * Mathf.Lerp(p.Go.transform.localScale.x, size, 0.3f);
            }

            float k = 1f - Mathf.Exp(-Time.deltaTime * 25f);
            foreach (var b in _beams.Values)
            {
                b.A = Vector3.Lerp(b.A, b.TA, k); b.B = Vector3.Lerp(b.B, b.TB, k);
                float alive = Mathf.Lerp(0.25f, 1f, b.Scale);
                Vfx.Strip(b.Core.transform, b.A, b.B, b.Width * 0.45f * alive + 0.05f);
                Vfx.Strip(b.Halo.transform, b.A, b.B, b.Width * 1.6f);
                FaceCamera(b.Core.transform, b.A, b.B); FaceCamera(b.Halo.transform, b.A, b.B);
                Vfx.SetColor(b.Core, Color.Lerp(b.Color, Color.white, 0.55f) * (1.2f + 0.3f * Mathf.Sin(Time.time * 40f)) * alive);
                Vfx.SetColor(b.Halo, b.Color * 0.55f * alive);
                b.Flare.position = b.B;
                b.Flare.localScale = Vector3.one * (0.8f + 0.5f * alive + 0.1f * Mathf.Sin(Time.time * 30f));
            }

            foreach (var z in _zones.Values)
            {
                if (z.Vel != Vector3.zero) z.Go.transform.position = z.From + z.Vel * Mathf.Max(0f, renderTime - z.Start);
                float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * (z.Danger ? 20f : 4f));
                z.Edge.transform.localScale = new Vector3(z.Edge.transform.localScale.x, 1f, z.Edge.transform.localScale.z);
                z.Go.transform.localScale = Vector3.one * (renderTime < z.Start ? 0.6f + 0.4f * Mathf.Clamp01(1f - (z.Start - renderTime) / 0.3f) : pulse * 0.08f + 0.92f);
            }

            for (int i = _rings.Count - 1; i >= 0; i--)
            {
                var r = _rings[i];
                float radius = r.StartRadius + r.Speed * Mathf.Max(0f, renderTime - r.Start);
                if (radius > _w.Content.Arena.Radius + r.Width) { Object.Destroy(r.R.gameObject); _rings.RemoveAt(i); continue; }
                r.R.transform.position = r.C + Vector3.up * 0.05f;
                r.R.transform.localScale = new Vector3(radius + r.Width * 0.5f, 1f, radius + r.Width * 0.5f);
            }

            for (int i = _tele.Count - 1; i >= 0; i--)
                if (renderTime > _tele[i].Until + 0.1f) { Object.Destroy(_tele[i].Go); _tele.RemoveAt(i); }
            _fx.RemoveAll(g => g == null);
        }

        /// Beams lie on the spell plane but tilt their face toward the camera so width reads the same at any angle.
        static void FaceCamera(Transform t, Vector3 a, Vector3 b)
        {
            var cam = Camera.main; if (cam == null) return;
            Vector3 along = (b - a).normalized; if (along.sqrMagnitude < 1e-6f) return;
            Vector3 toCam = -cam.transform.forward;
            Vector3 normal = Vector3.ProjectOnPlane(toCam, along).normalized;
            t.rotation = Quaternion.LookRotation(-normal, along);
        }

        static void FadeOut(GameObject go, float seconds) => Object.Destroy(go, seconds);
    }

    /// A boss's area mark filling like an NPC's bar (T100, SPEC-v4 §5.1): out from its centre to `Radius`, the share of the
    /// telegraph gone by the server's clock the world is drawn at (WorldView.RenderTime), full when it strikes.
    public sealed class FillOverTime : MonoBehaviour
    {
        public float Start { get; private set; }    // s of server time: the attack's tick
        public float End { get; private set; }      // and when its emitter fires
        public float Radius { get; private set; }   // m, full
        public float Filled { get; private set; }   // 0..1
        public Transform Fill => _fill.transform;
        MeshRenderer _fill;

        /// The bar's fill: its element with 40 % white, 90 % opaque (StrikeBar).
        public static Color Colour(Color hostile) { var f = Color.Lerp(hostile, Color.white, 0.4f); f.a = 0.9f; return f; }

        public void Init(MeshRenderer fill, float radius, float start, float end) { _fill = fill; Radius = radius; Start = start; End = end; Show(start); }

        public void Show(float now)
        {
            Filled = End > Start ? Mathf.Clamp01((now - Start) / (End - Start)) : 1f;
            _fill.enabled = Filled > 0f;
            Fill.localScale = new Vector3(Radius * Filled, 1f, Radius * Filled);
        }

        void Update() { var w = ClientApp.Instance?.World; if (w != null) Show(w.RenderTime); }
    }

    public sealed class PulseScale : MonoBehaviour
    {
        void Update() { float s = 1f + Mathf.Repeat(Time.time * 1.6f, 1f) * 2.5f; transform.localScale = new Vector3(s, 1f, s); }
    }
}
