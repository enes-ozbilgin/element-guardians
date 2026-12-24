using System;
using System.Collections.Generic;
using System.Numerics;

namespace EG.Core
{
    /// Authoritative battle simulation. Runs only on the server; knows nothing about Unity or networking.
    /// Tick order is fixed (plan 3.4) so results are deterministic for a given seed and input stream.
    public sealed partial class CombatSim
    {
        public const float Dt = SimConstants.Dt;

        public readonly Content C;
        public uint Tick { get; private set; }
        public readonly PlayerState[] Players;
        public readonly List<Enemy> Enemies = new();
        /// Picks the boss's attacks when the content asks for a learning boss; null for the v1 picker.
        public readonly IBossBrain Brain;
        /// The arena boss, always Enemies[0] (HUD and boss AI read it directly).
        public readonly Enemy Boss;
        public readonly List<Projectile> Projectiles = new();
        public readonly List<Beam> Beams = new();
        public readonly List<AreaZone> Areas = new();
        public readonly List<Ring> Rings = new();
        public readonly List<Wall> Walls = new();
        public readonly List<Prop> Props = new();
        public readonly List<Chest> Chests = new();
        /// The level being played (SPEC-v2 §13.1); null: the v1 arena, where the battle runs from the first tick.
        public readonly MapDef Map;
        /// This battle's boss: the level's (MapDef.Boss), else the content's arena guardian.
        public readonly BossDef BossRules;
        /// The party is in the arena and the boss is awake. Until then the boss neither attacks nor takes damage.
        public bool BattleStarted { get; private set; }
        public int CheckpointsReached { get; private set; }
        public Vector2 RespawnPoint { get; private set; }
        public const int MaxNpcs = 40;   // live NPCs at once (SPEC-v2 §6.1)
        readonly bool[] _zonesDone;
        bool _altarReached;
        public readonly List<SimEvent> Events = new();
        readonly List<SimEvent> _queued = new();   // spawns made between steps (server debug flags), reported by the next step
        bool _stepping;
        public Outcome Outcome { get; private set; }
        public readonly int Seed;

        readonly Random _rng;
        uint _nextId = 1;
        int _nextEnemyId = 1;
        uint _nextPropId = 1;
        readonly HashSet<(uint, uint)> _resolvedThisTick = new();

        public CombatSim(Content content, Element p0, Element p1, int seed, uint startTick) : this(content, new[] { p0, p1 }, seed, startTick) { }

        /// One player per element, in slot order. `brain`: the learning boss from the previous battle, kept (SPEC-v2 §4.1).
        /// `characters`: each slot's level, XP and stats (kept by MatchMachine); a fresh level-1 character when missing.
        /// `map`: a campaign level (null: the v1 arena). `respawn`: start there instead of the map's spawns (a checkpoint).
        public CombatSim(Content content, Element[] elements, int seed, uint startTick, IBossBrain brain = null, CharacterState[] characters = null,
                         MapDef map = null, Vector2? respawn = null)
        {
            C = content; Seed = seed; _rng = new Random(seed); Tick = startTick;
            Map = map; BattleStarted = map == null;
            BossRules = C.BossOf(map?.Boss ?? 0);
            var spawns = map?.Spawns ?? C.Arena.Spawns;
            if (elements.Length == 0 || elements.Length > spawns.Length)
                throw new ArgumentException($"{elements.Length} players need 1..{spawns.Length} spawns");
            Players = new PlayerState[elements.Length];
            for (int i = 0; i < Players.Length; i++)
            {
                var el = C.ElementOf(elements[i]) ?? throw new ArgumentException($"Unknown element for slot {i}");
                Players[i] = new PlayerState
                {
                    Slot = i, Element = el.Element, Role = el, MaxHp = (int)el.MaxHp,
                    Pos = respawn.HasValue ? respawn.Value + new Vector2(i - (elements.Length - 1) * 0.5f, 0f) : spawns[i],
                    Hp = (int)el.MaxHp, Mana = C.Player.MaxMana,
                };
                var ch = Players[i].Character = characters != null && i < characters.Length && characters[i] != null ? characters[i] : CharacterState.Fresh(C);
                Players[i].Stats = DerivedStats.Of(el, Players[i].Character, C.Progression, C.Talisman(Players[i].Character.Talisman));
                Players[i].MaxHp = Players[i].Hp = Players[i].Stats.MaxHp;
                Players[i].Spells[0] = el.PrimarySpell; Players[i].Spells[1] = el.SecondarySpell;
                Array.Copy(ch.Loadout, Players[i].Loadout, Players[i].Loadout.Length);
                Players[i].Spells[2] = ch.SpellSlots[0]; Players[i].Spells[3] = ch.SpellSlots[1];
                if (Players[i].Loadout[0] != 0) Equip(i, Players[i].Loadout[0]);
            }
            Boss = new Enemy { Id = 0, Pos = C.Arena.BossPosition, Radius = BossRules.BodyRadius };
            if (BossRules.Policy != BossPolicy.Classic) { Brain = brain != null && brain.Boss == BossRules ? brain : Brains.Factory?.Boss(C, BossRules, seed); Brain?.NewBattle(); }
            Boss.MaxHp = Boss.Hp = (int)MathF.Round(BossRules.MaxHp * (map?.HpScale ?? 1f));
            Enemies.Add(Boss);
            Boss.NextAttackTick = startTick + Ticks.From(BossRules.FirstAttackDelay);
            if (map == null) return;
            _zonesDone = new bool[map.Zones.Length];
            RespawnPoint = respawn ?? (map.Spawns.Length > 0 ? map.Spawns[0] : Vector2.Zero);
            foreach (var pl in map.Props) { var d = C.Prop(pl.Def); if (d != null) SpawnProp(d, pl.Pos); }
            foreach (var pl in map.Chests) { var d = C.Chest(pl.Def); if (d != null) SpawnChest(d, pl.Pos, pl.Key); }
        }

        /// Adds a plain enemy (no AI yet) and returns it.
        /// An NPC that runs its archetype's behaviour from `pos` (its home for the leash).
        public Enemy SpawnEnemy(EnemyDef def, Vector2 pos)
        {
            var e = SpawnEnemy(pos, (int)MathF.Round(def.MaxHp * (Map?.HpScale ?? 1f)), def.Radius, def.Id);
            e.Def = def; e.Npc = Brains.Factory?.Npc(def, pos);
            return e;
        }

        /// Dev flag and tests: `n` NPCs on a ring 8 m from the arena centre, cycling through the content's enemies by id.
        public List<Enemy> SpawnWave(int n)
        {
            var defs = new List<EnemyDef>(C.Enemies.Values);
            defs.Sort((a, b) => a.Id.CompareTo(b.Id));
            var wave = new List<Enemy>();
            for (int i = 0; i < n && defs.Count > 0; i++)
            {
                float a = i * MathF.PI * 2f / n;
                wave.Add(SpawnEnemy(defs[i % defs.Count], new Vector2(MathF.Cos(a), MathF.Sin(a)) * 8f));
            }
            return wave;
        }

        public Enemy SpawnEnemy(Vector2 pos, int maxHp, float radius, ushort def = 0)
        {
            var e = new Enemy { Id = _nextEnemyId++, Pos = pos, Radius = radius, Hp = maxHp, MaxHp = maxHp };
            Enemies.Add(e);
            var spawn = new SimEvent { Type = EvType.EnemySpawn, A = Actor.Enemy(e.Id), P = pos, F1 = radius, F2 = maxHp, Def = def };
            if (_stepping) Emit(spawn); else _queued.Add(spawn);   // Step() clears Events, so a spawn between steps waits for the next one
            return e;
        }

        /// A breakable rock or tree at `pos` (SPEC-v2 §13.3).
        public Prop SpawnProp(PropDef def, Vector2 pos)
        {
            var pr = new Prop { Id = _nextPropId++, Def = def, Pos = pos, Radius = def.Radius, Hp = def.MaxHp };
            Props.Add(pr);
            return pr;
        }

        public const float ChestReach = 1.5f;

        /// A treasure chest (SPEC-v2 §13.4). It starts open when any player's save already lists `key`.
        public Chest SpawnChest(ChestDef def, Vector2 pos, int key)
        {
            var chest = new Chest { Key = key, Def = def, Pos = pos, Opened = Array.Exists(Players, p => p.Character.OpenedChests.Contains(key)) };
            Chests.Add(chest);
            return chest;
        }

        /// The interact intent (AC-T1): within reach, still shut, no enemy within 8 m. Every living player gets the whole
        /// loot; every player's save remembers the chest, so it never opens again.
        public Reject OpenChest(int slot, int key)
        {
            var p = Players[slot];
            if (!p.Alive) return Reject.Dead;
            Chest chest = null;   // a loop, not Find with a lambda: the AI tries once a second (AC-B5)
            foreach (var x in Chests) if (x.Key == key) { chest = x; break; }
            if (chest == null) return Reject.NoChest;
            if (chest.Opened) return Reject.AlreadyOpen;
            if (Vector2.Distance(p.Pos, chest.Pos) > ChestReach) return Reject.TooFar;
            if (EnemyNear(p)) return Reject.EnemiesNear;

            chest.Opened = true;
            var def = chest.Def;
            bool potion = def.PotionChance > 0f && _rng.NextDouble() < def.PotionChance;
            bool item = def.Item != 0 && def.ItemChance > 0f && _rng.NextDouble() < def.ItemChance;
            var flask = C.ItemOf(ItemKind.HealthPotion);
            foreach (var q in Players)
            {
                q.Character.OpenedChests.Add(key);
                if (!q.Alive) continue;
                q.Character.EarnGold((int)MathF.Round(def.Gold * q.Stats.Gold));
                if (potion && flask != null && q.Character.HealthPotions < flask.StackLimit) q.Character.HealthPotions++;
                if (item && Shop.Give(C, q.Character, def.Item, q.Element)) RefreshLoadout(q.Slot);
            }
            Announce(new SimEvent { Type = EvType.ChestOpened, Id = (uint)key, Def = def.Id, A = slot, P = chest.Pos, F1 = def.Gold,
                Code = (byte)((potion ? 1 : 0) | (item ? 2 : 0)) });
            return Reject.None;
        }

        bool EnemyNear(PlayerState p)
        {
            foreach (var e in Enemies) if (Vector2.Distance(e.Pos, p.Pos) - e.Radius <= Shop.EnemyClearance) return true;
            return false;
        }

        /// One movement step for anyone, through everything that blocks (Movement.StepWorld, shared with the client's prediction).
        public Vector2 Walk(Vector2 pos, Vector2 velocity, float radius, bool npc = false)
            => Movement.StepWorld(pos, velocity, Dt, radius, npc, C.Arena, Map, BattleStarted, Boss.Pos, BossRules.BodyRadius, Props, Walls);

        /// A player's walking speed now (m/s): the snapshot carries it for the client's prediction (T75). MovePlayer
        /// multiplies the factors into the input one by one, as it always has (the golden replays); with a factor other
        /// than 1 the client's single product can differ in the last bit, which the next snapshot corrects.
        public float WalkSpeed(PlayerState p) => p.Role.Speed * p.Statuses.SpeedMultiplier() * p.Stats.Speed;

        /// Where the next steps cannot be foreseen from the input alone: a push or pull, frozen ground, the arena wind, and
        /// a fallen player, who comes back where the server says (a teammate's hand, a checkpoint). The client follows the
        /// server instead of predicting (SPEC-v3 §11).
        public bool Unpredictable(PlayerState p) => !p.Alive || p.IsDisplaced(Tick) || IceGrip > 0f || _windTurn >= 0;

        /// A dash's speed (m/s): its distance over its time, half again on frozen ground. The client's prediction (T76)
        /// uses it too, so a predicted dash goes exactly where the server's does.
        public static float DashSpeed(PlayerStatsDef player, float grip) => player.DashDistance * (grip > 0f ? IceDash : 1f) / Math.Max(Dt, player.DashDuration);

        /// The way a dash goes (T126): the way it was pressed (InputIntent.DashDir), else (none: the AI) along the move,
        /// standing the way the player faces. The client's prediction starts its dashes the same way.
        public static Vector2 DashWay(Vector2 pressed, Vector2 move, Vector2 facing) => pressed != Vector2.Zero ? pressed : Geo.SafeNormalize(move, facing);

        /// Only players break props (AC-D1). The tick Hp reaches 0 it stops blocking and pays its loot (AC-D2).
        void DamageProp(Prop pr, float amount, int sourceSlot)
        {
            if (pr.Dead || sourceSlot < 0 || amount <= 0f) return;
            pr.Hp -= amount;
            if (pr.Hp > 0f) return;
            pr.Dead = true;
            var def = pr.Def;
            int gold = def.GoldChance > 0f && _rng.NextDouble() < def.GoldChance ? def.Gold : 0;
            bool potion = def.PotionChance > 0f && _rng.NextDouble() < def.PotionChance;
            var flask = C.ItemOf(ItemKind.HealthPotion);
            foreach (var p in Players)
            {
                if (!p.Alive) continue;
                p.Character.EarnGold((int)MathF.Round(gold * p.Stats.Gold));
                if (potion && flask != null && p.Character.HealthPotions < flask.StackLimit) p.Character.HealthPotions++;
            }
            Emit(new SimEvent { Type = EvType.PropBroken, Id = pr.Id, Def = def.Id, P = pr.Pos, F1 = gold, Code = (byte)(potion ? 1 : 0) });
        }

        /// Puts a weapon in the player's hands: its two spells become the mouse spells (0 = the element's own).
        /// Unknown ids are ignored. Ends any channel and combo.
        public void Equip(int slot, ushort weaponId)
        {
            var w = C.Weapon(weaponId);
            if (w == null) return;
            var p = Players[slot];
            EndChannel(p);
            p.ChargeSpell = 0;   // a charge in progress is dropped (mana already spent)
            p.Weapon = w;
            (p.Spells[0], p.Spells[1]) = C.MouseSpells(w.Id, p.Element);
            for (int i = 0; i < 2; i++) p.CooldownEnd[i] = p.SpellCooldowns.TryGetValue(p.Spells[i], out var end) ? end : 0;
            p.ComboSpell = 0;
        }

        /// Draws another loadout weapon (SPEC-v2 §3.2): 0.15 s during which nothing can be cast; a channel ends.
        void TrySwitch(PlayerState p, int slot)
        {
            if (slot < 0 || slot >= p.Loadout.Length || p.Loadout[slot] == 0)
            {
                if (slot != p.LastRejectedSlot) RejectEv(p.Slot, Reject.BadSlot, (ushort)slot);   // once per request, not every tick
                p.LastRejectedSlot = slot;
                return;
            }
            p.LastRejectedSlot = -1;
            p.ActiveSlot = slot;
            p.SwitchEnd = Tick + Ticks.From(C.Player.WeaponSwitchTime);
            Equip(p.Slot, p.Loadout[slot]);
        }

        /// The Phoenix Rune's return (code 0) or a teammate's (1): a share of max HP and a short invulnerability, where the player fell.
        void Revive(PlayerState p, byte code = 0)
        {
            p.ReviveTick = 0;
            p.Alive = true; p.DamageAcc = 0f;
            p.Hp = Math.Max(1, (int)MathF.Round(p.MaxHp * C.Player.ReviveHp));
            p.InvulnerableEnd = Tick + Ticks.From(C.Player.ReviveInvulnerable);
            Emit(new SimEvent { Type = EvType.Revive, A = p.Slot, P = p.Pos, F1 = p.Hp, Code = code });
        }

        /// A teammate's revive (SPEC-v2 §5.4, Should): one standing by the fallen player for RescueTime lifts it;
        /// a hit on the one standing by starts the count again.
        void StepRescue(PlayerState p)
        {
            PlayerState by = null;
            foreach (var q in Players) if (q != p && q.Alive && Vector2.Distance(q.Pos, p.Pos) <= C.Player.RescueRange) by = q;
            if (by == null) { p.RescueStart = 0; return; }
            if (p.RescueStart == 0 || by.HurtTick >= p.RescueStart) p.RescueStart = Tick;
            if (Tick - p.RescueStart >= Ticks.From(C.Player.RescueTime)) { p.RescueStart = 0; Revive(p, 1); }
        }

        /// After an equip intent: the sim takes the character's weapon slots and E/R spells (cooldowns carry over).
        public void RefreshLoadout(int slot)
        {
            var p = Players[slot]; var ch = p.Character;
            Array.Copy(ch.Loadout, p.Loadout, p.Loadout.Length);
            p.Spells[2] = ch.SpellSlots[0]; p.Spells[3] = ch.SpellSlots[1];
            for (int i = 2; i < 4; i++) p.CooldownEnd[i] = p.SpellCooldowns.TryGetValue(p.Spells[i], out var end) ? end : 0;
            ushort inHand = p.Loadout[p.ActiveSlot];
            if (inHand == (p.Weapon?.Id ?? 0)) return;
            if (inHand != 0) { Equip(slot, inHand); return; }
            EndChannel(p); p.Weapon = null; p.ComboSpell = 0;   // the slot was emptied: the element's own spells
            (p.Spells[0], p.Spells[1]) = C.MouseSpells(0, p.Element);
            for (int i = 0; i < 2; i++) p.CooldownEnd[i] = p.SpellCooldowns.TryGetValue(p.Spells[i], out var end) ? end : 0;
        }

        /// The F/G intent: a potion restores a share of max health or mana. It is not the caster's spell, so it
        /// heals Water too (SPEC-v2 Assumption 4). The Phoenix Rune is passive and cannot be used.
        public Reject UseItem(int slot, ItemKind kind)
        {
            var p = Players[slot];
            if (!p.Alive) return Reject.Dead;
            var def = C.ItemOf(kind);
            if (kind == ItemKind.Phoenix || def == null || p.Character.Count(kind) <= 0) return Reject.NoItem;
            if (kind == ItemKind.HealthPotion)
            {
                int before = p.Hp;
                p.Hp = Math.Min(p.MaxHp, p.Hp + (int)MathF.Round(p.MaxHp * def.Amount));
                p.Character.HealthPotions--;
                Announce(new SimEvent { Type = EvType.Heal, A = p.Slot, B = p.Slot, Def = def.Id, F1 = p.Hp - before, F2 = p.Hp, P = p.Pos });
            }
            else
            {
                p.Mana = Math.Min(C.Player.MaxMana, p.Mana + C.Player.MaxMana * def.Amount);
                p.Character.ManaPotions--;
            }
            return Reject.None;
        }

        /// The purchase intent at the arena's altar: the player's own place and the nearest enemy decide (AC-S1).
        public Reject Buy(int slot, ushort id)
        {
            var p = Players[slot];
            if (!p.Alive) return Reject.Dead;
            var r = Map == null ? Shop.Buy(C, p.Character, C.Arena.Shop, id, p.Pos, C.Arena.Altar, EnemyNear(p), p.Element)
                                : Shop.Buy(C, p.Character, Map.Shop, id, p.Pos, Map.Altar, EnemyNear(p), p.Element);
            if (r == Reject.None && C.Talisman(id) != null) RefreshStats(slot);   // worn at once
            if (r == Reject.None && C.Weapon(id) != null) RefreshLoadout(slot);   // T49: a weapon that took a slot is in hand at once
            return r;
        }

        /// An event raised from outside Step (intents, debug flags) goes out with the next step.
        void Announce(SimEvent e) { if (_stepping) Emit(e); else _queued.Add(e); }

        /// XP for one player (loot, debug flag): as many levels as it covers, then new stats and a LevelUp event.
        public void GrantXp(int slot, int amount)
        {
            var p = Players[slot];
            if (p.Character.AddXp(C.Progression, amount) == 0) return;
            RefreshStats(slot);
            Announce(new SimEvent { Type = EvType.LevelUp, A = slot, Code = (byte)p.Character.Level, F1 = p.MaxHp, P = p.Pos });
        }

        /// After a level-up or a stat allocation: new multipliers; max HP changes and current HP moves with it.
        public void RefreshStats(int slot)
        {
            var p = Players[slot];
            int old = p.MaxHp;
            p.Stats = DerivedStats.Of(p.Role, p.Character, C.Progression, C.Talisman(p.Character.Talisman));
            p.MaxHp = p.Stats.MaxHp;
            if (p.Alive) p.Hp = Math.Clamp(p.Hp + p.MaxHp - old, 1, p.MaxHp);
        }

        void SetCooldown(PlayerState p, int index, float seconds)
        {
            uint end = Tick + Ticks.From(seconds * p.Stats.Cooldown);
            p.CooldownEnd[index] = end;
            p.SpellCooldowns[p.Spells[index]] = end;
        }

        Enemy EnemyOf(int actor) { int id = Actor.EnemyId(actor); return Enemies.Find(e => e.Id == id); }

        /// Input that has not been refreshed for this long is treated as released (no running or channelling on after a stall).
        public const uint InputHoldTicks = 10;

        public void SetInput(int slot, in InputIntent intent)
        {
            var p = Players[slot];
            // Press counters are client-lifetime counters: the first intent of a battle is only a baseline, otherwise
            // presses from the lobby or a previous match would fire a phantom cast/dash on the first tick.
            if (!p.HasInput) { p.LastCastPresses = intent.CastPresses; p.LastDashPresses = intent.DashPresses; }
            p.Input = intent; p.HasInput = true; p.InputTick = Tick; p.Held = false;
        }

        /// This tick the player's intent has not come (MatchServer's queue is empty, T76): the player takes no step and a
        /// dash waits a tick, so the late intent, when it comes, is walked as the client predicted it. Anything else the
        /// last intent holds (an aim, a held spell) goes on; another hand's SetInput this tick undoes it.
        public void Hold(int slot) => Players[slot].Held = true;

        /// Another hand takes the slot over (the AI for a person who dropped out, or that person coming back): what the
        /// last one ordered stops, and the next intent is a baseline for the press counters again.
        public void ReleaseInput(int slot) { Players[slot].Input = default; Players[slot].HasInput = false; }

        /// What somebody who was not there needs to draw the level as it stands (a client that comes back, SPEC-v3
        /// §3.3): a spawn for every NPC alive, where it is now, and every broken prop, with no loot to show again.
        /// The boss, the chests and the players are published as state; whatever is in flight is gone in a moment.
        public List<SimEvent> Recap()
        {
            var recap = new List<SimEvent>();
            foreach (var e in Enemies)
                if (e != Boss) recap.Add(new SimEvent { Type = EvType.EnemySpawn, Tick = Tick, A = Actor.Enemy(e.Id), P = e.Pos, F1 = e.Radius, F2 = e.MaxHp, Def = e.Def?.Id ?? 0 });
            // A broken prop is forgotten at the end of its tick: the broken ones are the ids no longer standing.
            var standing = new HashSet<uint>();
            foreach (var pr in Props) if (!pr.Dead) standing.Add(pr.Id);
            for (uint id = 1; id < _nextPropId; id++)
                if (!standing.Contains(id)) recap.Add(new SimEvent { Type = EvType.PropBroken, Tick = Tick, Id = id });
            return recap;
        }

        public void Step()
        {
            Events.Clear();
            Brain?.Rewarded.Clear();
            _resolvedThisTick.Clear();
            if (Outcome != Outcome.None) return;
            Tick++;
            _stepping = true;
            foreach (var q in _queued) Emit(q);
            _queued.Clear();
            foreach (var p in Players) ApplyInput(p);           // 1
            StepWind();                                         // 1b the arena wind (this boss's signature)
            foreach (var p in Players) MovePlayer(p);           // 2
            MoveEnemies();                                      // 2b (pushed enemies)
            StepLevel();                                        // 2c encounters, checkpoints, the arena gate
            if (BattleStarted) StepBoss();                      // 3 (+ boss spawns)
            foreach (var e in Enemies) e.Npc?.Step(this, e);    // 3b NPCs
                                                                // 4 player spawns happened in ApplyInput
            ClashProjectiles();                                 // 5
            MoveProjectiles();                                  // 6
            StepBeams();                                        // 7
            StepAreasRingsWalls();                              // 8
            StepStatuses();                                     // 9
            WakeGroups();                                       // 9b
            ResolveDeathsAndOutcome();                          // 10
            RegenMana();                                        // 11
            if (BattleStarted)
            {
                Brain?.Step(this);                              // 11b telemetry, 11c rewards
            }
            RemoveDead();                                       // 12
            _stepping = false;
        }

        // ---------- players ----------

        void ApplyInput(PlayerState p)
        {
            if (!p.Alive || !p.HasInput) return;
            if (Tick - p.InputTick > InputHoldTicks) { p.Input.Move = Vector2.Zero; p.Input.HeldSpell = 0; }
            ref InputIntent input = ref p.Input;
            p.Aim = p.Pos + Movement.ClampInside(input.Aim - p.Pos, IntentGate.MaxAimDistance);   // around the player: levels run far from the origin
            p.Facing = Geo.SafeNormalize(input.Aim - p.Pos, p.Facing);

            if (input.DashPresses != p.LastDashPresses)
            {
                p.LastDashPresses = input.DashPresses;
                if (Tick < p.DashCooldownEnd) RejectEv(p.Slot, Reject.Cooldown, 0);
                else
                {
                    p.DashDir = DashWay(input.DashDir, input.Move, p.Facing);
                    p.DisplaceEnd = 0;                                  // a dash breaks out of a push/pull
                    p.DashEnd = Tick + Ticks.From(C.Player.DashDuration);
                    p.InvulnerableEnd = Tick + Ticks.From(C.Player.DashInvulnerable);
                    p.DashCooldownEnd = Tick + Ticks.From(C.Player.DashCooldown);
                    Emit(new SimEvent { Type = EvType.Dash, A = p.Slot, P = p.Pos, V = p.DashDir, T1 = p.DashEnd, T2 = p.DashCooldownEnd });
                    Brain?.OnDash(Tick, p.Slot);
                }
            }

            if (input.WeaponSlot != p.ActiveSlot) TrySwitch(p, input.WeaponSlot);

            ushort held = input.HeldSpell;
            int index = held == 0 ? -1 : Array.IndexOf(p.Spells, held);
            if (held != 0 && index < 0 && held != p.LastRejectedHeld)   // report once per change, not every tick
                RejectEv(p.Slot, C.Spell(held) == null ? Reject.UnknownSpell : Reject.SpellNotOwned, held);
            p.LastRejectedHeld = index < 0 ? held : (ushort)0;

            if (p.ChannelSpell != 0 && held != p.ChannelSpell) EndChannel(p);
            if (p.ChargeSpell != 0 && (held != p.ChargeSpell || Tick - p.ChargeStart >= Ticks.From(C.Spell(p.ChargeSpell).ChargeMax)))
                ReleaseCharge(p);

            if (input.CastPresses != p.LastCastPresses)
            {
                p.LastCastPresses = input.CastPresses;
                if (index >= 0) TryCast(p, index);
            }
        }

        void MovePlayer(PlayerState p)
        {
            bool held = p.Held;
            p.Held = false;
            if (!p.Alive) return;
            Vector2 velocity;
            float grip = IceGrip;
            if (p.IsDashing(Tick))
            {
                if (held) { p.DashEnd++; return; }   // the dash waits for its intent (T76)
                velocity = p.DashDir * DashSpeed(C.Player, grip);
            }
            else if (Tick > p.DisplaceStart && Tick <= p.DisplaceEnd) { p.Pos = DisplaceStep(p.Pos, ref p.DisplaceEnd, p.DisplaceVel, C.Player.Radius, npc: false); return; }
            else
            {
                Vector2 want = (p.HasInput && !held ? p.Input.Move : Vector2.Zero) * p.Role.Speed * p.Statuses.SpeedMultiplier() * p.Stats.Speed;
                Vector2 turn = want - p.Vel; float len = turn.Length(), step = grip * Dt;
                p.Vel = grip <= 0f || len <= step ? want : p.Vel + turn * (step / len);   // on ice the velocity only turns so fast
                velocity = p.Vel;
            }
            if (_windTurn >= 0) velocity += WindDir * WindSpeed;   // drag, through the same Walk a push takes
            // note: only the boss body blocks players; NPC bodies join when NPCs move (T18)
            p.Pos = Walk(p.Pos, velocity, C.Player.Radius);
        }

        void RegenMana()
        {
            foreach (var p in Players)
                if (p.Alive && p.ChannelSpell == 0) p.Mana = Math.Min(C.Player.MaxMana, p.Mana + C.Player.ManaRegen * Dt);
        }

        // ---------- damage ----------

        /// Plan 4.1. Returns whole hit points removed this call.
        int DamagePlayer(PlayerState p, float raw, Element element, int source, ushort def)
        {
            if (!p.Alive || raw <= 0f || p.IsInvulnerable(Tick)) return 0;
            if (Actor.IsEnemy(source) && Map != null) raw *= Map.DamageScale;   // the level's difficulty (T45)
            float affinity = C.Affinity.Of(element, p.Element);
            float amount = Damage.Compute(raw, Resistances.Of(C.Player.Resist, element) * affinity, p.Statuses.DamageTakenMultiplier()) * p.Role.DamageTaken;
            if (element != Element.None && element == p.Stats.Resist) amount *= 1f - p.Stats.ResistCut;   // a talisman's ward (T47)
            amount = p.Statuses.Absorb(amount);
            int whole = Damage.Accumulate(ref p.DamageAcc, amount);
            if (whole <= 0) return 0;
            p.Hp = Math.Max(0, p.Hp - whole);
            p.HurtTick = Tick;
            if (source == Actor.Boss) Brain?.OnPlayerDamaged(whole);
            Emit(new SimEvent { Type = EvType.Damage, A = p.Slot, B = source, Def = def, F1 = whole, F2 = p.Hp, P = p.Pos, Code = Damage.Mark(affinity) });
            return whole;
        }

        int DamageEnemy(Enemy e, float raw, Element element, int sourceSlot, ushort def)
        {
            if (raw <= 0f || e.Hp <= 0 || e.Transitioning || (e == Boss && (!BattleStarted || Burrowed))) return 0;   // a sleeping or buried boss cannot be hurt
            bool crit = false;
            if (sourceSlot >= 0)
            {
                var by = Players[sourceSlot];
                raw *= by.Role.DamageOut * by.Statuses.DamageDealtMultiplier() * (C.Spell(def)?.Family == SpellFamily.Melee ? by.Stats.Melee : by.Stats.Spell);
                if (by.Stats.Crit > 0f && _rng.NextDouble() < by.Stats.Crit) { raw *= C.Progression.CritMultiplier; crit = true; }   // no draw at 0 Luck: v1 seeds replay
            }
            float[] resist = e == Boss ? Phase.Resist : e.Resist;
            float affinity = C.Affinity.Of(element, e == Boss ? Phase.Element : e.Def?.Element ?? Element.None);   // SPEC-v3 §5.1: on top of the resist, inside its clamp
            float amount = Damage.Compute(raw, Resistances.Of(resist, element) * affinity, e.Statuses.DamageTakenMultiplier());
            int whole = Damage.Accumulate(ref e.DamageAcc, amount);
            if (whole <= 0) return 0;
            e.Hp = Math.Max(0, e.Hp - whole);
            if (e == Boss) Brain?.OnBossDamaged(this, whole, sourceSlot, def);
            if (sourceSlot >= 0)
            {
                var src = Players[sourceSlot];
                src.DamageDealt += whole;
                src.RecentDamage.Enqueue((Tick, whole));
                if (src.Alive) e.Npc?.Provoke(sourceSlot);   // hurt from beyond its Aggro, it still turns (SPEC-v4 §3.1)
            }
            Emit(new SimEvent { Type = EvType.Damage, A = Actor.Enemy(e.Id), B = sourceSlot, Def = def, F1 = whole, F2 = e.Hp, P = e.Pos, Code = (byte)((crit ? Damage.Crit : 0) | Damage.Mark(affinity)) });
            return whole;
        }

        void HealPlayer(PlayerState p, float amount, int source, ushort def)
        {
            if (!p.Alive || p.Hp <= 0 || amount <= 0f || p.Hp >= p.MaxHp) return;   // a lethal hit this tick is final
            if (source >= 0)
            {
                amount *= Players[source].Stats.Spell;   // Magic also strengthens healing
                var healer = Players[source].Role;
                if (source == p.Slot) { if (!healer.SelfHeal) return; }
                else amount *= healer.HealOthers;
            }
            int whole = Damage.Accumulate(ref p.HealAcc, amount);
            if (whole <= 0) return;
            int before = p.Hp;
            p.Hp = Math.Min(p.MaxHp, p.Hp + whole);
            if (source >= 0) Players[source].HealingDone += p.Hp - before;
            Emit(new SimEvent { Type = EvType.Heal, A = p.Slot, B = source, Def = def, F1 = p.Hp - before, F2 = p.Hp, P = p.Pos });
        }

        void ApplyStatus(ushort statusId, Element element, int target, int source, float scale = 1f)
        {
            var def = C.Status(statusId);
            if (def == null) return;
            if (scale != 1f) def = Scaled(def, scale);
            if (Actor.IsEnemy(target)) { var e = EnemyOf(target); if (e == null || e.Transitioning) return; e.Statuses.Apply(def, element, Tick, source); }
            else { var p = Players[target]; if (!p.Alive) return; p.Statuses.Apply(def, element, Tick, source); }
            Emit(new SimEvent { Type = EvType.Status, A = target, B = source, Def = statusId, T1 = Tick + Ticks.From(def.Duration) });
        }

        void StepStatuses()
        {
            foreach (var p in Players)
            {
                if (!p.Alive) continue;
                foreach (var s in p.Statuses.Items.ToArray())
                    if (s.Kind == StatusKind.DamageOverTime) DamagePlayer(p, s.Magnitude * Dt, s.Element, s.Source, s.Id);
                p.Statuses.Expire(Tick);
            }
            foreach (var e in Enemies)
            {
                foreach (var s in e.Statuses.Items.ToArray())
                    if (s.Kind == StatusKind.DamageOverTime) DamageEnemy(e, s.Magnitude * Dt, s.Element, s.Source, s.Id);
                e.Statuses.Expire(Tick);
            }
        }

        /// Same status at a fraction of its effect: pools and damage scale, multipliers move toward 1.
        static StatusDef Scaled(StatusDef d, float k) => new()
        {
            Id = d.Id, Key = d.Key, Kind = d.Kind, Duration = d.Duration,
            Magnitude = d.Kind == StatusKind.Absorb || d.Kind == StatusKind.DamageOverTime ? d.Magnitude * k : 1f + (d.Magnitude - 1f) * k,
        };

        // ---------- lava (SPEC-v2 §6.2, the Magma Titan's signature) ----------

        /// How far from the arena's centre the ground is still safe: the phase's lava creeps in from the rim at LavaSpeed
        /// and stops at LavaMin. Clients draw it from the same rule, timed from the phase's start.
        public static float LavaRadius(BossPhaseDef ph, float arena, float seconds) =>
            ph.LavaSpeed <= 0f ? arena : Math.Max(Math.Min(ph.LavaMin, arena), arena - ph.LavaSpeed * seconds);

        public float SafeRadius => BattleStarted && !Boss.Transitioning ? LavaRadius(Phase, ArenaRadius, (Tick - _phaseStart) * Dt) : ArenaRadius;
        float ArenaRadius => Map != null ? Map.ArenaRadius : C.Arena.Radius;
        uint _phaseStart;   // the tick the boss's current phase began

        /// Once a second the lava burns every living player standing in it (no boss reward: it is the ground, not an attack).
        void StepLava()
        {
            if (Phase.LavaSpeed <= 0f || Tick % SimConstants.TickRate != 0) return;
            float safe = SafeRadius;
            foreach (var p in Players)
                if (p.Alive && p.Pos.Length() > safe) DamagePlayer(p, Phase.LavaDamage, Element.Fire, Actor.None, 0);
        }

        // ---------- frozen ground (SPEC-v2 §6.2, the Frost Giant's signature) ----------

        public const float IceDash = 1.5f;
        /// The current phase's ice grip in m/s² once the battle is on (0: dry ground).
        public float IceGrip => BattleStarted ? Phase.Ice : 0f;

        // ---------- arena wind (SPEC-v2 §6.2, the Storm Monolith's signature) ----------

        public Vector2 WindDir { get; private set; }
        /// Drag in m/s now: the current phase's wind.
        public float WindSpeed => BossRules.Phases[Math.Clamp(Boss.Phase, 1, BossRules.Phases.Length) - 1].Wind;
        uint _windStart; int _windTurn = -1; float _windSent = -1f;

        /// Turns every WindPeriod from the battle's start; an event goes out on every turn and every change of strength.
        void StepWind()
        {
            if (!BattleStarted || BossRules.WindPeriod <= 0f || WindSpeed <= 0f)
            {
                if (_windTurn >= 0) { _windTurn = -1; _windSent = 0f; Emit(new SimEvent { Type = EvType.Wind, V = WindDir, F1 = 0f }); }   // still air
                return;
            }
            if (_windTurn < 0) _windStart = Tick;
            int turn = (int)((Tick - _windStart) / Ticks.From(BossRules.WindPeriod));
            if (turn == _windTurn && WindSpeed == _windSent) return;
            if (turn != _windTurn) WindDir = Geo.Dir((BossRules.WindStartDeg + turn * BossRules.WindTurnDeg) * Geo.Deg2Rad);
            _windTurn = turn; _windSent = WindSpeed;
            Emit(new SimEvent { Type = EvType.Wind, V = WindDir, F1 = WindSpeed });
        }

        // ---------- level (SPEC-v2 §13.1): encounters, checkpoints, the arena gate ----------

        void StepLevel()
        {
            if (Map == null) return;
            for (int z = 0; z < Map.Zones.Length; z++)
            {
                var zone = Map.Zones[z];
                if (_zonesDone[z] || !AnyPlayerWithin(zone.Center, zone.Kind == ZoneKind.Checkpoint ? zone.Radius : Map.SpawnDistance)) continue;
                _zonesDone[z] = true;
                if (zone.Kind == ZoneKind.Checkpoint) ReachCheckpoint(zone.Center);
                else SpawnGroup(z);
            }
            if (Map.Shop != 0 && !_altarReached && AnyPlayerWithin(Map.Altar, Shop.AltarReach)) { _altarReached = true; ReachCheckpoint(Map.Altar); }
            if (!BattleStarted && AnyAlive() && Array.TrueForAll(Players, p => !p.Alive || p.Pos.Length() <= Map.ArenaRadius - C.Player.Radius))
                StartBattle();
        }

        bool AnyPlayerWithin(Vector2 at, float radius) => Array.Exists(Players, p => p.Alive && Vector2.Distance(p.Pos, at) <= radius);

        /// An encounter's NPCs on a ring halfway out from its centre (never past MaxNpcs alive), marked with its index.
        void SpawnGroup(int z)
        {
            var zone = Map.Zones[z];
            for (int i = 0; i < zone.Enemies.Length && Enemies.Count - 1 < MaxNpcs; i++)
            {
                var def = C.Enemy(zone.Enemies[i]);
                if (def == null) continue;
                float a = i * MathF.PI * 2f / zone.Enemies.Length;
                SpawnEnemy(def, zone.Center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * zone.Radius * 0.5f).Group = z;
            }
        }

        /// An NPC with a living target wakes the untargeted NPCs of its encounter onto that player (SPEC-v4 §3.1). No allocation.
        // note: n² over the living NPCs (≤ MaxNpcs, and the inner loop only for one with a target); a per-group table if that grows
        void WakeGroups()
        {
            for (int i = 0; i < Enemies.Count; i++)
            {
                var e = Enemies[i];
                if (e.Group < 0 || e.Hp <= 0 || e.Npc == null || e.Npc.Target < 0 || !Players[e.Npc.Target].Alive) continue;
                for (int j = 0; j < Enemies.Count; j++)
                {
                    var o = Enemies[j];
                    if (o.Group == e.Group && o.Hp > 0 && o.Npc != null && o.Npc.Target < 0) o.Npc.Provoke(e.Npc.Target);
                }
            }
        }

        void ReachCheckpoint(Vector2 at)
        {
            CheckpointsReached++; RespawnPoint = at;
            Emit(new SimEvent { Type = EvType.Checkpoint, P = at });
        }

        /// Every living player is in the ring (SPEC-v2 §6.1): the gate closes, the boss wakes, nothing but the boss stays
        /// in the arena (AC-M7) and the fallen are brought in.
        void StartBattle()
        {
            BattleStarted = true;
            _phaseStart = Tick;
            _windTurn = -1;   // the wind starts with the battle
            Boss.NextAttackTick = Tick + Ticks.From(BossRules.FirstAttackDelay);
            for (int i = Enemies.Count - 1; i >= 0; i--)
            {
                var e = Enemies[i];
                if (e == Boss || e.Summoned || e.Pos.Length() >= Map.ArenaRadius + e.Radius) continue;
                Enemies.RemoveAt(i);
                Emit(new SimEvent { Type = EvType.Death, A = Actor.Enemy(e.Id), P = e.Pos, Code = 1 });
            }
            foreach (var p in Players) if (!p.Alive) p.Pos = C.Arena.Spawns[p.Slot % C.Arena.Spawns.Length];
            Emit(new SimEvent { Type = EvType.ArenaSealed, P = Map.Gate });
        }

        // ---------- outcome ----------

        void ResolveDeathsAndOutcome()
        {
            foreach (var p in Players)
            {
                if (p.ReviveTick != 0 && Tick >= p.ReviveTick) Revive(p);
                if (p.Alive && p.Hp <= 0)
                {
                    p.Alive = false;
                    EndChannel(p);
                    p.Statuses.Clear();
                    Emit(new SimEvent { Type = EvType.Death, A = p.Slot, P = p.Pos });
                    if (p.Character.Phoenix > 0) { p.Character.Phoenix--; p.ReviveTick = Tick + Ticks.From(C.Player.ReviveDelay); }   // AC-S2
                }
                if (!p.Alive && p.ReviveTick == 0) StepRescue(p);
            }

            for (int i = Enemies.Count - 1; i >= 0; i--)
            {
                var e = Enemies[i];
                if (e == Boss || e.Hp > 0) continue;
                Enemies.RemoveAt(i);
                // Loot (AC-E1): every living player gets all of it; summons give XP but no gold (SPEC-v2 §13.2).
                var def = e.Def;
                float pay = Map?.HpScale ?? 1f;   // a tougher level pays in proportion (T45)
                int gold = def == null || e.Summoned ? 0 : (int)MathF.Round(def.Gold * pay), xp = (int)MathF.Round((def?.Xp ?? 0) * pay);
                bool drop = def != null && def.Drop != 0 && !e.Summoned && _rng.NextDouble() < def.DropChance;   // an elite's weapon (T47); no draw otherwise: old seeds replay
                foreach (var p in Players)
                {
                    if (!p.Alive) continue;
                    p.Character.EarnGold((int)MathF.Round(gold * p.Stats.Gold));   // Luck: more gold
                    GrantXp(p.Slot, xp);
                    if (drop && Shop.Give(C, p.Character, def.Drop, p.Element)) RefreshLoadout(p.Slot);
                }
                Emit(new SimEvent { Type = EvType.Death, A = Actor.Enemy(e.Id), P = e.Pos, Def = def?.Id ?? 0, F1 = gold, F2 = xp, Code = (byte)(drop ? 2 : 0) });
            }

            // Single evaluation per tick; boss death has priority over a simultaneous team wipe (plan 3.9).
            if (Boss.Hp <= 0) { DespawnSummoned(); Finish(Outcome.Victory); return; }
            if (!AnyAlive() && !Array.Exists(Players, p => p.ReviveTick != 0)) { Finish(Outcome.Defeat); return; }   // a rune still burning is not a wipe

            if (!Boss.Transitioning && Boss.Phase < BossRules.Phases.Length && Boss.Hp <= Boss.MaxHp * BossRules.Phases[Boss.Phase].AtFraction)
                BeginPhaseTransition();
        }

        void Finish(Outcome outcome)
        {
            Outcome = outcome;
            foreach (var p in Players) EndChannel(p);
            foreach (var b in Beams.ToArray()) EndBeam(b);   // boss beams too, so no stale beam survives the result
            Emit(new SimEvent { Type = EvType.Result, Code = (byte)outcome, F1 = Players[0].DamageDealt, F2 = Players.Length > 1 ? Players[1].DamageDealt : 0f });
        }

        void RemoveDead()
        {
            Projectiles.RemoveAll(x => x.Dead);
            Rings.RemoveAll(x => x.Dead);
            Walls.RemoveAll(x => x.Dead);
            Props.RemoveAll(x => x.Dead);
            uint window = Ticks.From(BossRules.ThreatWindow);
            foreach (var p in Players)
                while (p.RecentDamage.Count > 0 && p.RecentDamage.Peek().tick + window < Tick) p.RecentDamage.Dequeue();
        }

        // ---------- helpers ----------

        uint NextId() => _nextId++;
        void Emit(SimEvent e) { e.Tick = Tick; Events.Add(e); }
        void RejectEv(int slot, Reject reason, ushort def) => Emit(new SimEvent { Type = EvType.Reject, A = slot, Code = (byte)reason, Def = def });

        bool IsTargetable(PlayerState p) => p.Alive && !p.IsInvulnerable(Tick);

        // ---------- NPC actions (an IEnemyBrain decides, the sim applies) ----------

        /// The closest living, hittable player within `range`, or -1.
        public int NearestTargetable(Vector2 from, float range)
        {
            int best = -1; float bestD = range;
            for (int i = 0; i < Players.Length; i++)
            {
                float d = Vector2.Distance(Players[i].Pos, from);
                if (IsTargetable(Players[i]) && d <= bestD) { best = i; bestD = d; }
            }
            return best;
        }

        /// Clients draw the telegraph from this: where it aims and when it lands. The strike is locked here (Enemy.Strike).
        public void NpcAnnounce(Enemy e, Vector2 dir, uint attackTick)
        {
            e.Strike = NpcStrikeShape(e.Def, e.Pos, dir);
            Emit(new SimEvent { Type = EvType.NpcWindup, A = Actor.Enemy(e.Id), Def = e.Def.Id, P = e.Pos, V = dir, T1 = attackTick });
        }

        /// What a swing or a charge from `pos` along `dir` covers (SPEC-v4 §5.1): a melee NPC's strip is its lunge (Lunge,
        /// its body wide), then its arc at the lunge's end (Reach from its surface, ArcDeg wide); a charger's strip is its
        /// charge (ChargeDistance), ended by its body's front. The sim hits by it, the client draws it, the AI reads it
        /// (Danger). A ranged NPC's shot is its projectile: no strike.
        public static NpcStrike NpcStrikeShape(EnemyDef def, Vector2 pos, Vector2 dir) => def.Archetype switch
        {
            Archetype.Melee => new NpcStrike(pos, dir, def.Lunge, def.Radius, def.Radius + def.Reach, def.ArcDeg * 0.5f * Geo.Deg2Rad),
            Archetype.Charger => new NpcStrike(pos, dir, def.ChargeDistance, def.Radius, def.Radius, MathF.PI * 0.5f),
            _ => default,
        };

        public bool NpcHit(Enemy e, PlayerState p) => DamagePlayer(p, e.Def.Damage, e.Def.Element, Actor.Enemy(e.Id), e.Def.Id) > 0;

        /// Melee (SPEC-v4 §5.1): the NPC lunges down the strike its windup announced, and everyone whose body is on the strike
        /// is hit. The strike decides who is hit, not where the lunge stopped: it is what the players were shown.
        public void NpcSwing(Enemy e)
        {
            var s = e.Strike;
            e.Pos = Lunge(e.Pos, s.Dir, s.Length, e.Radius);
            foreach (var p in Players) if (s.Hits(p.Pos, C.Player.Radius)) NpcHit(e, p);
        }

        const float LungeStep = 0.25f, LungeGap = 0.01f;   // m: no step jumps a pillar or a wall's thickness; kept off a player's body

        /// A lunge up to `length` along `dir`, in steps through everything that blocks (Walk): it stops short of a living
        /// player's body and where the way is shut, and goes into or through neither (AC-YB5). A player it already stands
        /// in (players walk through NPCs) stops only a lunge into them.
        Vector2 Lunge(Vector2 from, Vector2 dir, float length, float radius)
        {
            float pr = C.Player.Radius, touch = radius + pr;
            foreach (var p in Players)
            {
                if (!p.Alive) continue;
                Vector2 to = p.Pos - from;
                float t = to.LengthSquared() < touch * touch ? (Vector2.Dot(to, dir) > 0f ? 0f : -1f)
                    : Geo.SweepCircle(from, from + dir * length, radius, p.Pos, pr);
                if (t >= 0f) length = MathF.Max(0f, MathF.Min(length, t * length - LungeGap));
            }
            Vector2 at = from;
            for (float done = 0f; length - done > 1e-4f; )
            {
                float step = MathF.Min(LungeStep, length - done);
                Vector2 next = Walk(at, dir * (step / Dt), radius, npc: true);
                foreach (var p in Players)   // pushed aside into someone, or deeper into one it stands in
                    if (p.Alive && Vector2.Distance(next, p.Pos) < MathF.Min(touch, Vector2.Distance(at, p.Pos))) return at;
                bool shut = Vector2.Distance(at, next) < step * 0.5f;
                at = next; done += step;
                if (shut) break;
            }
            return at;
        }

        public void NpcShoot(Enemy e, Vector2 dir)
        {
            var def = e.Def;
            SpawnProjectile(Team.Boss, Actor.Enemy(e.Id), def.Id, def.Element, e.Pos + dir * (e.Radius + def.ProjectileRadius), dir,
                def.ProjectileSpeed, def.ProjectileRadius, 20f, def.Damage, 1f, def.KeepMax + 3f, 0);
        }
    }
}
