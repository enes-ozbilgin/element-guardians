using System;
using System.Collections.Generic;
using System.Numerics;
using EG.AI.BehaviorTree;
using EG.Core;

namespace EG.AI
{
    /// The AI teammate (SPEC-v2 §7, Form2): runs on the server and drives an empty player slot with the same
    /// InputIntent a person sends, so every rule (cooldown, mana, invulnerability) applies to it unchanged.
    /// Its priorities are a tree (AllyTrees): Flee (inside a telegraph or in a projectile's path) > Revive (stand by
    /// a fallen partner until it is back up) > Support (Water heals, Air shields a partner below 70 % health)
    /// > Follow (partner over 10 m away) > Fight (orbit the boss and keep firing); a ring is dashed through first.
    /// On a level before the arena seals (T46) it walks instead: keeps up with the partner along the map's waypoints,
    /// fights the NPCs in reach, stocks up on potions at the Market Altar and follows the partner into the arena.
    /// As the Leader (T20: -autoplay, CampaignSim) it is the AI player: it walks the level itself (a chest, the Market
    /// Altar, where it takes a better weapon and potions, then the arena) and fights in its Style.
    /// This class is the tree's blackboard and the leaves it calls.
    public sealed class AllyBrain : IPlayerBrain, IBlackboard
    {
        public enum Mode : byte { Fight = 0, Flee = 1, Follow = 2, Support = 3, Revive = 4 }

        /// Set by the branch that ran; a dash through a ring, or a tick spent fallen, keeps the last one.
        public Mode State { get; private set; }
        /// Ticks spent inside a boss attack's danger, and boss attacks seen: the "< 1 s per attack" measure.
        public int DangerTicks { get; private set; }
        public int AttacksSeen { get; private set; }
        /// Paths it has planned (A*, toward its partner or along its route), each a new list: the ticks AC-B5 lets its tree allocate on.
        public int Plans => _plans + (_route?.Plans ?? 0);
        public Node<AllyBrain> Tree { get; }
        /// It leads instead of following: walks the level on its own and does not keep to its partner in a fight.
        public bool Leader { get; set; }
        /// How it fights the boss (the solo ally's way is Ranged).
        public PlayStyle Style { get; set; }
        /// How slow it is to see a boss attack coming: ticks inside the danger before it steps out (0: at once).
        public int ReactionTicks { get; set; }
        /// A novice (ML data, T33): keeps firing into the boss's mirror and prism instead of holding fire while they are up.
        public bool FeedsCounters { get; set; }

        const float Orbit = 7f, FollowRange = 10f, TargetNpcRange = 9f, HuntingNpcRange = 15f, SupportBelow = 0.7f, Lookahead = 0.5f;
        const float WalkFollow = 4f, DrinkBelow = 0.4f;
        const int Potions = 3, MixedSeconds = 20;
        static readonly WeaponKind[] Sword = { WeaponKind.Sword }, Book = { WeaponKind.Book }, Both = { WeaponKind.Sword, WeaponKind.Book };
        readonly int _slot;
        AttackRun _lastRun;
        uint _seq;
        byte _presses, _dashes;
        ushort _held;
        float _orbit;
        bool _shopped;
        uint _drinkAt;
        List<Vector2> _path;
        int _next, _plans;
        LevelBot _route; MapDef _routeMap;   // the leader's way through the level
        readonly List<(Vector2 pos, float radius)> _standing = new();   // the breakables still up, for the route
        readonly Func<int, bool> _opened;
        readonly Danger _danger = new();
        bool _healer;   // aiming at one of the boss's healing minions
        int _dangerFor; // ticks in a row it has seen itself in danger

        // ---------- this tick ----------
        CombatSim _sim;
        PlayerState _me, _fallen;
        AttackRun _run;
        ushort _primary, _secondary;
        SpellDef _support;
        Vector2 _away;
        InputIntent _intent;
        /// The first other player still standing, null for none.
        internal PlayerState Partner { get; private set; }

        public uint Now => _sim.Tick;

        /// It plays the character of a person who is away (SPEC-v3 §3.3): it fights with what they have and spends
        /// nothing of theirs, neither gold nor stat points.
        public bool StandIn { get; set; }

        public AllyBrain(int slot) { _slot = slot; _orbit = slot * 2.1f; _opened = Opened; Tree = AllyTrees.Build(); }

        /// The role a teammate should take next to `player` (Fire ↔ Water, Earth ↔ Air).
        public static Element Complement(Element player) => player switch
        {
            Element.Fire => Element.Water, Element.Water => Element.Fire, Element.Earth => Element.Air, _ => Element.Earth,
        };

        static readonly Element[] Playable = { Element.Fire, Element.Water, Element.Earth, Element.Air };

        /// SPEC-v3 §5.2: the element strongest against the level's, if that beats it and is not the person's own; else the missing role.
        public static Element ElementFor(AffinityDef affinity, Element player, Element level)
        {
            Element best = Complement(player); float top = 1f;
            foreach (var e in Playable)
                if (e != player && affinity.Of(e, level) > top) { best = e; top = affinity.Of(e, level); }
            return best;
        }

        /// Where an ally's stat points go: its role's main stat.
        public static Stat FavouriteStat(Element e) => e switch { Element.Earth => Stat.Vitality, Element.Air => Stat.Agility, _ => Stat.Magic };
        public Stat PreferredStat(Element element) => FavouriteStat(element);

        public InputIntent Think(CombatSim sim)
        {
            _sim = sim; _me = sim.Players[_slot];
            _intent = new InputIntent { Seq = ++_seq, ClientTick = sim.Tick, Aim = sim.Boss.Pos };
            if (!_me.Alive) { _held = 0; _shopped = false; return Pack(); }   // back at the checkpoint: restock, as a player would
            _run = sim.Boss.Current;
            (_primary, _secondary) = sim.C.MouseSpells(_me.Weapon?.Id ?? 0, _me.Element);
            Partner = FindPartner(sim);
            _danger.Gather(sim);
            Tree.Tick(this);
            return Pack();
        }

        // ---------- every tick ----------

        internal bool ShouldDrink => _me.Character.HealthPotions > 0 && _me.Hp < _me.MaxHp * DrinkBelow && Now >= _drinkAt;

        internal Status Drink()
        {
            _sim.UseItem(_slot, ItemKind.HealthPotion);
            _drinkAt = Now + 2u * SimConstants.TickRate;
            return Status.Success;
        }

        internal Status CountAttack()
        {
            if (_run != null && _run != _lastRun) { _lastRun = _run; AttacksSeen++; }
            return Status.Success;
        }

        internal Status Aim() { _intent.Aim = Target(_sim, _me.Pos, out _healer); return Status.Success; }

        /// The style's weapon in hand: the sword for melee, the book otherwise (the slot it is in; slot 0 if it has none).
        internal Status HoldWeapon() { _intent.WeaponSlot = SlotOf(Fighting == PlayStyle.Melee ? WeaponKind.Sword : WeaponKind.Book); return Status.Success; }

        /// Never feed the boss's counters: no projectiles into its mirror, no beams into its prism (a novice does).
        internal Status Trigger()
        {
            ushort spell = Attack;
            var family = FamilyOf(spell);
            bool blocked = !FeedsCounters && _intent.Aim == _sim.Boss.Pos && (family == SpellFamily.Projectile && Uses(_run, PatternKind.Mirror)
                                                         || family == SpellFamily.Beam && Uses(_run, PatternKind.Prism));
            _held = blocked ? (ushort)0 : spell;
            if (!blocked && Now % 8 == 0) _presses++;
            return Status.Success;
        }

        // ---------- the branches ----------

        /// An expanding ring cannot be outrun: dash through it toward the boss as it arrives, invulnerable the whole way.
        internal bool RingArriving => RingNear(_sim, _me.Pos) && Now >= _me.DashCooldownEnd;

        internal Status DashThrough()
        {
            _dashes++;
            _intent.Move = Geo.SafeNormalize(_sim.Boss.Pos - _me.Pos, Vector2.Zero);
            return Status.Success;
        }

        internal bool InDanger
        {
            get
            {
                if (!_danger.Way(_sim, _me, out _away)) { _dangerFor = 0; return false; }
                return ++_dangerFor > ReactionTicks;
            }
        }

        internal Status StepOut()
        {
            State = Mode.Flee;
            if (_run != null) DangerTicks++;
            _intent.Move = _away;
            bool saveForRing = Uses(_run, PatternKind.ExpandingRing);   // the ring needs the dash more
            if (Now >= _me.DashCooldownEnd && !saveForRing && (_run == null || _run.Stage == AttackStage.Telegraph)) _dashes++;
            return Status.Success;
        }

        /// Fallen, no rune burning: stand by it (SPEC-v2 §5.4).
        internal bool PartnerDown
        {
            get
            {
                foreach (var p in _sim.Players)
                    if (p.Slot != _slot && !p.Alive && p.ReviveTick == 0) { _fallen = p; return true; }
                return false;
            }
        }

        internal Status StandBy()
        {
            State = Mode.Revive;
            if (Vector2.Distance(_me.Pos, _fallen.Pos) > _sim.C.Player.RescueRange * 0.6f) Go(_fallen.Pos - _me.Pos);
            return Status.Success;
        }

        /// A level before the arena seals (T46).
        internal bool OnLevel => _sim.Map != null && !_sim.BattleStarted;

        internal Status HoldFire()
        {
            State = Mode.Follow;
            if (!AimsAtNpc) _held = 0;   // nothing to shoot at here
            return Status.Success;
        }

        bool AimsAtNpc => _intent.Aim != _sim.Boss.Pos;
        float ToAltar => Vector2.Distance(_me.Pos, _sim.Map.Altar);

        internal bool ShouldShop => _sim.Map.Shop != 0 && !StandIn && !_shopped && !AimsAtNpc && ToAltar < 8f;

        internal Status Restock()
        {
            if (ToAltar > Shop.AltarReach - 0.5f) _intent.Move = Geo.SafeNormalize(_sim.Map.Altar - _me.Pos, Vector2.Zero);
            else if (Now % SimConstants.TickRate == 0) _shopped = !(Leader && Upgrade() || BuyPotion());   // one purchase a second
            return Status.Success;
        }

        /// The leader's way (T20): LevelBot's route, a chest, the Market Altar, then into the arena ring, shooting a
        /// breakable that stands in the way; an NPC in reach is fought from where it stands.
        internal Status Route()
        {
            if (_route == null || _routeMap != _sim.Map)   // a new route is a plan too; the old one's plans stay counted
            {
                _plans += 1 + (_route?.Plans ?? 0);
                _route = new LevelBot(_sim.Map, _sim.C.Player.Radius); _routeMap = _sim.Map;
            }
            _standing.Clear();
            foreach (var x in _sim.Props) if (!x.Dead) _standing.Add((x.Pos, x.Radius));
            bool npc = AimsAtNpc;
            var step = _route.Next(_me.Pos, _standing, _opened, npc ? _intent.Aim : (Vector2?)null);
            _intent.Move = step.Move;
            if (step.Shoot is Vector2 at && !npc) { _intent.Aim = at; _held = Attack; }
            if (step.OpenChest != 0 && Now % SimConstants.TickRate == 0) _sim.OpenChest(_slot, step.OpenChest);   // once a second until it opens
            return Status.Success;
        }

        internal bool PartnerNear
        {
            get
            {
                float inside = _sim.Map.ArenaRadius - _sim.C.Player.Radius - 1f;
                bool left = Partner.Pos.Length() <= _sim.Map.ArenaRadius && _me.Pos.Length() > inside;   // it waits in the arena: join it
                return Vector2.Distance(_me.Pos, Partner.Pos) <= WalkFollow && !left;
            }
        }

        internal Status WaitHere() { _path = null; return Status.Success; }

        internal Status WalkToPartner()
        {
            var partner = Partner;
            if (_path == null || _path.Count == 0 || Vector2.Distance(_path[_path.Count - 1], partner.Pos) > 2f)
            {
                _path = _sim.Map.FindPath(_me.Pos, partner.Pos);
                _plans++;
                _next = _path.Count >= 2 && Vector2.Distance(_me.Pos, _path[1]) < Vector2.Distance(_path[0], _path[1]) ? 1 : 0;   // the nearest waypoint may be behind
            }
            if (_path.Count == 0) { _intent.Move = Geo.SafeNormalize(partner.Pos - _me.Pos, Vector2.Zero); return Status.Success; }
            while (_next < _path.Count - 1 && Vector2.Distance(_me.Pos, _path[_next]) < 1f) _next++;
            _intent.Move = Geo.SafeNormalize(_path[_next] - _me.Pos, Vector2.Zero);
            return Status.Success;
        }

        internal bool CanSupport
        {
            get
            {
                _support = _sim.C.Spell(_secondary);
                return Partner != null && Partner.Hp < Partner.MaxHp * SupportBelow && _support != null && IsSupport(_support)
                    && Now >= _me.CooldownEnd[1] && _me.Mana >= _support.ManaCost;
            }
        }

        internal Status Support()
        {
            State = Mode.Support;
            _intent.Aim = Partner.Pos;
            float d = Vector2.Distance(_me.Pos, Partner.Pos);
            if (d > _support.Range * 0.8f) Go(Partner.Pos - _me.Pos);
            else { _held = _secondary; _presses++; }
            return Status.Success;
        }

        internal bool PartnerFar => !Leader && Partner != null && Vector2.Distance(_me.Pos, Partner.Pos) > FollowRange;

        internal Status CatchUp()
        {
            State = Mode.Follow;
            Go(Partner.Pos - _me.Pos);
            return Status.Success;
        }

        internal Status Fight()
        {
            State = Mode.Fight;
            _orbit += 0.3f * SimConstants.Dt;
            float reach = (_sim.C.Spell(Attack)?.Range ?? Orbit) * 0.8f;
            if (_healer && Vector2.Distance(_intent.Aim, _me.Pos) > reach) { Go(_intent.Aim - _me.Pos); return Status.Success; }   // a healer out of reach: go to it
            var spot = _sim.Boss.Pos + new Vector2(MathF.Sin(_orbit), -MathF.Abs(MathF.Cos(_orbit))) * FightDistance;
            if (Vector2.Distance(spot, _me.Pos) > 0.4f) Go(spot - _me.Pos);
            return Status.Success;
        }

        // ---------- helpers ----------

        /// The style it fights in now: on a level every style fights with the book; Mixed changes every 20 s.
        PlayStyle Fighting => OnLevel ? PlayStyle.Ranged
            : Style != PlayStyle.Mixed ? Style
            : Now / (MixedSeconds * SimConstants.TickRate) % 2 == 0 ? PlayStyle.Melee : PlayStyle.Ranged;

        /// What it fires: the primary, or for Beam the book's beam (Fire's is its second spell).
        ushort Attack => Fighting == PlayStyle.Beam && FamilyOf(_primary) != SpellFamily.Beam && FamilyOf(_secondary) == SpellFamily.Beam ? _secondary : _primary;

        /// How far from the boss's centre it fights: in sword reach for melee, inside its beam's range, else Orbit;
        /// never out where the lava is creeping in.
        float FightDistance => MathF.Min(Fighting switch
        {
            PlayStyle.Melee => _sim.Boss.Radius + 1f,
            PlayStyle.Beam when FamilyOf(Attack) == SpellFamily.Beam => MathF.Min(Orbit, _sim.C.Spell(Attack).Range * 0.8f),
            _ => Orbit,
        }, MathF.Max(_sim.Boss.Radius + 1f, _sim.SafeRadius - _sim.Boss.Pos.Length() - 1.5f));

        /// Toward `toward` at full speed, unless the next half metre is in danger: then it waits where it is.
        void Go(Vector2 toward)
        {
            var dir = Geo.SafeNormalize(toward, Vector2.Zero);
            _intent.Move = dir != Vector2.Zero && _danger.Cost(_me.Pos + dir * Lookahead) > 0f ? Vector2.Zero : dir;
        }

        SpellFamily? FamilyOf(ushort spell) => _sim.C.Spell(spell)?.Family;

        byte SlotOf(WeaponKind kind)
        {
            for (int i = 0; i < _me.Loadout.Length; i++) if (_sim.C.Weapon(_me.Loadout[i])?.Kind == kind) return (byte)i;
            return 0;
        }

        /// The leader's market (T20), one step a call: the best weapon it owns of its style's kind into that kind's slot,
        /// else the best one the altar sells within its gold; false when nothing betters what it holds.
        bool Upgrade()
        {
            var c = _sim.C; var ch = _me.Character;
            foreach (var kind in Style == PlayStyle.Melee ? Sword : Style == PlayStyle.Mixed ? Both : Book)
            {
                int slot = SlotOf(kind);
                var held = c.Weapon(ch.Loadout[slot]);
                if (held == null || held.Kind != kind) continue;   // none of this kind to replace
                ushort best = 0; int tier = held.Tier;
                foreach (var id in ch.Weapons) if (c.Weapon(id) is { } w && w.Kind == kind && w.Tier > tier) { best = id; tier = w.Tier; }
                if (best == 0)
                    foreach (var e in Shop.Stock(c, _sim.Map.Shop))
                        if (c.Weapon(e.Id) is { } w && w.Kind == kind && w.Tier > tier && e.Price <= ch.Gold) { best = e.Id; tier = w.Tier; }
                if (best == 0 || !ch.Weapons.Contains(best) && _sim.Buy(_slot, best) != Reject.None) continue;
                if (ch.EquipWeapon(c, slot, best) == Reject.None) { _sim.RefreshLoadout(_slot); return true; }
            }
            return false;
        }

        bool Opened(int key)
        {
            foreach (var ch in _sim.Chests) if (ch.Key == key) return ch.Opened;
            return false;
        }

        /// One health potion while short of three and the gold lasts; false when done.
        bool BuyPotion()
        {
            var flask = _sim.C.ItemOf(ItemKind.HealthPotion);
            return flask != null && _me.Character.HealthPotions < Potions && _sim.Buy(_slot, flask.Id) == Reject.None;
        }

        InputIntent Pack()
        {
            _intent.HeldSpell = _held; _intent.CastPresses = _presses; _intent.DashPresses = _dashes;
            return _intent;
        }

        /// Is the boss's current attack (telegraph or active) using this pattern?
        static bool Uses(AttackRun run, PatternKind pattern)
        {
            if (run == null || run.Stage == AttackStage.Recovery) return false;
            foreach (var em in run.Def.Emitters) if (em.Pattern == pattern) return true;
            return false;
        }

        static bool IsSupport(SpellDef s) => (s.Family == SpellFamily.Area && s.Heal > 0f) || (s.Family == SpellFamily.Ward && s.WardKind == WardKind.Ally);

        PlayerState FindPartner(CombatSim sim)
        {
            foreach (var p in sim.Players) if (p.Slot != _slot && p.Alive) return p;
            return null;
        }

        /// The boss's healing minions first, the nearest anywhere (they mend it while they live: the Forest's saplings,
        /// T21), then an NPC within reach (it is the one hitting us), otherwise the boss. On the way to the arena, an
        /// encounter's NPC that hunts one of us is fought from farther off, until it falls or lets go: the leader does not
        /// walk off from a Seer keeping its distance while the party dodges the rest (T97).
        static Vector2 Target(CombatSim sim, Vector2 from, out bool healer)
        {
            Vector2 best = sim.Boss.Pos; float bestD = float.MaxValue; healer = false;
            foreach (var e in sim.Enemies)
            {
                if (e == sim.Boss) continue;
                float d = Vector2.Distance(e.Pos, from);
                if (e.Summoned && e.Def != null && e.Def.HealBoss > 0f) { if (!healer || d < bestD) { best = e.Pos; bestD = d; healer = true; } }
                else if (!healer && d < bestD && d < (!sim.BattleStarted && e.Group >= 0 && e.Npc?.Target >= 0 ? HuntingNpcRange : TargetNpcRange)) { best = e.Pos; bestD = d; }
            }
            return best;
        }

        static bool RingNear(CombatSim sim, Vector2 pos)
        {
            foreach (var ring in sim.Rings)
            {
                if (ring.Dead) continue;
                float gap = Vector2.Distance(pos, ring.Center) - ring.Radius - ring.Width * 0.5f - sim.C.Player.Radius;
                if (gap > 0.1f && gap < 0.9f) return true;
            }
            return false;
        }
    }
}
