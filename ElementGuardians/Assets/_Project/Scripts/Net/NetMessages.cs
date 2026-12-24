using EG.Core;
using FishNet.Broadcast;
using UnityEngine;

namespace EG.Net
{
    /// Client -> server, first thing after authentication.
    public struct HelloMsg : IBroadcast { public uint ContentHash; public string Build; public string Name; }   // Name: the save's name (SaveStore rules)

    /// Server -> client, then the connection is closed.
    public struct RejectMsg : IBroadcast { public string Reason; }

    /// Server -> client after a slot was granted.
    public struct WelcomeMsg : IBroadcast { public int Slot; public uint ContentHash; }

    public enum RejectReason { server_full, match_in_progress, content_mismatch, no_hello, flood, bad_name, name_in_use, version_mismatch, host_left }

    /// The server's answer to a hello (SPEC-v3 §3.3). Pure, so the rule is tested without a connection.
    public static class Handshake
    {
        /// Why a hello is refused, or null to let the client in. The version is compared first: two versions rarely
        /// share their content, and "use the same version" is the answer a player can act on.
        public static RejectReason? Check(string clientVersion, uint clientHash, string serverVersion, uint serverHash) =>
            clientVersion != serverVersion ? RejectReason.version_mismatch : clientHash != serverHash ? RejectReason.content_mismatch : (RejectReason?)null;

        /// Where a name sits (SPEC-v3 §3.3). `held`: the slot that was kept for it while the AI played it; -1 with no
        /// refusal: any free slot. A name that is playing is not let in twice, and nobody else gets a slot that is kept.
        public static (int held, RejectReason? refused) Seat(LobbySlot[] slots, string[] names, string name)
        {
            int own = System.Array.IndexOf(names, name);
            if (own >= 0) return slots[own].Away ? (own, null) : (-1, RejectReason.name_in_use);
            if (System.Array.Exists(slots, s => !s.Connected)) return (-1, null);
            return (-1, System.Array.Exists(slots, s => s.Away) ? RejectReason.match_in_progress : RejectReason.server_full);
        }

        /// A refusal as it travels in RejectMsg.Reason: the reason's name, then ":" and a detail (the server's version on a
        /// version mismatch). One string on purpose: a client too old to know the reason still shows it whole.
        public static string Wire(RejectReason reason, string detail = null) => detail == null ? reason.ToString() : $"{reason}:{detail}";

        /// Splits what Wire wrote into the reason's name and its detail ("" when there is none).
        public static (string reason, string detail) Read(string wire)
        {
            wire ??= "";
            int i = wire.IndexOf(':');
            return i < 0 ? (wire, "") : (wire.Substring(0, i), wire.Substring(i + 1));
        }
    }

    /// Wire form of InputIntent (UnityEngine types so FishNet can generate serializers).
    public struct NetIntent
    {
        public uint Seq, ClientTick;
        public Vector2 Move, Aim, DashDir;   // DashDir: the way of the last dash press (T126)
        public ushort HeldSpell;
        public byte CastPresses, DashPresses, WeaponSlot;

        public InputIntent ToCore() => new()
        {
            Seq = Seq, ClientTick = ClientTick, Move = new System.Numerics.Vector2(Move.x, Move.y),
            Aim = new System.Numerics.Vector2(Aim.x, Aim.y), HeldSpell = HeldSpell, CastPresses = CastPresses, DashPresses = DashPresses,
            DashDir = new System.Numerics.Vector2(DashDir.x, DashDir.y), WeaponSlot = WeaponSlot,
        };
    }

    /// Wire form of SimEvent plus a server-unique id for loss/duplicate accounting.
    public struct NetEvent
    {
        public uint EventId, Tick;
        public byte Type, Code;
        public int A, B;
        public uint Id, Id2, T1, T2;
        public ushort Def;
        public Vector2 P, V;
        public float F1, F2;

        public EvType Kind => (EvType)Type;

        public static NetEvent From(in SimEvent e, uint eventId) => new()
        {
            EventId = eventId, Tick = e.Tick, Type = (byte)e.Type, Code = e.Code, A = e.A, B = e.B, Id = e.Id, Id2 = e.Id2,
            T1 = e.T1, T2 = e.T2, Def = e.Def, P = new Vector2(e.P.X, e.P.Y), V = new Vector2(e.V.X, e.V.Y), F1 = e.F1, F2 = e.F2,
        };
    }

    /// Per-tick beam geometry (sent unreliably at tick rate, never per render frame).
    public struct BeamView
    {
        public uint Id; public ushort Def; public int Owner;
        public Vector2 Start, End; public float Scale, Width;
    }

    /// Absolute authoritative pose of one player for one server tick (sent every tick, unreliable). Ack: the Seq of the
    /// last intent of this player's that the pose includes (T74), 0 before the first. Speed: the walking speed now (m/s);
    /// Unpredictable: a push, ice or the wind moves it, so the client follows the server instead of predicting (T75).
    public struct PlayerSnap
    {
        public byte Slot; public Vector2 Pos; public float Facing; public uint Ack; public float Speed; public bool Unpredictable;
        public byte DashLeft;     // T79: dash steps still to come (a lost intent puts the server's dash a tick after the client's)
        public Vector2 DashDir;   // T79: and its way

        /// A player as the sim holds it after this tick's step, `ack` the last of its intents that step took.
        public static PlayerSnap Of(CombatSim sim, int slot, uint ack)
        {
            var p = sim.Players[slot];
            return new PlayerSnap
            {
                Slot = (byte)slot, Pos = new Vector2(p.Pos.X, p.Pos.Y), Facing = Mathf.Atan2(p.Facing.X, p.Facing.Y), Ack = ack,
                Speed = sim.WalkSpeed(p), Unpredictable = sim.Unpredictable(p),
                DashLeft = (byte)System.Math.Min(255u, p.DashEnd > sim.Tick + 1 ? p.DashEnd - sim.Tick - 1 : 0u),   // the step at Tick is done
                DashDir = new Vector2(p.DashDir.X, p.DashDir.Y),
            };
        }
    }

    /// Absolute pose of one non-boss enemy for one server tick (unreliable). Spawn/death travel as reliable events.
    public struct EnemySnap { public ushort Id; public Vector2 Pos; }

    /// Per-slot arrays sized by MaxPlayers. Accessors return defaults before the first sync or for a missing slot.
    /// A player's level, XP, gold and stats as the server holds them (stat screen, HUD). Plain value fields, so the
    /// SyncVar holding it only resends when something actually changed.
    public struct CharacterView
    {
        public int Level, Xp, XpToNext, Gold, StatPoints, Strength, Magic, Vitality, Agility, Luck, Phoenix;
        public int HealthPotions, ManaPotions;
        public ushort Weapon0, Weapon1, Weapon2, SpellE, SpellR;   // loadout and E/R spells (T25)
        public ushort Talisman;                                    // the one worn (T47)
        public ushort Loadout(int slot) => slot == 0 ? Weapon0 : slot == 1 ? Weapon1 : Weapon2;

        public int Stat(EG.Core.Stat s) => s switch
        {
            EG.Core.Stat.Strength => Strength, EG.Core.Stat.Magic => Magic, EG.Core.Stat.Vitality => Vitality,
            EG.Core.Stat.Agility => Agility, _ => Luck,
        };

        public static CharacterView Of(EG.Core.CharacterState c, EG.Core.ProgressionDef d) => new()
        {
            Level = c.Level, Xp = c.Xp, XpToNext = c.Level < d.LevelCap ? EG.Core.CharacterState.XpToNext(d, c.Level) : 0,
            Gold = c.Gold, StatPoints = c.StatPoints,
            Strength = c[EG.Core.Stat.Strength], Magic = c[EG.Core.Stat.Magic], Vitality = c[EG.Core.Stat.Vitality],
            Agility = c[EG.Core.Stat.Agility], Luck = c[EG.Core.Stat.Luck], Phoenix = c.Phoenix,
            HealthPotions = c.HealthPotions, ManaPotions = c.ManaPotions,
            Weapon0 = c.Loadout[0], Weapon1 = c.Loadout[1], Weapon2 = c.Loadout[2], SpellE = c.SpellSlots[0], SpellR = c.SpellSlots[1],
            Talisman = c.Talisman,
        };
    }

    public struct LobbyInfo
    {
        public byte[] Elements;
        public bool[] IsConnected, IsReady, WantsRematch;

        public byte Element(int slot) => BySlot.At(Elements, slot);
        public bool Connected(int slot) => BySlot.At(IsConnected, slot);
        public bool Ready(int slot) => BySlot.At(IsReady, slot);
        public bool Rematch(int slot) => BySlot.At(WantsRematch, slot);
    }

    public struct ResultInfo
    {
        public byte Outcome; public uint Ticks; public float[] Damage, Healing; public int Match;
        public int[] Xp, Gold; public byte[] Opened;   // what each slot earned in the level, and the biome it opened (0: none) (T45)

        public float DamageOf(int slot) => BySlot.At(Damage, slot);
        public float HealingOf(int slot) => BySlot.At(Healing, slot);
        public int XpOf(int slot) => BySlot.At(Xp, slot);
        public int GoldOf(int slot) => BySlot.At(Gold, slot);
        public byte OpenedBy(int slot) => BySlot.At(Opened, slot);
    }

    static class BySlot
    {
        public static T At<T>(T[] values, int slot) => values != null && slot >= 0 && slot < values.Length ? values[slot] : default;
    }

    public static class NetConvert
    {
        public static Vector3 ToWorld(System.Numerics.Vector2 v, float y = 0f) => new(v.X, y, v.Y);
        public static Vector3 ToWorld(Vector2 v, float y = 0f) => new(v.x, y, v.y);
        public static Vector2 ToPlane(Vector3 v) => new(v.x, v.z);
    }
}
