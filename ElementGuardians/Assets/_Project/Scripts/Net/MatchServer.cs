using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using EG.AI;
using EG.Core;
using EG.Data;
using FishNet.Connection;
using FishNet.Managing.Server;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using FishNet.Transporting;
using UnityEngine;

namespace EG.Net
{
    /// The single authoritative match object. Server: owns MatchMachine/CombatSim, validates every intent,
    /// publishes state (SyncVars) and happenings (event batches). Clients: read-only mirror + event source.
    public sealed class MatchServer : NetworkBehaviour
    {
        public static MatchServer Instance { get; private set; }
        public static event Action<NetEvent[]> ClientEvents;
        public static event Action<NetEvent[]> ClientRecap;
        public static event Action<BeamView[], uint> ClientBeams;
        public static event Action<PlayerSnap[], uint> ClientSnapshot;
        public static event Action<EnemySnap[], uint> ClientEnemies;

        [SerializeField] PlayerAvatar _avatarPrefab;

        public readonly SyncVar<byte> State = new();
        public readonly SyncVar<uint> CountdownEnd = new();
        public readonly SyncVar<int> BossHp = new(), BossMaxHp = new();
        public readonly SyncVar<byte> BossPhase = new(1);
        public readonly SyncVar<bool> BossTransitioning = new();
        public readonly SyncVar<ushort> BossStatusMask = new();
        public readonly SyncVar<LobbyInfo> Lobby = new();
        public readonly SyncVar<ResultInfo> Result = new();
        public readonly SyncVar<uint> ContentHash = new();
        public readonly SyncVar<int> Level = new(-1);           // index into the campaign's levels; -1: none (or the v1 arena)
        public readonly SyncVar<byte> OpenLevels = new();       // how many levels the party may pick
        public readonly SyncVar<bool> ArenaSealed = new();      // the level's boss battle is on: cameras lock onto the arena
        public readonly SyncVar<bool> Paused = new();       // a solo game's pause menu holds the battle (T46)
        /// The battle's own tick (the sim's; the server's outside a battle). It stops in a pause, so snapshots, enemy poses
        /// and the HUD's cooldowns are on it, not on the network tick: a pause freezes the world for the client too.
        public readonly SyncVar<uint> SimTick = new();
        public readonly SyncVar<float> TickMs = new();   // T77: the server's tick time, a second's mean, for the F3 layer
        public readonly SyncVar<int[]> OpenedChests = new(Array.Empty<int>());
        public readonly SyncVar<ushort> BossId = new();   // the boss being fought (BossDef id; 0: the arena guardian)   // chest keys the party's saves list: those stay open (T33b)

        public MatchState MatchState => (MatchState)State.Value;
        public Content Content { get; private set; }

        // ---------- server state ----------
        MatchMachine _machine;
        PlayerAvatar[] _avatars;
        readonly Dictionary<int, int> _slotByClient = new();
        readonly Dictionary<int, uint> _pendingHello = new();
        IntentGate[] _gates;
        IntentQueue[] _queues;   // T74: one intent applied per tick; the snapshot carries the last one's Seq
        int _waiting;            // over the perf window, the intents left in the queues after each tick's take
        int _held;               // T76: ticks a player was held for an intent that had not come
        readonly List<NetEvent> _outgoing = new();
        readonly List<BeamView> _beams = new();
        readonly List<PlayerSnap> _snaps = new();
        readonly List<EnemySnap> _enemySnaps = new();
        readonly List<double> _tickMs = new();
        double _secondMs; int _secondTicks;   // T77: toward TickMs
        readonly long[] _upBytes = new long[8]; readonly int[] _upPackets = new int[8];   // T79: by slot, this second
        readonly Stopwatch _perfClock = Stopwatch.StartNew();
        double _perfCpuMs, _perfWallMs;      // T78: CPU and wall time at the last perf line
        EG.ML.InferenceRewardModel _model;   // the final boss's network (T32), null when no boss decides by a model
        string[] _names;    // each slot's save name
        const uint AutosaveTicks = 10 * SimConstants.TickRate;
        SaveStore _saves;
        uint _nextEventId = 1, _battleStartTick;
        int _lastBeamCount;
        bool _wasInBattle;

        public override void OnStartNetwork()
        {
            Instance = this;
            Content = ContentRegistry.Load().Build();
        }

        public override void OnStopNetwork() { if (Instance == this) Instance = null; }

        public override void OnStartServer()
        {
            var errors = ContentValidator.Validate(ContentRegistry.Load());
            foreach (var err in errors) EventLog.Begin("content_error", 0).Add("error", err).End();
            if (errors.Count > 0) throw new InvalidOperationException($"Content validation failed: {errors[0]} (+{errors.Count - 1} more)");
            if (TimeManager.TickRate != SimConstants.TickRate)
                throw new InvalidOperationException($"FishNet tick rate {TimeManager.TickRate} != simulation tick rate {SimConstants.TickRate}");
            NetworkManager.TransportManager.Transport.OnServerReceivedData += a =>   // T79 (AC-R1): each player's upload
            {
                if (_slotByClient.TryGetValue(a.ConnectionId, out int s) && s < _upBytes.Length) { _upBytes[s] += a.Data.Count; _upPackets[s]++; }
            };
            var factory = new AiFactory();
            Brains.Factory = factory;
            _machine = new MatchMachine(Content, GameArgs.GetInt("-seed", Environment.TickCount)) { Solo = GameArgs.Has("-solo") };   // -solo: AI ally (SPEC-v2 §7)
            if (Content.Maps.Count > 0 && !GameArgs.Has("-arena")) _machine.Campaign = new Campaign(Content);   // -arena: the v1 test bed
            // -autoplay melee|ranged|beam|mixed (T20): AI players take every slot and play on their own (load and balance runs).
            var autoplay = GameArgs.Get("-autoplay");
            if (autoplay != null && Enum.TryParse(autoplay, true, out PlayStyle style))
            {
                _machine.StartAutoplay(style);
                EventLog.Begin("autoplay", 0).Add("style", style.ToString()).End();
            }
            _avatars = new PlayerAvatar[Content.Player.MaxPlayers];
            _names = new string[Content.Player.MaxPlayers];
            _saves = new SaveStore(ServerOptions.Current.SavesRoot);
            _gates = Array.ConvertAll(_avatars, _ => new IntentGate());
            _queues = Array.ConvertAll(_avatars, _ => new IntentQueue());
            ContentHash.Value = Content.ComputeHash();
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            // -debug-boss boss.storm_monolith: the arena test bed fights a level's boss (captures). Clients follow BossId.
            var bossKey = GameArgs.Get("-debug-boss");
            foreach (var b in Content.Bosses.Values)
                if (b.Key == bossKey) { Content.Boss = b; EventLog.Begin("debug_boss", 0).Add("boss", bossKey).End(); }
            // -debug-boss-attacks 1021,1023: the boss only uses these attacks (captures of one attack). Set after the
            // hash: the clients only look attacks up by id, which they all have.
            var only = GameArgs.Get("-debug-boss-attacks");
            if (only != null)
            {
                var ids = Array.ConvertAll(only.Split(','), ushort.Parse);
                foreach (var ph in Content.Boss.Phases) ph.Attacks = ids;
                EventLog.Begin("debug_boss_attacks", 0).Add("ids", only).End();
            }
#endif
            // -boss-policy model|random|linucb|bt|classic: the learning experiments' switch for the arena's boss (after
            // -debug-boss, so it is the boss being fought; server only, after the hash).
            var policy = GameArgs.Get("-boss-policy");
            if (policy != null && Enum.TryParse(policy, true, out BossPolicy p)) Content.Boss.Policy = p;
            EventLog.Begin("boss_policy", 0).Add("policy", Content.Boss.Policy.ToString()).Add("boss", Content.Boss.Key ?? "arena").End();
            factory.Model = _model = LoadBossModel();
            ServerManager.OnRemoteConnectionState += OnRemoteConnection;
            ServerManager.RegisterBroadcast<HelloMsg>(OnHello);
            TimeManager.OnTick += ServerTick;
            PublishLobby();
            EventLog.Begin("match_server_started", TimeManager.Tick).Add("contentHash", (long)ContentHash.Value).End();
        }

        /// T32 (AC-ML8): the trained model, if any boss decides by it (after -boss-policy and -debug-boss). Every such boss
        /// must fit the model card and the network (feature version, sizes, arms in brain order); if one does not, the
        /// server logs model_error and stops here.
        EG.ML.InferenceRewardModel LoadBossModel()
        {
            var bosses = new List<BossDef>();
            foreach (var b in Content.Bosses.Values) if (b.Policy == BossPolicy.Model) bosses.Add(b);
            if (Content.Boss != null && Content.Boss.Policy == BossPolicy.Model && !bosses.Contains(Content.Boss)) bosses.Add(Content.Boss);
            if (bosses.Count == 0) return null;
            EG.ML.InferenceRewardModel model = null;
            try
            {
                foreach (var b in bosses)
                {
                    var m = EG.ML.InferenceRewardModel.ForArms(BossBrain.ArmsOf(Content, b).arms);   // throws if this boss does not fit
                    if (model == null) model = m; else m.Dispose();
                }
            }
            catch (Exception e)
            {
                model?.Dispose();
                EventLog.Begin("model_error", 0).Add("error", e.Message).End();
                NetBootstrap.Stop("model_mismatch");
                throw;
            }
            EventLog.Begin("boss_model", 0).Add("inputs", model.Inputs).Add("outputs", model.Outputs)
                .Add("bosses", string.Join(",", bosses.ConvertAll(x => x.Key))).End();
            return model;
        }

        public override void OnStopServer()
        {
            ServerManager.OnRemoteConnectionState -= OnRemoteConnection;
            ServerManager.UnregisterBroadcast<HelloMsg>(OnHello);
            TimeManager.OnTick -= ServerTick;
            _model?.Dispose(); _model = null;
        }

        // ---------- connections ----------

        void OnRemoteConnection(NetworkConnection conn, RemoteConnectionStateArgs args)
        {
            uint tick = TimeManager.Tick;
            if (args.ConnectionState == RemoteConnectionState.Stopped) _traffic.Remove(conn.ClientId);
            if (args.ConnectionState == RemoteConnectionState.Started)
            {
                _pendingHello[conn.ClientId] = tick;
                EventLog.Begin("conn_started", tick).Add("client", conn.ClientId).End();
                return;
            }
            if (args.ConnectionState != RemoteConnectionState.Stopped) return;
            _pendingHello.Remove(conn.ClientId);
            if (!_slotByClient.TryGetValue(conn.ClientId, out int slot)) return;
            _slotByClient.Remove(conn.ClientId);
            bool aborted = _machine.State == MatchState.InBattle || _machine.State == MatchState.Countdown;
            WriteSave(slot);
            _machine.Leave(slot);
            // A campaign level goes on (SPEC-v3 §3.3): the AI plays the slot (FlushNotes gives it an avatar with no
            // owner) and the name keeps it, so the same name gets it back and nobody else does.
            bool away = _machine.Slots[slot].Away;
            if (!away) _names[slot] = null;
            if (_avatars[slot] != null) { ServerManager.Despawn(_avatars[slot].gameObject); _avatars[slot] = null; }
            _gates[slot] = new IntentGate();
            _queues[slot] = new IntentQueue();
            _back.Remove(slot);
            EventLog.Begin("player_left", tick).Add("client", conn.ClientId).Add("slot", slot).Add("abortedMatch", aborted && !away).Add("away", away).End();
            FlushNotes(tick);
            if (!away) ResetAvatarsToSpawns();
            PublishLobby();
            if (conn.ClientId == _host) HostLeft();
        }

        int _host = -1;    // -hosted: the client this server was started for (SPEC-v3 §3.1); -1 until it has joined
        bool _hostLeft;    // ... and it is gone: the server ends once everybody else has been told (ServerTick)

        /// -hosted: the game this server was started for is over. Everyone is saved at once (the game kills a server
        /// still running two seconds after it left), then the others are told why and dropped.
        void HostLeft()
        {
            SaveAll();
            foreach (var other in ServerManager.Clients.Values)
                if (other.ClientId != _host) Kick(other, RejectReason.host_left);   // the host's own entry is still listed here
            _hostLeft = true;
        }

        void OnHello(NetworkConnection conn, HelloMsg msg, Channel channel)
        {
            uint tick = TimeManager.Tick;
            if (!_pendingHello.Remove(conn.ClientId)) return;   // duplicate hello
            var refused = Handshake.Check(msg.Build, msg.ContentHash, GameArgs.Version, ContentHash.Value);
            if (refused != null) { Kick(conn, refused.Value, refused == RejectReason.version_mismatch ? GameArgs.Version : null); return; }
            if (!SaveStore.IsValidName(msg.Name)) { Kick(conn, RejectReason.bad_name); return; }   // the name becomes a file name (plan §3.8)
            var (slot, noSeat) = Handshake.Seat(_machine.Slots, _names, msg.Name);
            if (noSeat != null) { Kick(conn, noSeat.Value); return; }
            bool back = slot >= 0;
            if (back)   // the slot the AI kept for this name: the character is as the level left it, not as a save has it
            {
                _machine.Return(slot);
                if (_avatars[slot] != null) ServerManager.Despawn(_avatars[slot].gameObject);
                _back.Add(slot);
            }
            else
            {
                slot = _machine.Join();
                _names[slot] = msg.Name;
                var saved = _saves.Load(msg.Name, Content, out var memory);
                if (saved != null)
                {
                    _machine.LoadCharacter(slot, saved, memory);
                    Saved(EventLog.Begin("save_loaded", tick).Add("slot", slot).Add("name", msg.Name), saved, memory).End();
                }
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                int open = GameArgs.GetInt("-debug-levels", 0);   // captures (T35): the first N levels open, whatever the save says
                if (open > 0) _machine.Characters[slot].UnlockedBiomes = Math.Max(_machine.Characters[slot].UnlockedBiomes, open);
#endif
            }

            _slotByClient[conn.ClientId] = slot;
            // The game joins the server it started over loopback, and it is the first to know the port.
            if (ServerOptions.Current.Hosted && _host < 0 && ServerOptions.IsLocal(conn.GetAddress())) _host = conn.ClientId;
            var avatar = Instantiate(_avatarPrefab, Stand(slot), Quaternion.identity);
            avatar.Slot.Value = slot;
            avatar.name = $"Player{slot}";
            _avatars[slot] = avatar;
            ServerManager.Spawn(avatar.gameObject, conn);
            ServerManager.Broadcast(conn, new WelcomeMsg { Slot = slot, ContentHash = ContentHash.Value });
            EventLog.Begin("player_joined", tick).Add("client", conn.ClientId).Add("slot", slot).Add("build", msg.Build).Add("host", conn.ClientId == _host).Add("back", back).End();
            FlushNotes(tick);
            PublishLobby();
        }

        /// Where a slot's avatar appears: where its character stands in the level that is running (somebody coming
        /// back, the AI taking over), else at its lobby spot.
        Vector3 Stand(int slot) => NetConvert.ToWorld(_machine.Sim != null ? _machine.Sim.Players[slot].Pos : Content.Arena.Spawns[slot]);

        /// Writes a connected person's save (allies have none). A failed write is logged, never fatal.
        void WriteSave(int slot)
        {
            if (slot < 0 || slot >= _names.Length || _names[slot] == null) return;
            try
            {
                _saves.Save(_names[slot], _machine.Characters[slot], _machine.BossMemory);
                Saved(EventLog.Begin("save_written", TimeManager.Tick).Add("slot", slot).Add("name", _names[slot]), _machine.Characters[slot], _machine.BossMemory).End();
            }
            catch (Exception e) { EventLog.Begin("save_error", TimeManager.Tick).Add("slot", slot).Add("error", e.Message).End(); }
        }

        /// Every connected person's save, now: the autosave, a finished level, a server about to end.
        public void SaveAll() { for (int i = 0; i < _names.Length; i++) WriteSave(i); }

        /// The AI ally gets an avatar like a person's but with no owner: clients draw it, nobody can send its intents.
        void SpawnAlly(int slot)
        {
            var avatar = Instantiate(_avatarPrefab, Stand(slot), Quaternion.identity);
            avatar.Slot.Value = slot;
            avatar.name = $"Ally{slot}";
            _avatars[slot] = avatar;
            ServerManager.Spawn(avatar.gameObject);
            EventLog.Begin("ally_joined", TimeManager.Tick).Add("slot", slot).End();
        }

        /// client -> tick it is dropped at. The reason goes out first and the link stays up a second, so it arrives over a slow or
        /// lossy link too (an immediate disconnect lost it at 100 ms RTT, T48).
        readonly Dictionary<int, uint> _kicks = new();

        /// `detail`: what the client is told besides the reason (the server's version on a version mismatch).
        void Kick(NetworkConnection conn, RejectReason reason, string detail = null)
        {
            if (_kicks.ContainsKey(conn.ClientId)) return;
            var line = EventLog.Begin("conn_rejected", TimeManager.Tick).Add("client", conn.ClientId).Add("reason", reason.ToString());
            if (detail != null) line.Add("detail", detail);
            line.End();
            ServerManager.Broadcast(conn, new RejectMsg { Reason = Handshake.Wire(reason, detail) }, requireAuthenticated: false);
            _kicks[conn.ClientId] = TimeManager.Tick + SimConstants.TickRate;
        }

        // ---------- intents ----------

        /// Every client RPC passes here first: flood control (before any other work), then the ownership check.
        bool TryGetSlot(PlayerAvatar avatar, NetworkConnection sender, string what, out int slot)
        {
            slot = -1;
            if (sender == null || _kicks.ContainsKey(sender.ClientId) || !_slotByClient.TryGetValue(sender.ClientId, out slot)) return false;
            if (IsFlooding(sender)) return false;
            if (avatar.Owner != sender)
            {
                LogReject(slot, Reject.NotOwner, what, avatar.Slot.Value);
                return false;
            }
            return true;
        }

        /// A client may send at most FloodLimit messages per second (normal: 30 intents + a few lobby commands);
        /// past that it is disconnected so it cannot stall the tick for both players.
        const int FloodLimit = IntentGate.MaxIntentsPerSecond * 4;
        readonly Dictionary<int, (uint windowStart, int count)> _traffic = new();

        bool IsFlooding(NetworkConnection conn)
        {
            uint tick = TimeManager.Tick;
            _traffic.TryGetValue(conn.ClientId, out var t);
            if (tick - t.windowStart >= SimConstants.TickRate) t = (tick, 0);
            t.count++;
            _traffic[conn.ClientId] = t;
            if (t.count == FloodLimit + 1 && !conn.Disconnecting)
            {
                EventLog.Begin("flood_kick", tick).Add("client", conn.ClientId).Add("perSecond", t.count).End();
                Kick(conn, RejectReason.flood);
            }
            return t.count > FloodLimit;
        }

        /// Rejections are evidence, but writing every one would let a hostile client turn logging into load:
        /// the first RejectLogBurst per slot/reason/second are written, the rest are summarised once per second.
        const int RejectLogBurst = 10;
        readonly Dictionary<(int slot, Reject reason), int> _rejectCounts = new();
        uint _rejectWindow;

        void LogReject(int slot, Reject reason, string what, long detail)
        {
            uint tick = TimeManager.Tick;
            if (tick - _rejectWindow >= SimConstants.TickRate) FlushRejectSummary(tick);
            _rejectCounts.TryGetValue((slot, reason), out int n);
            _rejectCounts[(slot, reason)] = n + 1;
            if (n < RejectLogBurst)
                EventLog.Begin("reject", tick).Add("slot", slot).Add("reason", reason.ToString()).Add("cmd", what).Add("detail", detail).End();
        }

        void FlushRejectSummary(uint tick)
        {
            foreach (var kv in _rejectCounts)
                if (kv.Value > RejectLogBurst)
                    EventLog.Begin("reject_summary", tick).Add("slot", kv.Key.slot).Add("reason", kv.Key.reason.ToString())
                        .Add("suppressed", kv.Value - RejectLogBurst).End();
            _rejectCounts.Clear();
            _rejectWindow = tick;
        }

        public void ServerIntent(PlayerAvatar avatar, NetworkConnection sender, NetIntent net)
        {
            if (!TryGetSlot(avatar, sender, "input", out int slot)) return;
            uint tick = TimeManager.Tick;
            var intent = net.ToCore();
            var reason = _gates[slot].Check(ref intent, tick);
            if (reason != Reject.None)
            {
                LogReject(slot, reason, "input", net.Seq);
                return;
            }
            if (_back.Remove(slot)) Recap(sender, slot, tick);
            if (_machine.State == MatchState.InBattle) _queues[slot].Push(intent);   // applied in ServerTick, one a tick
        }

        readonly HashSet<int> _back = new();   // slots whose person came back and has not sent an intent yet

        /// The first intent of somebody who came back: from here the slot does what they say. A client sends intents
        /// once it is drawing the level, so this is the moment to tell it what it missed (CombatSim.Recap): sent
        /// earlier, it could arrive before there is a level to put it in.
        void Recap(NetworkConnection conn, int slot, uint tick)
        {
            var events = _machine.State == MatchState.InBattle ? _machine.Sim.Recap().ConvertAll(e => NetEvent.From(e, 0)) : new List<NetEvent>();
            if (events.Count > 0) TargetRecap(conn, events.ToArray());
            EventLog.Begin("player_control", tick).Add("client", conn.ClientId).Add("slot", slot).Add("recap", events.Count).End();
        }

        public void ServerAllocate(PlayerAvatar avatar, NetworkConnection sender, byte stat, int points)
        {
            if (!TryGetSlot(avatar, sender, "allocate", out int slot)) return;
            var r = _machine.AllocateStat(slot, stat, points);
            EventLog.Begin(r == Reject.None ? "stat_allocated" : "reject", TimeManager.Tick).Add("slot", slot).Add("cmd", "allocate")
                .Add("stat", stat).Add("points", points).Add("reason", r.ToString()).End();
        }

        /// Equip and item intents (T25): validated in MatchMachine / CombatSim, every answer logged.
        public void ServerInventory(PlayerAvatar avatar, NetworkConnection sender, string cmd, int slot, ushort id)
        {
            if (!TryGetSlot(avatar, sender, cmd, out int player)) return;
            var r = cmd switch
            {
                "equip_weapon" => _machine.EquipWeapon(player, slot, id),
                "equip_spell" => _machine.EquipSpell(player, slot, id),
                "buy" => _machine.Buy(player, id),
                "open_chest" => _machine.OpenChest(player, slot),
                _ => _machine.UseItem(player, (Core.ItemKind)slot),
            };
            EventLog.Begin(r == Reject.None ? "inventory" : "reject", TimeManager.Tick).Add("slot", player).Add("cmd", cmd)
                .Add("value", slot).Add("id", id).Add("reason", r.ToString()).End();
            if (cmd == "buy") avatar.TargetShopResult(avatar.Owner, (byte)r, id);
        }

        public void ServerLobby(PlayerAvatar avatar, NetworkConnection sender, LobbyCmd cmd, byte value)
        {
            if (!TryGetSlot(avatar, sender, cmd.ToString(), out int slot)) return;
            Reject r = cmd switch
            {
                LobbyCmd.Element => _machine.SelectElement(slot, (Core.Element)value),
                LobbyCmd.Ready => _machine.SetReady(slot, value != 0),
                LobbyCmd.Level => _machine.SelectLevel(slot, value),
                LobbyCmd.Pause => _machine.SetPaused(slot, value != 0),
                _ => _machine.RequestRematch(slot),
            };
            EventLog.Begin(r == Reject.None ? "lobby" : "reject", TimeManager.Tick).Add("slot", slot).Add("cmd", cmd.ToString())
                .Add("value", value).Add("reason", r.ToString()).End();
            PublishLobby();
        }

        // ---------- tick ----------

        void ServerTick()
        {
            var sw = Stopwatch.StartNew();
            uint tick = TimeManager.Tick;

            foreach (var kv in _pendingHello)
                if (tick - kv.Value > 5 * SimConstants.TickRate)
                {
                    if (ServerManager.Clients.TryGetValue(kv.Key, out var c)) Kick(c, RejectReason.no_hello);
                    _pendingHello.Remove(kv.Key);
                    break;
                }
            foreach (var kv in _kicks)
                if (tick >= kv.Value)
                {
                    if (ServerManager.Clients.TryGetValue(kv.Key, out var c)) c.Disconnect(false);
                    _kicks.Remove(kv.Key);
                    break;
                }
            if (_hostLeft && _kicks.Count == 0) { _hostLeft = false; NetBootstrap.Stop("host_left"); }

            bool inBattle = _machine.State == MatchState.InBattle;
            for (int i = 0; i < _queues.Length; i++)
            {
                if (!inBattle || _machine.Sim == null) { _queues[i].Clear(); continue; }   // T76: a battle's leftovers are not the next one's
                if (_queues[i].TryTake(out var intent)) _machine.Sim.SetInput(i, intent);
                else if (_queues[i].Ack != 0) { _machine.Sim.Hold(i); _held++; }   // T76: its intent is late, the player waits for it
                _waiting += _queues[i].Count;   // intents left for a later tick: each waits 33 ms more
            }
            _machine.Tick(tick);
            if (inBattle && _machine.Sim != null) PublishSimEvents(_machine.Sim);
            FlushNotes(tick);
            PublishState(tick);
            PublishSnapshot(tick);
            PublishEnemies(tick);

            sw.Stop();
            _tickMs.Add(sw.Elapsed.TotalMilliseconds);
            if (_tickMs.Count >= 300) LogPerf(tick);
            _secondMs += sw.Elapsed.TotalMilliseconds;
            if (++_secondTicks >= SimConstants.TickRate)
            {
                TickMs.Value = (float)(_secondMs / _secondTicks); _secondMs = 0; _secondTicks = 0;
                foreach (var slot in _slotByClient.Values)   // T79 (AC-R1): FishNet payload each player sent in the last second
                    if (slot < _upBytes.Length) EventLog.Begin("net_upload", tick).Add("slot", slot).Add("upKBps", _upBytes[slot] / 1024f).Add("pps", _upPackets[slot]).End();
                Array.Clear(_upBytes, 0, _upBytes.Length); Array.Clear(_upPackets, 0, _upPackets.Length);
            }
            if (tick % AutosaveTicks == 0) SaveAll();   // a crash loses at most 10 s
        }

        void PublishSimEvents(CombatSim sim)
        {
            _outgoing.Clear();
            foreach (var e in sim.Events)
            {
                if (e.Type == EvType.Reject)
                {
                    LogReject(e.A, (Reject)e.Code, "sim", e.Def);
                    continue;
                }
                var ne = NetEvent.From(e, _nextEventId++);
                _outgoing.Add(ne);
                LogEvent("ev", ne);
            }
            if (_outgoing.Count > 0) RpcEvents(_outgoing.ToArray());
            if (sim.Brain != null) foreach (var d in sim.Brain.Rewarded) LogDecision(sim.Brain, d);

            _beams.Clear();
            foreach (var b in sim.Beams)
                _beams.Add(new BeamView { Id = b.Id, Def = b.Def, Owner = b.Owner, Start = new Vector2(b.Start.X, b.Start.Y), End = new Vector2(b.End.X, b.End.Y), Scale = b.Scale, Width = b.Width });
            if (_beams.Count > 0 || _lastBeamCount > 0) RpcBeams(_beams.ToArray(), sim.Tick);
            _lastBeamCount = _beams.Count;
        }

        /// SPEC-v2 §4.5: one line per decision once its reward is in (Tools/learning_report.py reads these).
        static void LogDecision(IBossBrain brain, BossDecision d)
        {
            var x = new string[d.Context.Length];
            for (int i = 0; i < x.Length; i++) x[i] = d.Context[i].ToString("0.###", CultureInfo.InvariantCulture);
            var scores = new string[d.Scores.Length];
            for (int a = 0; a < scores.Length; a++) scores[a] = brain.Arms[a] + ":" + d.Scores[a].ToString("0.###", CultureInfo.InvariantCulture);
            EventLog.Begin("boss_decision", d.Tick).Add("attack", d.Attack).Add("x", string.Join(",", x)).Add("scores", string.Join(",", scores))
                .Add("reward", d.Reward).Add("rewardTick", d.RewardTick).End();
        }

        void FlushNotes(uint tick)
        {
            foreach (var (note, slot, code) in _machine.Notes)
            {
                var line = EventLog.Begin("match", tick).Add("note", note.ToString()).Add("slot", slot);
                if (note == MatchNote.StateChanged) line.Add("state", ((MatchState)code).ToString());
                if (note == MatchNote.Finished)
                {
                    line.Add("outcome", ((Outcome)code).ToString()).Add("match", _machine.MatchesStarted);
                    for (int i = 0; i < _machine.Slots.Length; i++)   // what the result screen says each earned (T45)
                    {
                        var (xp, gold, opened) = _machine.Earned(i);
                        line.Add($"xp{i}", xp).Add($"gold{i}", gold).Add($"opened{i}", opened);
                    }
                }
                if (note == MatchNote.Started) line.Add("match", _machine.MatchesStarted).Add("seed", _machine.Sim.Seed);
                line.End();

                if (note == MatchNote.Started) { _battleStartTick = tick; _wasInBattle = true; ApplyDebugFlags(); }
                if (note == MatchNote.StateChanged && (MatchState)code == MatchState.Lobby) ResetAvatarsToSpawns();
                if (note == MatchNote.Finished) { PublishResult(tick); SaveAll(); }
                // An AI's avatar: an ally's (Joined 1), or the one standing in for a person who dropped out (Left 2).
                if (note == MatchNote.Joined && code == 1 || note == MatchNote.Left && code == 2) SpawnAlly(slot);
                if (note == MatchNote.Left && code == 1)   // the last person left: allies go, and so does a stand-in, its person's save written
                {
                    WriteSave(slot); _names[slot] = null;
                    if (_avatars[slot] != null) { ServerManager.Despawn(_avatars[slot].gameObject); _avatars[slot] = null; }
                }
                if (note == MatchNote.Finished)
                    foreach (var (allySlot, brain) in _machine.Allies)
                        EventLog.Begin("ally_report", tick).Add("slot", allySlot).Add("dangerTicks", brain.DangerTicks).Add("attacks", brain.AttacksSeen).End();
            }
            _machine.Notes.Clear();
        }

        /// Development builds only (see also -debug-boss-attacks in OnStartServer): -debug-boss-hp 0.55 starts battles with the boss at 55 % (phase tests, screenshots);
        /// -debug-dummies N adds N motionless enemies on a ring (bandwidth measurement, AC-M5); -debug-wave N adds N NPCs.
        /// What a save holds, for the logs (AC-M4 compares a reload with the last write; AC-L6 follows the counters' knowledge).
        static EventLog.Line Saved(EventLog.Line line, CharacterState c, System.Collections.Generic.List<CounterMemory> memory) => line
            .Add("level", c.Level).Add("xp", c.Xp).Add("gold", c.Gold).Add("biomes", c.UnlockedBiomes).Add("stats", string.Join(",", c.Stats))
            .Add("weapons", string.Join(",", c.Weapons)).Add("spells", string.Join(",", c.Spells)).Add("potions", c.HealthPotions * 100 + c.ManaPotions)
            .Add("chests", c.OpenedChests.Count).Add("counters", CounterMemory.Knowledge(memory));

        void ApplyDebugFlags()
        {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            int dummies = GameArgs.GetInt("-debug-dummies", 0);
            for (int i = 0; i < dummies && _machine.Sim != null; i++)
            {
                float a = i * Mathf.PI * 2f / dummies;
                _machine.Sim.SpawnEnemy(new System.Numerics.Vector2(Mathf.Cos(a) * 7.5f, Mathf.Sin(a) * 7.5f), 200, 0.5f);
            }
            if (dummies > 0) EventLog.Begin("debug_dummies", TimeManager.Tick).Add("count", dummies).End();
            var give = GameArgs.Get("-debug-give", "");   // phoenix,potions: full stacks until the shop sells them (T26)
            foreach (var c in _machine.Characters)
            {
                if (give.Contains("phoenix")) c.Phoenix = Content.ItemOf(Core.ItemKind.Phoenix)?.StackLimit ?? 0;
                if (give.Contains("potions")) { c.HealthPotions = Content.ItemOf(Core.ItemKind.HealthPotion)?.StackLimit ?? 0; c.ManaPotions = Content.ItemOf(Core.ItemKind.ManaPotion)?.StackLimit ?? 0; }
            }
            int gold = GameArgs.GetInt("-debug-gold", 0);   // money for shop tests
            if (gold > 0) foreach (var c in _machine.Characters) c.Gold = gold;
            int xp = GameArgs.GetInt("-debug-xp", 0);   // level everyone up at battle start (stat screen captures)
            for (int i = 0; xp > 0 && _machine.Sim != null && i < _machine.Sim.Players.Length; i++) _machine.Sim.GrantXp(i, xp);
            if (GameArgs.Has("-debug-chest") && _machine.Sim != null)   // one chest inside the boss: never in reach (cheats smoke, T29c)
                _machine.Sim.SpawnChest(new Core.ChestDef { Key = "chest.debug", Gold = 25, PotionChance = 1f }, Content.Arena.BossPosition, 1);
            int wave = GameArgs.GetInt("-debug-wave", 0);   // NPC wave on a ring around the arena (T19)
            if (wave > 0 && _machine.Sim != null) EventLog.Begin("debug_wave", TimeManager.Tick).Add("spawned", _machine.Sim.SpawnWave(wave).Count).End();
            float hp = GameArgs.GetFloat("-debug-boss-hp", -1f);
            if (hp > 0f && _machine.Sim != null)
            {
                _machine.Sim.Boss.Hp = Mathf.Max(1, (int)(_machine.Sim.Boss.MaxHp * hp));
                EventLog.Begin("debug_boss_hp", TimeManager.Tick).Add("hp", _machine.Sim.Boss.Hp).End();
            }
#endif
        }

        void PublishState(uint tick)
        {
            State.Value = (byte)_machine.State;
            CountdownEnd.Value = _machine.CountdownEnd;
            Level.Value = _machine.Level;
            Paused.Value = _machine.Paused;
            SimTick.Value = _machine.Sim?.Tick ?? tick;
            PublishOpenedChests();
            ArenaSealed.Value = _machine.Sim?.Map != null && _machine.Sim.BattleStarted;
            if (_machine.Campaign != null)
            {
                var party = new List<CharacterState>();
                for (int i = 0; i < _machine.Slots.Length; i++) if (_machine.Slots[i].Connected) party.Add(_machine.Characters[i]);
                OpenLevels.Value = (byte)_machine.Campaign.Open(party);
            }
            for (int i = 0; i < _avatars.Length; i++)
                if (_avatars[i] != null)
                {
                    _avatars[i].Character.Value = CharacterView.Of(_machine.Characters[i], Content.Progression);
                    if (PlayerAvatar.OwnedUpdate(_avatars[i].Owned.Value, _machine.Characters[i]) is { } owned) _avatars[i].Owned.Value = owned;   // only on a change (T53)
                }
            var sim = _machine.Sim;
            var boss = sim?.BossRules ?? Content.BossOf(_machine.Campaign != null && _machine.Level >= 0 ? _machine.Campaign.Levels[_machine.Level].Boss : (ushort)0);
            BossId.Value = boss.Id;
            if (sim == null)
            {
                BossHp.Value = BossMaxHp.Value = (int)boss.MaxHp;
                BossPhase.Value = 1; BossTransitioning.Value = false; BossStatusMask.Value = 0;
                return;
            }
            BossHp.Value = sim.Boss.Hp; BossMaxHp.Value = sim.Boss.MaxHp; BossPhase.Value = (byte)sim.Boss.Phase;
            BossTransitioning.Value = sim.Boss.Transitioning; BossStatusMask.Value = sim.Boss.Statuses.Mask();

            var sample = EventLog.Begin("state", sim.Tick).Add("bossHp", sim.Boss.Hp);
            for (int i = 0; i < _avatars.Length; i++)
            {
                var p = sim.Players[i]; var a = _avatars[i];
                sample.Add($"hp{i}", p.Hp).Add($"mana{i}", (int)p.Mana).Add($"x{i}", p.Pos.X).Add($"z{i}", p.Pos.Y);
                if (a == null) continue;
                a.transform.SetPositionAndRotation(NetConvert.ToWorld(p.Pos), Quaternion.LookRotation(new Vector3(p.Facing.X, 0f, p.Facing.Y)));
                a.Element.Value = (byte)p.Element; a.Hp.Value = p.Hp; a.MaxHp.Value = p.MaxHp; a.Weapon.Value = p.Weapon?.Id ?? 0;
                a.Mana.Value = (int)p.Mana; a.MaxMana.Value = (int)Content.Player.MaxMana; a.Alive.Value = p.Alive;
                a.Cooldown0End.Value = p.CooldownEnd[0]; a.Cooldown1End.Value = p.CooldownEnd[1];
                a.Cooldown2End.Value = p.CooldownEnd[2]; a.Cooldown3End.Value = p.CooldownEnd[3];
                a.DashCooldownEnd.Value = p.DashCooldownEnd; a.InvulnerableEnd.Value = p.InvulnerableEnd;
                a.StatusMask.Value = p.Statuses.Mask(); a.ChannelSpell.Value = p.ChannelSpell;
            }
            if (_machine.State == MatchState.InBattle || _wasInBattle) sample.End();
            if (_machine.State != MatchState.InBattle) _wasInBattle = false;
        }

        /// Every tick, both players' absolute poses in one small unreliable message. A lost packet is simply
        /// superseded by the next one, so clients can never keep a stale position.
        void PublishSnapshot(uint tick)
        {
            _snaps.Clear();
            for (int i = 0; i < _avatars.Length; i++)
            {
                if (_avatars[i] == null) continue;
                var sim = _machine.Sim;
                var spawn = Content.Arena.Spawns[i];
                _snaps.Add(sim != null ? PlayerSnap.Of(sim, i, _queues[i].Ack)
                    : new PlayerSnap { Slot = (byte)i, Pos = new Vector2(spawn.X, spawn.Y), Ack = _queues[i].Ack, Unpredictable = true });   // facing +z
            }
            if (_snaps.Count > 0) RpcSnapshot(_snaps.ToArray(), _machine.Sim?.Tick ?? tick);   // the battle's time (SimTick)
        }

        /// Every tick while in battle, every enemy's pose, the boss's too (Id 0: it walks between its attacks, T103). note: no interest management; fine for 2 players and <= 40 NPCs (SPEC-v2 6.1).
        void PublishEnemies(uint tick)
        {
            var sim = _machine.Sim;
            if (sim == null || _machine.State != MatchState.InBattle) return;
            _enemySnaps.Clear();
            foreach (var e in sim.Enemies) _enemySnaps.Add(new EnemySnap { Id = (ushort)e.Id, Pos = new Vector2(e.Pos.X, e.Pos.Y) });
            if (_enemySnaps.Count > 0) RpcEnemies(_enemySnaps.ToArray(), _machine.Sim?.Tick ?? tick);
        }

        /// The sim's rule: a chest is open when any present player's save lists it. Sent only when the set grows.
        void PublishOpenedChests()
        {
            var keys = new HashSet<int>();
            for (int i = 0; i < _machine.Slots.Length; i++) if (_machine.Slots[i].Connected) keys.UnionWith(_machine.Characters[i].OpenedChests);
            if (keys.Count == OpenedChests.Value.Length) return;
            var sorted = new List<int>(keys); sorted.Sort();
            OpenedChests.Value = sorted.ToArray();
        }

        void PublishLobby()
        {
            var s = _machine.Slots;
            Lobby.Value = new LobbyInfo
            {
                Elements = Array.ConvertAll(s, x => (byte)x.Element), IsConnected = Array.ConvertAll(s, x => x.Connected),
                IsReady = Array.ConvertAll(s, x => x.Ready), WantsRematch = Array.ConvertAll(s, x => x.WantsRematch),
            };
            for (int i = 0; i < _avatars.Length; i++) if (_avatars[i] != null) _avatars[i].Element.Value = (byte)s[i].Element;
        }

        void PublishResult(uint tick)
        {
            var sim = _machine.Sim;
            Result.Value = new ResultInfo
            {
                Outcome = (byte)sim.Outcome, Ticks = sim.Tick - _battleStartTick, Match = _machine.MatchesStarted,   // the battle's time: a pause does not count
                Damage = Array.ConvertAll(sim.Players, p => p.DamageDealt),
                Healing = Array.ConvertAll(sim.Players, p => p.HealingDone),
                Xp = Array.ConvertAll(sim.Players, p => _machine.Earned(p.Slot).xp),
                Gold = Array.ConvertAll(sim.Players, p => _machine.Earned(p.Slot).gold),
                Opened = Array.ConvertAll(sim.Players, p => (byte)_machine.Earned(p.Slot).opened),
            };
        }

        void ResetAvatarsToSpawns()
        {
            for (int i = 0; i < _avatars.Length; i++)
            {
                var a = _avatars[i];
                if (a == null) continue;
                a.transform.SetPositionAndRotation(NetConvert.ToWorld(Content.Arena.Spawns[i]), Quaternion.identity);
                var el = Content.ElementOf(_machine.Slots[i].Element);
                if (el != null) a.Hp.Value = a.MaxHp.Value = (int)el.MaxHp;
                a.Mana.Value = a.MaxMana.Value = (int)Content.Player.MaxMana;
                a.Alive.Value = true; a.StatusMask.Value = 0; a.ChannelSpell.Value = 0;
                a.Cooldown0End.Value = a.Cooldown1End.Value = a.Cooldown2End.Value = a.Cooldown3End.Value = a.DashCooldownEnd.Value = a.InvulnerableEnd.Value = 0;
                a.Weapon.Value = Content.Player.StartLoadout.Length > 0 ? Content.Player.StartLoadout[0] : (ushort)0;
                _gates[i] = new IntentGate();
                _queues[i] = new IntentQueue();
            }
            PublishLobby();
        }

        /// T78 (AC-R2, AC-R3): this process's memory (working set, MB) and the CPU time it has used so far (ms, every thread).
        /// The working set comes from Windows itself: Unity's Mono answers 0 for Process.WorkingSet64.
        public static (float memMB, double cpuMs) ProcessUsage()
        {
            using var p = Process.GetCurrentProcess();
            return (WorkingSet.MB(), p.TotalProcessorTime.TotalMilliseconds);
        }

        void LogPerf(uint tick)
        {
            var (memMB, cpuMs) = ProcessUsage();
            double wallMs = _perfClock.Elapsed.TotalMilliseconds;
            float cpuPct = _perfWallMs > 0 ? (float)((cpuMs - _perfCpuMs) / (wallMs - _perfWallMs) * 100.0) : float.NaN;   // 100: one core busy
            _perfCpuMs = cpuMs; _perfWallMs = wallMs;
            _tickMs.Sort();
            int dropped = 0;
            foreach (var q in _queues) dropped += q.Dropped;
            var line = EventLog.Begin("perf", tick).Add("p50Ms", (float)_tickMs[_tickMs.Count / 2]).Add("p95Ms", (float)_tickMs[(int)(_tickMs.Count * 0.95)])
                .Add("maxMs", (float)_tickMs[_tickMs.Count - 1]).Add("monoMB", (float)(GC.GetTotalMemory(false) / (1024.0 * 1024.0)))
                .Add("inputDropped", dropped)   // T74: intents a full queue let go, since each player joined
                .Add("inputHeld", _held)   // T76: ticks a player waited for a late intent, since the server started
                .Add("inputWaiting", (float)_waiting / _tickMs.Count)   // T74: intents waiting in the queues, a tick's mean
                .Add("procMB", memMB);   // T78: the process's working set
            if (!float.IsNaN(cpuPct)) line.Add("cpuPct", cpuPct);   // T78: CPU over the window (the first has no start)
            var us = _model?.TimingsUs;   // AC-ML7: the model's answers in this window
            if (us != null && us.Count > 0)
            {
                us.Sort();
                line.Add("inferN", us.Count).Add("inferP50Us", us[us.Count / 2]).Add("inferP95Us", us[(int)(us.Count * 0.95f)])
                    .Add("inferUs", string.Join(",", us.ConvertAll(x => x.ToString("0.0", CultureInfo.InvariantCulture))));   // each answer: a run's p95 (T33)
                us.Clear();
            }
            line.End();
            _tickMs.Clear();
            _waiting = 0;
        }

        public static void LogEvent(string type, in NetEvent e) =>
            EventLog.Begin(type, e.Tick).Add("id", e.EventId).Add("ev", ((EvType)e.Type).ToString()).Add("a", e.A).Add("b", e.B)
                .Add("eid", e.Id).Add("eid2", e.Id2).Add("def", e.Def).Add("f1", e.F1).Add("f2", e.F2).Add("code", e.Code).End();

        // ---------- client side ----------

        [ObserversRpc]
        void RpcEvents(NetEvent[] events)
        {
            foreach (var e in events) LogEvent("rx", e);          // evidence first, presentation second
            if (ClientEvents == null) return;
            foreach (Action<NetEvent[]> handler in ClientEvents.GetInvocationList())
                try { handler(events); } catch (Exception ex) { UnityEngine.Debug.LogException(ex); }
        }

        /// To one client that came back into a level: the NPCs alive and the props broken, to draw without a sound.
        [TargetRpc]
        void TargetRecap(NetworkConnection conn, NetEvent[] events)
        {
            EventLog.Begin("recap", TimeManager.Tick).Add("events", events.Length).End();
            try { ClientRecap?.Invoke(events); } catch (Exception ex) { UnityEngine.Debug.LogException(ex); }
        }

        [ObserversRpc]
        void RpcSnapshot(PlayerSnap[] snaps, uint tick, Channel channel = Channel.Unreliable)
        {
            try { ClientSnapshot?.Invoke(snaps, tick); } catch (Exception ex) { UnityEngine.Debug.LogException(ex); }
        }

        [ObserversRpc]
        void RpcEnemies(EnemySnap[] enemies, uint tick, Channel channel = Channel.Unreliable)
        {
            try { ClientEnemies?.Invoke(enemies, tick); } catch (Exception ex) { UnityEngine.Debug.LogException(ex); }
        }

        [ObserversRpc]
        void RpcBeams(BeamView[] beams, uint tick, Channel channel = Channel.Unreliable)
        {
            try { ClientBeams?.Invoke(beams, tick); } catch (Exception ex) { UnityEngine.Debug.LogException(ex); }
        }
    }

    /// T78: the process's working set from Windows (PROCESS_MEMORY_COUNTERS), NaN if it will not say. Outside MatchServer:
    /// FishNet's code generator fails on extern methods inside a NetworkBehaviour.
    static class WorkingSet
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct Counters
        {
            public uint cb, PageFaultCount;
            public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage,
                QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(IntPtr process, ref Counters counters, uint size);

        public static float MB()
        {
            var c = new Counters { cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Counters>() };
            return K32GetProcessMemoryInfo(GetCurrentProcess(), ref c, c.cb) ? (ulong)c.WorkingSetSize / (1024f * 1024f) : float.NaN;
        }
    }
}
