using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace EG.Core
{
    public enum Element : byte { None = 0, Fire = 1, Water = 2, Earth = 3, Air = 4, Arcane = 5 }
    public enum Team : byte { Players = 0, Boss = 1 }
    public enum SpellFamily : byte { Projectile = 0, Beam = 1, Area = 2, Ward = 3, Melee = 4 }
    public enum WeaponKind : byte { Book = 0, Sword = 1, Staff = 2 }
    public enum WardKind : byte { Self = 0, Wall = 1, Ally = 2 }   // Ally: nearest ally to the aim point in Range gets it in full, the caster scaled by SelfBuff
    public enum StatusKind : byte { DamageOverTime = 0, MoveSpeedMultiplier = 1, DamageTakenMultiplier = 2, Absorb = 3, DamageDealtMultiplier = 4 }
    public enum PatternKind : byte { Fan = 0, Ring = 1, Beam = 2, Circles = 3, ExpandingRing = 4, Shove = 5, Mirror = 6, Prism = 7, Summon = 8,
                                     Tornado = 9, Lightning = 10, Gust = 11, Spikes = 12, Burrow = 13, Wall = 14 }
    public enum AimMode : byte { Primary = 0, Secondary = 1, Fixed = 2 }
    /// Classic: v1 picker (random over the phase list). LinUcb / Random: BossBrain over own attacks + counters (SPEC-v2 §4).
    public enum BossPolicy : byte { Classic = 0, LinUcb = 1, Random = 2, Bt = 3, Model = 4 }
    public enum Archetype : byte { Melee = 0, Ranged = 1, Charger = 2 }

    // Immutable rule data. Filled from ScriptableObjects (EG.Data) or directly in tests; never written at runtime.

    [Serializable]
    public sealed class StatusDef
    {
        public ushort Id; public string Key;
        public StatusKind Kind;
        public float Magnitude;   // dps, multiplier or absorb amount
        public float Duration;    // seconds
    }

    /// One flat record per spell; the family decides which fields are read (see Validator).
    [Serializable]
    public sealed class SpellDef
    {
        public ushort Id; public string Key;
        public Element Element; public SpellFamily Family;
        public float ManaCost, ManaPerSecond, Cooldown;
        // Projectile
        public float Speed, Radius, Range, Damage, Energy, ClashCoefficient = 1f;
        public float ChargeMin, ChargeMax, ChargeScaleMax = 1f;   // ChargeMax > 0: hold to charge, release fires; damage x1 at ChargeMin .. xChargeScaleMax at ChargeMax
        // Beam (Range = length, Damage unused: power is damage per second)
        public float Power, Width, MaxChannel, TurnRateDeg;
        // Area (Radius, Range = max cast distance, Damage per pulse)
        public float Delay, Duration, PulseInterval, Heal;
        // Ward
        public WardKind WardKind; public float Durability, WallLength, WallOffset;
        // Melee (Range = reach to the target's edge, Damage per hit, Push = knockback on the last combo step)
        public float ArcDeg, ComboWindow, Push; public int ComboSteps = 1;
        public float Lunge, Invulnerable;   // Lunge > 0: dash forward and hit everything within Range of the path instead of the sector
        public ushort StatusId, SecondaryStatusId;
    }

    [Serializable]
    public sealed class ElementDef
    {
        public Element Element; public string Key;
        public ushort PrimarySpell, SecondarySpell;
        // Team role (SPEC-v2 §2)
        public float MaxHp = 100, Speed = 5;
        public float DamageOut = 1, DamageTaken = 1;   // multipliers on damage dealt / received
        public float HealOthers = 1, SelfBuff = 1;     // healing given to allies; strength of own Ally-ward buffs on the caster
        public bool SelfHeal = true;                    // false: the element's own spells never heal the caster (Water)
        public ushort OnHitStatus;                      // applied by element-less weapon spells cast by this element
    }

    /// A weapon picks the two mouse spells (SPEC-v2 §3.1). Weapon spells are element-less: the caster's element
    /// and its OnHitStatus are applied at cast time, so one record serves every element.
    [Serializable]
    public sealed class WeaponDef
    {
        public ushort Id; public string Key; public WeaponKind Kind; public int Tier = 1;
        public ushort LeftSpell, RightSpell;   // 0 = the element's own primary/secondary spell (Book)
        public float TierMultiplier = 1f;      // damage multiplier for everything cast with this weapon
    }

    [Serializable]
    public sealed class EmitterDef
    {
        public PatternKind Pattern; public AimMode Aim;
        public float Delay;              // seconds after Active starts
        public int Count = 1, Repeats = 1;
        public float Interval;           // seconds between repeats
        public float SpreadDeg, AngleStepDeg, StartAngleDeg;
        public float Speed, Radius, Energy, Damage;
        public float Power, Length, Width, TurnRateDeg, RotateDegPerSec, Duration;
        public float Pulse;              // Circles: seconds between bites while it lingers (0: one bite)
        public ushort StatusId;
        // Shove: players MinRange..Radius from the boss's surface (Radius 0 = no limit) take Damage and slide Push m
        // over Duration (+ away, - toward). Mirror: reflects player projectiles for Duration. Prism: cuts player beams at
        // the boss for Duration and answers each caster with a beam (Power, Length, Width, TurnRateDeg).
        public float MinRange, Push;
        // Summon: Count NPCs on the arena edge (CombatSim.SummonPoints), cycling through EnemyIds; at most BossDef.SummonCap alive.
        // Tornado: Count twisters (fanned over SpreadDeg) leave the boss toward the aim at Speed for Duration, hurting Damage every
        // half second within Radius. Lightning: Damage within Radius at each target and at Count-1 marks MinRange around it
        // (CombatSim.LightningPoints). Gust: a Shove limited to a SpreadDeg cone toward the aim, Radius from the boss's surface.
        // Spikes: Count circles of Radius erupt in a line from the boss's edge toward the aim (CombatSim.SpikePoints), Damage once.
        public ushort[] EnemyIds = Array.Empty<ushort>();
    }

    [Serializable]
    public sealed class BossAttackDef
    {
        public ushort Id; public string Key;
        public float Telegraph, Active, Recovery;
        /// s from one use's start before the move (or another of its group) may be picked again (SPEC-v4 boss-cooldown:
        /// a move that heals or shields the boss); 0: none. Every decision method reads it through BossBrain.Mask.
        public float Cooldown;
        /// The moves that share the cooldown (a move and its phase version); empty: the move's own key.
        public string CooldownGroup;
        public EmitterDef[] Emitters = Array.Empty<EmitterDef>();
    }

    [Serializable]
    public sealed class BossPhaseDef
    {
        public ushort[] Attacks = Array.Empty<ushort>();
        public float RecoveryScale = 1f;
        public float[] Resist = Resistances.Neutral();   // index = (int)Element
        public Element Element;                          // what its hits carry and what it is hit as (SPEC-v3 §5.1; None: no affinity)
        public float AtFraction = 1f;                    // entered when HP <= MaxHp * AtFraction (ignored for the first phase)
        public float Wind;                               // arena wind drag in m/s during this phase (0: still air)
        public float Sight;                              // sandstorm: players see this many metres round them (0: clear); clients draw it
        public float LavaSpeed, LavaMin, LavaDamage;     // lava creeps in from the arena rim at LavaSpeed m/s to LavaMin m from the centre; LavaDamage HP/s to anyone in it
        public float Ice;                                // frozen ground: players' velocity turns toward their input at this many m/s² (0: dry); dashes go IceDash× as far
        /// SPEC-v4 §7.1 (boss-move): between its attacks (the idle gap, the battle's opening delay) the boss walks toward the
        /// player most likely to be its next target at MoveSpeed m/s and stops PreferredRange m (centres) from it. 0: it stays
        /// where it stands. At most 60 % of the slowest element's walking speed, so a player can always walk away (ContentValidator).
        /// A burrowing boss (the Sun Sphinx, T112) comes up PreferredRange from its target.
        public float MoveSpeed, PreferredRange;
    }

    [Serializable]
    public sealed class BossDef
    {
        public ushort Id; public string Key;   // 0: the arena test bed's guardian
        public float MaxHp = 1800, BodyRadius = 1.6f;
        public float TransitionTime = 2f;
        public float VulnerableMultiplier = 1.25f, IdleGap = 0.6f, FirstAttackDelay = 2f;
        public float MinTelegraph = 0.6f, ThreatWindow = 5f;
        public int MaxSameTargetStreak = 2;
        public BossPolicy Policy;
        public int SummonCap = 6;   // summoned NPCs alive at once (SPEC-v2 §13.2)
        public float Alpha = 0.6f, W1 = 0.5f, W2 = 0.3f, W3 = 0.2f;   // LinUCB exploration; reward weights (SPEC-v2 §4.4)
        // Bt (T19): the context values that call for a counter: melee share, mean distance to the boss / 12 m, projectile and beam shares
        public float MeleeCue = 0.5f, FarCue = 0.45f, ProjectileCue = 0.5f, BeamCue = 0.5f;
        public float Explore = 0.05f;   // Model (T31): the share of decisions that take a uniform allowed arm instead of the best predicted
        public BossPhaseDef[] Phases = { new(), new() { AtFraction = 0.5f } };
        // Arena wind (a boss's signature, SPEC-v2 §6.2): every WindPeriod s it turns by WindTurnDeg, from WindStartDeg (0 = +Z).
        public float WindPeriod, WindTurnDeg = 90f, WindStartDeg;
    }

    /// An NPC enemy (SPEC-v2 §5.1). Distances are metres between centres unless noted; times in seconds.
    [Serializable]
    public sealed class EnemyDef
    {
        public ushort Id; public string Key; public Archetype Archetype;
        public Element Element;                                       // what its hits carry and what it is hit as (SPEC-v3 §5.1; None: no affinity)
        public int MaxHp = 60; public float Radius = 0.5f, Speed = 3.5f, Damage = 10f;
        public float Aggro = 10f, Leash = 15f;                       // notices players within Aggro; walks home past Leash from its spawn
        public float Windup = 0.6f, Recovery = 0.8f;
        public float Reach = 1f, ArcDeg = 120f, Lunge = 1.5f;         // Melee: reach from its surface to the player's; the step it lunges as it swings (SPEC-v4 §5.1)
        public float KeepMin = 6f, KeepMax = 9f, ProjectileSpeed = 9f, ProjectileRadius = 0.3f;   // Ranged
        public float ChargeSpeed = 12f, ChargeDistance = 7f, Stun = 1.5f;                       // Charger
        public int Gold = 5, Xp = 10;                                 // loot (T20)
        public float HealBoss;                                        // a boss's minion: HP a second it gives the boss while it lives (T38)
        public ushort Drop; public float DropChance;                  // an elite (T47): this weapon to each living player, on the seeded roll
    }

    /// SPEC-v4 §5.2 (T99): an attack that marks ground and strikes when its telegraph ends takes the longer the more ground
    /// it marks: t₀ · Growth^log₂(A / A₀), clamped to [Min, Max] (twice the ground, 1.2 times the time). A is what one target
    /// sees marked. Content data: ContentRegistry.Build writes the times into the attacks in scope (Area > 0); the rest keep
    /// their own.
    [Serializable]
    public sealed class TelegraphRules
    {
        public float NpcBase = 0.45f, BossBase = 0.7f;   // t₀ (s)
        public float BaseArea = 4.2f;                    // A₀ (m²): a Brute's lunging swing
        public float Min = 0.35f, Max = 2f, Growth = 1.2f;

        public float Time(float t0, float area) => Math.Min(Max, Math.Max(Min, t0 * (float)Math.Pow(Growth, Math.Log(area / BaseArea, 2))));

        /// What an NPC's windup and a boss attack's telegraph take: the rule's time in scope, their own out of it.
        public float Windup(EnemyDef d) { float a = Area(d); return a > 0f ? Time(NpcBase, a) : d.Windup; }
        public float Telegraph(BossAttackDef d, float bodyRadius) { float a = Area(d, bodyRadius); return a > 0f ? Time(BossBase, a) : d.Telegraph; }

        /// A swing's lunge and arc, a charge's path: the strike CombatSim.NpcStrikeShape gives. 0 (out of scope): a ranged or
        /// harmless NPC.
        public static float Area(EnemyDef d)
        {
            if (d.Damage <= 0f || d.Archetype == Archetype.Ranged) return 0f;
            var s = CombatSim.NpcStrikeShape(d, Vector2.Zero, Vector2.UnitX);
            return s.Length * 2f * s.HalfWidth + s.HalfAngle * s.Reach * s.Reach;
        }

        /// A boss attack whose every emitter marks ground: a circle round each target, Count circles of a target's meteor or
        /// lightning cluster and of the whole spike line, a gust's whole cone from the boss's centre. 0 (out of scope): any
        /// other (a projectile, beam, ring, twister, wall, summon, burrow, shove, mirror or prism).
        public static float Area(BossAttackDef a, float bodyRadius)
        {
            float sum = 0f;
            foreach (var em in a.Emitters)
            {
                float circle = MathF.PI * em.Radius * em.Radius, cone = bodyRadius + em.Radius;
                switch (em.Pattern)
                {
                    case PatternKind.Circles: sum += circle; break;
                    case PatternKind.Spikes: case PatternKind.Lightning: sum += em.Count * circle; break;
                    case PatternKind.Gust: sum += em.SpreadDeg / 360f * MathF.PI * cone * cone; break;
                    default: return 0f;
                }
            }
            return sum;
        }
    }

    /// A breakable rock or tree (SPEC-v2 §13.3): blocks like a pillar until players break it. Loot rolls on the seeded RNG.
    [Serializable]
    public sealed class PropDef
    {
        public ushort Id; public string Key;
        public float Radius = 0.8f; public int MaxHp = 40;
        public float GoldChance; public int Gold;   // gold to each living player (times their Luck bonus)
        public float PotionChance;                  // a health potion to each living player with room for it
    }

    /// A treasure chest's loot table (SPEC-v2 §13.4). Every living player gets all of it.
    [Serializable]
    public sealed class ChestDef
    {
        public ushort Id; public string Key;
        public int Gold;                               // times each player's Luck bonus
        public float PotionChance;                     // a health potion to each player with room for it
        public float ItemChance; public ushort Item;   // a weapon, spell, spell set or item (the biome's own stock, rarely)
    }

    [Serializable]
    public sealed class PlayerStatsDef
    {
        public int MaxPlayers = 2;
        public float MaxMana = 100, ManaRegen = 10, Radius = 0.45f;   // health and speed are per element
        public float DashDistance = 4, DashDuration = 0.2f, DashInvulnerable = 0.25f, DashCooldown = 3;
        public ushort[] StartLoadout = { 0, 0, 0 };   // weapon ids in the three slots (0 = empty); slot 0 is held at the start
        public float WeaponSwitchTime = 0.15f;
        public float ReviveDelay = 1f, ReviveHp = 0.3f, ReviveInvulnerable = 2f;   // Phoenix Rune (SPEC-v2 §5.4)
        public float RescueRange = 1.5f, RescueTime = 3f;   // a teammate's revive: stand this close this long (SPEC-v2 §5.4, Should)
        public float[] Resist = Resistances.Neutral();
    }

    public readonly struct Pillar
    {
        public readonly Vector2 Center; public readonly float Radius;
        public Pillar(Vector2 center, float radius) { Center = center; Radius = radius; }
    }

    public sealed class ArenaDef
    {
        public float Radius = 11f;
        public Pillar[] Pillars = Array.Empty<Pillar>();
        public Vector2[] Spawns = { new(-3f, -6f), new(3f, -6f) };
        public Vector2 BossPosition = new(0f, 2f);
        public Vector2 Altar = new(0f, -9f);   // the arena test bed's Market Altar (the campaign takes it from MapDef)
        public ushort Shop;                    // which shop that altar is
    }

    public static class Resistances
    {
        public static float[] Neutral() => new[] { 1f, 1f, 1f, 1f, 1f, 1f };
        public static float Of(float[] table, Element e) => table != null && (int)e < table.Length ? table[(int)e] : 1f;
    }

    /// Attacker element × defender element (SPEC-v3 §5.1): a flat Size × Size table, row = attacker, index = (int)Element.
    /// A pair outside it, or a table of the wrong length, is 1: no matrix, no change.
    [Serializable]
    public sealed class AffinityDef
    {
        public int Size; public float[] Table = Array.Empty<float>();
        public float Of(Element attacker, Element defender) =>
            (int)attacker < Size && (int)defender < Size && Table.Length == Size * Size ? Table[(int)attacker * Size + (int)defender] : 1f;
    }

    /// All rule data for one match plus a deterministic hash used as the client/server compatibility check.
    public sealed class Content
    {
        public PlayerStatsDef Player = new();
        public BossDef Boss = new();
        public ArenaDef Arena = new();
        public ProgressionDef Progression = new();
        public AffinityDef Affinity = new();
        public readonly Dictionary<ushort, SpellDef> Spells = new();
        public readonly Dictionary<ushort, StatusDef> Statuses = new();
        public readonly Dictionary<ushort, BossAttackDef> Attacks = new();
        public readonly Dictionary<Element, ElementDef> Elements = new();
        public readonly Dictionary<ushort, WeaponDef> Weapons = new();
        public readonly Dictionary<ushort, EnemyDef> Enemies = new();
        public readonly Dictionary<ushort, ItemDef> Items = new();
        public readonly Dictionary<ushort, TalismanDef> Talismans = new();
        public readonly Dictionary<ushort, ShopDef> Shops = new();
        public readonly Dictionary<ushort, SpellSetDef> SpellSets = new();
        public readonly Dictionary<ushort, MapDef> Maps = new();
        public readonly Dictionary<ushort, PropDef> Props = new();
        public readonly Dictionary<ushort, ChestDef> Chests = new();
        public readonly Dictionary<ushort, BossDef> Bosses = new();   // the levels' bosses (Boss stays the arena's)
        public ushort[] Counters = Array.Empty<ushort>();   // attack ids every boss shares (SPEC-v2 §4.3); the defs are in Attacks

        public SpellDef Spell(ushort id) => Spells.TryGetValue(id, out var s) ? s : null;
        public StatusDef Status(ushort id) => id != 0 && Statuses.TryGetValue(id, out var s) ? s : null;
        public BossAttackDef Attack(ushort id) => Attacks.TryGetValue(id, out var a) ? a : null;
        public ElementDef ElementOf(Element e) => Elements.TryGetValue(e, out var d) ? d : null;
        public WeaponDef Weapon(ushort id) => Weapons.TryGetValue(id, out var w) ? w : null;
        public EnemyDef Enemy(ushort id) => Enemies.TryGetValue(id, out var e) ? e : null;
        public ItemDef Item(ushort id) => Items.TryGetValue(id, out var i) ? i : null;
        public TalismanDef Talisman(ushort id) => id != 0 && Talismans.TryGetValue(id, out var t) ? t : null;
        public ShopDef Shop(ushort id) => Shops.TryGetValue(id, out var s) ? s : null;
        public SpellSetDef SpellSet(ushort id) => SpellSets.TryGetValue(id, out var s) ? s : null;
        public MapDef Map(ushort id) => Maps.TryGetValue(id, out var m) ? m : null;
        public PropDef Prop(ushort id) => Props.TryGetValue(id, out var p) ? p : null;
        public ChestDef Chest(ushort id) => Chests.TryGetValue(id, out var c) ? c : null;
        /// A level's boss; 0 or unknown: the arena's.
        public BossDef BossOf(ushort id) => id != 0 && Bosses.TryGetValue(id, out var b) ? b : Boss;
        public ItemDef ItemOf(ItemKind kind) { foreach (var i in Items.Values) if (i.Kind == kind) return i; return null; }

        /// The two mouse spells for a weapon in an element's hands (no weapon, or 0 in the weapon = the element's own).
        public (ushort left, ushort right) MouseSpells(ushort weaponId, Element element)
        {
            var e = ElementOf(element); var w = Weapon(weaponId);
            ushort l = e?.PrimarySpell ?? 0, r = e?.SecondarySpell ?? 0;
            if (w != null) { if (w.LeftSpell != 0) l = w.LeftSpell; if (w.RightSpell != 0) r = w.RightSpell; }
            return (l, r);
        }

        public void Add(SpellDef d) => Spells.Add(d.Id, d);
        public void Add(StatusDef d) => Statuses.Add(d.Id, d);
        public void Add(BossAttackDef d) => Attacks.Add(d.Id, d);
        public void Add(ElementDef d) => Elements.Add(d.Element, d);
        public void Add(WeaponDef d) => Weapons.Add(d.Id, d);
        public void Add(EnemyDef d) => Enemies.Add(d.Id, d);
        public void Add(ItemDef d) => Items.Add(d.Id, d);
        public void Add(TalismanDef d) => Talismans.Add(d.Id, d);
        public void Add(ShopDef d) => Shops.Add(d.Id, d);
        public void Add(SpellSetDef d) => SpellSets.Add(d.Id, d);
        public void Add(MapDef d) => Maps.Add(d.Id, d);
        public void Add(PropDef d) => Props.Add(d.Id, d);
        public void Add(ChestDef d) => Chests.Add(d.Id, d);
        public void Add(BossDef d) => Bosses.Add(d.Id, d);

        /// FNV-1a over a canonical text form of every rule field, ordered by id.
        public uint ComputeHash()
        {
            var sb = new StringBuilder();
            void F(object v) => sb.Append(v is float f ? f.ToString("R", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)).Append('|');
            void Fields(object o)
            {
                if (o == null) { F("null"); return; }
                foreach (var fi in o.GetType().GetFields())
                {
                    var v = fi.GetValue(o);
                    if (v is float[] fa) foreach (var x in fa) F(x);
                    else if (v is ushort[] ua) foreach (var x in ua) F(x);
                    else if (v is EmitterDef[] ea) foreach (var x in ea) Fields(x);
                    else if (v is Pillar[] pa) foreach (var p in pa) { F(p.Center.X); F(p.Center.Y); F(p.Radius); }
                    else if (v is Vector2[] va) foreach (var p in va) { F(p.X); F(p.Y); }
                    else if (v is Vector2 vv) { F(vv.X); F(vv.Y); }
                    else if (v is BossPhaseDef[] pha) foreach (var x in pha) Fields(x);
                    else if (v is ShopEntry[] sea) foreach (var x in sea) { F(x.Id); F(x.Price); }
                    else if (v is Array arr) foreach (var x in arr) { if (x == null || x is string || x is Enum || x.GetType().IsPrimitive) F(x); else Fields(x); }   // map shapes, zones, placements
                    else F(v);
                }
            }
            Fields(Player); Fields(Boss); Fields(Arena); Fields(Progression); Fields(Affinity);
            foreach (var k in Sorted(Spells.Keys)) Fields(Spells[k]);
            foreach (var k in Sorted(Statuses.Keys)) Fields(Statuses[k]);
            foreach (var k in Sorted(Attacks.Keys)) Fields(Attacks[k]);
            foreach (var k in Sorted(Weapons.Keys)) Fields(Weapons[k]);
            foreach (var k in Sorted(Enemies.Keys)) Fields(Enemies[k]);
            foreach (var k in Sorted(Items.Keys)) Fields(Items[k]);
            foreach (var k in Sorted(Talismans.Keys)) Fields(Talismans[k]);
            foreach (var k in Sorted(Shops.Keys)) Fields(Shops[k]);
            foreach (var k in Sorted(SpellSets.Keys)) Fields(SpellSets[k]);
            foreach (var k in Sorted(Maps.Keys)) Fields(Maps[k]);
            foreach (var k in Sorted(Props.Keys)) Fields(Props[k]);
            foreach (var k in Sorted(Chests.Keys)) Fields(Chests[k]);
            foreach (var k in Sorted(Bosses.Keys)) Fields(Bosses[k]);
            var elements = new List<Element>(Elements.Keys); elements.Sort();
            foreach (var e in elements) Fields(Elements[e]);

            uint hash = 2166136261;
            foreach (char c in sb.ToString()) { hash ^= c; hash *= 16777619; }
            return hash;
        }

        static List<ushort> Sorted(IEnumerable<ushort> keys) { var l = new List<ushort>(keys); l.Sort(); return l; }
    }
}
