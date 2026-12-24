using System;
using System.Collections.Generic;
using System.Numerics;
using EG.Core;

namespace EG.AI
{
    /// The AI player's sense of danger (SPEC-v3 §4.3, T21): every spot the boss is about to hit or is hitting, and the
    /// safest step from where the player stands. A telegraphed attack counts from its first tick, in the shape the sim
    /// will give it: circles at the locked spots, lightning and meteor marks, spike lines, the gust's cone, a shove's band,
    /// a fan's sector, a beam's line (a sweeping beam's whole sweep), each tornado's path and a glacier wall's line. What
    /// is already out counts too: lingering zones, tornadoes a second ahead, beams (a sweep half a second ahead),
    /// projectiles in flight, and the lava's edge as it creeps in. An NPC's swing or charge counts from its windup, in the
    /// strike it announced (SPEC-v4 §5.1). The expanding ring is the brain's: it dashes through.
    /// Gather once a tick, then ask Cost and Way. Nothing is allocated after the first ticks (T22): the lists are reused.
    public sealed class Danger
    {
        enum Shape : byte { Disc, Capsule, Sector, Band, Outside, Strike }

        /// A disc (A, R); a capsule (A to B, R); a sector from apex A round Angle by ±Half, Inner to R from A; a band round
        /// A from Inner to R; everything beyond R from the arena's centre (the lava); an NPC's strike.
        struct Threat { public Shape Shape; public Vector2 A, B; public float R, Inner, Angle, Half, Weight; public NpcStrike Strike; }

        /// Kept clear of every edge, on top of the player's radius.
        public const float Margin = 0.6f;
        const float LavaMargin = 0.3f, LavaAhead = 1.5f, ZoneAhead = 1f, ProjectileAhead = 0.6f, SweepAhead = 0.5f;
        static readonly float[] Steps = { 1.5f, 3f, 4.5f };
        static readonly Vector2[] Dirs = MakeDirs(16);

        // Sized up front: a busier tick than any before would otherwise grow them, an allocation in that tick (AC-B5).
        readonly List<Threat> _threats = new(256);
        readonly List<Vector2> _points = new(64);
        float _m;
        Vector2 _last;   // the last way out: kept while nothing is better, so it does not dither

        /// This tick's threats.
        public void Gather(CombatSim sim)
        {
            _threats.Clear();
            _m = sim.C.Player.Radius + Margin;
            var boss = sim.Boss; Vector2 bp = boss.Pos; float body = sim.BossRules.BodyRadius;
            var run = boss.Current;
            if (run != null && run.Stage != AttackStage.Recovery)
                for (int e = 0; e < run.Def.Emitters.Length; e++)
                {
                    var em = run.Def.Emitters[e];
                    int k = run.Fired[e];   // the next repeat
                    if (k >= Math.Max(1, em.Repeats)) continue;   // all fired: what it left is out in the sim's lists
                    if (em.Pattern == PatternKind.Shove && run.Stage == AttackStage.Telegraph && CombatSim.Burrows(run.Def)) continue;   // T112: known as it goes under
                    Vector2 aim = em.Aim == AimMode.Secondary ? run.LockB : run.LockA;
                    float angle = (em.Aim == AimMode.Fixed ? 0f : Geo.Angle(Geo.SafeNormalize(aim - bp, new Vector2(0, -1))))
                                  + (em.StartAngleDeg + em.AngleStepDeg * k) * Geo.Deg2Rad;
                    float w = Math.Max(1f, em.Damage);
                    switch (em.Pattern)
                    {
                        case PatternKind.Circles:
                            Add(Shape.Disc, run.LockA, default, em.Radius, w);
                            if (run.Primary != run.Secondary) Add(Shape.Disc, run.LockB, default, em.Radius, w);
                            break;
                        case PatternKind.Lightning:
                            CombatSim.LightningPoints(em, run.LockA, run.LockB, run.Primary != run.Secondary, _points);
                            foreach (var p in _points) Add(Shape.Disc, p, default, em.Radius, w);
                            break;
                        case PatternKind.Spikes:
                            CombatSim.SpikePoints(em, bp, body, aim, k, _points);
                            foreach (var p in _points) Add(Shape.Disc, p, default, em.Radius, w);
                            break;
                        case PatternKind.Gust:
                            Sector(bp, angle, em.SpreadDeg * 0.5f * Geo.Deg2Rad, 0f, boss.Radius + em.Radius, w);
                            break;
                        case PatternKind.Shove:
                        {
                            var (inner, outer) = CombatSim.ShoveBand(em, boss.Radius);
                            _threats.Add(new Threat { Shape = Shape.Band, A = bp, Inner = inner, R = outer, Weight = w });
                            break;
                        }
                        case PatternKind.Fan:   // its bolts fly the arena's width
                            Sector(bp, angle, em.SpreadDeg * 0.5f * Geo.Deg2Rad, 0f, 1000f, w);
                            break;
                        case PatternKind.Ring:
                            for (int i = 0; i < em.Count; i++) Ray(bp, angle + i * MathF.PI * 2f / em.Count, 1000f, em.Radius, w);
                            break;
                        case PatternKind.Beam:
                        {
                            float sweep = em.TurnRateDeg > 0f ? 0f : em.RotateDegPerSec * em.Duration * Geo.Deg2Rad;
                            float reach = body + em.Length, bite = Math.Max(1f, em.Power);
                            if (sweep == 0f) Ray(bp, angle, reach, em.Width * 0.5f, bite);   // fixed or tracking: the line to its target
                            else Sector(bp, angle + sweep * 0.5f, Math.Abs(sweep) * 0.5f, 0f, reach, bite);   // all it will sweep
                            break;
                        }
                        case PatternKind.Tornado:
                            for (int i = 0; i < em.Count; i++)
                            {
                                float off = em.Count <= 1 ? 0f : (i / (float)(em.Count - 1) - 0.5f) * em.SpreadDeg * Geo.Deg2Rad;
                                Vector2 dir = Geo.Dir(angle + off), start = bp + dir * (body + em.Radius);
                                Add(Shape.Capsule, start, start + dir * (em.Speed * em.Duration), em.Radius, w);
                            }
                            break;
                        case PatternKind.Wall:
                        {
                            var (a, b) = CombatSim.GlacierWall(em, bp, aim);
                            Add(Shape.Capsule, a, b, 0.35f, 1f);   // no damage, but it shuts the way: be off its line when it rises
                            break;
                        }
                    }
                }

            foreach (var z in sim.Areas)
            {
                if (z.Team != Team.Boss || z.NextPulse > z.EndTick) continue;   // spent (a strike's mark): it will not bite again
                float w = Math.Max(1f, z.Damage);
                if (z.Vel != Vector2.Zero) Add(Shape.Capsule, z.Center, z.Center + z.Vel * ZoneAhead, z.Radius, w);
                else Add(Shape.Disc, z.Center, default, z.Radius, w);
            }
            foreach (var b in sim.Beams)
            {
                if (b.Team != Team.Boss) continue;
                float w = Math.Max(1f, b.Power);
                Add(Shape.Capsule, b.Start, b.End, b.Width * 0.5f, w);
                if (b.RotateDegPerSec != 0f)
                {
                    float sweep = b.RotateDegPerSec * SweepAhead * Geo.Deg2Rad;
                    Sector(b.Origin, b.Angle + sweep * 0.5f, Math.Abs(sweep) * 0.5f, 0f, b.StartOffset + b.Length, w);
                }
            }
            foreach (var pr in sim.Projectiles)
                if (!pr.Dead && pr.Team == Team.Boss) Add(Shape.Capsule, pr.Pos, pr.Pos + pr.Vel * ProjectileAhead, pr.Radius, Math.Max(1f, pr.Damage));
            foreach (var e in sim.Enemies)   // a swing or a charge on its way: its strike (a ranged NPC's shot counts once it flies;
                                             // one that hurts nobody, the Forest sapling's, is no danger)
                if (e.Npc != null && e.Def != null && e.Hp > 0 && e.Def.Damage > 0f && e.Def.Archetype != Archetype.Ranged && (e.Npc.State == NpcState.Windup || e.Npc.State == NpcState.Attack))
                    _threats.Add(new Threat { Shape = Shape.Strike, Strike = e.Strike, Weight = Math.Max(1f, e.Def.Damage) });

            var phase = sim.BossRules.Phases[Math.Clamp(boss.Phase, 1, sim.BossRules.Phases.Length) - 1];
            if (sim.BattleStarted && phase.LavaSpeed > 0f)
                _threats.Add(new Threat { Shape = Shape.Outside, R = sim.SafeRadius - phase.LavaSpeed * LavaAhead, Weight = Math.Max(1f, phase.LavaDamage) });
        }

        /// How much `p` is about to hurt: every threat it is inside, by its weight times one plus how deep (metres), so the
        /// cost slopes toward the nearest edge. 0: safe.
        public float Cost(Vector2 p)
        {
            float cost = 0f;
            foreach (var t in _threats)
            {
                float depth = Depth(t, p);
                if (depth > 0f) cost += t.Weight * (1f + depth);
            }
            return cost;
        }

        /// In danger now: the way toward the safest spot one to three steps off that the player can reach (fewer steps,
        /// a clean way there and keeping the last heading break ties). False when it stands clear.
        public bool Way(CombatSim sim, PlayerState me, out Vector2 away)
        {
            away = Vector2.Zero;
            if (Cost(me.Pos) <= 0f) { _last = Vector2.Zero; return false; }
            float best = float.MaxValue;
            for (int k = 0; k < Dirs.Length; k++)
            {
                float path = 0f;
                for (int s = 0; s < Steps.Length; s++)
                {
                    Vector2 at = me.Pos + Dirs[k] * Steps[s];
                    if (!Reachable(sim, me.Pos, at)) break;
                    float cost = Cost(at);
                    float score = cost * 100f + path * 20f + s + (1f - Vector2.Dot(Dirs[k], _last)) * 0.25f;
                    if (score < best) { best = score; away = Dirs[k]; }
                    path += cost;
                }
            }
            if (away == Vector2.Zero) away = Geo.SafeNormalize(me.Pos - sim.Boss.Pos, new Vector2(1f, 0f));   // boxed in: away from the boss
            _last = away;
            return true;
        }

        void Add(Shape shape, Vector2 a, Vector2 b, float r, float weight) => _threats.Add(new Threat { Shape = shape, A = a, B = b, R = r, Weight = weight });
        void Ray(Vector2 from, float angle, float length, float halfWidth, float weight) => Add(Shape.Capsule, from, from + Geo.Dir(angle) * length, halfWidth, weight);
        void Sector(Vector2 apex, float angle, float half, float inner, float reach, float weight) =>
            _threats.Add(new Threat { Shape = Shape.Sector, A = apex, Angle = angle, Half = half, Inner = inner, R = reach, Weight = weight });

        float Depth(in Threat t, Vector2 p)
        {
            switch (t.Shape)
            {
                case Shape.Disc: return t.R + _m - Vector2.Distance(p, t.A);
                case Shape.Capsule: return t.R + _m - Geo.DistanceToSegment(t.A, t.B, p);
                case Shape.Band: { float d = Vector2.Distance(p, t.A); return Math.Min(d - (t.Inner - _m), t.R + _m - d); }
                case Shape.Sector:
                {
                    Vector2 v = p - t.A; float d = v.Length();
                    float radial = Math.Min(d - (t.Inner - _m), t.R + _m - d);
                    if (radial <= 0f || d < 1e-4f) return radial;
                    float off = MathF.Abs(Wrap(Geo.Angle(v / d) - t.Angle));
                    return Math.Min(radial, (t.Half - off) * d + _m);   // metres inside the nearer side (along the arc)
                }
                case Shape.Strike: return t.Strike.Depth(p) + _m;
                default: return p.Length() - (t.R - LavaMargin);
            }
        }

        static bool Reachable(CombatSim sim, Vector2 from, Vector2 to)
        {
            float r = sim.C.Player.Radius;
            if (sim.BattleStarted && to.Length() > (sim.Map?.ArenaRadius ?? sim.C.Arena.Radius) - r) return false;   // inside the ring
            if (Vector2.Distance(to, sim.Boss.Pos) < sim.Boss.Radius + r) return false;
            foreach (var w in sim.Walls) if (!w.Dead && Geo.SegmentsIntersect(from, to, w.A, w.B, out _, out _)) return false;
            foreach (var pl in sim.Map?.Circles ?? sim.C.Arena.Pillars) if (Vector2.Distance(to, pl.Center) < pl.Radius + r) return false;
            return true;
        }

        static float Wrap(float a)
        {
            while (a > MathF.PI) a -= 2f * MathF.PI;
            while (a < -MathF.PI) a += 2f * MathF.PI;
            return a;
        }

        static Vector2[] MakeDirs(int n)
        {
            var d = new Vector2[n];
            for (int i = 0; i < n; i++) d[i] = Geo.Dir(i * 2f * MathF.PI / n);
            return d;
        }
    }
}
