using System.Collections.Generic;
using System.Numerics;

namespace EG.Core
{
    public enum EvType : byte
    {
        Cast, Dash, ProjSpawn, ProjEnd, ProjEnergy, Clash, BeamStart, BeamEnd, AreaSpawn, AreaEnd,
        RingSpawn, WallSpawn, WallEnd, Damage, Heal, Status, Death, BossAttack, Phase, Result, Reject,
        EnemySpawn,   // A = Actor.Enemy(id), P = position, F1 = body radius, F2 = max HP, Def = EnemyDef id (0: scripted dummy)
                      // Death of an enemy: Code 0 = killed (Def = EnemyDef id, F1 = gold, F2 = XP paid to each living player),
                      //                   1 = sent away (a boss's summons; no loot)
        LevelUp,      // A = slot, Code = new level, F1 = new max HP
        Revive,       // A = slot, P = position, F1 = HP it came back with; Code 0 the Phoenix Rune, 1 a teammate
        NpcWindup,    // A = Actor.Enemy(id), Def = EnemyDef id, P = its position, V = aim direction, T1 = tick the attack lands
        PropBroken,   // Id = prop id, Def = PropDef id, P = position, F1 = gold paid to each living player, Code 1 = a health potion too
        ChestOpened,  // Id = chest key, Def = ChestDef id, A = slot that opened it, P = position, F1 = gold to each living player,
                      // Code bit 0 = a health potion, bit 1 = the item
        Checkpoint,   // P = where a wiped party comes back (a checkpoint zone or the Market Altar)
        ArenaSealed,  // every living player is in the arena: the rune wall closes and the boss wakes. P = the gate
        Wind,         // the arena wind turned or changed strength: V = direction, F1 = m/s (0: still)
    }

    public enum EndReason : byte { Hit = 0, Clash = 1, Range = 2, Blocked = 3, Wall = 4, Cancelled = 5 }
    public enum AttackStage : byte { Telegraph = 0, Active = 1, Recovery = 2 }
    public enum Outcome : byte { None = 0, Victory = 1, Defeat = 2 }

    /// Target/actor encoding used in events: player slots are >= 0, enemy ids map to <= -100 (the boss is enemy 0).
    public static class Actor
    {
        public const int Wall = -2, None = -3, Boss = -100;
        public static int Enemy(int id) => -100 - id;
        public static int EnemyId(int actor) => -100 - actor;
        public static bool IsEnemy(int actor) => actor <= -100;
    }

    /// One authoritative happening. Generic fields keep the wire format a single struct.
    public struct SimEvent
    {
        public EvType Type; public uint Tick;
        public int A, B;          // actors (slot, Actor.Enemy(id), ...)
        public uint Id, Id2;      // entity ids
        public ushort Def;        // spell / attack / status id
        public Vector2 P, V;      // position, velocity/direction/second point
        public float F1, F2;      // amount, radius, energy, hp after ...
        public uint T1, T2;       // tick windows
        public byte Code;         // EndReason, AttackStage, Reject, Outcome ...
    }

    public sealed class PlayerState
    {
        public int Slot; public Element Element; public ElementDef Role; public WeaponDef Weapon; public readonly ushort[] Spells = new ushort[4];   // 0/1 mouse, 2/3 the E/R spell slots
        public Vector2 Pos, Facing = new(0, 1), Aim;
        public int Hp, MaxHp; public float Mana, DamageAcc, HealAcc;
        public bool Alive = true;
        public readonly uint[] CooldownEnd = new uint[4];
        public uint DashCooldownEnd, DashEnd, InvulnerableEnd; public Vector2 DashDir;
        public Vector2 DisplaceVel; public uint DisplaceStart, DisplaceEnd;   // moves on ticks (start, end]; end 0 = none
        public Vector2 Vel;                       // walking velocity (on frozen ground it only turns toward the input so fast)
        public ushort ComboSpell; public int ComboStep; public uint ComboExpire;
        public readonly ushort[] Loadout = new ushort[3]; public int ActiveSlot; public uint SwitchEnd; public int LastRejectedSlot = -1;
        public readonly Dictionary<ushort, uint> SpellCooldowns = new();   // per spell id, so a stowed weapon keeps cooling down
        public ushort ChannelSpell; public uint ChannelStart; public uint ChannelBeam;
        public ushort ChargeSpell; public uint ChargeStart; public int ChargeIndex;   // charged projectile being held
        public readonly StatusSet Statuses = new();
        public InputIntent Input; public bool HasInput; public uint InputTick;
        public bool Held;                         // this tick's intent has not come (T76): no step, a dash waits
        public byte LastCastPresses, LastDashPresses; public ushort LastRejectedHeld;
        public float DamageDealt, HealingDone;
        public uint ReviveTick;                   // a Phoenix Rune brings this player back at this tick (0 = none)
        public uint RescueStart, HurtTick;        // fallen: since when a teammate stands by (0 = none); last tick this player lost HP
        public CharacterState Character;          // level, XP, gold, stats: lives outside the sim (plan §3.3)
        public DerivedStats Stats = new();        // what the character's level and stats do in this sim
        public readonly Queue<(uint tick, float amount)> RecentDamage = new();
        public bool IsDashing(uint tick) => tick < DashEnd;
        public bool IsInvulnerable(uint tick) => tick < InvulnerableEnd;
        public bool IsDisplaced(uint tick) => tick < DisplaceEnd;   // more pushed steps to come
    }

    /// A hostile body with its own health and statuses. The boss is enemy 0.
    public sealed class Enemy
    {
        public int Id; public Vector2 Pos; public float Radius; public float[] Resist = Resistances.Neutral();
        public int Hp, MaxHp; public float DamageAcc;
        public Vector2 DisplaceVel; public uint DisplaceStart, DisplaceEnd;
        public EnemyDef Def;      // what it is (loot, damage, events); null for the boss and for scripted dummies
        public IEnemyBrain Npc;   // what it does; null for the boss and for scripted dummies
        public bool Summoned;  // called by the boss: gives no gold, leaves on a phase change or the boss's death
        public int Group = -1;   // its encounter (MapDef.Zones index), -1 for none: the group wakes together (SPEC-v4 §3.1)
        public NpcStrike Strike;  // what its last windup announced (SPEC-v4 §5.1): its swing or charge lands there and nowhere else
        // note: boss-only state below stays on Enemy (unused by others) until BossBrain (T16) owns it
        public int Phase = 1; public bool Transitioning; public uint TransitionEnd;
        public readonly StatusSet Statuses = new();
        public AttackRun Current; public uint NextAttackTick;
        public int LastTarget = -1, Streak; public ushort LastAttack;
        public int WalkTarget = -1;   // the slot the boss's last step went toward (SPEC-v4 §7.1); -1: none
    }

    /// What a melee NPC's swing or a charger's charge covers (SPEC-v4 §5.1, CombatSim.NpcStrikeShape): the strip its body
    /// sweeps from From along Dir (Length long, HalfWidth to each side), then the arc round its end To (Reach, HalfAngle to
    /// each side of Dir). A body that overlaps it is hit; one clear of it is not. The default strike covers nothing.
    public readonly struct NpcStrike
    {
        public readonly Vector2 From, Dir;
        public readonly float Length, HalfWidth, Reach, HalfAngle;
        readonly float _cos, _sin;

        public NpcStrike(Vector2 from, Vector2 dir, float length, float halfWidth, float reach, float halfAngle)
        {
            From = from; Dir = dir; Length = length; HalfWidth = halfWidth; Reach = reach; HalfAngle = halfAngle;
            _cos = System.MathF.Cos(halfAngle); _sin = System.MathF.Sin(halfAngle);
        }

        public Vector2 To => From + Dir * Length;

        /// A circle round `p` of radius `r` overlaps it.
        public bool Hits(Vector2 p, float r) => Depth(p) >= -r;

        /// How deep `p` is inside (metres to the nearer edge of the part it is in), or minus its distance outside.
        public float Depth(Vector2 p) => System.MathF.Max(StripDepth(p), ArcDepth(p));

        float StripDepth(Vector2 p)
        {
            if (Length <= 0f) return float.NegativeInfinity;
            Vector2 v = p - From;
            float along = Vector2.Dot(v, Dir), side = System.MathF.Abs(Dir.X * v.Y - Dir.Y * v.X);
            if (along >= 0f && along <= Length && side <= HalfWidth) return System.MathF.Min(System.MathF.Min(along, Length - along), HalfWidth - side);
            float du = System.MathF.Max(0f, System.MathF.Max(-along, along - Length)), dw = System.MathF.Max(0f, side - HalfWidth);
            return -System.MathF.Sqrt(du * du + dw * dw);
        }

        float ArcDepth(Vector2 p)
        {
            if (Reach <= 0f) return float.NegativeInfinity;
            Vector2 v = p - To;
            float d = v.Length();
            if (d < 1e-6f) return 0f;
            float along = Vector2.Dot(v, Dir), cross = Dir.X * v.Y - Dir.Y * v.X, side = System.MathF.Abs(cross);
            if (along >= d * _cos) return d <= Reach ? System.MathF.Min(Reach - d, _sin * along - _cos * side) : Reach - d;   // within its angle
            Vector2 edge = (Dir * _cos + new Vector2(-Dir.Y, Dir.X) * (System.MathF.Sign(cross) * _sin)) * Reach;           // beside it: the nearer edge
            return -Geo.DistanceToSegment(To, To + edge, p);
        }
    }

    public sealed class AttackRun
    {
        public BossAttackDef Def; public AttackStage Stage;
        public uint TelegraphStart, ActiveStart, RecoveryStart, End;
        public int Primary, Secondary; public Vector2 LockA, LockB;
        public int[] Fired;   // repeats fired per emitter
    }

    public sealed class Projectile
    {
        public uint Id; public Team Team; public int Owner; public ushort Def; public Element Element;
        public Vector2 Pos, Vel; public float Radius, Energy, InitialEnergy, Damage, K, RangeLeft;
        public ushort StatusId; public bool Dead;
        public float EffectiveDamage => InitialEnergy > 0f ? Damage * Energy / InitialEnergy : Damage;
    }

    public sealed class Beam
    {
        public uint Id; public Team Team; public int Owner; public ushort Def; public Element Element;
        public Vector2 Origin; public float Angle, Length, Power, Width, TurnRateDeg, RotateDegPerSec, StartOffset;
        public ushort StatusId; public uint EndTick; public bool Tracking; public int TrackTarget = -1;
        public bool NoClash;   // prism counter beams: never meet player beams in a clash
        // Resolved each tick
        public Vector2 Start, End; public float Scale = 1f; public uint ClashWith;
        public Vector2 Dir => Geo.Dir(Angle);
    }

    public sealed class AreaZone
    {
        public uint Id; public Team Team; public int Owner; public ushort Def; public Element Element;
        public Vector2 Center; public float Radius, Damage, Heal; public ushort StatusId;
        public uint StartTick, EndTick, PulseTicks, NextPulse;
        public Vector2 Vel;   // a moving area (the Storm Monolith's tornadoes); clients place it at P + V·t
        public float Push;    // a boss area's bite also slides players this far from its centre (negative: toward it)
    }

    public sealed class Ring
    {
        public uint Id; public Vector2 Center; public float Radius, Speed, Width, Damage; public ushort Def;
        public readonly HashSet<int> Hit = new(); public bool Dead;
    }

    /// A standing rock or tree; ids count from 1 in spawn order, so a level's props match their map order (T32).
    public sealed class Prop
    {
        public uint Id; public PropDef Def; public Vector2 Pos; public float Radius, Hp; public bool Dead;
    }

    /// Key: the chest's campaign-wide id, the one saves remember (AC-T1).
    public sealed class Chest
    {
        public int Key; public ChestDef Def; public Vector2 Pos; public bool Opened;
    }

    public sealed class Wall
    {
        public uint Id; public Team Team; public int Owner; public Vector2 A, B; public float HalfThickness = 0.35f, Durability; public uint EndTick; public bool Dead;
    }
}
