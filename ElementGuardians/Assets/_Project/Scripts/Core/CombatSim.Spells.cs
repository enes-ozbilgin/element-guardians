using System;
using System.Collections.Generic;
using System.Numerics;

namespace EG.Core
{
    public sealed partial class CombatSim
    {
        // ---------- casting (one code path per family) ----------

        void TryCast(PlayerState p, int index)
        {
            var s = C.Spell(p.Spells[index]);
            if (s == null) { RejectEv(p.Slot, Reject.UnknownSpell, p.Spells[index]); return; }
            if (Tick < p.CooldownEnd[index]) { RejectEv(p.Slot, Reject.Cooldown, s.Id); return; }
            if (p.ChannelSpell != 0 || p.ChargeSpell != 0) { RejectEv(p.Slot, Reject.Channeling, s.Id); return; }
            if (Tick < p.SwitchEnd) { RejectEv(p.Slot, Reject.Switching, s.Id); return; }
            float needed = s.Family == SpellFamily.Beam ? s.ManaPerSecond * 0.25f : s.ManaCost;
            if (p.Mana < needed) { RejectEv(p.Slot, Reject.Mana, s.Id); return; }

            p.Mana -= s.ManaCost;
            Vector2 dir = Geo.SafeNormalize(p.Aim - p.Pos, p.Facing);
            int combo = s.Family == SpellFamily.Melee && p.ComboSpell == s.Id && Tick <= p.ComboExpire ? p.ComboStep : 0;
            Emit(new SimEvent { Type = EvType.Cast, A = p.Slot, Def = s.Id, P = p.Pos, V = dir, Code = (byte)combo });   // Code = melee combo step
            var (element, status, tier) = Traits(p, s);

            switch (s.Family)
            {
                case SpellFamily.Projectile:
                    if (s.ChargeMax > 0f) { p.ChargeSpell = s.Id; p.ChargeStart = Tick; p.ChargeIndex = index; break; }   // fires on release
                    FireProjectile(p, s, dir, s.Damage * tier, element, status);
                    SetCooldown(p, index, s.Cooldown);
                    break;

                case SpellFamily.Beam:
                    var beam = new Beam
                    {
                        Id = NextId(), Team = Team.Players, Owner = p.Slot, Def = s.Id, Element = element,
                        Origin = p.Pos, Angle = Geo.Angle(dir), Length = s.Range, Power = s.Power * tier, Width = s.Width,
                        TurnRateDeg = s.TurnRateDeg, StatusId = status, StartOffset = C.Player.Radius,
                        EndTick = Tick + Ticks.From(s.MaxChannel),
                    };
                    Beams.Add(beam);
                    p.ChannelSpell = s.Id; p.ChannelStart = Tick; p.ChannelBeam = beam.Id;
                    Emit(new SimEvent { Type = EvType.BeamStart, A = p.Slot, Id = beam.Id, Def = s.Id, P = beam.Origin, F1 = beam.Angle, T1 = beam.EndTick });
                    break;

                case SpellFamily.Area:
                    Vector2 offset = p.Aim - p.Pos;
                    if (offset.Length() > s.Range) offset = Geo.SafeNormalize(offset, dir) * s.Range;   // range check: clamp
                    var zone = new AreaZone
                    {
                        Id = NextId(), Team = Team.Players, Owner = p.Slot, Def = s.Id, Element = element,
                        Center = Map == null ? Movement.ClampInside(p.Pos + offset, C.Arena.Radius) : p.Pos + offset, Radius = s.Radius,
                        Damage = s.Damage * tier, Heal = s.Heal, StatusId = status,
                        StartTick = Tick + Ticks.From(s.Delay), PulseTicks = Math.Max(1u, Ticks.From(s.PulseInterval)),
                    };
                    zone.EndTick = zone.StartTick + Ticks.From(s.Duration);
                    zone.NextPulse = zone.StartTick;
                    Areas.Add(zone);
                    Emit(new SimEvent { Type = EvType.AreaSpawn, A = p.Slot, Id = zone.Id, Def = s.Id, P = zone.Center, F1 = zone.Radius, T1 = zone.StartTick, T2 = zone.EndTick });
                    SetCooldown(p, index, s.Cooldown);
                    break;

                case SpellFamily.Melee:
                    bool finisher = combo == s.ComboSteps - 1;
                    float halfArc = s.ArcDeg * 0.5f * Geo.Deg2Rad;
                    // note: a lunge hits along its planned path at cast time even if a pillar cuts the dash short
                    Vector2 lungeEnd = p.Pos + dir * s.Lunge;
                    bool Reaches(Vector2 at, float r)
                    {
                        if (s.Lunge > 0f) return Geo.DistanceToSegment(p.Pos, lungeEnd, at) - r <= s.Range;
                        Vector2 to = at - p.Pos; float dist = to.Length();
                        return dist - r <= s.Range && (dist <= 1e-4f || Math.Acos(Math.Clamp(Vector2.Dot(to / dist, dir), -1f, 1f)) <= halfArc);
                    }
                    foreach (var e in Enemies.ToArray())
                    {
                        if (!Reaches(e.Pos, e.Radius)) continue;
                        DamageEnemy(e, s.Damage * tier, element, p.Slot, s.Id);
                        ApplyStatus(status, element, Actor.Enemy(e.Id), p.Slot);
                        if (finisher && s.Push > 0f) Displace(Actor.Enemy(e.Id), e.Pos - p.Pos, s.Push, MeleePushTime);
                    }
                    foreach (var pr in Props) if (Reaches(pr.Pos, pr.Radius)) DamageProp(pr, s.Damage * tier, p.Slot);
                    if (s.Lunge > 0f)
                    {
                        Displace(p.Slot, dir, s.Lunge, LungeTime);
                        p.InvulnerableEnd = Math.Max(p.InvulnerableEnd, Tick + Ticks.From(s.Invulnerable));
                    }
                    p.ComboSpell = s.Id; p.ComboStep = (combo + 1) % Math.Max(1, s.ComboSteps);
                    p.ComboExpire = Tick + Ticks.From(s.ComboWindow);
                    SetCooldown(p, index, s.Cooldown);
                    break;

                case SpellFamily.Ward:
                    if (s.WardKind == WardKind.Self)
                    {
                        ApplyStatus(s.StatusId, s.Element, p.Slot, p.Slot);
                        ApplyStatus(s.SecondaryStatusId, s.Element, p.Slot, p.Slot);
                    }
                    else if (s.WardKind == WardKind.Ally)
                    {
                        var ally = AllyNearest(p, p.Aim, s.Range);
                        if (ally != null)
                        {
                            ApplyStatus(s.StatusId, s.Element, ally.Slot, p.Slot);
                            ApplyStatus(s.SecondaryStatusId, s.Element, ally.Slot, p.Slot);
                        }
                        ApplyStatus(s.StatusId, s.Element, p.Slot, p.Slot, p.Role.SelfBuff);
                        ApplyStatus(s.SecondaryStatusId, s.Element, p.Slot, p.Slot, p.Role.SelfBuff);
                    }
                    else
                    {
                        Vector2 center = p.Pos + dir * s.WallOffset;
                        Vector2 perp = new(dir.Y, -dir.X);
                        var wall = new Wall
                        {
                            Id = NextId(), Team = Team.Players, Owner = p.Slot, Durability = s.Durability,
                            A = center - perp * (s.WallLength * 0.5f), B = center + perp * (s.WallLength * 0.5f),
                            EndTick = Tick + Ticks.From(s.Duration),
                        };
                        Walls.Add(wall);
                        Emit(new SimEvent { Type = EvType.WallSpawn, A = p.Slot, Id = wall.Id, Def = s.Id, P = wall.A, V = wall.B, F1 = wall.Durability, T1 = wall.EndTick });
                    }
                    SetCooldown(p, index, s.Cooldown);
                    break;
            }
        }

        /// Weapon spells are element-less: they take the caster's element and its on-hit status. The weapon tier scales damage.
        (Element element, ushort status, float tier) Traits(PlayerState p, SpellDef s) => (
            s.Element == Element.None ? p.Element : s.Element,
            s.Element == Element.None && s.StatusId == 0 ? p.Role.OnHitStatus : s.StatusId,
            p.Weapon?.TierMultiplier ?? 1f);

        void FireProjectile(PlayerState p, SpellDef s, Vector2 dir, float damage, Element element, ushort status) =>
            SpawnProjectile(Team.Players, p.Slot, s.Id, element, p.Pos + dir * (C.Player.Radius + s.Radius), dir,
                s.Speed, s.Radius, s.Energy, damage, s.ClashCoefficient, s.Range, status);

        /// Fires a held charged projectile: damage scales linearly from x1 (ChargeMin) to xChargeScaleMax (ChargeMax).
        void ReleaseCharge(PlayerState p)
        {
            var s = C.Spell(p.ChargeSpell);
            p.ChargeSpell = 0;
            if (s == null || !p.Alive) return;
            float held = (Tick - p.ChargeStart) * Dt;
            float k = Math.Clamp((held - s.ChargeMin) / Math.Max(1e-4f, s.ChargeMax - s.ChargeMin), 0f, 1f);
            var (element, status, tier) = Traits(p, s);
            Vector2 dir = Geo.SafeNormalize(p.Aim - p.Pos, p.Facing);
            FireProjectile(p, s, dir, s.Damage * tier * (1f + (s.ChargeScaleMax - 1f) * k), element, status);
            SetCooldown(p, p.ChargeIndex, s.Cooldown);
        }

        void EndChannel(PlayerState p)
        {
            if (p.ChannelSpell == 0) return;
            int index = Array.IndexOf(p.Spells, p.ChannelSpell);
            var s = C.Spell(p.ChannelSpell);
            if (index >= 0 && s != null) SetCooldown(p, index, s.Cooldown);
            var beam = Beams.Find(b => b.Id == p.ChannelBeam);
            if (beam != null) EndBeam(beam);
            p.ChannelSpell = 0; p.ChannelBeam = 0;
        }

        void EndBeam(Beam b)
        {
            if (!Beams.Remove(b)) return;
            Emit(new SimEvent { Type = EvType.BeamEnd, Id = b.Id, A = b.Owner });
        }

        public Projectile SpawnProjectile(Team team, int owner, ushort def, Element element, Vector2 pos, Vector2 dir,
            float speed, float radius, float energy, float damage, float k, float range, ushort status)
        {
            var pr = new Projectile
            {
                Id = NextId(), Team = team, Owner = owner, Def = def, Element = element, Pos = pos, Vel = dir * speed,
                Radius = radius, Energy = energy, InitialEnergy = energy, Damage = damage, K = k <= 0f ? 1f : k,
                RangeLeft = range, StatusId = status,
            };
            Projectiles.Add(pr);
            Emit(new SimEvent { Type = EvType.ProjSpawn, A = owner, Id = pr.Id, Def = def, P = pos, V = pr.Vel, F1 = radius, F2 = energy, Code = (byte)team });
            return pr;
        }

        // ---------- projectile vs projectile (plan 4.3, 4.5) ----------

        void ClashProjectiles()
        {
            var candidates = new List<(float t, uint a, uint b, Projectile pa, Projectile pb)>();
            // A projectile that reaches a pillar, wall or target first cannot clash with anything beyond that point.
            var firstHit = new Dictionary<uint, float>();
            foreach (var p in Projectiles) if (!p.Dead) firstHit[p.Id] = FirstHit(p, out _, out _);
            for (int i = 0; i < Projectiles.Count; i++)
            {
                var a = Projectiles[i];
                if (a.Dead) continue;
                for (int j = i + 1; j < Projectiles.Count; j++)
                {
                    var b = Projectiles[j];
                    if (b.Dead || a.Team == b.Team) continue;   // co-op spells never cancel each other
                    float t = Geo.SweepCircles(a.Pos, a.Pos + a.Vel * Dt, a.Radius, b.Pos, b.Pos + b.Vel * Dt, b.Radius);
                    if (t < 0f || t > firstHit[a.Id] || t > firstHit[b.Id]) continue;
                    uint lo = Math.Min(a.Id, b.Id), hi = Math.Max(a.Id, b.Id);
                    candidates.Add((t, lo, hi, a, b));
                }
            }
            // Stable order: time of impact, then ids.
            candidates.Sort((x, y) => x.t != y.t ? x.t.CompareTo(y.t) : x.a != y.a ? x.a.CompareTo(y.a) : x.b.CompareTo(y.b));

            foreach (var (t, lo, hi, a, b) in candidates)
            {
                if (a.Dead || b.Dead || !_resolvedThisTick.Add((lo, hi))) continue;
                ResolveProjectileClash(a, b, out float ea, out float eb);
                Vector2 contact = Vector2.Lerp(a.Pos + a.Vel * (Dt * t), b.Pos + b.Vel * (Dt * t), 0.5f);
                Emit(new SimEvent { Type = EvType.Clash, Id = a.Id, Id2 = b.Id, P = contact, F1 = ea, F2 = eb, Code = 0 });
                Settle(a, ea, contact); Settle(b, eb, contact);
            }
        }

        /// S = E*k; both lose min(Sa,Sb). With k=1: 10 vs 6 -> 4 and 0.
        public static void ResolveProjectileClash(Projectile a, Projectile b, out float energyA, out float energyB)
        {
            float sa = a.Energy * a.K, sb = b.Energy * b.K;
            float d = Math.Min(sa, sb);
            energyA = (sa - d) / a.K; energyB = (sb - d) / b.K;
            if (energyA <= 1e-4f) energyA = 0f;
            if (energyB <= 1e-4f) energyB = 0f;
        }

        void Settle(Projectile p, float energy, Vector2 at)
        {
            p.Energy = energy;
            if (energy <= 0f) { p.Dead = true; Emit(new SimEvent { Type = EvType.ProjEnd, Id = p.Id, P = at, Code = (byte)EndReason.Clash }); }
            else Emit(new SimEvent { Type = EvType.ProjEnergy, Id = p.Id, P = p.Pos, F1 = energy });
        }

        // ---------- projectile movement and hits ----------

        /// Round things that stop shots and beams: the level's rocks, or the arena's pillars.
        Pillar[] Blockers => Map?.Circles ?? C.Arena.Pillars;

        /// Earliest thing this projectile touches this tick (pillar, prop, enemy wall, target); t in [0,1] or 2 if none.
        float FirstHit(Projectile pr, out int kind, out object target)
        {
            Vector2 p0 = pr.Pos, p1 = pr.Pos + pr.Vel * Dt;
            float best = 2f; kind = -1; target = null;
            foreach (var pillar in Blockers)
            {
                float t = Geo.SweepCircle(p0, p1, pr.Radius, pillar.Center, pillar.Radius);
                if (t >= 0f && t < best) { best = t; kind = 0; target = null; }
            }
            if (Map != null)
                foreach (var w in Map.Walls)
                {
                    float d = Geo.SegmentSegmentDistance(p0, p1, w.A, w.B, out float t);
                    if (d <= pr.Radius + w.Thickness * 0.5f && t < best) { best = t; kind = 0; target = null; }
                }
            foreach (var prop in Props)
            {
                if (prop.Dead) continue;
                float t = Geo.SweepCircle(p0, p1, pr.Radius, prop.Pos, prop.Radius);
                if (t >= 0f && t < best) { best = t; kind = 4; target = prop; }
            }
            foreach (var w in Walls)
            {
                if (w.Dead || w.Team == pr.Team) continue;
                float d = Geo.SegmentSegmentDistance(p0, p1, w.A, w.B, out float t);
                if (d <= pr.Radius + w.HalfThickness && t < best) { best = t; kind = 1; target = w; }
            }
            if (pr.Team == Team.Players)
            {
                foreach (var e in Enemies)
                {
                    float t = Geo.SweepCircle(p0, p1, pr.Radius, e.Pos, e.Radius);
                    if (t >= 0f && t < best) { best = t; kind = 2; target = e; }
                }
            }
            else
            {
                foreach (var pl in Players)
                {
                    if (!IsTargetable(pl)) continue;
                    float t = Geo.SweepCircle(p0, p1, pr.Radius, pl.Pos, C.Player.Radius);
                    if (t >= 0f && t < best) { best = t; kind = 3; target = pl; }
                }
            }
            return best;
        }

        void MoveProjectiles()
        {
            foreach (var pr in Projectiles)
            {
                if (pr.Dead) continue;   // destroyed in a clash this tick: cannot hit anything
                Vector2 p0 = pr.Pos, p1 = pr.Pos + pr.Vel * Dt;
                float best = FirstHit(pr, out int kind, out object target);

                if (kind < 0)
                {
                    pr.Pos = p1;
                    pr.RangeLeft -= pr.Vel.Length() * Dt;
                    if (pr.RangeLeft <= 0f || (Map == null && pr.Pos.Length() > C.Arena.Radius + 3f)) EndProjectile(pr, EndReason.Range);
                    continue;
                }

                pr.Pos = Vector2.Lerp(p0, p1, best);
                switch (kind)
                {
                    case 0: EndProjectile(pr, EndReason.Blocked); break;
                    case 1:
                        var wall = (Wall)target;
                        DamageWall(wall, pr.Energy);
                        EndProjectile(pr, EndReason.Wall);
                        break;
                    case 2:
                        var enemy = (Enemy)target;
                        if (enemy == Boss && Tick < _mirrorEnd) { Reflect(pr); break; }
                        DamageEnemy(enemy, pr.EffectiveDamage, pr.Element, pr.Owner, pr.Def);
                        ApplyStatus(pr.StatusId, pr.Element, Actor.Enemy(enemy.Id), pr.Owner);
                        EndProjectile(pr, EndReason.Hit, Actor.Enemy(enemy.Id));
                        break;
                    case 3:
                        var pl = (PlayerState)target;
                        DamagePlayer(pl, pr.EffectiveDamage, pr.Element, pr.Owner, pr.Def);
                        ApplyStatus(pr.StatusId, pr.Element, pl.Slot, pr.Owner);
                        EndProjectile(pr, EndReason.Hit, pl.Slot);
                        break;
                    case 4:
                        if (pr.Team == Team.Players) DamageProp((Prop)target, pr.EffectiveDamage, pr.Owner);   // enemy shots just stop
                        EndProjectile(pr, EndReason.Blocked);
                        break;
                }
            }
        }

        const float MeleePushTime = 0.2f, LungeTime = 0.2f;

        /// The living ally closest to `point` within `range` of the caster, or null.
        PlayerState AllyNearest(PlayerState caster, Vector2 point, float range)
        {
            PlayerState best = null;
            foreach (var o in Players)
                if (o != caster && o.Alive && Vector2.Distance(o.Pos, caster.Pos) <= range &&
                    (best == null || Vector2.Distance(o.Pos, point) < Vector2.Distance(best.Pos, point))) best = o;
            return best;
        }

        void EndProjectile(Projectile pr, EndReason reason, int target = Actor.None)
        {
            pr.Dead = true;
            Emit(new SimEvent { Type = EvType.ProjEnd, Id = pr.Id, P = pr.Pos, A = target, Code = (byte)reason });
        }

        void DamageWall(Wall w, float amount)
        {
            w.Durability -= amount;
            if (w.Durability <= 0f && !w.Dead) { w.Dead = true; Emit(new SimEvent { Type = EvType.WallEnd, Id = w.Id }); }
        }

        // ---------- beams (plan 4.4) ----------

        void StepBeams()
        {
            // Aim, channel limits, mana.
            foreach (var b in Beams.ToArray())
            {
                if (b.Team == Team.Players)
                {
                    var p = Players[b.Owner];
                    var s = C.Spell(b.Def);
                    float drain = s.ManaPerSecond * Dt;
                    if (!p.Alive || Tick >= b.EndTick || p.Mana < drain) { EndChannel(p); continue; }
                    p.Mana -= drain;
                    b.Origin = p.Pos;
                    b.Angle = TurnToward(b.Angle, Geo.Angle(Geo.SafeNormalize(p.Aim - p.Pos, p.Facing)), b.TurnRateDeg);
                }
                else
                {
                    if (Tick >= b.EndTick) { EndBeam(b); continue; }
                    if (b.Tracking && b.TrackTarget >= 0 && Players[b.TrackTarget].Alive)
                        b.Angle = TurnToward(b.Angle, Geo.Angle(Geo.SafeNormalize(Players[b.TrackTarget].Pos - b.Origin, b.Dir)), b.TurnRateDeg);
                    b.Angle += b.RotateDegPerSec * Geo.Deg2Rad * Dt;
                }
            }

            // Truncate by blockers (pillars and props for everyone, enemy walls, the boss behind a prism).
            var answer = new List<int>();
            foreach (var b in Beams)
            {
                b.Scale = 1f;
                Vector2 dir = b.Dir;
                b.Start = b.Origin + dir * b.StartOffset;
                Vector2 full = b.Start + dir * b.Length;
                float best = 1f; Wall blocking = null; Prop prop = null;
                // note: beams stop at the level's rocks, not its segment walls; add a segment test if a map needs it
                foreach (var pillar in Blockers)
                {
                    float t = Geo.SegmentCircleEnter(b.Start, full, pillar.Center, pillar.Radius);
                    if (t >= 0f && t < best) { best = t; blocking = null; }
                }
                foreach (var pp in Props)
                {
                    if (pp.Dead) continue;
                    float t = Geo.SegmentCircleEnter(b.Start, full, pp.Pos, pp.Radius);
                    if (t >= 0f && t < best) { best = t; blocking = null; prop = pp; }
                }
                if (b.Team == Team.Players && Tick < _prismEnd)
                {
                    float t = Geo.SegmentCircleEnter(b.Start, full, Boss.Pos, Boss.Radius);
                    if (t >= 0f && t < best) { best = t; blocking = null; prop = null; answer.Add(b.Owner); }
                }
                foreach (var w in Walls)
                {
                    if (w.Dead || w.Team == b.Team) continue;
                    if (Geo.SegmentsIntersect(b.Start, full, w.A, w.B, out float t, out _) && t < best) { best = t; blocking = w; prop = null; }
                }
                b.End = Vector2.Lerp(b.Start, full, best);
                if (blocking != null) DamageWall(blocking, b.Power * Dt);
                if (prop != null && b.Team == Team.Players) DamageProp(prop, b.Power * Dt, b.Owner);
            }
            foreach (int owner in answer) PrismAnswer(owner);

            ClashBeams();

            // Damage along whatever is left.
            foreach (var b in Beams)
            {
                if (b.Scale <= 0f) continue;
                float amount = b.Power * Dt * b.Scale;
                float half = b.Width * 0.5f;
                if (b.Team == Team.Players)
                {
                    foreach (var e in Enemies)
                        if ((e != Boss || Tick >= _prismEnd) && Geo.DistanceToSegment(b.Start, b.End, e.Pos) <= half + e.Radius)
                        {
                            DamageEnemy(e, amount, b.Element, b.Owner, b.Def);
                            if (b.StatusId != 0) ApplyStatusQuiet(b.StatusId, b.Element, Actor.Enemy(e.Id), b.Owner);
                        }
                }
                else
                {
                    foreach (var pl in Players)
                        if (IsTargetable(pl) && Geo.DistanceToSegment(b.Start, b.End, pl.Pos) <= half + C.Player.Radius)
                        {
                            DamagePlayer(pl, amount, b.Element, b.Owner, b.Def);
                            if (b.StatusId != 0) ApplyStatusQuiet(b.StatusId, b.Element, pl.Slot, b.Owner);
                        }
                }
            }
        }

        /// Groups every player beam with the boss beam it meets closest to its own origin, then settles
        /// each group once per tick: net = sum(P players) - P boss. Winner keeps full length with damage
        /// scaled by net / its side's power; loser (and both sides on a tie) stops at the contact point.
        void ClashBeams()
        {
            var groups = new SortedDictionary<uint, List<(Beam pb, Vector2 point, float tBoss)>>();
            foreach (var pb in Beams)
            {
                if (pb.Team != Team.Players) continue;
                Beam bestBoss = null; float bestT = 2f, bestU = 0f;
                foreach (var bb in Beams)
                {
                    if (bb.Team != Team.Boss || bb.NoClash) continue;
                    if (Geo.BeamContact(pb.Start, pb.End, pb.Width, bb.Start, bb.End, bb.Width, out float t, out float u, out _) &&
                        (t < bestT || (t == bestT && bestBoss != null && bb.Id < bestBoss.Id)))
                    { bestT = t; bestU = u; bestBoss = bb; }
                }
                uint prev = pb.ClashWith;
                pb.ClashWith = bestBoss?.Id ?? 0;
                if (bestBoss == null) continue;
                if (!groups.TryGetValue(bestBoss.Id, out var list)) groups[bestBoss.Id] = list = new();
                list.Add((pb, Vector2.Lerp(pb.Start, pb.End, bestT), bestU));
                if (prev != pb.ClashWith) Emit(new SimEvent { Type = EvType.Clash, Id = pb.Id, Id2 = bestBoss.Id, P = Vector2.Lerp(pb.Start, pb.End, bestT), Code = 1 });
            }

            foreach (var bb in Beams) if (bb.Team == Team.Boss && !groups.ContainsKey(bb.Id)) bb.ClashWith = 0;

            foreach (var kv in groups)
            {
                var boss = Beams.Find(x => x.Id == kv.Key);
                if (!_resolvedThisTick.Add((kv.Key, 0u))) continue;     // one resolution per group per tick
                float players = 0f; float nearestU = 1f;
                foreach (var (pb, _, u) in kv.Value) { players += pb.Power; nearestU = Math.Min(nearestU, u); }
                float net = players - boss.Power;
                boss.ClashWith = kv.Value[0].pb.Id;
                if (net > 0f)
                {
                    boss.End = Vector2.Lerp(boss.Start, boss.End, nearestU); boss.Scale = 0f;
                    foreach (var (pb, _, _) in kv.Value) pb.Scale = net / players;
                }
                else
                {
                    foreach (var (pb, point, _) in kv.Value) { pb.End = point; pb.Scale = 0f; }
                    if (net < 0f) boss.Scale = -net / boss.Power;
                    else { boss.End = Vector2.Lerp(boss.Start, boss.End, nearestU); boss.Scale = 0f; }
                }
            }
        }

        static float TurnToward(float current, float target, float turnRateDeg)
        {
            if (turnRateDeg <= 0f) return target;
            float delta = (float)Math.IEEERemainder(target - current, Math.PI * 2);
            float max = turnRateDeg * Geo.Deg2Rad * Dt;
            return current + Math.Clamp(delta, -max, max);
        }

        /// Continuous sources (beams, zones) refresh statuses every tick; only report the first application.
        void ApplyStatusQuiet(ushort statusId, Element element, int target, int source)
        {
            var enemy = Actor.IsEnemy(target) ? EnemyOf(target) : null;
            if (Actor.IsEnemy(target) && enemy == null) return;
            var set = enemy != null ? enemy.Statuses : Players[target].Statuses;
            bool had = set.Items.Exists(s => s.Id == statusId);
            if (had) { var def = C.Status(statusId); if (def != null && !(enemy != null && enemy.Transitioning)) set.Apply(def, element, Tick, source); }
            else ApplyStatus(statusId, element, target, source);
        }

        // ---------- zones, rings, walls ----------

        void StepAreasRingsWalls()
        {
            foreach (var z in Areas.ToArray())
            {
                if (Tick >= z.EndTick) { Areas.Remove(z); Emit(new SimEvent { Type = EvType.AreaEnd, Id = z.Id }); continue; }
                if (z.Vel != Vector2.Zero) z.Center += z.Vel * Dt;
                if (Tick < z.NextPulse) continue;
                z.NextPulse = Tick + z.PulseTicks;
                if (z.Team == Team.Players)
                {
                    foreach (var ally in Players)
                        if (ally.Alive && Vector2.Distance(ally.Pos, z.Center) <= z.Radius + C.Player.Radius) HealPlayer(ally, z.Heal, z.Owner, z.Def);
                    foreach (var e in Enemies)
                        if (Vector2.Distance(e.Pos, z.Center) <= z.Radius + e.Radius)
                        {
                            DamageEnemy(e, z.Damage, z.Element, z.Owner, z.Def);
                            ApplyStatusQuiet(z.StatusId, z.Element, Actor.Enemy(e.Id), z.Owner);
                        }
                    foreach (var pp in Props)
                        if (Vector2.Distance(pp.Pos, z.Center) <= z.Radius + pp.Radius) DamageProp(pp, z.Damage, z.Owner);
                }
                else
                {
                    foreach (var pl in Players)
                        if (IsTargetable(pl) && Vector2.Distance(pl.Pos, z.Center) <= z.Radius + C.Player.Radius)
                        {
                            DamagePlayer(pl, z.Damage, z.Element, z.Owner, z.Def);
                            ApplyStatus(z.StatusId, z.Element, pl.Slot, z.Owner);
                            if (z.Push != 0f)   // a pull never carries anyone past the centre
                            {
                                float d = Vector2.Distance(pl.Pos, z.Center);
                                Displace(pl.Slot, z.Push > 0f ? pl.Pos - z.Center : z.Center - pl.Pos, z.Push > 0f ? z.Push : Math.Min(-z.Push, d), Math.Min(0.4f, z.PulseTicks * Dt));
                            }
                        }
                }
            }

            foreach (var r in Rings)
            {
                r.Radius += r.Speed * Dt;
                if (r.Radius > C.Arena.Radius + r.Width) { r.Dead = true; continue; }
                foreach (var pl in Players)
                {
                    if (!IsTargetable(pl) || r.Hit.Contains(pl.Slot)) continue;
                    if (Math.Abs(Vector2.Distance(pl.Pos, r.Center) - r.Radius) <= r.Width * 0.5f + C.Player.Radius)
                    {
                        r.Hit.Add(pl.Slot);
                        DamagePlayer(pl, r.Damage, Phase.Element, Actor.Boss, r.Def);
                    }
                }
            }

            foreach (var w in Walls)
                if (!w.Dead && Tick >= w.EndTick) { w.Dead = true; Emit(new SimEvent { Type = EvType.WallEnd, Id = w.Id }); }
        }
    }
}
