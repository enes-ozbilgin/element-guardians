using System.Numerics;
using EG.Core;

namespace EG.Tests
{
    /// Minimal rule set for unit tests. Real values live in the ScriptableObject data (see ContentDataTests).
    public static class TestContent
    {
        public const ushort Burn = 1, Soaked = 2, Shield = 3, Haste = 4;
        public const ushort EmberBolt = 101, FlameStream = 102, TideOrb = 201, Spring = 202, StoneShard = 301, Bulwark = 302, GaleLance = 401, Zephyr = 402;
        public const ushort Volley = 1001, CoreBeam = 1002, Slam = 1003;

        public static Content Build()
        {
            var c = new Content();
            c.Arena = new ArenaDef { Radius = 11f, Pillars = new Pillar[0], Spawns = new[] { new Vector2(-3, -6), new Vector2(3, -6) }, BossPosition = new Vector2(0, 2) };
            c.Add(new StatusDef { Id = Burn, Key = "burn", Kind = StatusKind.DamageOverTime, Magnitude = 3, Duration = 3 });
            c.Add(new StatusDef { Id = Soaked, Key = "soaked", Kind = StatusKind.MoveSpeedMultiplier, Magnitude = 0.7f, Duration = 2 });
            c.Add(new StatusDef { Id = Shield, Key = "shield", Kind = StatusKind.Absorb, Magnitude = 30, Duration = 3 });
            c.Add(new StatusDef { Id = Haste, Key = "haste", Kind = StatusKind.MoveSpeedMultiplier, Magnitude = 1.3f, Duration = 3 });

            c.Add(new SpellDef { Id = EmberBolt, Key = "fire.ember_bolt", Element = Element.Fire, Family = SpellFamily.Projectile, ManaCost = 8, Cooldown = 0.5f, Speed = 18, Radius = 0.25f, Range = 16, Damage = 12, Energy = 20, StatusId = Burn });
            c.Add(new SpellDef { Id = FlameStream, Key = "fire.flame_stream", Element = Element.Fire, Family = SpellFamily.Beam, ManaPerSecond = 18, Cooldown = 4, Range = 8, Power = 22, Width = 0.8f, MaxChannel = 2.5f, StatusId = Burn });
            c.Add(new SpellDef { Id = TideOrb, Key = "water.tide_orb", Element = Element.Water, Family = SpellFamily.Projectile, ManaCost = 14, Cooldown = 1.4f, Speed = 9, Radius = 0.45f, Range = 14, Damage = 16, Energy = 45, StatusId = Soaked });
            c.Add(new SpellDef { Id = Spring, Key = "water.healing_spring", Element = Element.Water, Family = SpellFamily.Area, ManaCost = 30, Cooldown = 12, Radius = 2.5f, Range = 9, Delay = 0.3f, Duration = 4, PulseInterval = 1, Heal = 5, StatusId = Soaked });
            c.Add(new SpellDef { Id = StoneShard, Key = "earth.stone_shard", Element = Element.Earth, Family = SpellFamily.Projectile, ManaCost = 15, Cooldown = 1.2f, Speed = 12, Radius = 0.35f, Range = 15, Damage = 22, Energy = 60 });
            c.Add(new SpellDef { Id = Bulwark, Key = "earth.bulwark", Element = Element.Earth, Family = SpellFamily.Ward, WardKind = WardKind.Wall, ManaCost = 35, Cooldown = 12, Durability = 150, WallLength = 3, WallOffset = 2, Duration = 5 });
            c.Add(new SpellDef { Id = GaleLance, Key = "air.gale_lance", Element = Element.Air, Family = SpellFamily.Beam, ManaPerSecond = 20, Cooldown = 5, Range = 12, Power = 30, Width = 0.5f, MaxChannel = 1.2f });
            c.Add(new SpellDef { Id = Zephyr, Key = "air.zephyr_veil", Element = Element.Air, Family = SpellFamily.Ward, WardKind = WardKind.Self, ManaCost = 25, Cooldown = 10, StatusId = Shield, SecondaryStatusId = Haste });

            c.Add(new ElementDef { Element = Element.Fire, Key = "fire", PrimarySpell = EmberBolt, SecondarySpell = FlameStream });
            c.Add(new ElementDef { Element = Element.Water, Key = "water", PrimarySpell = TideOrb, SecondarySpell = Spring });
            c.Add(new ElementDef { Element = Element.Earth, Key = "earth", PrimarySpell = StoneShard, SecondarySpell = Bulwark });
            c.Add(new ElementDef { Element = Element.Air, Key = "air", PrimarySpell = GaleLance, SecondarySpell = Zephyr });

            c.Add(new BossAttackDef { Id = Volley, Key = "boss.rune_volley", Telegraph = 0.8f, Active = 0.5f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Fan, Count = 5, SpreadDeg = 40, Speed = 10, Radius = 0.3f, Energy = 30, Damage = 10 } } });
            c.Add(new BossAttackDef { Id = CoreBeam, Key = "boss.core_beam", Telegraph = 1f, Active = 2.5f, Recovery = 1.5f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Beam, Power = 25, Length = 16, Width = 0.9f, TurnRateDeg = 20, Duration = 2.5f } } });
            c.Add(new BossAttackDef { Id = Slam, Key = "boss.ground_slam", Telegraph = 1.2f, Active = 0.3f, Recovery = 1.2f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 2.5f, Damage = 30 } } });

            c.Boss = new BossDef { MaxHp = 1800, BodyRadius = 1.6f, FirstAttackDelay = 1000f,   // tests start attacks explicitly
                Phases = new[] { new BossPhaseDef { Attacks = new[] { Volley, CoreBeam, Slam } },
                                 new BossPhaseDef { Attacks = new[] { Volley, CoreBeam, Slam }, RecoveryScale = 0.75f, AtFraction = 0.5f } } };
            return c;
        }

        public const ushort Quake = 1021, Vortex = 1022, Mirror = 1023, Prism = 1024;

        /// The four shared counters (SPEC-v2 §4.3) with their shipped values, registered as Content.Counters.
        public static Content WithCounters(Content c)
        {
            c.Add(new BossAttackDef { Id = Quake, Key = "counter.quake_wave", Telegraph = 0.8f, Active = 0.2f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Shove, Radius = 3.5f, Damage = 15, Push = 6, Duration = 0.35f } } });
            c.Add(new BossAttackDef { Id = Vortex, Key = "counter.vortex", Telegraph = 1f, Active = 0.8f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Shove, MinRange = 6, Push = -5, Duration = 0.4f },
                                   new EmitterDef { Pattern = PatternKind.Shove, Delay = 0.5f, Radius = 2.5f, Damage = 15 } } });
            c.Add(new BossAttackDef { Id = Mirror, Key = "counter.mirror", Telegraph = 0.6f, Active = 3f, Recovery = 0.8f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Mirror, Duration = 3 } } });
            c.Add(new BossAttackDef { Id = Prism, Key = "counter.prism", Telegraph = 0.6f, Active = 2.5f, Recovery = 0.8f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Prism, Duration = 2.5f, Power = 12, Length = 14, Width = 0.3f, TurnRateDeg = 90 } } });
            c.Counters = new[] { Quake, Vortex, Mirror, Prism };
            return c;
        }

        public static CombatSim Sim(Element p0 = Element.Fire, Element p1 = Element.Fire, Content content = null)
            => new CombatSim(content ?? Build(), p0, p1, seed: 7, startTick: 100);

        /// Steps the sim while re-sending each player's current intent every tick, like a real client holding keys.
        public static void Run(CombatSim sim, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                foreach (var p in sim.Players) if (p.HasInput) { var again = p.Input; again.Seq++; sim.SetInput(p.Slot, again); }
                sim.Step();
            }
        }

        /// Steps without any client traffic (stall / packet loss burst).
        public static void RunSilent(CombatSim sim, int ticks) { for (int i = 0; i < ticks; i++) sim.Step(); }

        /// The client was already connected when the battle started: its first intent is the press baseline.
        public static void Baseline(CombatSim sim, int slot)
        {
            if (!sim.Players[slot].HasInput) sim.SetInput(slot, new InputIntent { Seq = sim.Tick, ClientTick = sim.Tick, Aim = new Vector2(0, 5) });
        }

        public static void Hold(CombatSim sim, int slot, ushort spell, Vector2 aim, byte presses, Vector2 move = default)
        {
            Baseline(sim, slot);
            var i = new InputIntent { Seq = (uint)(sim.Tick + 1), ClientTick = sim.Tick, Aim = aim, Move = move, HeldSpell = spell, CastPresses = presses };
            sim.SetInput(slot, i);
        }
    }
}
