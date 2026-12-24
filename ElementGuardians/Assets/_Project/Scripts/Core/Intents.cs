using System.Numerics;

namespace EG.Core
{
    /// Everything a client may ask for during battle. Presses are counters so a duplicated or
    /// re-ordered packet can never produce a second cast or dash.
    public struct InputIntent
    {
        public uint Seq;
        public uint ClientTick;
        public Vector2 Move;       // desired direction, |Move| <= 1
        public Vector2 Aim;        // point on the combat plane
        public ushort HeldSpell;   // spell id the player is holding (0 = none)
        public byte CastPresses;   // increments on every new press
        public byte DashPresses;
        /// T126: the way of the last dash press, in every intent after it, so a press whose intent is lost goes, with the
        /// next intent, the way the client predicted it. Zero: none (the AI), the sim's own way (CombatSim.DashWay).
        public Vector2 DashDir;
        public byte WeaponSlot;    // requested weapon slot 0..2 (SPEC-v2 §3.2)
    }

    public enum Reject : byte
    {
        None = 0,
        StaleOrDuplicate, NonFinite, TooOld, FromFuture, RateLimited,
        NotOwner, UnknownSpell, SpellNotOwned, UnknownElement, WrongState, Dead,
        Cooldown, Mana, Channeling, NotInLobby,
        BadSlot, Switching,
        UnknownStat, BadAmount, NoStatPoints,   // stat allocation (AC-P2)
        NotOwned, WrongElement, NoItem,         // inventory (T25)
        NotForSale, TooFar, EnemiesNear, NoGold, StackFull, AlreadyOwned,   // market (T26)
        NoChest, AlreadyOpen,                   // chests (T29c)
        UnknownLevel, Locked,                   // level select (T32)
        SoloOnly,                               // pause (T46): a game of two goes on
    }

    /// Per-connection transport-level checks. Game rules (mana, cooldown, spell ownership) live in CombatSim.
    public sealed class IntentGate
    {
        public const int MaxAgeTicks = SimConstants.TickRate;        // 1 s
        public const int MaxLeadTicks = SimConstants.TickRate;
        public const int MaxIntentsPerSecond = SimConstants.TickRate * 2;
        public const float MaxAimDistance = 100f;

        uint _lastSeq;
        bool _hasSeq;
        uint _windowStartTick;
        int _windowCount;

        public Reject Check(ref InputIntent intent, uint serverTick)
        {
            if (serverTick - _windowStartTick >= SimConstants.TickRate) { _windowStartTick = serverTick; _windowCount = 0; }
            if (++_windowCount > MaxIntentsPerSecond) return Reject.RateLimited;

            if (_hasSeq && intent.Seq <= _lastSeq) return Reject.StaleOrDuplicate;
            if (!Geo.IsFinite(intent.Move) || !Geo.IsFinite(intent.Aim) || !Geo.IsFinite(intent.DashDir)) return Reject.NonFinite;
            if (intent.ClientTick + MaxAgeTicks < serverTick) return Reject.TooOld;
            if (intent.ClientTick > serverTick + MaxLeadTicks) return Reject.FromFuture;

            _lastSeq = intent.Seq; _hasSeq = true;
            intent.Move = ClampMove(intent.Move);                           // clamp, don't reject
            intent.DashDir = UnitDashDir(intent.DashDir);
            return Reject.None;
        }

        /// A move longer than 1 is cut to 1. The client's prediction (T76) clamps its own the same way, to the bit.
        public static Vector2 ClampMove(Vector2 move)
        {
            float len = move.Length();
            return len > 1f ? move / len : move;
        }

        /// T126: a dash's way is made 1 long, so no way sent makes a dash go farther; none stays none. The client's
        /// prediction takes its own the same way, to the bit.
        public static Vector2 UnitDashDir(Vector2 dir) => Geo.SafeNormalize(dir, Vector2.Zero);
    }

    /// T74: one player's intents between the gate and the sim. The server applies one per tick, so intents bunched by
    /// the network are each applied, in order; a full queue lets its oldest go (press counters make that safe: the next
    /// intent carries the press). Ack, the last one applied, travels in the snapshot so the client knows which of its
    /// intents the server's position already includes (T76).
    /// T76: a tick that brings none takes none. The server holds the player for that tick (CombatSim.Hold) and walks the
    /// late intent when it comes, so every intent is walked exactly once, as the client's prediction walks it. T74's
    /// guesses each put the server a step from the prediction: the last intent taken again on an empty tick, a backlog that
    /// stood 3 ticks let go (the T76 matrix: 7.7 % of the walking steps off in a phase run, 66 intents let go). What they
    /// saved, a tick of waiting, the prediction hides from the player's own movement.
    public sealed class IntentQueue
    {
        /// One tick of network jitter on either side; more would only add latency, 33 ms an intent.
        public const int Capacity = 3;

        readonly InputIntent[] _items = new InputIntent[Capacity];
        int _head, _count;

        public uint Ack { get; private set; }
        public int Dropped { get; private set; }
        public int Count => _count;

        public void Push(in InputIntent intent)
        {
            if (_count == Capacity) { _head = (_head + 1) % Capacity; _count--; Dropped++; }
            _items[(_head + _count++) % Capacity] = intent;
        }

        /// Out of battle: what is left is from the battle that ended, not for the next one (T76).
        public void Clear() { _head = _count = 0; }

        public bool TryTake(out InputIntent intent)
        {
            intent = _items[_head];
            if (_count == 0) return false;
            _head = (_head + 1) % Capacity; _count--;
            Ack = intent.Seq;
            return true;
        }
    }
}
