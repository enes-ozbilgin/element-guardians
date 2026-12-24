using EG.AI;
using EG.Core;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// Scripted player for process-level tests: joins, picks an element, readies, fights, rematches. On a campaign level it
    /// walks the LevelBot route (a pocket chest, the altar, the arena) before the boss fight.
    /// Args: -bot -element Fire|Water|Earth|Air -matches N -autoquit seconds -bot-idle (stand still, never cast)
    ///       -weapon Book|Sword (draws the first start-loadout slot holding that kind; swords fight up close)
    ///       -bot-shop (walk to the altar first and buy a health and a mana potion)
    ///       -bot-shop-ui (T54: buy Sword T2 through the market's window, put it in slot 1 through the inventory, fight with it)
    ///       -level N (campaign: play level N, 1-based; default the furthest open one)
    ///       -bot-style melee|ranged|switch|beam (T17 learning scenarios: sword up close, book at range, or melee for
    ///       -bot-switch-after seconds of battle (default 75) and then ranged; the switch is logged as bot_style;
    ///       T33: beam holds the book's beam spell on the boss, the style the final boss's model never saw)
    public sealed class BotDriver : IIntentSource
    {
        readonly Element _element;
        readonly int _matches, _pickLevel;
        readonly bool _idle, _shop, _shopUi;
        int _uiStep, _uiWait, _uiWaits;   // -bot-shop-ui: the step, a step a second, how long it has waited
        int _shopStep, _shopWait;   // -bot-shop: walk to the altar, buy a health then a mana potion, linger, then fight
        WeaponKind? _weapon;
        readonly string _style;
        readonly int _switchAfterTicks;
        int _battleTicks;
        float _lobbyActionAt = -1f, _rematchAt = -1f;
        float _orbit;
        byte _presses, _dash;
        ushort _held;
        int _tick, _potionAt, _shoppedLevel = -1, _shopTries;
        MapDef[] _levels;
        LevelBot _level;   // the route through the level being played (campaign)
        int _levelIndex = -1;

        public BotDriver(int slotHint)
        {
            _element = System.Enum.TryParse(GameArgs.Get("-element", ""), true, out Element e) && e >= Element.Fire && e <= Element.Air
                ? e : (Element)(1 + Mathf.Abs(slotHint) % 4);
            _matches = GameArgs.GetInt("-matches", 1);
            _pickLevel = GameArgs.GetInt("-level", 0) - 1;
            _idle = GameArgs.Has("-bot-idle"); _shop = GameArgs.Has("-bot-shop"); _shopUi = GameArgs.Has("-bot-shop-ui");
            if (System.Enum.TryParse(GameArgs.Get("-weapon", ""), true, out WeaponKind k)) _weapon = k;
            _style = GameArgs.Get("-bot-style", "").ToLowerInvariant();
            _switchAfterTicks = GameArgs.GetInt("-bot-switch-after", 75) * SimConstants.TickRate;
            if (_style == "melee" || _style == "switch") _weapon = WeaponKind.Sword;
            else if (_style == "ranged" || _style == "beam") _weapon = WeaponKind.Book;
            _orbit = Random.Range(0f, Mathf.PI * 2f);
        }

        /// Lobby/results automation, called every frame.
        public void Update(PlayerAvatar self, MatchServer match)
        {
            if (self == null || match == null) return;
            int slot = self.Slot.Value;
            if (slot < 0) return;
            var lobby = match.Lobby.Value;
            switch (match.MatchState)
            {
                case MatchState.WaitingForPlayers:
                case MatchState.Lobby:
                    if (_lobbyActionAt < 0f) _lobbyActionAt = Time.unscaledTime + 1f;
                    if (Time.unscaledTime < _lobbyActionAt) break;
                    if (lobby.Element(slot) != (byte)_element) { self.CmdSelectElement((byte)_element); _lobbyActionAt = Time.unscaledTime + 0.5f; }
                    else if (!lobby.Ready(slot) && match.MatchState == MatchState.Lobby) { self.CmdSetReady(true); _lobbyActionAt = Time.unscaledTime + 0.5f; }
                    break;
                case MatchState.LevelSelect:   // -level or the furthest open level, once a second until the server moves on
                    if (Time.unscaledTime < _lobbyActionAt) break;
                    self.CmdSelectLevel((byte)(_pickLevel >= 0 ? _pickLevel : Mathf.Max(0, match.OpenLevels.Value - 1)));
                    _lobbyActionAt = Time.unscaledTime + 1f;
                    break;
                case MatchState.Results:
                    _lobbyActionAt = -1f;
                    if (match.Result.Value.Match >= _matches || lobby.Rematch(slot)) break;
                    if (_rematchAt < 0f) _rematchAt = Time.unscaledTime + 2f;
                    if (Time.unscaledTime >= _rematchAt) { self.CmdRematch(); _rematchAt = -1f; }
                    break;
                default:
                    _lobbyActionAt = -1f;
                    break;
            }
        }

        public void Fill(ref NetIntent intent, PlayerAvatar self, MatchServer match)
        {
            _tick++;
            var world = ClientApp.Instance?.World;   // the boss where it is drawn (T104): the Magma Titan walks
            var boss = world != null ? NetConvert.ToPlane(world.Boss.transform.position) : new Vector2(match.Content.Arena.BossPosition.X, match.Content.Arena.BossPosition.Y);
            Vector2 pos = NetConvert.ToPlane(self.transform.position);
            intent.Aim = ClientApp.Instance?.World?.NearestEnemy(pos, 9f) ?? boss;   // NPCs in reach first, then the boss
            if (_style == "switch" && ++_battleTicks == _switchAfterTicks)   // battle time across matches, alive or not
            {
                _weapon = WeaponKind.Book;
                EventLog.Begin("bot_style", match.TimeManager.Tick).Add("style", "ranged").End();
            }
            if (!self.Alive.Value) _shoppedLevel = -1;   // back at the altar checkpoint: restock, as a player would
            if (_idle || !self.Alive.Value) { intent.Move = Vector2.zero; intent.HeldSpell = 0; return; }
            // Like a player (and the AI ally): spend new stat points on the element's favourite stat, drink a potion when hurt.
            var ch = self.Character.Value;
            if (ch.StatPoints > 0 && _tick % SimConstants.TickRate == 0) self.CmdAllocateStat((byte)AllyBrain.FavouriteStat(_element), ch.StatPoints);
            if (ch.HealthPotions > 0 && self.Hp.Value < self.MaxHp.Value * 0.4f && _tick >= _potionAt)
            {
                self.CmdUseItem((byte)ItemKind.HealthPotion);
                _potionAt = _tick + 2 * SimConstants.TickRate;
            }
            if (match.Level.Value >= 0 && !match.ArenaSealed.Value && WalkLevel(ref intent, self, match, pos)) return;
            if (_shopUi && _uiStep < 7 && ShopThroughTheWindows(ref intent, self, match)) return;
            if (_shop && _shopStep < 3)
            {
                var altar = new Vector2(match.Content.Arena.Altar.X, match.Content.Arena.Altar.Y);
                var at = NetConvert.ToPlane(self.transform.position);
                intent.HeldSpell = 0;
                if (Vector2.Distance(at, altar) > 2f) { intent.Move = (altar - at).normalized; return; }
                intent.Move = Vector2.zero;
                if (_shopWait++ % 30 != 0) return;   // one purchase a second
                if (_shopStep < 2) { self.CmdBuy(_shopStep == 0 ? (ushort)901 : (ushort)902); EventLog.Begin("bot_shop", match.TimeManager.Tick).Add("step", _shopStep).End(); }
                _shopStep++;
                return;
            }

            // Orbit the boss at ~7 m; stop for 0.5 s every 4 s so input latency can be sampled from rest.
            bool pause = _tick % 120 < 15;
            _orbit += 0.35f * SimConstants.Dt;
            byte slot = WeaponSlot(match.Content, self.Character.Value);
            intent.WeaponSlot = slot;
            var held = match.Content.Weapon(self.Weapon.Value);
            var (primary, secondaryId) = match.Content.MouseSpells(self.Weapon.Value, (Element)self.Element.Value);
            var secondary = match.Content.Spell(secondaryId);
            ushort beam = match.Content.Spell(primary)?.Family == SpellFamily.Beam ? primary : secondary?.Family == SpellFamily.Beam ? secondaryId : (ushort)0;
            float orbit = held != null && held.Kind == WeaponKind.Sword ? 2.6f : 7f;   // boss body 1.6 m + sword reach 1.8 m
            if (_style == "beam" && beam != 0) orbit = Mathf.Min(orbit, match.Content.Spell(beam).Range * 0.8f);   // in the beam's reach
            float safe = ClientApp.Instance?.World?.Boss.SafeRadius ?? float.PositiveInfinity;   // like a player, keep out of the lava
            if (!float.IsInfinity(safe)) orbit = Mathf.Min(orbit, Mathf.Max(2.2f, safe - boss.magnitude - 1f));
            var target = boss + new Vector2(Mathf.Sin(_orbit), -Mathf.Abs(Mathf.Cos(_orbit))) * orbit;
            if (target.magnitude > safe - 1f) target = target.normalized * Mathf.Max(0f, safe - 1f);   // a boss off the centre: its orbit may reach the lava
            Vector2 to = target - pos;
            intent.Move = pause ? Vector2.zero : (to.magnitude > 0.3f ? to.normalized : Vector2.zero);

            if (secondary == null) return;
            if (_style == "beam" && beam != 0)   // keep the beam on the boss
            {
                if (_held != beam) { _held = beam; _presses++; }
                else if (_tick % 8 == 0) _presses++;
            }
            else   // every 5 s use the secondary (beams are held for 1 s), otherwise keep firing the primary
            {
                int phase = _tick % 150;
                if (phase == 0) { _held = secondaryId; _presses++; }
                else if (phase == (secondary.Family == SpellFamily.Beam ? 30 : 2)) { _held = primary; _presses++; }
                else if (_held != primary && _held != secondaryId) _held = primary;
                else if (_held == primary && _tick % 8 == 0) _presses++;
            }
            if (_tick % 170 == 85) _dash++;

            intent.HeldSpell = _held;
            intent.CastPresses = _presses;
            intent.DashPresses = _dash;
        }

        /// A campaign level before the arena seals (T36): the LevelBot's route (a chest, the altar, the arena), fighting what comes.
        bool WalkLevel(ref NetIntent intent, PlayerAvatar self, MatchServer match, Vector2 pos)
        {
            var world = ClientApp.Instance?.World;
            _levels ??= new Campaign(match.Content).Levels;
            if (world == null || match.Level.Value >= _levels.Length) return false;
            if (_levelIndex != match.Level.Value) { _levelIndex = match.Level.Value; _level = new LevelBot(_levels[_levelIndex], match.Content.Player.Radius); }
            var enemy = world.NearestEnemy(pos, 9f);
            // A player spends gold at the altar on the way (T45): the best weapon of the kind in hand, then potions.
            var altar = new Vector2(world.MarketAltar.X, world.MarketAltar.Y);
            float toAltar = Vector2.Distance(pos, altar);
            if (_shoppedLevel != _levelIndex && enemy == null && toAltar < 8f)
            {
                intent.Move = toAltar > 1.5f ? (altar - pos).normalized : Vector2.zero;
                intent.HeldSpell = 0;
                if (toAltar <= 2.5f && _shopTries == 0 && _tick % SimConstants.TickRate == 0) ClientApp.Instance?.Ui.AskShop();   // the window, as E would (T52)
                if (toAltar <= 2.5f && _tick % SimConstants.TickRate == 0 && (++_shopTries > 8 || !BuyAtAltar(self, match, world.MarketShop)))
                {
                    _shoppedLevel = _levelIndex; _shopTries = 0;
                }
                return true;
            }
            var step = _level.Next(new System.Numerics.Vector2(pos.x, pos.y), world.Props.Standing(), key => world.Props.ChestFor(key)?.Opened ?? false,
                                   enemy is Vector2 e ? new System.Numerics.Vector2(e.x, e.y) : null);
            intent.WeaponSlot = WeaponSlot(match.Content, self.Character.Value);
            intent.Move = new Vector2(step.Move.X, step.Move.Y);
            _held = 0;
            if (step.Shoot is { } at)
            {
                intent.Aim = new Vector2(at.X, at.Y);
                _held = match.Content.MouseSpells(self.Weapon.Value, (Element)self.Element.Value).left;
                if (_tick % 8 == 0) _presses++;
            }
            if (step.OpenChest != 0 && _tick % SimConstants.TickRate == 0) self.CmdOpenChest(step.OpenChest);   // once a second until it opens
            intent.HeldSpell = _held;
            intent.CastPresses = _presses;
            return true;
        }

        /// One purchase a call, as a player would make them; false when there is nothing (more) worth buying.
        bool BuyAtAltar(PlayerAvatar self, MatchServer match, ushort shop)
        {
            var c = match.Content; var ch = self.Character.Value;
            byte slot = WeaponSlot(c, ch);
            var held = c.Weapon(ch.Loadout(slot));
            ShopEntry? best = null;
            foreach (var e in Shop.Stock(c, shop))
                if (c.Weapon(e.Id) is { } w && held != null && w.Kind == held.Kind && w.Tier > held.Tier && e.Price <= ch.Gold
                    && (best == null || w.Tier > c.Weapon(best.Value.Id).Tier)) best = e;
            ushort buy = 0;
            if (best != null) { buy = best.Value.Id; self.CmdBuy(buy); self.CmdEquipWeapon(slot, buy); }
            else if (c.ItemOf(ItemKind.HealthPotion) is { } flask && ch.HealthPotions < 3)
                foreach (var e in Shop.Stock(c, shop)) if (e.Id == flask.Id && e.Price <= ch.Gold) { buy = e.Id; self.CmdBuy(buy); }
            if (buy != 0) EventLog.Begin("bot_shop", match.TimeManager.Tick).Add("item", buy).Add("gold", ch.Gold).End();
            return buy != 0;
        }

        /// The slot holding a weapon of the kind the bot fights with (the loadout as it is now: T54 moves the sword to slot 1).
        byte WeaponSlot(Content c, CharacterView v)
        {
            for (int i = 0; _weapon != null && i < 3; i++)
                if (c.Weapon(v.Loadout(i))?.Kind == _weapon) return (byte)i;
            return 0;
        }

        /// -bot-shop-ui (T54, AC-K1): the market and the inventory used as a player uses them. At the arena's counter E opens the
        /// window and the Sword T2 row's button buys it (the purchase goes from the window: ui_intent); E again closes it. I opens
        /// the inventory and the sword's slot-1 button puts it in hand; I closes it; then the bot fights with the sword. A step a
        /// second, each once the one before has done its work; ten seconds without that and it logs where it stuck and fights.
        bool ShopThroughTheWindows(ref NetIntent intent, PlayerAvatar self, MatchServer match)
        {
            const ushort SwordT2 = 705;
            var ui = ClientApp.Instance?.Ui;
            if (ui == null) return false;
            intent.HeldSpell = 0;
            intent.Move = Vector2.zero;
            var altar = new Vector2(match.Content.Arena.Altar.X, match.Content.Arena.Altar.Y);
            var at = NetConvert.ToPlane(self.transform.position);
            if (_uiStep == 0 && Vector2.Distance(at, altar) > 2f) { intent.Move = (altar - at).normalized; return true; }
            if (_uiWait++ % SimConstants.TickRate != 0) return true;
            var (shop, inventory, v) = (ui.ShopWindow, ui.InventoryWindow, self.Character.Value);
            bool ready = _uiStep switch
            {
                1 => shop.IsOpen,
                2 => System.Array.IndexOf(self.Owned.Value ?? System.Array.Empty<ushort>(), SwordT2) >= 0,
                3 => !shop.IsOpen,
                4 => inventory.IsOpen,
                5 => v.Weapon0 == SwordT2,
                6 => !inventory.IsOpen,
                _ => true,
            };
            if (!ready && ++_uiWaits < 10) return true;
            EventLog.Begin("bot_ui", match.TimeManager.Tick).Add("step", _uiStep).Add("ready", ready).End();
            _uiWaits = 0;
            if (!ready) { _uiStep = 7; _weapon = WeaponKind.Sword; return true; }
            switch (_uiStep++)
            {
                case 0: ui.AskShop(); break;                                                            // E at the counter
                case 1: shop.Rows.Find(r => r.Id == SwordT2)?.Button.onClick.Invoke(); break;          // the Sword T2 row
                case 2: ui.AskShop(); break;                                                            // E again: closed
                case 3: ui.AskInventory(); break;                                                       // I
                case 4: inventory.Rows.Find(r => r.Id == SwordT2)?.Slots[0].onClick.Invoke(); break;   // its slot-1 button
                case 5: ui.AskInventory(); break;                                                       // I again: closed
                case 6: _weapon = WeaponKind.Sword; break;                                              // to the fight, sword in hand
            }
            return true;
        }
    }
}
