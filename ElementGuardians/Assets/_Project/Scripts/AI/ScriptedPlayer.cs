using System;
using System.Numerics;
using EG.Core;

namespace EG.AI
{
    /// The process bots' way of fighting (Client/BotDriver.Fill) as a brain for the sim: it circles the boss at 2.6 m
    /// with the sword or 7 m with the book, pausing 0.5 s every 4 s; keeps firing the primary, the secondary every 5 s
    /// (a beam held 1 s); dashes every 170 ticks; never steps out of danger and keeps firing into the boss's mirror and
    /// prism. Beam holds the book's beam on the boss from within its reach; Mixed swaps sword and book every 20 s (as the
    /// AI player does); `switchAfterTicks` > 0 fights melee until then and ranged after (BotDriver's switch style).
    /// Uses: the ML data's scripted novice and ModelSimTests' stand-in for the process bots (T33). Keep it in step with
    /// BotDriver, whose runs the model is measured against.
    public sealed class ScriptedPlayer : IPlayerBrain
    {
        const int MixedTicks = 20 * SimConstants.TickRate;
        readonly int _slot, _switchAfterTicks;
        readonly PlayStyle _style;
        float _orbit;
        int _tick;
        byte _presses, _dash;
        ushort _held;

        /// The sim tick at which the switch style went from melee to range; 0 before.
        public uint SwitchedAt { get; private set; }
        public bool StandIn => false;
        public int DangerTicks => 0;
        public int AttacksSeen => 0;

        public ScriptedPlayer(int slot, PlayStyle style, float orbitStart, int switchAfterTicks = 0)
        {
            _slot = slot; _style = style; _orbit = orbitStart; _switchAfterTicks = switchAfterTicks;
        }

        public Stat PreferredStat(Element element) => AllyBrain.FavouriteStat(element);

        /// The weapon kind in hand now.
        WeaponKind Weapon => _switchAfterTicks > 0 ? (_tick < _switchAfterTicks ? WeaponKind.Sword : WeaponKind.Book)
            : _style == PlayStyle.Melee ? WeaponKind.Sword
            : _style == PlayStyle.Mixed ? (_tick / MixedTicks % 2 == 0 ? WeaponKind.Sword : WeaponKind.Book)
            : WeaponKind.Book;

        public InputIntent Think(CombatSim sim)
        {
            _tick++;   // battle time, alive or not (BotDriver counts the switch the same way)
            if (_switchAfterTicks > 0 && _tick == _switchAfterTicks) SwitchedAt = sim.Tick;
            var me = sim.Players[_slot];
            var intent = new InputIntent { Seq = (uint)(sim.Tick + 1), ClientTick = sim.Tick, Aim = sim.Boss.Pos };
            if (!me.Alive) return intent;
            var c = sim.C; var ch = me.Character;
            if (ch.StatPoints > 0 && _tick % SimConstants.TickRate == 0 && ch.Allocate((byte)PreferredStat(me.Element), ch.StatPoints) == Reject.None)
                sim.RefreshStats(_slot);

            bool pause = _tick % 120 < 15;
            _orbit += 0.35f * SimConstants.Dt;
            var kind = Weapon;
            for (int i = 0; i < c.Player.StartLoadout.Length; i++)
                if (c.Weapon(c.Player.StartLoadout[i])?.Kind == kind) { intent.WeaponSlot = (byte)i; break; }
            var held = me.Weapon;
            var (primary, secondaryId) = c.MouseSpells(held?.Id ?? 0, me.Element);
            var secondary = c.Spell(secondaryId);
            ushort beam = c.Spell(primary)?.Family == SpellFamily.Beam ? primary : secondary?.Family == SpellFamily.Beam ? secondaryId : (ushort)0;
            float orbit = held != null && held.Kind == WeaponKind.Sword ? 2.6f : 7f;   // boss body 1.6 m + sword reach 1.8 m
            if (_style == PlayStyle.Beam && beam != 0) orbit = MathF.Min(orbit, c.Spell(beam).Range * 0.8f);
            if (sim.BossRules.Phases[sim.Boss.Phase - 1].LavaSpeed > 0f) orbit = MathF.Min(orbit, MathF.Max(2.2f, sim.SafeRadius - sim.Boss.Pos.Length() - 1f));
            var target = sim.Boss.Pos + new Vector2(MathF.Sin(_orbit), -MathF.Abs(MathF.Cos(_orbit))) * orbit;
            var to = target - me.Pos;
            intent.Move = pause || to.Length() <= 0.3f ? Vector2.Zero : Vector2.Normalize(to);

            if (secondary == null) return intent;
            if (_style == PlayStyle.Beam && beam != 0)   // keep the beam on the boss
            {
                if (_held != beam) { _held = beam; _presses++; }
                else if (_tick % 8 == 0) _presses++;
            }
            else
            {
                int phase = _tick % 150;
                if (phase == 0) { _held = secondaryId; _presses++; }
                else if (phase == (secondary.Family == SpellFamily.Beam ? 30 : 2)) { _held = primary; _presses++; }
                else if (_held != primary && _held != secondaryId) _held = primary;
                else if (_held == primary && _tick % 8 == 0) _presses++;
            }
            if (_tick % 170 == 85) _dash++;
            intent.HeldSpell = _held; intent.CastPresses = _presses; intent.DashPresses = _dash;
            return intent;
        }
    }
}
