using System;
using System.Collections.Generic;

namespace EG.Core
{
    /// In a campaign InBattle is a whole level (exploration, altar and boss in one sim, plan §3.3) and Results its
    /// result; a Countdown also comes before a respawn at the last checkpoint.
    public enum MatchState : byte { WaitingForPlayers = 0, Lobby = 1, Countdown = 2, InBattle = 3, Results = 4, LevelSelect = 5 }
    public enum MatchNote : byte { StateChanged, Joined, Left, Aborted, Started, Finished }

    public sealed class LobbySlot
    {
        public bool Connected; public Element Element; public bool Ready; public bool WantsRematch;
        public bool Ally;   // an AI teammate fills this slot (solo mode)
        public bool Away;   // its person dropped out of a level: the AI plays it until they are back (SPEC-v3 §3.3)
    }

    /// Server-side match flow (SPEC 3.9). Owns the CombatSim for the current battle.
    public sealed class MatchMachine
    {
        public const float CountdownSeconds = 3f;

        public readonly Content C;
        public readonly LobbySlot[] Slots;
        public MatchState State { get; private set; }
        public CombatSim Sim { get; private set; }
        public Outcome LastOutcome { get; private set; }
        public uint CountdownEnd { get; private set; }
        public int MatchesStarted { get; private set; }
        public readonly List<(MatchNote note, int slot, byte code)> Notes = new();

        readonly int _baseSeed;
        IBossBrain _brain;
        /// Each slot's level, XP, gold and stats; kept across matches (the campaign save comes in T28).
        public readonly CharacterState[] Characters;
        int[] _checkpointGold, _checkpointEarned;
        (int xp, int gold, int open)[] _levelStart;
        System.Collections.Generic.List<CounterMemory> _memory;   // shared counters from a save, for the first boss brain
        /// Solo (SPEC-v2 §7): one person plays; every other slot is an AI ally that joins and leaves with them.
        public bool Solo { get; set; }
        /// -autoplay (T20): AI players hold every slot and play with nobody at the keys; the first leads in this style.
        public PlayStyle? Autoplay { get; private set; }
        int _leader = -1;
        readonly System.Collections.Generic.List<(int slot, IPlayerBrain brain)> _allies = new();
        public System.Collections.Generic.IReadOnlyList<(int slot, IPlayerBrain brain)> Allies => _allies;
        uint _tick;
        /// The campaign's levels; null: the v1 arena test bed (one boss battle per match).
        public Campaign Campaign { get; set; }
        /// Index into Campaign.Levels of the level being played, -1 before the first pick.
        public int Level { get; private set; } = -1;
        System.Numerics.Vector2? _respawn;   // the last checkpoint reached in this level; null: the level's spawns
        int _checkpointsSeen;

        public MatchMachine(Content content, int baseSeed)
        {
            C = content; _baseSeed = baseSeed;
            Slots = new LobbySlot[content.Player.MaxPlayers];
            for (int i = 0; i < Slots.Length; i++) Slots[i] = new LobbySlot();
            Characters = new CharacterState[Slots.Length];
            for (int i = 0; i < Characters.Length; i++) Characters[i] = CharacterState.Fresh(C);
        }

        /// Returns the slot for a new player, or -1 when every slot is taken.
        public int Join()
        {
            for (int i = 0; i < Slots.Length; i++)
            {
                if (Slots[i].Connected) continue;
                Slots[i] = new LobbySlot { Connected = true };
                Characters[i] = CharacterState.Fresh(C);   // note: a new player starts at level 1 until saves load by name (T28)
                Notes.Add((MatchNote.Joined, i, 0));
                if (Solo) FillAllies();
                return i;
            }
            return -1;
        }

        void FillAllies()
        {
            for (int i = 0; i < Slots.Length; i++)
            {
                if (Slots[i].Connected) continue;
                Slots[i] = new LobbySlot { Connected = true, Ally = true };
                Characters[i] = CharacterState.Fresh(C);
                Notes.Add((MatchNote.Joined, i, 1));   // Code 1: an ally (the server gives it an avatar with no owner)
            }
        }

        /// -autoplay (T20): every empty slot gets an AI player, ready, the first as the leader (`element`; the others take
        /// their ally element). The party then picks the furthest open level by itself, again after every result.
        public void StartAutoplay(PlayStyle style, Element element = Element.Fire)
        {
            Autoplay = style;
            for (int i = 0; i < Slots.Length; i++)
            {
                if (Slots[i].Connected) continue;
                if (_leader < 0) _leader = i;
                var e = i == _leader ? element : Brains.Factory?.AllyElement(C, element, Element.None) ?? element;
                Slots[i] = new LobbySlot { Connected = true, Ally = true, Ready = true, Element = e };
                Characters[i] = CharacterState.Fresh(C);
                Notes.Add((MatchNote.Joined, i, 1));   // the server gives it an avatar with no owner, as an ally's
            }
        }

        static bool Present(LobbySlot s) => s.Connected && !s.Ally && !s.Away;   // a person who is there

        /// Disconnect policy. A campaign level goes on while somebody is still there (SPEC-v3 §3.3): the AI plays the
        /// slot and it is kept for its person (Left with code 2). Anywhere else a leave during Countdown/InBattle
        /// aborts the match and the remaining player waits in the lobby.
        public void Leave(int slot)
        {
            if (slot < 0 || !Slots[slot].Connected) return;
            if (Campaign != null && (State == MatchState.Countdown || State == MatchState.InBattle) && Array.Exists(Slots, s => s != Slots[slot] && Present(s)))
            {
                Slots[slot].Away = true;
                if (State == MatchState.InBattle) { Sim.ReleaseInput(slot); AddAlly(slot, true); }
                Notes.Add((MatchNote.Left, slot, 2));
                return;
            }
            Slots[slot] = new LobbySlot();
            Notes.Add((MatchNote.Left, slot, 0));
            for (int i = 0; i < Slots.Length; i++)   // allies and stand-ins leave with the last person
                if ((Slots[i].Ally || Slots[i].Away) && !Array.Exists(Slots, Present)) { Slots[i] = new LobbySlot(); Notes.Add((MatchNote.Left, i, 1)); }
            _allies.Clear();
            if (State == MatchState.Countdown || State == MatchState.InBattle)
                Notes.Add((MatchNote.Aborted, slot, 0));
            Sim = null;
            foreach (var s in Slots) { s.Ready = false; s.WantsRematch = false; }
            SetState(MatchState.WaitingForPlayers);
        }

        /// The person of a slot that was kept for them is back (Joined with code 2): the AI lets go, and the character
        /// is as the level left it.
        public void Return(int slot)
        {
            Slots[slot].Away = false;
            _allies.RemoveAll(a => a.slot == slot);
            if (State == MatchState.InBattle) Sim.ReleaseInput(slot);
            Notes.Add((MatchNote.Joined, slot, 2));
        }

        public Reject SelectElement(int slot, Element element)
        {
            if (State != MatchState.Lobby && State != MatchState.WaitingForPlayers) return Reject.NotInLobby;
            if (C.ElementOf(element) == null || element == Element.Arcane) return Reject.UnknownElement;
            Slots[slot].Element = element;
            foreach (var s in Slots) if (s.Ally) { s.Element = Brains.Factory?.AllyElement(C, element, Element.None) ?? element; s.Ready = true; }
            return Reject.None;
        }

        /// Ready or not. Not ready in the countdown, or in the level select (T43: "change element"), takes the party back
        /// to the lobby, where elements can be changed; a "ready" in the level select changes nothing.
        public Reject SetReady(int slot, bool ready)
        {
            if (State != MatchState.Lobby && State != MatchState.Countdown && State != MatchState.LevelSelect) return Reject.NotInLobby;
            if (ready && Slots[slot].Element == Element.None) return Reject.UnknownElement;
            Slots[slot].Ready = ready;
            if (!ready && State is MatchState.Countdown or MatchState.LevelSelect) SetState(MatchState.Lobby);
            return Reject.None;
        }

        /// Equip intents (SPEC-v2 §3.2): validated on the character; a running battle takes the new loadout at once.
        public Reject EquipWeapon(int slot, int weaponSlot, ushort weaponId) => Refresh(slot, Characters[slot].EquipWeapon(C, weaponSlot, weaponId));
        public Reject EquipSpell(int slot, int spellSlot, ushort spellId) => Refresh(slot, Characters[slot].EquipSpell(C, Slots[slot].Element, spellSlot, spellId));
        public Reject Buy(int slot, ushort id) => State == MatchState.InBattle ? Sim.Buy(slot, id) : Reject.WrongState;
        public Reject OpenChest(int slot, int key) => State == MatchState.InBattle ? Sim.OpenChest(slot, key) : Reject.WrongState;
        public Reject UseItem(int slot, ItemKind kind) => State == MatchState.InBattle ? Sim.UseItem(slot, kind) : Reject.WrongState;

        Reject Refresh(int slot, Reject r)
        {
            if (r == Reject.None && State == MatchState.InBattle) Sim.RefreshLoadout(slot);
            return r;
        }

        /// A returning player's saved character, and the boss memory their save carries (used if no boss has learned yet).
        public void LoadCharacter(int slot, CharacterState ch, System.Collections.Generic.List<CounterMemory> memory)
        {
            Characters[slot] = ch;
            if (_brain == null && memory != null) _memory = memory;
        }

        /// What the boss knows about the shared counters, for the save.
        public System.Collections.Generic.List<CounterMemory> BossMemory => _brain?.ExportCounters() ?? _memory;

        /// Remembers everyone's gold; a team defeat returns to it.
        public void Checkpoint() => (_checkpointGold, _checkpointEarned) = (Array.ConvertAll(Characters, c => c.Gold), Array.ConvertAll(Characters, c => c.GoldEarned));

        /// Stat allocation intent (AC-P2): validated on the character; a running battle picks it up at once.
        public Reject AllocateStat(int slot, byte stat, int points)
        {
            var r = Characters[slot].Allocate(stat, points);
            if (r == Reject.None && State == MatchState.InBattle) Sim.RefreshStats(slot);
            return r;
        }

        /// The level select intent: any player picks an open level for the party.
        public Reject SelectLevel(int slot, int index)
        {
            if (State != MatchState.LevelSelect || Campaign == null) return Reject.WrongState;
            if (index < 0 || index >= Campaign.Levels.Length) return Reject.UnknownLevel;
            if (index >= OpenLevels()) return Reject.Locked;
            Level = index; _respawn = null;
            BeginLevel();
            AllyElements(Campaign.ElementOf(C, Campaign.Levels[index]));
            CountdownEnd = _tick + Ticks.From(CountdownSeconds);
            SetState(MatchState.Countdown);
            return Reject.None;
        }

        /// The allies retake their element for the picked level (SPEC-v3 §5.2), next to the person's or the autoplay leader's.
        void AllyElements(Element level)
        {
            int lead = _leader >= 0 ? _leader : Array.FindIndex(Slots, s => s.Connected && !s.Ally);
            if (lead < 0 || Brains.Factory == null) return;
            for (int i = 0; i < Slots.Length; i++)
                if (i != lead && Slots[i].Ally) Slots[i].Element = Brains.Factory.AllyElement(C, Slots[lead].Element, level);
        }

        int OpenLevels()
        {
            var party = new List<CharacterState>();
            for (int i = 0; i < Slots.Length; i++) if (Slots[i].Connected) party.Add(Characters[i]);
            return Campaign.Open(party);
        }

        /// What `slot` earned in the level being played or just finished (T45): XP across level-ups, gold paid (gold a
        /// team wipe took back is not counted), and the biome it opened (its number; 0: none).
        public (int xp, int gold, int opened) Earned(int slot)
        {
            if (_levelStart == null) return default;
            var (ch, start) = (Characters[slot], _levelStart[slot]);
            return (CharacterState.TotalXp(C.Progression, ch.Level, ch.Xp) - start.xp, ch.GoldEarned - start.gold, ch.UnlockedBiomes > start.open ? ch.UnlockedBiomes : 0);
        }

        /// Each slot's XP count, gold earned and open biomes as a level starts, for Earned.
        void BeginLevel() => _levelStart = Array.ConvertAll(Characters, ch => (CharacterState.TotalXp(C.Progression, ch.Level, ch.Xp), ch.GoldEarned, ch.UnlockedBiomes));

        /// The pause menu of a solo game (T46): its player stops the battle and the sim holds its tick (Tick does not step
        /// it). A game of two goes on; the end of the battle or a leave ends the pause.
        public bool Paused { get; private set; }

        public Reject SetPaused(int slot, bool paused)
        {
            if (!Solo) return Reject.SoloOnly;
            if (State != MatchState.InBattle || Slots[slot].Ally) return Reject.WrongState;
            Paused = paused;
            return Reject.None;
        }

        public Reject RequestRematch(int slot)
        {
            if (State != MatchState.Results) return Reject.WrongState;
            Slots[slot].WantsRematch = true;
            return Reject.None;
        }

        public void Tick(uint tick)
        {
            _tick = tick;
            switch (State)
            {
                case MatchState.WaitingForPlayers:
                    if (Array.TrueForAll(Slots, s => s.Connected)) SetState(MatchState.Lobby);
                    break;
                case MatchState.Lobby:
                    if (Array.TrueForAll(Slots, s => s.Ready))
                    {
                        if (Campaign != null) { SetState(MatchState.LevelSelect); break; }
                        BeginLevel();
                        CountdownEnd = tick + Ticks.From(CountdownSeconds);
                        SetState(MatchState.Countdown);
                    }
                    break;
                case MatchState.LevelSelect:
                    if (Autoplay != null) SelectLevel(_leader, OpenLevels() - 1);   // nobody to pick: the furthest open level
                    break;
                case MatchState.Countdown:
                    if (tick >= CountdownEnd)
                    {
                        var map = Campaign != null && Level >= 0 ? Campaign.Levels[Level] : null;
                        if (_brain != null && _brain.Boss != C.BossOf(map?.Boss ?? 0)) { _memory = _brain.ExportCounters(); _brain = null; }   // a new boss learns its own arms afresh
                        Sim = new CombatSim(C, Array.ConvertAll(Slots, s => s.Element), _baseSeed + MatchesStarted, tick, _brain, Characters, map, _respawn);
                        _checkpointsSeen = 0;
                        Checkpoint();   // the start of a battle is a checkpoint (SPEC-v2 §5.4)
                        _allies.Clear();
                        for (int i = 0; i < Slots.Length; i++) if (Slots[i].Ally || Slots[i].Away) AddAlly(i, Slots[i].Away);
                        if (_brain == null) Sim.Brain?.ImportCounters(_memory);
                        _brain = Sim.Brain;   // note: lives as long as the server; the campaign save (T28) persists it
                        MatchesStarted++;
                        Notes.Add((MatchNote.Started, -1, 0));
                        SetState(MatchState.InBattle);
                    }
                    break;
                case MatchState.InBattle:
                    if (Paused) break;   // the pause menu of a solo game: nothing moves
                    foreach (var (slot, brain) in _allies)
                    {
                        var c = Characters[slot];
                        if (!brain.StandIn && c.StatPoints > 0 && c.Allocate((byte)brain.PreferredStat(Slots[slot].Element), c.StatPoints) == Reject.None) Sim.RefreshStats(slot);
                        Sim.SetInput(slot, brain.Think(Sim));
                    }
                    Sim.Step();
                    if (Sim.CheckpointsReached != _checkpointsSeen)
                    {
                        _checkpointsSeen = Sim.CheckpointsReached; _respawn = Sim.RespawnPoint;
                        Checkpoint();
                    }
                    if (Sim.Outcome != Outcome.None)
                    {
                        LastOutcome = Sim.Outcome;
                        // T28: a fight with a boss of biomes 1–4 joins each player's campaign profile (the final boss reads it)
                        if (Campaign != null && Sim.BattleStarted && Level >= 0 && Level < Campaign.Levels.Length - 1 && Sim.Brain != null)
                            for (int i = 0; i < Characters.Length; i++)
                                if (Sim.Brain.BattleBehaviour(i) is { } fought) Characters[i].FoldProfile(fought);
                        if (LastOutcome == Outcome.Defeat)   // team defeat: XP and level stay, gold since the checkpoint is lost
                            for (int i = 0; i < Characters.Length; i++) (Characters[i].Gold, Characters[i].GoldEarned) = (_checkpointGold[i], _checkpointEarned[i]);
                        if (Campaign != null && LastOutcome == Outcome.Defeat)   // the level goes on from the last checkpoint (SPEC-v2 §5.4)
                        {
                            CountdownEnd = tick + Ticks.From(CountdownSeconds);
                            SetState(MatchState.Countdown);
                            break;
                        }
                        if (Campaign != null)   // victory opens the next biome for everyone who was there
                            foreach (var ch in Characters) ch.UnlockedBiomes = Math.Max(ch.UnlockedBiomes, Math.Min(Level + 2, Campaign.Levels.Length));
                        Notes.Add((MatchNote.Finished, -1, (byte)LastOutcome));
                        foreach (var s in Slots) if (s.Ally || s.Away) s.WantsRematch = true;
                        SetState(MatchState.Results);
                    }
                    break;
                case MatchState.Results:
                    if (Array.TrueForAll(Slots, s => s.WantsRematch))
                    {
                        foreach (var s in Slots) { s.Ready = s.Ally || s.Away; s.WantsRematch = false; }
                        Sim = null;
                        SetState(Campaign != null ? MatchState.LevelSelect : MatchState.Lobby);
                    }
                    break;
            }
        }

        /// An AI plays `slot` (Brains.Factory; none registered: nobody does).
        void AddAlly(int slot, bool standIn)
        {
            var brain = slot == _leader ? Brains.Factory?.Leader(slot, Autoplay.Value) : Brains.Factory?.Ally(slot, standIn);
            if (brain != null) _allies.Add((slot, brain));
        }

        void SetState(MatchState next)
        {
            if (State == next) return;
            State = next;
            if (next != MatchState.InBattle) Paused = false;
            Notes.Add((MatchNote.StateChanged, -1, (byte)next));
        }
    }
}
