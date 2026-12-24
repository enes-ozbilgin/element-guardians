#if DEVELOPMENT_BUILD || UNITY_EDITOR
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// Development-build only: makes this client send rule-breaking intents so tests can prove the server rejects them.
    /// Flags: -cheat-foreign -cheat-speed -cheat-nan -cheat-replay -cheat-stale -cheat-badid -cheat-spam -cheat-ignore-cooldown
    ///        -cheat-stats (stat allocations with an unknown stat, a negative amount, more points than earned)
    ///        -cheat-items (equip a weapon and a spell it does not own, drink a potion it does not have)
    ///        -cheat-free-shop (buy far from the altar, without the gold, things the altar does not sell)
    ///        -cheat-chest (open the server's -debug-chest from across the arena)
    public sealed class Cheats
    {
        public static Cheats Active { get; private set; }

        readonly bool _foreign, _speed, _nan, _replay, _stale, _badId, _spam, _ignoreCooldown, _stats, _items, _freeShop, _chest;
        uint _count;

        Cheats()
        {
            _foreign = GameArgs.Has("-cheat-foreign"); _speed = GameArgs.Has("-cheat-speed"); _nan = GameArgs.Has("-cheat-nan");
            _replay = GameArgs.Has("-cheat-replay"); _stale = GameArgs.Has("-cheat-stale"); _badId = GameArgs.Has("-cheat-badid");
            _spam = GameArgs.Has("-cheat-spam"); _ignoreCooldown = GameArgs.Has("-cheat-ignore-cooldown"); _stats = GameArgs.Has("-cheat-stats"); _items = GameArgs.Has("-cheat-items"); _freeShop = GameArgs.Has("-cheat-free-shop"); _chest = GameArgs.Has("-cheat-chest");
        }

        public static void InitFromArgs()
        {
            var c = new Cheats();
            if (c._foreign || c._speed || c._nan || c._replay || c._stale || c._badId || c._spam || c._ignoreCooldown || c._stats || c._items || c._freeShop || c._chest)
            {
                Active = c;
                EventLog.Begin("cheats_enabled", 0).Add("foreign", c._foreign).Add("speed", c._speed).Add("nan", c._nan)
                    .Add("replay", c._replay).Add("stale", c._stale).Add("badid", c._badId).Add("spam", c._spam).Add("ignoreCooldown", c._ignoreCooldown).Add("stats", c._stats).Add("items", c._items).Add("freeShop", c._freeShop).Add("chest", c._chest).End();
            }
        }

        public void Send(NetIntent intent, PlayerAvatar self, uint tick)
        {
            _count++;
            if (_speed) intent.Move = intent.Move.sqrMagnitude > 0f ? intent.Move.normalized * 10f : new Vector2(10f, 0f);
            if (_ignoreCooldown && intent.HeldSpell != 0) intent.CastPresses++;      // new press every tick
            if (_badId && _count % 15 == 0) intent.HeldSpell = (ushort)(_count % 30 == 0 ? 9999 : 201);
            if (_stale && _count % 20 == 5) intent.ClientTick = tick > 200 ? tick - 200 : 0;
            if (_nan && _count % 10 == 0) intent.Aim = new Vector2(float.NaN, float.PositiveInfinity);

            Log("sent", intent);
            self.CmdInput(intent);

            if (_replay && _count % 10 == 0)
                for (int i = 0; i < 5; i++) { Log("replayed", intent); self.CmdInput(intent); }
            // Flood only one second in three, so the other rule-breaking intents are not all absorbed by the rate limit.
            if (_spam && (_count / 30) % 3 == 0)
                for (int i = 0; i < 3; i++) { Log("spam", intent); self.CmdInput(intent); }   // duplicates + rate flood
            if (_stats && _count % 30 == 0)   // AC-P2: each must come back rejected
            {
                var (stat, points) = (_count / 30 % 3) switch { 0 => ((byte)9, 1), 1 => ((byte)2, -3), _ => ((byte)2, 50) };
                EventLog.Begin("cheat_stats", tick).Add("stat", stat).Add("points", points).End();
                self.CmdAllocateStat(stat, points);
            }
            if (_items && _count % 45 == 0)   // T25: each must come back NotOwned / NoItem
            {
                EventLog.Begin("cheat_items", tick).End();
                self.CmdEquipWeapon(1, 705);     // sword T2: never bought
                self.CmdEquipSpell(0, 101);      // not in the spell book
                self.CmdUseItem(0);              // no health potion
            }
            if (_freeShop && _count % 45 == 20)   // T26 (AC-S1): every purchase must come back refused
            {
                EventLog.Begin("cheat_shop", tick).End();
                self.CmdBuy(903);     // Phoenix Rune: far from the altar, no gold
                self.CmdBuy(706);     // sword T3: not sold here
            }
            if (_chest && _count % 45 == 30)   // T29c (AC-T1): a chest out of reach must stay shut
            {
                EventLog.Begin("cheat_chest", tick).End();
                self.CmdOpenChest(1);
            }
            if (_foreign && _count % 15 == 0)
                foreach (var other in PlayerAvatar.All)
                    if (other != self)
                    {
                        var hijack = intent; hijack.Move = new Vector2(-1f, 0f);
                        EventLog.Begin("cheat_foreign", tick).Add("targetSlot", other.Slot.Value).End();
                        other.CmdInput(hijack);
                        other.CmdSetReady(false);
                    }
        }

        static void Log(string kind, in NetIntent i) =>
            EventLog.Begin("cheat_intent", i.ClientTick).Add("kind", kind).Add("seq", i.Seq).Add("held", i.HeldSpell).Add("presses", i.CastPresses).End();
    }
}
#endif
