using System.Collections.Generic;
using System.Linq;
using EG.Core;
using EG.Data;
using EG.Net;
using UnityEngine;
using UnityEngine.SceneManagement;
using EG.Client.Ui;

namespace EG.Client
{
    /// Presentation hub. Turns server state/events into visuals; never decides an outcome.
    public sealed class WorldView : MonoBehaviour
    {
        public ClientApp App { get; private set; }
        public Content Content { get; private set; }
        /// The rules of the boss being fought (the level's, or the arena guardian).
        public BossDef BossRules => Content.BossOf(MatchServer.Instance != null ? MatchServer.Instance.BossId.Value : (ushort)0);
        readonly WindStreaks _wind = new();
        /// The level's breakable props and chests (T33b).
        public PropViews Props { get; private set; }
        MapDef[] _levels;
        MarketView _market;
        string _levelScene;   // the biome scene loaded for the level's look

        /// Where the Market Altar stands and which shop it is: the level's, or the arena test bed's.
        public System.Numerics.Vector2 MarketAltar => Props.Map != null ? new System.Numerics.Vector2(Props.Map.Altar.x, Props.Map.Altar.y) : Content.Arena.Altar;
        public ushort MarketShop => Props.Map != null && Props.Map.Shop != null ? Props.Map.Shop.Def.Id : Content.Arena.Shop;
        public BossView Boss { get; private set; }
        public SpellViews Spells { get; private set; }
        public SnapshotClock Clock { get; private set; }
        /// The own character, moved the moment its intent is sent (T76).
        public Prediction Prediction { get; private set; }
        float _nextPredictionLog;
        public Transform Root => transform;
        /// The main menu's backdrop (T70).
        public MenuBackdrop Backdrop { get; private set; }

        MatchState _lastState;
        readonly Dictionary<int, Transform> _enemies = new();
        readonly Dictionary<int, Vector3> _enemyTargets = new();
        Vector3? _bossTarget;   // T103: where the last snapshot has the boss
        float _nextBossLog;
        readonly List<(Transform from, Transform vine)> _vines = new();   // T104: each healing minion's vine, drawn to the boss every frame
        readonly Dictionary<int, StrikeBar> _bars = new();   // T98: an NPC's windup bar, until its strike lands
        const float ShotLine = 0.2f;   // m: a ranged NPC's windup line (AC-YB1: a line is at most 0.3 m wide, a bar at least 1 m)
        uint _levelTick;   // the tick of the first NPCs since they were last cleared: those load with the level (T93)
        static Mesh _enemyMesh;
        static readonly Dictionary<Archetype, Mesh> NpcMeshes = new();
        static readonly Color NpcEyes = new(1f, 0.6f, 0.25f);

        public void Init(ClientApp app)
        {
            App = app;
            Content = app.Registry.Build();
            Lighting.Setup(transform);
            ArenaView.Create(transform, Content, app.Registry);
            _market = new MarketView(transform);   // T51
            Boss = BossView.Create(transform, Content);
            Spells = new SpellViews(this);
            Props = new PropViews(transform);
            _levels = new Campaign(Content).Levels;
            Clock = new SnapshotClock();
            Prediction = new Prediction(Content);
            Backdrop = new MenuBackdrop(transform, app.Registry);
            PlayerAvatar.ClientAdded += OnAvatarAdded;
            MatchServer.ClientEvents += OnEvents;
            MatchServer.ClientBeams += OnBeams;
            MatchServer.ClientEnemies += OnEnemies;
            MatchServer.ClientRecap += OnRecap;
            MatchServer.ClientSnapshot += OnSnapshot;
        }

        void OnDestroy()
        {
            PlayerAvatar.ClientAdded -= OnAvatarAdded;
            MatchServer.ClientEvents -= OnEvents;
            MatchServer.ClientBeams -= OnBeams;
            MatchServer.ClientEnemies -= OnEnemies;
            MatchServer.ClientRecap -= OnRecap;
            MatchServer.ClientSnapshot -= OnSnapshot;
            Clock.Dispose();
        }

        void OnAvatarAdded(PlayerAvatar a)
        {
            if (a.GetComponent<AvatarView>() == null) a.gameObject.AddComponent<AvatarView>().Init(this, a);
        }

        /// Server time the world is drawn at (seconds). Players, projectiles and beams all use this one clock.
        public float RenderTime => Clock.RenderTime;

        /// The battle's tick as last heard (MatchServer.SimTick): the sim's ends (invulnerability, cooldowns) are on it, and it
        /// stops in a solo pause where the network tick goes on (T46).
        public static uint ServerTickEstimate => MatchServer.Instance != null ? MatchServer.Instance.SimTick.Value : NetBootstrap.Manager.TimeManager.LastPacketTick.LastRemoteTick;

        void Update()
        {
            Clock.Advance(Time.unscaledDeltaTime);
            foreach (var a in PlayerAvatar.All)
            {
                int slot = a.Slot.Value;
                if (slot < 0 || slot > 1 || !Clock.TryPose(slot, out var pos, out float facing)) continue;
                if (a.IsOwner)   // T76: as predicted, or the server's pose while it is followed, with the corrections smoothed
                {
                    var drawn = Prediction.Draw(new System.Numerics.Vector2(pos.x, pos.y), Time.unscaledTime);
                    if (Prediction.Predicting) facing = Prediction.FacingAt(drawn, facing);
                    pos = new Vector2(drawn.X, drawn.Y);
                }
                a.transform.SetPositionAndRotation(new Vector3(pos.x, 0f, pos.y), Quaternion.Euler(0f, facing * Mathf.Rad2Deg, 0f));
            }
            var match = MatchServer.Instance;
            if (match == null)   // back on the main menu (T58): the level goes, the arena's light comes back
            {
                if (Props.Map != null) { Props.Clear(); ShowLevel(null); }
                if (Clock.Ready) { Clock.Reset(); Prediction.Forget(); }   // T133: the next game's server counts its ticks from 0 again
                return;
            }
            var state = match.MatchState;
            if (state != _lastState)
            {
                if (state == MatchState.Lobby || state == MatchState.WaitingForPlayers || state == MatchState.Countdown) { Spells.ClearAll(); ClearEnemies(); Props.Clear(); Prediction.SetLevel(null); }
                _lastState = state;
            }
            var map = state is MatchState.Countdown or MatchState.InBattle or MatchState.Results ? LevelMap(match.Level.Value) : null;
            if (map != Props.Map)   // a new level, or a new sim after a respawn (Countdown cleared it): props stand again
            {
                if (map == null) Props.Clear();
                else { Props.Build(map); Props.SyncOpened(match.OpenedChests.Value); }
                Prediction.SetLevel(map != null ? _levels[match.Level.Value] : null, map != null ? match.Level.Value : -1);
                ShowLevel(map);
            }
            Prediction.Sealed = match.ArenaSealed.Value;
            Prediction.BossRadius = BossRules.BodyRadius;
            if (Time.unscaledTime >= _nextPredictionLog) { _nextPredictionLog = Time.unscaledTime + 5f; LogPrediction(); }
            Props.Update(Time.deltaTime);
            Boss.SetBoss(match.BossId.Value, App.Registry.BossAssetOf(match.BossId.Value));
            Boss.Tint(BossHostile);
            Boss.Sync(match, RenderTime);
            if (state != MatchState.InBattle) _wind.Set(Vector3.forward, 0f);
            _wind.Update(Root, Time.deltaTime);
            Spells.Update(RenderTime);
            float k = 1f - Mathf.Exp(-Time.deltaTime * 15f);   // NPC poses arrive at tick rate: glide between them
            foreach (var (actor, t) in _enemies)
            {
                if (t == null || !_enemyTargets.TryGetValue(actor, out var target)) continue;
                Vector3 step = target - t.position;
                if (step.sqrMagnitude > 1e-4f) t.rotation = Quaternion.Slerp(t.rotation, Quaternion.LookRotation(new Vector3(step.x, 0f, step.z)), k);
                t.position = Vector3.Lerp(t.position, target, k);
            }
            if (_bossTarget is { } boss)   // the boss glides as they do; under the sand it sinks where it stood, then goes where it comes up unseen (T112)
                Boss.transform.position = Boss.Sunk ? boss : Boss.Burrowing ? Boss.transform.position : Vector3.Lerp(Boss.transform.position, boss, k);
            DrawVines();
            if (state == MatchState.InBattle && _bossTarget is { } heard && !Boss.Burrowing && Time.unscaledTime >= _nextBossLog)   // AC-BM5 (T104): drawn and heard, twice a second (not drawn under the sand)
            {
                _nextBossLog = Time.unscaledTime + 0.5f;
                var drawn = Boss.transform.position;
                EventLog.Begin("boss_pos", ServerTickEstimate).Add("dx", drawn.x).Add("dz", drawn.z).Add("sx", heard.x).Add("sz", heard.z).End();
            }
        }

        void OnEvents(NetEvent[] events)
        {
            foreach (var e in events)
            {
                try
                {
                    Spells.Handle(e);
                    HandleEnemy(e);
                    HandleWorld(e);
                    Prediction.OnEvent(e);
                    Boss.Handle(e);
                    if (e.Kind == EvType.Damage || e.Kind == EvType.Heal) FloatingText.Spawn(this, e);
                    if (e.Kind == EvType.Damage) HitSparks(e);
                    else if (e.Kind == EvType.LevelUp) Vfx.LevelUp(NetConvert.ToWorld(e.P, 0.05f));   // T69
                    bool heard = false;   // T77: the own cast's sound played at its press
                    foreach (var a in PlayerAvatar.All) { var view = a.GetComponent<AvatarView>(); if (view != null) heard |= view.Handle(e); }
                    if (!heard) Sfx.Play(e);
                }
                catch (System.Exception ex) { Debug.LogException(ex); }   // one broken visual must not hide the rest
            }
        }

        /// The biome scene carries the level's look (ground, decor) and its biome the light (T58); the arena, boss, props and
        /// chests are drawn as always. Out of the level, the arena's light again.
        void ShowLevel(MapAsset map)
        {
            if (_levelScene != null && (map == null || map.Scene != _levelScene))
            {
                SceneManager.UnloadSceneAsync(_levelScene); _levelScene = null;
                Lighting.Apply(Root, Lighting.Arena);
            }
            _market.Show(MarketAltar, map != null);
            if (map == null || string.IsNullOrEmpty(map.Scene) || _levelScene != null) return;
            _levelScene = map.Scene;
            SceneManager.LoadSceneAsync(map.Scene, LoadSceneMode.Additive).completed += _ =>
            {
                bool still = _levelScene == map.Scene;   // left before it was up: the arena's light stays
                Dress(SceneManager.GetSceneByName(map.Scene), still ? map.Biome : null, Root);
                if (still) EventLog.Begin("level_scene", 0).Add("scenes", Scenes()).End();   // T70: no backdrop left with it
            };
        }

        /// A biome scene, loaded: its decor fades before characters and its market's sign is lit; then (with a biome) the
        /// biome's light and motes (T58), the motes moved into the scene so they go with it. A level's, and the menu's backdrop (T70).
        internal static void Dress(Scene scene, BiomeAsset b, Transform root)
        {
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.name != "Decor") continue;
                Occluder.ApplyToDecor(r.transform);
                if (r.transform.Find("Market") is { } house) MarketView.LightSign(house);   // T51: the level's market house
            }
            if (b == null) return;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (GameArgs.Get("-look") is string look) JsonUtility.FromJsonOverwrite(look, b);   // tuning a profile without a build: -look {"Exposure":0.4}
#endif
            Lighting.Apply(root, b);
            if (b.Fall.a > 0f) SceneManager.MoveGameObjectToScene(Vfx.Fall(b.Fall, b.FallRate, b.FallSpeed, b.FallSize, b.FallBlinks, b.FallWind, b.FallFlakes).gameObject, scene);   // goes with the scene
            if (b.Embers.a > 0f) SceneManager.MoveGameObjectToScene(Vfx.Embers(b.Embers, b.EmberRate).gameObject, scene);   // T68: the Volcano's, over its ash
            if (b.Shafts.a > 0f) SceneManager.MoveGameObjectToScene(Vfx.Shafts(b.Shafts, Quaternion.Euler(b.SunAngles.x, b.SunAngles.y, 0f) * Vector3.forward).gameObject, scene);
        }

        /// The scenes loaded now, in order (T70: the menu-loop scenario finds what was left behind).
        internal static string Scenes() => string.Join(",", Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(s => s.isLoaded).Select(s => s.name));

        MapAsset LevelMap(int index) => index >= 0 && index < _levels.Length ? App.Registry.Maps.Find(m => m.Id == _levels[index].Id) : null;

        static readonly Color StoneDust = new(0.78f, 0.74f, 0.66f), Gold = new(1f, 0.85f, 0.4f);

        /// The moment a prop breaks or a chest opens (both clients get the same event at the same tick).
        void HandleWorld(in NetEvent e)
        {
            if (e.Kind == EvType.Wind) _wind.Set(new Vector3(e.V.x, 0f, e.V.y), e.F1);
            if (e.Kind == EvType.PropBroken && Props.Break(e.Id))
            {
                var at = NetConvert.ToWorld(e.P, 0.6f);
                Vfx.Burst(at, StoneDust, 40, 5f, 0.25f, 0.7f);
                string loot = (e.F1 > 0 ? Strings.T("loot.gold", e.F1) : "") + ((e.Code & 1) != 0 ? (e.F1 > 0 ? " · " : "") + Strings.T("loot.potion") : "");
                if (loot.Length > 0) FloatingText.Say(Root, at + Vector3.up * 1.4f, loot, Gold);
            }
            else if (e.Kind == EvType.ChestOpened && Props.Open((int)e.Id))
            {
                var at = NetConvert.ToWorld(e.P, 0.7f);
                Vfx.Burst(at, ArenaView.RuneColor, 50, 3.5f, 0.2f, 0.9f);
                string loot = Strings.T("loot.gold", e.F1) + ((e.Code & 1) != 0 ? " · " + Strings.T("loot.potion") : "") + ((e.Code & 2) != 0 ? " · " + Strings.T("loot.rare") : "");
                FloatingText.Say(Root, at + Vector3.up * 1.6f, loot, Gold);
            }
        }

        /// Back in a level that went on without us (SPEC-v3 §3.3): the NPCs alive and the props broken are put in
        /// place as they stand, with none of the effects of the moment they appeared or broke.
        void OnRecap(NetEvent[] events)
        {
            foreach (var e in events)
            {
                if (e.Kind == EvType.EnemySpawn) HandleEnemy(e, recap: true);
                else if (e.Kind == EvType.PropBroken) { Props.Break(e.Id); Prediction.OnEvent(e); }
            }
        }

        void OnSnapshot(PlayerSnap[] snaps, uint tick)
        {
            var own = InputSender.Own();
            if (own == null) return;
            foreach (var s in snaps) if (s.Slot == own.Slot.Value) Prediction.OnSnapshot(s, tick, Time.unscaledTime);
        }

        /// AC-F2 evidence every 5 s while there is any (Tools/check_events.py sums the lines): how far the walking steps the
        /// server took were from where the client had put them, and the corrections, teleports and switches it drew.
        void LogPrediction()
        {
            var p = Prediction;
            foreach (var (tick, ack, size, dash, owed) in p.BigFixes)
                EventLog.Begin("pred_fix", tick).Add("ack", ack).Add("m", size).Add("dash", dash).Add("owed", owed).End();
            foreach (var (tick, size, atSwitch, sinceJump, server, drawn) in p.Snaps)
                EventLog.Begin("pred_snap", tick).Add("m", size).Add("atSwitch", atSwitch).Add("sinceJump", sinceJump)
                    .Add("sx", server.X).Add("sz", server.Y).Add("dx", drawn.X).Add("dz", drawn.Y).End();
            if (p.Errors.Count == 0 && p.Jumps + p.Teleports + p.Switches == 0) { p.ClearEvidence(); return; }
            p.Errors.Sort();
            int n = p.Errors.Count;
            EventLog.Begin("pred", ServerTickEstimate).Add("n", n).Add("over", p.Errors.Count(e => e > 0.1f))
                .Add("p95", n > 0 ? p.Errors[(int)(n * 0.95f)] : 0f).Add("max", n > 0 ? p.Errors[n - 1] : 0f).Add("maxFix", p.MaxCorrection).Add("maxStep", p.MaxStep)
                .Add("jumps", p.Jumps).Add("teleports", p.Teleports).Add("switches", p.Switches).End();
            p.ClearEvidence();
        }

        void OnBeams(BeamView[] beams, uint tick) => Spells.SetBeams(beams);

        /// A healing minion's vine of light reaches the boss wherever it is drawn (T104), every frame; it goes with its minion.
        void DrawVines()
        {
            _vines.RemoveAll(v => v.from == null);
            var to = Boss.transform.position + Vector3.up * 0.3f;
            foreach (var (from, vine) in _vines) Vfx.Strip(vine, from.position + Vector3.up * 0.3f, to, 0.14f);
        }

        // ---------- non-boss enemies: the biome kit's model when the enemy has one (T33), else carved-stone placeholders ----------

        void HandleEnemy(in NetEvent e, bool recap = false)
        {
            if (e.Kind == EvType.Death) DropBar(e.A);   // a dead NPC strikes nobody: its bar goes with it
            if (e.Kind == EvType.EnemySpawn)
            {
                if (_levelTick == 0) _levelTick = e.Tick;
                if (_enemies.Remove(e.A, out var old)) Destroy(old.gameObject);
                var def = Content.Enemy(e.Def);
                var asset = def != null ? App.Registry.Enemies.Find(x => x.Def.Id == def.Id) : null;
                var kit = asset?.Model;
                // The root goes where the server says; the model is its child, posed by the NpcAnimator (T59).
                var go = new GameObject($"Enemy{Actor.EnemyId(e.A)}");
                go.transform.SetParent(Root, false);
                go.transform.SetPositionAndRotation(new Vector3(e.P.x, 0f, e.P.y), Quaternion.Euler(0f, 180f, 0f));
                go.transform.localScale = Vector3.one * (kit != null ? e.F1 / def.Radius * asset.ModelScale : def != null ? e.F1 / 0.5f : e.F1);   // kit models are built at size
                var body = kit != null ? Instantiate(kit) : def != null ? NpcModel(def.Archetype) : Shapes.Spawn("Dummy", EnemyMesh, Vfx.Mat("M_StoneDark"), Root);
                body.transform.SetParent(go.transform, false);
                var anim = go.AddComponent<NpcAnimator>();
                anim.Init(def, body.transform);
                bool withTheLevel = e.Tick == _levelTick && MatchServer.Instance != null && MatchServer.Instance.Level.Value >= 0;   // the v1 arena loads none
                if (NpcAnimator.RisesInView(App.Camera, go.transform.position, 2f, recap, withTheLevel))   // T93: none pops up in sight
                    anim.Rise(summoned: MatchServer.Instance != null && (MatchServer.Instance.ArenaSealed.Value || MatchServer.Instance.Level.Value < 0));   // in the boss's ring: its call
                _enemies[e.A] = go.transform;
                _enemyTargets[e.A] = go.transform.position;
                if (def != null && def.Element != Element.None && def.Element != Element.Arcane) ElementMark(go.transform, def.Element);
                if (def != null && def.HealBoss > 0f)   // a boss's healing minion (it never moves): a vine of light to the boss it mends, wherever the boss is
                {
                    var vine = Vfx.StripRenderer("HealVine", go.transform, Vfx.Mat("M_Line"));
                    Vfx.SetColor(vine, new Color(0.6f, 1f, 0.35f) * 0.9f);
                    _vines.Add((go.transform, vine.transform));
                    DrawVines();
                }
            }
            else if (e.Kind == EvType.NpcWindup)
            {
                float seconds = Mathf.Max(0.1f, (e.T1 - e.Tick) * SimConstants.Dt);
                if (_enemies.TryGetValue(e.A, out var npc)) npc.GetComponent<NpcAnimator>().Windup(new Vector3(e.V.x, 0f, e.V.y), seconds);
                var def = Content.Enemy(e.Def);
                if (def == null || def.Damage <= 0f) return;   // a harmless swing (the Root Guardian's sapling) is no danger; the AI reads none either (Danger)
                float width;
                if (def.Archetype == Archetype.Ranged)   // SPEC-v4 §5.1: a shot is a thin line down its aim, as far as it keeps away
                {
                    width = ShotLine;
                    var line = Vfx.StripRenderer("NpcTelegraph", Root, Vfx.Mat("M_Line"));
                    var from = new Vector3(e.P.x, 0.05f, e.P.y);
                    Vfx.Strip(line.transform, from, from + new Vector3(e.V.x, 0f, e.V.y) * def.KeepMax, width);
                    DangerEdge.Mark(line, HostileOf(e.A, e.Def) * 1.2f);
                    Destroy(line.gameObject, seconds);
                }
                else   // a swing or a charge: the ground the server's strike covers, filling until it lands (T98)
                {
                    DropBar(e.A);
                    var strike = CombatSim.NpcStrikeShape(def, new System.Numerics.Vector2(e.P.x, e.P.y), new System.Numerics.Vector2(e.V.x, e.V.y));
                    var bar = _bars[e.A] = StrikeBar.Draw(Root, strike, HostileOf(e.A, e.Def), e.Tick * SimConstants.Dt, e.T1 * SimConstants.Dt);
                    width = bar.Width;
                }
                // AC-YB1, AC-YB2 (Tools/check_events.py): what was drawn, and the tick its bar is full (the strike's)
                EventLog.Begin("npc_mark", e.Tick).Add("a", e.A).Add("def", e.Def).Add("arch", def.Archetype.ToString()).Add("w", width).Add("end", e.T1).End();
            }
            else if (e.Kind == EvType.Damage && e.F1 > 0f && Actor.IsEnemy(e.A) && _enemies.TryGetValue(e.A, out var hurt))
                hurt.GetComponent<NpcAnimator>().Hit();
            else if (e.Kind == EvType.Death && Actor.IsEnemy(e.A) && _enemies.Remove(e.A, out var dead))
            {
                Vfx.Burst(dead.position + Vector3.up * 0.6f, new Color(0.7f, 0.65f, 0.6f), 30, 4f, 0.2f, 0.6f);
                if (e.Code != 1) LootOrb.Drop(Root, dead.position, (int)e.F1, (int)e.F2);   // 1: cleared at the arena seal
                if (e.Code == 2) Vfx.Burst(dead.position + Vector3.up * 1f, new Color(1f, 0.85f, 0.4f), 50, 5f, 0.25f, 0.8f);   // an elite's weapon (T47)
                dead.GetComponent<NpcAnimator>().Die();   // it falls apart, then goes (T59)
                _enemyTargets.Remove(e.A);
            }
        }

        void OnEnemies(EnemySnap[] snaps, uint tick)
        {
            foreach (var s in snaps)
                if (s.Id == 0)   // the boss (Actor.Enemy(0) is Actor.Boss): drawn there, and the own character meets its body there (T104)
                {
                    _bossTarget = new Vector3(s.Pos.x, 0f, s.Pos.y);
                    Prediction.BossPos = new System.Numerics.Vector2(s.Pos.x, s.Pos.y);
                }
                else if (_enemies.ContainsKey(Actor.Enemy(s.Id))) _enemyTargets[Actor.Enemy(s.Id)] = new Vector3(s.Pos.x, 0f, s.Pos.y);
        }

        /// Where the closest drawn NPC is, if one is within `range` (bots use it to pick a target).
        public Vector2? NearestEnemy(Vector2 from, float range)
        {
            Vector2? best = null; float bestD = range;
            foreach (var t in _enemies.Values)
            {
                if (t == null) continue;
                var p = new Vector2(t.position.x, t.position.z);
                float d = Vector2.Distance(p, from);
                if (d <= bestD) { best = p; bestD = d; }
            }
            return best;
        }

        void ClearEnemies()
        {
            foreach (var t in _enemies.Values) if (t != null) Destroy(t.gameObject);
            foreach (var b in _bars.Values) if (b != null) Destroy(b.gameObject);
            _enemies.Clear(); _enemyTargets.Clear(); _bars.Clear(); _levelTick = 0;
            _bossTarget = null; Boss.transform.position = new Vector3(Content.Arena.BossPosition.X, 0f, Content.Arena.BossPosition.Y);   // a new sim: at its spawn
            Prediction.BossPos = Content.Arena.BossPosition; _vines.Clear();
        }

        /// The bar of `actor`'s windup goes (it ends itself once its strike has landed: StrikeBar).
        void DropBar(int actor) { if (_bars.Remove(actor, out var bar) && bar != null) Destroy(bar.gameObject); }

        /// Carved-stone NPC, built for a 0.5 m body: brute (boulder with fists), seer (tall crystal), ram (low slab with a horn).
        GameObject NpcModel(Archetype a)
        {
            if (!NpcMeshes.TryGetValue(a, out var mesh))
            {
                var mb = new MeshBuilder(); var stone = new Color(0.55f, 0.52f, 0.56f);
                switch (a)
                {
                    case Archetype.Melee:
                        Shapes.Rock(mb, new Vector3(0f, 0.75f, 0f), new Vector3(0.55f, 0.6f, 0.45f), 41, 0.2f, stone);
                        Shapes.Rock(mb, new Vector3(0f, 1.45f, 0.05f), new Vector3(0.28f, 0.25f, 0.26f), 42, 0.2f, stone);
                        Shapes.Rock(mb, new Vector3(-0.62f, 0.55f, 0.15f), new Vector3(0.22f, 0.24f, 0.22f), 43, 0.25f, stone);
                        Shapes.Rock(mb, new Vector3(0.62f, 0.55f, 0.15f), new Vector3(0.22f, 0.24f, 0.22f), 44, 0.25f, stone);
                        break;
                    case Archetype.Ranged:
                        Shapes.Crystal(mb, new Vector3(0f, 0.1f, 0f), 0.32f, 1.7f, stone, Quaternion.identity, 5);
                        Shapes.Rock(mb, new Vector3(0f, 0.15f, 0f), new Vector3(0.42f, 0.18f, 0.42f), 45, 0.2f, stone);
                        break;
                    default:
                        Shapes.Rock(mb, new Vector3(0f, 0.42f, 0f), new Vector3(0.5f, 0.36f, 0.65f), 46, 0.22f, stone);
                        Shapes.Crystal(mb, new Vector3(0f, 0.55f, 0.55f), 0.13f, 0.7f, stone, Quaternion.Euler(80f, 0f, 0f), 4);
                        break;
                }
                NpcMeshes[a] = mesh = mb.Build($"Npc{a}");
            }
            var go = Shapes.Spawn("Npc", mesh, Vfx.Mat("M_StoneDark"), Root);
            var eyes = new GameObject("Eyes"); eyes.transform.SetParent(go.transform, false);
            eyes.transform.localPosition = a switch { Archetype.Melee => new Vector3(0f, 1.5f, 0.28f), Archetype.Ranged => new Vector3(0f, 1.95f, 0f), _ => new Vector3(0f, 0.6f, 0.62f) };
            Vfx.Glow(eyes.transform, NpcEyes, a == Archetype.Ranged ? 0.9f : 0.5f, 1.4f);
            return go;
        }

        static Mesh _gem;

        /// The NPC's element over its head (T25, AC-E5): a glowing gem in the element's colour, one size whatever the model's scale.
        void ElementMark(Transform enemy, Element element)
        {
            float top = enemy.position.y + 1.5f;
            foreach (var r in enemy.GetComponentsInChildren<Renderer>()) top = Mathf.Max(top, r.bounds.max.y);
            if (_gem == null) { var mb = new MeshBuilder(); Shapes.Crystal(mb, Vector3.zero, 0.17f, 0.42f, Color.white, Quaternion.identity, 4); _gem = mb.Build("ElementGem"); }
            var gem = Shapes.Spawn("ElementMark", _gem, Vfx.Mat("M_RuneGlow"), enemy, shadows: false);
            gem.transform.position = new Vector3(enemy.position.x, top + 0.4f, enemy.position.z);
            gem.transform.localScale = Vector3.one / Mathf.Max(0.01f, enemy.lossyScale.x);
            var c = ColorOf(element);
            Vfx.SetColor(gem.GetComponent<MeshRenderer>(), c * 1.8f);
            Vfx.Glow(gem.transform, c, 0.8f, 0.8f);
        }

        /// Unit-radius carved stone (scaled by the enemy's body radius).
        static Mesh EnemyMesh
        {
            get
            {
                if (_enemyMesh != null) return _enemyMesh;
                var mb = new MeshBuilder();
                Shapes.Lathe(mb, Vector3.zero, new[]
                {
                    new Vector2(1.1f, 0f), new Vector2(1.0f, 0.3f), new Vector2(0.85f, 1.9f), new Vector2(1.0f, 2.1f),
                    new Vector2(0.7f, 2.6f), new Vector2(0.01f, 2.8f),
                }, 7, new Color(0.55f, 0.52f, 0.56f));
                return _enemyMesh = mb.Build("EnemyPlaceholder");
            }
        }

        public Color ColorOf(Element e) => App.Registry.ColorOf(e);

        /// T69: a hit's sparks where it landed, in its element's colour: a player's spell's (a weapon spell's, its caster's); an
        /// NPC's own; the boss's and the lava's a neutral white, never its danger magenta. Strong or weak as the affinity matrix
        /// took it. Damage over time is shown by its status.
        void HitSparks(in NetEvent e)
        {
            if (e.F1 < 1f || Content.Status(e.Def) != null) return;
            Element element = Element.None;
            if (e.B >= 0)
            {
                var spell = Content.Spell(e.Def);
                element = spell != null && spell.Element != Element.None ? spell.Element : ElementOf(e.B);
            }
            else if (Actor.IsEnemy(e.B) && e.B != Actor.Boss)
                element = Content.Enemy(e.Def)?.Element ?? Content.Spell(e.Def)?.Element ?? Element.None;   // its blow (Def: the NPC) or its shot
            var at = NetConvert.ToWorld(e.P, e.A == Actor.Boss ? 2.2f : 1f);
            Vfx.Hit(at, element == Element.None ? Vfx.NeutralHit : ColorOf(element), (e.Code & Damage.Strong) != 0, (e.Code & Damage.Weak) != 0);
        }

        static Element ElementOf(int slot)
        {
            foreach (var a in PlayerAvatar.All) if (a.Slot.Value == slot) return (Element)a.Element.Value;
            return Element.None;
        }
        public Color ColorOfSpell(ushort def, int owner)
        {
            var s = Content.Spell(def);
            return s != null ? ColorOf(s.Element) : Hostile.Of(ColorOf, Element.None);
        }

        /// SPEC-v4 §4.1: an enemy's thing in its element's colour (Hostile): an NPC's (`actor` an NPC, `def` its EnemyDef)
        /// in the NPC's element, the boss's in its phase's.
        public Color HostileOf(int actor, ushort def)
        {
            var boss = Content.BossOf(MatchServer.Instance != null ? MatchServer.Instance.BossId.Value : (ushort)0);
            return Hostile.Of(ColorOf, Hostile.ElementOf(Content, boss, Boss.Phase, actor, def));
        }

        /// The boss's things now.
        public Color BossHostile => HostileOf(Actor.Boss, 0);
    }
}
