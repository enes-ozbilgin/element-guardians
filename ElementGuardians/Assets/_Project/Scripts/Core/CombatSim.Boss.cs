using System;
using System.Collections.Generic;
using System.Numerics;

namespace EG.Core
{
    public sealed partial class CombatSim
    {
        BossPhaseDef Phase => BossRules.Phases[Boss.Phase - 1];   // Boss.Phase is 1-based
        const float TornadoPulse = 0.5f;   // a tornado bites every half second

        void StepBoss()
        {
            if (Tick % SimConstants.TickRate == 0) HealFromMinions();
            if (!Boss.Transitioning) StepLava();
            if (Boss.Transitioning)
            {
                if (Tick < Boss.TransitionEnd) return;
                Boss.Transitioning = false; Boss.Phase++; _phaseStart = Tick;
                Boss.NextAttackTick = Tick + Ticks.From(BossRules.IdleGap);
                Emit(new SimEvent { Type = EvType.Phase, Code = (byte)Boss.Phase, A = Actor.Boss, T1 = Tick });   // Code 1 = transition started, N >= 2 = entered phase N (T1: its start)
                return;
            }

            var run = Boss.Current;
            if (run == null)
            {
                if (Tick >= Boss.NextAttackTick && AnyAlive()) StartAttack();
                else WalkBoss();
                return;
            }

            if (run.Stage == AttackStage.Telegraph && Tick >= run.ActiveStart)
            {
                run.Stage = AttackStage.Active;
                if (Burrows(run.Def)) Boss.Pos = BurrowExit(Players[run.Primary].Alive ? run.Primary : NextAlive(run.Primary));   // before its event: it says where
                EmitAttack(run);
            }
            if (run.Stage == AttackStage.Active)
            {
                FireEmitters(run);
                if (Tick >= run.RecoveryStart)
                {
                    run.Stage = AttackStage.Recovery;
                    var vulnerable = new StatusDef { Id = VulnerableStatusId, Kind = StatusKind.DamageTakenMultiplier, Magnitude = BossRules.VulnerableMultiplier, Duration = (run.End - run.RecoveryStart) * Dt };
                    Boss.Statuses.Apply(vulnerable, Element.Arcane, Tick, Actor.Boss);
                    EmitAttack(run);
                }
            }
            if (run.Stage == AttackStage.Recovery && Tick >= run.End)
            {
                Boss.Current = null;
                Boss.NextAttackTick = Tick + Ticks.From(BossRules.IdleGap);
            }
        }

        /// Reserved status id for the boss recovery window (not part of the data set).
        public const ushort VulnerableStatusId = 16;

        bool AnyAlive() => Array.Exists(Players, p => p.Alive);

        /// SPEC-v4 §7.1 (boss-move): out of its attacks (the idle gap, the battle's opening delay) the boss walks at its
        /// phase's MoveSpeed toward the living player with the most threat (the nearer of equals) and stops PreferredRange
        /// from it. Pillars and the rim hold it as they hold a player (Movement.StepWorld); it takes no step into a player,
        /// nor pushes one, and keeps a player's width from the rim, so nobody is squeezed between them (a player pushed off
        /// its body is then held by the rune ring); in a lava phase it keeps to the ground the lava never reaches, walking
        /// in first if the phase finds it outside.
        void WalkBoss()
        {
            var ph = Phase;
            if (ph.MoveSpeed <= 0f) return;
            int target = -1; float lead = 0f, near = 0f;
            for (int i = 0; i < Players.Length; i++)
            {
                if (!Players[i].Alive) continue;
                float threat = 0f, d = Vector2.Distance(Players[i].Pos, Boss.Pos);
                foreach (var (_, amount) in Players[i].RecentDamage) threat += amount;
                if (target < 0 || threat > lead || (threat == lead && d < near)) { target = i; lead = threat; near = d; }
            }
            if (target < 0) return;
            Vector2 goal = Players[target].Pos; float stop = ph.PreferredRange;
            float room = Room(ph);
            bool inside = Boss.Pos.Length() <= room;
            if (!inside) { goal = Vector2.Zero; stop = room; target = -1; }
            Vector2 to = goal - Boss.Pos; float dist = to.Length();
            if (dist <= stop) return;
            float step = Math.Min(ph.MoveSpeed * Dt, dist - stop);
            var next = Movement.StepWorld(Boss.Pos, to * (step / dist / Dt), Dt, BossRules.BodyRadius, true, C.Arena, Map, BattleStarted, Boss.Pos, 0f, Props, Walls);
            if (inside) next = Movement.ClampInside(next, room);
            float touch = BossRules.BodyRadius + C.Player.Radius;
            foreach (var p in Players) if (Vector2.DistanceSquared(next, p.Pos) < touch * touch) return;
            Boss.Pos = next; Boss.WalkTarget = target;
        }

        /// How far from the arena's centre the boss's centre goes: a player's width in from the rim, so nobody is squeezed
        /// between them, and in a lava phase within the ground the lava never reaches.
        float Room(BossPhaseDef ph) => Math.Min(ArenaRadius - 2f * C.Player.Radius, ph.LavaSpeed > 0f ? ph.LavaMin : float.MaxValue) - BossRules.BodyRadius;

        /// SPEC-v4 §7.1, AC-BM2's one exception (T112): where a burrowing boss comes up, locked as it goes under (its burrow
        /// starts with the attack's active stage): its phase's PreferredRange from `target`, past the target from where the
        /// boss stands, or turned round the target 30 degrees at a time, one way then the other, to the first spot within its
        /// room, off every pillar and rock, and clear of every player's body; nowhere clear, where it stands. It is moved there
        /// at once, under the sand: its body is there for everyone to walk round until it comes up, so it comes up in nobody.
        Vector2 BurrowExit(int target)
        {
            Vector2 at = Players[target].Pos;
            float body = BossRules.BodyRadius, touch = body + C.Player.Radius, reach = Math.Max(Phase.PreferredRange, touch), room = Room(Phase);
            float past = Geo.Angle(Geo.SafeNormalize(at - Boss.Pos, new Vector2(0f, -1f)));
            for (int k = 0; k < 12; k++)   // 0, +30, -30, +60, ... +180 degrees
            {
                Vector2 c = at + Geo.Dir(past + (k + 1) / 2 * (k % 2 == 1 ? 30f : -30f) * Geo.Deg2Rad) * reach;
                if (c.Length() > room || Movement.StepWorld(c, Vector2.Zero, Dt, body, true, C.Arena, Map, BattleStarted, c, 0f, Props, Walls) != c) continue;
                bool clear = true;
                foreach (var p in Players) clear &= Vector2.DistanceSquared(c, p.Pos) >= touch * touch;
                if (clear) return c;
            }
            return Boss.Pos;
        }

        void StartAttack()
        {
            if (Brain != null)
            {
                var d = Brain.Decide(this);
                StartAttack(d.Attack);
                Brain.Started(this, d);
                return;
            }
            var ids = Phase.Attacks;
            if (ids.Length == 0) return;
            ushort id = ids[_rng.Next(ids.Length)];
            if (ids.Length > 1 && id == Boss.LastAttack) id = ids[(Array.IndexOf(ids, id) + 1) % ids.Length];
            StartAttack(id);
        }

        /// Also used by tests and the debug flag to run a specific attack.
        public void StartAttack(ushort id)
        {
            var def = C.Attack(id);
            if (def == null) return;
            Boss.LastAttack = id;

            int primary = ChooseTarget();
            int secondary = NextAlive(primary);
            uint telegraph = Ticks.From(Math.Max(def.Telegraph, BossRules.MinTelegraph));
            uint active = Ticks.From(def.Active);
            uint recovery = Ticks.From(def.Recovery * Phase.RecoveryScale);
            var run = new AttackRun
            {
                Def = def, Stage = AttackStage.Telegraph, TelegraphStart = Tick,
                ActiveStart = Tick + telegraph, Primary = primary, Secondary = secondary,
                LockA = Players[primary].Pos, LockB = Players[secondary].Pos, Fired = new int[def.Emitters.Length],
            };
            run.RecoveryStart = run.ActiveStart + active;
            run.End = run.RecoveryStart + recovery;
            Boss.Current = run;
            EmitAttack(run);
        }

        /// F1, F2: where the boss stands (T103): the clients draw the attack's marks from there; it stands still until the attack ends.
        void EmitAttack(AttackRun run) => Emit(new SimEvent
        {
            Type = EvType.BossAttack, Def = run.Def.Id, Code = (byte)run.Stage, A = run.Primary, B = run.Secondary,
            P = run.LockA, V = run.LockB, T1 = run.ActiveStart, T2 = run.RecoveryStart, Id = run.End, F1 = Boss.Pos.X, F2 = Boss.Pos.Y,
        });

        /// The first living player after `slot` in slot order, or `slot` itself when nobody else is alive.
        int NextAlive(int slot)
        {
            for (int k = 1; k < Players.Length; k++)
            {
                int i = (slot + k) % Players.Length;
                if (Players[i].Alive) return i;
            }
            return slot;
        }

        /// Highest recent damage dealer, but never the same player more than MaxSameTargetStreak times in a row.
        /// Equal threat is broken by the seeded RNG (the only RNG draw here, so 2-player v1 seeds replay unchanged).
        int ChooseTarget()
        {
            var threat = new float[Players.Length];
            for (int i = 0; i < Players.Length; i++) foreach (var (_, amount) in Players[i].RecentDamage) threat[i] += amount;
            var top = new List<int>();
            for (int i = 0; i < Players.Length; i++)
            {
                if (!Players[i].Alive) continue;
                if (top.Count > 0 && threat[i] > threat[top[0]]) top.Clear();
                if (top.Count == 0 || threat[i] == threat[top[0]]) top.Add(i);
            }
            int pick = top.Count == 0 ? 0 : top.Count == 1 ? top[0] : top[_rng.Next(top.Count)];
            if (pick == Boss.LastTarget && Boss.Streak >= BossRules.MaxSameTargetStreak)
            {
                int other = -1;   // next-highest threat among the others; lowest slot wins ties (no RNG draw)
                for (int i = 0; i < Players.Length; i++)
                    if (i != pick && Players[i].Alive && (other < 0 || threat[i] > threat[other])) other = i;
                if (other >= 0) pick = other;
            }
            Boss.Streak = pick == Boss.LastTarget ? Boss.Streak + 1 : 1;
            Boss.LastTarget = pick;
            return pick;
        }

        void FireEmitters(AttackRun run)
        {
            for (int e = 0; e < run.Def.Emitters.Length; e++)
            {
                var em = run.Def.Emitters[e];
                while (run.Fired[e] < Math.Max(1, em.Repeats) &&
                       Tick >= run.ActiveStart + Ticks.From(em.Delay + run.Fired[e] * em.Interval))
                {
                    Fire(run, em, run.Fired[e]);
                    run.Fired[e]++;
                }
            }
        }

        void Fire(AttackRun run, EmitterDef em, int repeat)
        {
            Vector2 aimPoint = em.Aim == AimMode.Secondary ? run.LockB : run.LockA;
            float baseAngle = em.Aim == AimMode.Fixed ? 0f : Geo.Angle(Geo.SafeNormalize(aimPoint - Boss.Pos, new Vector2(0, -1)));
            baseAngle += (em.StartAngleDeg + em.AngleStepDeg * repeat) * Geo.Deg2Rad;
            ushort def = run.Def.Id;

            switch (em.Pattern)
            {
                case PatternKind.Fan:
                    for (int i = 0; i < em.Count; i++)
                    {
                        float offset = em.Count <= 1 ? 0f : (i / (float)(em.Count - 1) - 0.5f) * em.SpreadDeg * Geo.Deg2Rad;
                        FireBossProjectile(em, def, baseAngle + offset);
                    }
                    break;
                case PatternKind.Ring:
                    for (int i = 0; i < em.Count; i++) FireBossProjectile(em, def, baseAngle + i * (float)(Math.PI * 2 / em.Count));
                    break;
                case PatternKind.Beam:
                    var b = new Beam
                    {
                        Id = NextId(), Team = Team.Boss, Owner = Actor.Boss, Def = def, Element = Phase.Element, Origin = Boss.Pos,
                        Angle = baseAngle, Length = em.Length, Power = em.Power, Width = em.Width, TurnRateDeg = em.TurnRateDeg,
                        RotateDegPerSec = em.RotateDegPerSec, StatusId = em.StatusId, StartOffset = BossRules.BodyRadius,
                        Tracking = em.TurnRateDeg > 0f, TrackTarget = em.Aim == AimMode.Secondary ? run.Secondary : run.Primary,
                        EndTick = Math.Min(run.RecoveryStart, Tick + Ticks.From(em.Duration)),
                    };
                    Beams.Add(b);
                    Emit(new SimEvent { Type = EvType.BeamStart, A = Actor.Boss, Id = b.Id, Def = def, P = b.Origin, F1 = b.Angle, T1 = b.EndTick });
                    break;
                case PatternKind.Circles:
                    foreach (var at in run.Primary == run.Secondary ? new[] { run.LockA } : new[] { run.LockA, run.LockB })
                    {
                        var z = new AreaZone
                        {
                            Id = NextId(), Team = Team.Boss, Owner = Actor.Boss, Def = def, Element = Phase.Element, Center = at,
                            Radius = em.Radius, Damage = em.Damage, StatusId = em.StatusId, StartTick = Tick, NextPulse = Tick,
                            EndTick = Tick + Ticks.From(Math.Max(0.3f, em.Duration)), PulseTicks = em.Pulse > 0f ? Ticks.From(em.Pulse) : 100000, Push = em.Push,
                        };
                        Areas.Add(z);
                        Emit(new SimEvent { Type = EvType.AreaSpawn, A = Actor.Boss, Id = z.Id, Def = def, P = z.Center, F1 = z.Radius, T1 = z.StartTick, T2 = z.EndTick });
                    }
                    break;
                case PatternKind.ExpandingRing:
                    var r = new Ring { Id = NextId(), Center = Boss.Pos, Radius = BossRules.BodyRadius, Speed = em.Speed, Width = em.Width, Damage = em.Damage, Def = def };
                    Rings.Add(r);
                    Emit(new SimEvent { Type = EvType.RingSpawn, Id = r.Id, Def = def, P = r.Center, F1 = r.Speed, F2 = r.Width });
                    break;
                case PatternKind.Shove:
                    foreach (var pl in Players)
                    {
                        if (!IsTargetable(pl)) continue;   // a dash dodges the shove too
                        Vector2 away = pl.Pos - Boss.Pos;
                        var (inner, outer) = ShoveBand(em, Boss.Radius);
                        float d = away.Length();
                        if (d < inner || d > outer) continue;
                        DamagePlayer(pl, em.Damage, Phase.Element, Actor.Boss, def);
                        if (em.Push != 0f) Displace(pl.Slot, em.Push > 0f ? away : -away, Math.Abs(em.Push), em.Duration);
                    }
                    break;
                case PatternKind.Mirror:
                    _mirrorEnd = Tick + Ticks.From(em.Duration);
                    break;
                case PatternKind.Burrow:
                    _burrowEnd = Tick + Ticks.From(em.Duration);
                    break;
                case PatternKind.Wall:
                {
                    var (a, bEnd) = GlacierWall(em, Boss.Pos, aimPoint);
                    var w = new Wall { Id = NextId(), Team = Team.Boss, Owner = Actor.Boss, A = a, B = bEnd, Durability = em.Power, EndTick = Tick + Ticks.From(em.Duration) };
                    Walls.Add(w);
                    Emit(new SimEvent { Type = EvType.WallSpawn, A = Actor.Boss, Id = w.Id, Def = def, P = w.A, V = w.B, F1 = w.Durability, T1 = w.EndTick });
                    break;
                }
                case PatternKind.Prism:
                    _prismEnd = Tick + Ticks.From(em.Duration); _prism = em; _prismDef = def;
                    break;
                case PatternKind.Tornado:
                    for (int i = 0; i < em.Count; i++)
                    {
                        float off = em.Count <= 1 ? 0f : (i / (float)(em.Count - 1) - 0.5f) * em.SpreadDeg * Geo.Deg2Rad;
                        Vector2 dir = Geo.Dir(baseAngle + off);
                        var tw = new AreaZone
                        {
                            Id = NextId(), Team = Team.Boss, Owner = Actor.Boss, Def = def, Element = Phase.Element,
                            Center = Boss.Pos + dir * (BossRules.BodyRadius + em.Radius), Vel = dir * em.Speed, Radius = em.Radius, Damage = em.Damage,
                            StatusId = em.StatusId, StartTick = Tick, NextPulse = Tick, EndTick = Tick + Ticks.From(em.Duration), PulseTicks = Ticks.From(TornadoPulse),
                        };
                        Areas.Add(tw);
                        Emit(new SimEvent { Type = EvType.AreaSpawn, A = Actor.Boss, Id = tw.Id, Def = def, P = tw.Center, V = tw.Vel, F1 = tw.Radius, T1 = tw.StartTick, T2 = tw.EndTick });
                    }
                    break;
                case PatternKind.Spikes:
                case PatternKind.Lightning:
                    foreach (var at in em.Pattern == PatternKind.Spikes ? SpikePoints(em, Boss.Pos, BossRules.BodyRadius, aimPoint, repeat)
                                                                        : LightningPoints(em, run.LockA, run.LockB, run.Primary != run.Secondary))
                    {
                        var z = new AreaZone
                        {
                            Id = NextId(), Team = Team.Boss, Owner = Actor.Boss, Def = def, Element = Phase.Element, Center = at,
                            Radius = em.Radius, Damage = em.Damage, StatusId = em.StatusId, StartTick = Tick, NextPulse = Tick,
                            EndTick = Tick + Ticks.From(0.3f), PulseTicks = 100000,
                        };
                        Areas.Add(z);
                        Emit(new SimEvent { Type = EvType.AreaSpawn, A = Actor.Boss, Id = z.Id, Def = def, P = z.Center, F1 = z.Radius, T1 = z.StartTick, T2 = z.EndTick });
                    }
                    break;
                case PatternKind.Gust:
                {
                    Vector2 aim = Geo.Dir(baseAngle);
                    float cos = MathF.Cos(em.SpreadDeg * 0.5f * Geo.Deg2Rad);
                    foreach (var pl in Players)
                    {
                        if (!IsTargetable(pl)) continue;
                        Vector2 away = pl.Pos - Boss.Pos;
                        float d = away.Length();
                        if (d < 1e-4f || d - Boss.Radius > em.Radius || Vector2.Dot(away / d, aim) < cos) continue;
                        DamagePlayer(pl, em.Damage, Phase.Element, Actor.Boss, def);
                        if (em.Push != 0f) Displace(pl.Slot, em.Push > 0f ? away : -away, Math.Abs(em.Push), em.Duration);
                    }
                    break;
                }
                case PatternKind.Summon:
                {
                    int alive = 0;
                    foreach (var e in Enemies) if (e.Summoned) alive++;
                    var points = SummonPoints(em, C.Arena);
                    for (int i = 0; i < points.Length && alive < BossRules.SummonCap; i++)
                    {
                        var npc = C.Enemy(em.EnemyIds[i % em.EnemyIds.Length]);
                        if (npc == null) continue;
                        SpawnEnemy(npc, points[i]).Summoned = true;
                        alive++;
                    }
                    break;
                }
            }
        }

        /// Centre distances a Shove reaches: players MinRange..Radius from the boss's surface (outer is +inf when
        /// Radius is 0). The client draws its ground marks from this, so the mark edge is the rule.
        public static (float inner, float outer) ShoveBand(EmitterDef em, float bodyRadius) =>
            (bodyRadius + em.MinRange, em.Radius > 0f ? bodyRadius + em.Radius : float.PositiveInfinity);

        /// A Wall emitter's segment: Length long, across the line from the boss, MinRange beyond the aim point (behind the
        /// target). Clients draw its telegraph from this.
        public static (Vector2 a, Vector2 b) GlacierWall(EmitterDef em, Vector2 bossPos, Vector2 aim)
        {
            Vector2 dir = Geo.SafeNormalize(aim - bossPos, new Vector2(0, -1));
            Vector2 c = aim + dir * em.MinRange, half = new Vector2(dir.Y, -dir.X) * (em.Length * 0.5f);
            return (c - half, c + half);
        }

        /// Under the sand (a Burrow emitter): nothing hurts the boss until it comes up.
        public bool Burrowed => Tick < _burrowEnd;
        uint _burrowEnd;

        /// An attack that goes under the sand (a Burrow emitter: the Sun Sphinx's burrow).
        public static bool Burrows(BossAttackDef d)
        {
            foreach (var em in d.Emitters) if (em.Pattern == PatternKind.Burrow) return true;
            return false;
        }

        public const float SummonInset = 1.5f;   // summons appear this far inside the arena rim

        /// Where a Lightning emitter strikes: each target's locked spot, and Count-1 marks MinRange around it from StartAngleDeg.
        /// Fixed by the locks, so clients draw the same marks from the attack event alone.
        public static Vector2[] LightningPoints(EmitterDef em, Vector2 lockA, Vector2 lockB, bool twoTargets)
        {
            var points = new List<Vector2>();
            LightningPoints(em, lockA, lockB, twoTargets, points);
            return points.ToArray();
        }

        /// The same into `points` (cleared first) with no allocation: the AI reads the marks every tick (T21).
        public static void LightningPoints(EmitterDef em, Vector2 lockA, Vector2 lockB, bool twoTargets, List<Vector2> points)
        {
            points.Clear();
            for (int t = 0; t < (twoTargets ? 2 : 1); t++)
            {
                var at = t == 0 ? lockA : lockB;
                points.Add(at);
                int ring = Math.Max(0, em.Count - 1);
                for (int k = 0; k < ring; k++) points.Add(at + Geo.Dir((em.StartAngleDeg + k * 360f / ring) * Geo.Deg2Rad) * em.MinRange);
            }
        }

        /// Where root spikes erupt: Count circles 1.6 radii apart, in a line from the boss's edge toward `aim` (turned by
        /// StartAngleDeg + AngleStepDeg per repeat). Fixed by the lock, so clients draw the same line from the attack event.
        public static Vector2[] SpikePoints(EmitterDef em, Vector2 bossPos, float bodyRadius, Vector2 aim, int repeat = 0)
        {
            var points = new List<Vector2>();
            SpikePoints(em, bossPos, bodyRadius, aim, repeat, points);
            return points.ToArray();
        }

        /// The same into `points` (cleared first) with no allocation (T21).
        public static void SpikePoints(EmitterDef em, Vector2 bossPos, float bodyRadius, Vector2 aim, int repeat, List<Vector2> points)
        {
            points.Clear();
            float a = Geo.Angle(Geo.SafeNormalize(aim - bossPos, new Vector2(0, -1))) + (em.StartAngleDeg + em.AngleStepDeg * repeat) * Geo.Deg2Rad;
            var dir = Geo.Dir(a);
            for (int i = 0; i < em.Count; i++) points.Add(bossPos + dir * (bodyRadius + em.Radius * (0.8f + 1.6f * i)));
        }

        /// Once a second: each living minion with HealBoss mends the boss (Heal event per minion, B = the minion).
        void HealFromMinions()
        {
            foreach (var e in Enemies)
            {
                float heal = e.Def?.HealBoss ?? 0f;
                if (heal <= 0f || e.Hp <= 0 || Boss.Hp <= 0 || Boss.Hp >= Boss.MaxHp) continue;
                int before = Boss.Hp;
                Boss.Hp = Math.Min(Boss.MaxHp, Boss.Hp + (int)MathF.Round(heal));
                Emit(new SimEvent { Type = EvType.Heal, A = Actor.Boss, B = Actor.Enemy(e.Id), Def = e.Def.Id, F1 = Boss.Hp - before, F2 = Boss.Hp, P = Boss.Pos });
            }
        }

        /// Where a Summon emitter brings its NPCs: Count points evenly round the arena rim, starting at StartAngleDeg.
        /// Fixed (not aimed), so clients draw the same marks from the attack data alone.
        public static Vector2[] SummonPoints(EmitterDef em, ArenaDef arena)
        {
            var points = new Vector2[Math.Max(0, em.Count)];
            for (int i = 0; i < points.Length; i++)
            {
                float a = (em.StartAngleDeg + i * 360f / points.Length) * Geo.Deg2Rad;
                points[i] = new Vector2(MathF.Sin(a), MathF.Cos(a)) * (arena.Radius - SummonInset);
            }
            return points;
        }

        /// The boss's summons leave (phase change, boss death): removed with a Death event, Code 1 = no loot.
        void DespawnSummoned()
        {
            for (int i = Enemies.Count - 1; i >= 0; i--)
            {
                var e = Enemies[i];
                if (!e.Summoned) continue;
                Enemies.RemoveAt(i);
                Emit(new SimEvent { Type = EvType.Death, A = Actor.Enemy(e.Id), P = e.Pos, Code = 1 });
            }
        }

        // Counter windows (SPEC-v2 §4.3). Tick < end means up; a phase transition drops both.
        uint _mirrorEnd, _prismEnd;
        EmitterDef _prism; ushort _prismDef;

        /// A player projectile meets the mirror: it turns around as a boss projectile under a new id
        /// (clients see the old one end and a new one start). Changed in place: MoveProjectiles is iterating the list.
        void Reflect(Projectile pr)
        {
            EndProjectile(pr, EndReason.Hit, Actor.Boss);
            pr.Dead = false; pr.Id = NextId(); pr.Team = Team.Boss; pr.Owner = Actor.Boss;
            pr.Vel = -pr.Vel; pr.RangeLeft = C.Arena.Radius * 2.5f;
            Emit(new SimEvent { Type = EvType.ProjSpawn, A = Actor.Boss, Id = pr.Id, Def = pr.Def, P = pr.Pos, V = pr.Vel, F1 = pr.Radius, F2 = pr.Energy, Code = (byte)Team.Boss });
        }

        /// A player beam hit the prism: answer its caster with one thin tracking beam until the prism ends.
        void PrismAnswer(int owner)
        {
            foreach (var x in Beams) if (x.NoClash && x.TrackTarget == owner) return;
            var em = _prism;
            var b = new Beam
            {
                Id = NextId(), Team = Team.Boss, Owner = Actor.Boss, Def = _prismDef, Element = Phase.Element, Origin = Boss.Pos,
                Angle = Geo.Angle(Geo.SafeNormalize(Players[owner].Pos - Boss.Pos, new Vector2(0, -1))), Length = em.Length, Power = em.Power,
                Width = em.Width, TurnRateDeg = em.TurnRateDeg, StartOffset = Boss.Radius, Tracking = true, TrackTarget = owner,
                EndTick = _prismEnd, NoClash = true,
            };
            b.Start = b.Origin + b.Dir * b.StartOffset; b.End = b.Start + b.Dir * b.Length;   // spawned after this tick's truncation pass
            Beams.Add(b);
            Emit(new SimEvent { Type = EvType.BeamStart, A = Actor.Boss, Id = b.Id, Def = b.Def, P = b.Origin, F1 = b.Angle, T1 = b.EndTick });
        }

        void FireBossProjectile(EmitterDef em, ushort def, float angle)
        {
            Vector2 dir = Geo.Dir(angle);
            SpawnProjectile(Team.Boss, Actor.Boss, def, Phase.Element, Boss.Pos + dir * (BossRules.BodyRadius + em.Radius), dir,
                em.Speed, em.Radius, em.Energy, em.Damage, 1f, C.Arena.Radius * 2.5f, em.StatusId);
        }

        void BeginPhaseTransition()
        {
            Boss.Transitioning = true;
            Boss.TransitionEnd = Tick + Ticks.From(BossRules.TransitionTime);
            Boss.Current = null;
            Boss.Statuses.Clear();
            _mirrorEnd = _prismEnd = _burrowEnd = 0;
            DespawnSummoned();
            // Cancel every boss-owned spell (plan 3.9).
            foreach (var pr in Projectiles) if (pr.Team == Team.Boss && !pr.Dead) EndProjectile(pr, EndReason.Cancelled);
            foreach (var b in Beams.ToArray()) if (b.Team == Team.Boss) EndBeam(b);
            foreach (var z in Areas.ToArray()) if (z.Team == Team.Boss) { Areas.Remove(z); Emit(new SimEvent { Type = EvType.AreaEnd, Id = z.Id }); }
            foreach (var r in Rings) r.Dead = true;
            foreach (var w in Walls) if (w.Team == Team.Boss && !w.Dead) { w.Dead = true; Emit(new SimEvent { Type = EvType.WallEnd, Id = w.Id }); }
            Emit(new SimEvent { Type = EvType.Phase, Code = 1, A = Actor.Boss, T1 = Boss.TransitionEnd });
        }
    }
}
