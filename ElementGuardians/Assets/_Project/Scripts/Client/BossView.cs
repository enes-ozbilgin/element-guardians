using System.Collections.Generic;
using EG.Core;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// SPEC-v4 §4.1 (AC-RK1, AC-RK2): the one place an enemy's colour comes from: its element's colour (ElementAsset.Color)
    /// in an enemy tone, Arcane purple for a thing of no element. A boss's thing is of its current phase's element, an NPC's
    /// of the NPC's own.
    public static class Hostile
    {
        /// An element's colour as an enemy's: its hue, strongly saturated and at full brightness.
        public static Color Tone(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out _);
            return Color.HSVToRGB(h, Mathf.Max(s, 0.75f), 1f);
        }

        /// What an enemy's thing is of: `actor` an NPC (`def` its EnemyDef), its element; else the boss's, its phase's.
        public static Element ElementOf(Content c, BossDef boss, int phase, int actor, ushort def)
        {
            if (Actor.IsEnemy(actor) && actor != Actor.Boss) return c.Enemy(def)?.Element ?? Element.None;
            return boss != null && phase >= 1 && phase <= boss.Phases.Length ? boss.Phases[phase - 1].Element : Element.None;
        }

        /// The enemy tone of `e` (none: Arcane) by the elements' colours.
        public static Color Of(System.Func<Element, Color> colorOf, Element e) => Tone(colorOf(e is Element.None ? Element.Arcane : e));
    }

    /// T105 (SPEC-v4 §7.1, AC-BM10): the walk read from where the boss is drawn (the server's position, glided like an NPC's):
    /// a step every stride, so as often as it goes fast; a sway, one swing a step, a forward lean and a dip as a foot lands,
    /// all with the speed. Standing, none of them.
    public sealed class BossGait
    {
        public const float Stride = 1.4f;              // m a step
        const float FullWalk = 2.5f;                   // m/s (the Magma Titan's): the full sway and lean
        const float Still = 0.05f, Jump = 20f;         // m/s: below, it stands; above, a new sim put it back, no walk
        const float SwayDeg = 5f, LeanDeg = 8f, BobM = 0.08f, SwingDeg = 28f;
        Vector3? _last;

        public float Speed { get; private set; }       // m/s, eased
        public float Cycle { get; private set; }       // steps taken, and how far into the next
        public Vector3 Heading { get; private set; } = Vector3.back;
        public int Steps => (int)Cycle;
        float Walking => Mathf.Clamp01(Speed / FullWalk);
        public float Sway => SwayDeg * Walking * Mathf.Sin(Cycle * Mathf.PI);
        public float Lean => LeanDeg * Walking;
        public float Bob => -BobM * Walking * (1f - Mathf.Abs(Mathf.Sin(Cycle * Mathf.PI)));
        /// The side whose foot came down last, as the boss's own x (it faces -Z, its left at +X): the right on an even step.
        public float FootSide => Steps % 2 == 0 ? -1f : 1f;
        /// T113: how far forward the leg on `side` (+1 left, -1 right) swings from the hip, in degrees: ahead as its foot comes
        /// down, as far behind as the other's does, the two passing mid-step; as far as it walks fast, straight standing.
        public float Swing(float side) => SwingDeg * Walking * Mathf.Cos((Cycle - Steps) * Mathf.PI) * side * FootSide;
        /// That leg's turn at the hip: about the body's x, a positive turn putting the foot forward (to -Z, the way it faces).
        public Quaternion LegTurn(float side) => Quaternion.Euler(Swing(side), 0f, 0f);
        /// The lean forward and the sway side to side, as a rotation of the whole body.
        public Quaternion Tilt => Quaternion.AngleAxis(Lean, Vector3.Cross(Vector3.up, Heading)) * Quaternion.AngleAxis(Sway, Heading);

        /// Where the boss is drawn this frame; true when a foot comes down.
        public bool Step(Vector3 pos, float dt)
        {
            var from = _last ?? pos;
            _last = pos;
            if (dt <= 0f) return false;
            var d = pos - from; d.y = 0f;
            float v = d.magnitude / dt;
            if (v > Jump) { Speed = 0f; return false; }
            if (v > Still) Heading = d / d.magnitude;
            Speed = Mathf.Lerp(Speed, v, 1f - Mathf.Exp(-dt * 8f));
            if (Speed < Still) Speed = 0f;
            int before = Steps;
            Cycle += Speed * dt / Stride;
            return Steps > before;
        }
    }

    /// The Ancient Guardian: floating carved-stone fragments around a crystal core, two broken rune rings.
    /// Rigid pieces animated procedurally (no skinning). Body silhouette stays inside the collision radius.
    /// A level's boss with a kit model (BossAsset.Model, T35+) is shown instead and animated the same way: its parts are
    /// found by name (Half.L/R part on a telegraph, Leg.L/R step with the walk, Ring.* spin, Shard.* orbit, Core glows with
    /// the attack stage).
    public sealed class BossView : MonoBehaviour
    {
        const float BodyScale = 1.3f;   // AC-V1: guardian >= 20 % of screen height
        static readonly Color CrackColor = new(0.9f, 0.35f, 1f);

        sealed class Frag { public Transform T; public Vector3 Rest; public Quaternion RestRot; public Vector3 Out; public float Phase; }

        readonly List<Frag> _frags = new();
        Transform _body, _core, _ringA, _ringB;
        MeshRenderer _coreRenderer, _stoneRenderer, _hitRing;
        Color _hostile;
        Light _coreLight;
        Content _c;
        AttackStage _stage = AttackStage.Recovery;
        bool _attacking, _transition, _dead;
        float _stageStart, _flash, _expand, _slump, _deathTime;
        int _phase = 1;
        Vector3 _face = Vector3.back;
        Occluder _occluder;
        ushort _bossId = ushort.MaxValue;
        GameObject _kit;
        readonly List<(Transform t, Vector3 rest, Quaternion restRot)> _halves = new(), _legs = new(), _shards = new(), _rings = new();
        Transform _kitCore;
        float _burrowFrom, _burrowUntil, _sink;   // under the sand (a Burrow emitter), in render time
        const float SinkTime = 0.35f;             // s to go under, and to come up
        /// T112: from the word that it goes under until it has come up again it is not drawn where the server has it (WorldView):
        /// it sinks where it stood, and only once it is under does it go where it comes up.
        public bool Burrowing { get; private set; }
        public bool Sunk => _sink >= 1f;
        MeshRenderer _storm; float _stormRadius = StormClear;   // the sandstorm (a phase's Sight) round the local player
        const float StormClear = 40f, StormInner = 0.25f;
        MeshRenderer _ice;   // frozen ground (a phase's Ice) over the whole arena
        MeshRenderer _lava; float _phaseFrom;   // lava creeping in from the rim (a phase's LavaSpeed), timed from the phase's start
        const float LavaInner = 0.3f;
        /// How far from the arena's centre the ground is safe right now (no lava: infinity). Bots keep inside it.
        public float SafeRadius { get; private set; } = float.PositiveInfinity;
        readonly BossGait _gait = new();   // T105
        Quaternion _turn = Quaternion.identity;   // the way it faces, eased; the walk tilts it

        public static BossView Create(Transform parent, Content c)
        {
            var go = new GameObject("Guardian");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(c.Arena.BossPosition.X, 0f, c.Arena.BossPosition.Y);
            var view = go.AddComponent<BossView>();
            view._c = c;
            view.Build();
            return view;
        }

        void Build()
        {
            _body = new GameObject("Body").transform; _body.SetParent(transform, false);
            _body.localScale = Vector3.one * BodyScale;
            var stone = new MeshBuilder();
            var rng = new System.Random(3);
            // Fragment layout: (center, size, seed). Silhouette: head, shoulders, chest shell, fists, skirt of rubble.
            var parts = new List<(string name, Vector3 at, Vector3 size, Vector3 outDir)>
            {
                ("Head", new Vector3(0f, 4.15f, 0.1f), new Vector3(0.62f, 0.66f, 0.55f), Vector3.up),
                ("Face", new Vector3(0f, 4.05f, -0.42f), new Vector3(0.52f, 0.62f, 0.16f), new Vector3(0f, 0f, -1f)),
                ("ShoulderL", new Vector3(-1.2f, 3.35f, 0.05f), new Vector3(0.9f, 0.55f, 0.72f), new Vector3(-1f, 0.4f, 0f)),
                ("ShoulderR", new Vector3(1.2f, 3.35f, 0.05f), new Vector3(0.9f, 0.55f, 0.72f), new Vector3(1f, 0.4f, 0f)),
                ("ChestL", new Vector3(-0.6f, 2.55f, -0.38f), new Vector3(0.5f, 0.7f, 0.38f), new Vector3(-1f, 0f, -0.5f)),
                ("ChestR", new Vector3(0.6f, 2.55f, -0.38f), new Vector3(0.5f, 0.7f, 0.38f), new Vector3(1f, 0f, -0.5f)),
                ("Back", new Vector3(0f, 2.8f, 0.6f), new Vector3(0.9f, 0.9f, 0.4f), Vector3.forward),
                ("Waist", new Vector3(0f, 1.6f, 0f), new Vector3(0.7f, 0.42f, 0.55f), Vector3.down),
                ("ArmL", new Vector3(-1.5f, 2.55f, 0.05f), new Vector3(0.36f, 0.62f, 0.36f), new Vector3(-1f, -0.2f, 0f)),
                ("ArmR", new Vector3(1.5f, 2.55f, 0.05f), new Vector3(0.36f, 0.62f, 0.36f), new Vector3(1f, -0.2f, 0f)),
                ("FistL", new Vector3(-1.3f, 1.6f, -0.35f), new Vector3(0.58f, 0.6f, 0.56f), new Vector3(-0.6f, -0.5f, -0.6f)),
                ("FistR", new Vector3(1.3f, 1.6f, -0.35f), new Vector3(0.58f, 0.6f, 0.56f), new Vector3(0.6f, -0.5f, -0.6f)),
            };
            for (int i = 0; i < 7; i++)
            {
                float a = i / 7f * Mathf.PI * 2f;
                parts.Add(($"Rubble{i}", new Vector3(Mathf.Sin(a) * 0.9f, 0.75f + (i % 2) * 0.2f, Mathf.Cos(a) * 0.9f), new Vector3(0.28f, 0.22f, 0.26f), new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a))));
            }

            var stoneMat = Vfx.Mat("M_GuardianStone");
            foreach (var (name, at, size, outDir) in parts)
            {
                var mb = new MeshBuilder();
                Shapes.Rock(mb, Vector3.zero, size, rng.Next(), 0.22f, new Color(0.55f, 0.55f, 0.6f));
                var go = Shapes.Spawn(name, mb.Build(name), stoneMat, _body);
                go.transform.localPosition = at;
                go.transform.localRotation = Quaternion.Euler((float)rng.NextDouble() * 20f - 10f, (float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 20f - 10f);
                _frags.Add(new Frag { T = go.transform, Rest = at, RestRot = go.transform.localRotation, Out = outDir.normalized, Phase = (float)rng.NextDouble() * 6f });
                if (_stoneRenderer == null) _stoneRenderer = go.GetComponent<MeshRenderer>();
            }

            // Horns: two long shards sweeping up and out — the silhouette read from the game camera.
            var head = _frags[0].T;
            foreach (float side in new[] { -1f, 1f })
            {
                var hb = new MeshBuilder();
                Shapes.Crystal(hb, Vector3.zero, 0.16f, 1.5f, new Color(0.6f, 0.58f, 0.64f), Quaternion.identity, 5);
                var horn = Shapes.Spawn("Horn", hb.Build("Horn"), stoneMat, head);
                horn.transform.localPosition = new Vector3(side * 0.42f, 0.55f, 0.05f);
                horn.transform.localRotation = Quaternion.Euler(-10f, 0f, -side * 38f);
            }
            head = _frags[1].T;   // eyes sit on the face plate
            foreach (float x in new[] { -0.17f, 0.17f })
            {
                var eye = new GameObject("Eye"); eye.transform.SetParent(head, false);
                eye.transform.localPosition = new Vector3(x * 1.2f, 0.1f, -0.22f);
                Vfx.Glow(eye.transform, Color.Lerp(CrackColor, Color.white, 0.4f), 0.7f, 3f);
            }

            var coreMb = new MeshBuilder();
            Shapes.Crystal(coreMb, Vector3.zero, 0.42f, 1.2f, Color.white, Quaternion.identity, 6);
            var core = Shapes.Spawn("Core", coreMb.Build("Core"), Vfx.Mat("M_GuardianCore"), _body, false);
            core.transform.localPosition = new Vector3(0f, 2.65f, 0f);
            _core = core.transform; _coreRenderer = core.GetComponent<MeshRenderer>();
            Vfx.Glow(_core, CrackColor, 1.8f, 0.7f);
            _coreLight = core.AddComponent<Light>();
            _coreLight.type = LightType.Point; _coreLight.color = CrackColor; _coreLight.range = 7f; _coreLight.intensity = 2.5f;

            _ringA = MakeRing("RingA", 1.8f, 0f, 0.13f, 0f, 3.2f, 5);
            _ringB = MakeRing("RingB", 2.15f, 0f, 0.1f, 0f, 3.6f, 4);
            _ringA.localPosition = _ringB.localPosition = new Vector3(0f, 2.65f, 0f);

            _occluder = _body.gameObject.AddComponent<Occluder>();
            _occluder.ManagedExternally = true;

            // Subtle ground ring at exactly the collision radius (already carved into the plinth edge).
            _hitRing = Vfx.Ground("HitRadius", Vfx.Ring, Vfx.Mat("M_DecalAdd"), transform, _c.Boss.BodyRadius, 0.3f);
        }

        /// The phase it is in, as this client has seen it (1 first).
        public int Phase => _phase;

        /// Its things' colour now (Hostile, its phase's element): the ring at its body's edge takes it.
        public void Tint(Color hostile)
        {
            if (hostile == _hostile) return;
            _hostile = hostile;
            Vfx.SetColor(_hitRing, hostile * 0.35f);
        }

        /// Rune halo: a flat band with the rune strip, additive, visible from both sides as it spins.
        Transform MakeRing(string name, float radius, float thickness, float width, float a0, float span, int pieces)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_body, false);
            int seg = 96;
            var v = new Vector3[(seg + 1) * 2]; var uv = new Vector2[v.Length]; var t = new System.Collections.Generic.List<int>();
            float r0 = radius - width, r1 = radius + width;
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                v[i * 2] = d * r0; v[i * 2 + 1] = d * r1;
                uv[i * 2] = new Vector2(i / (float)seg * pieces * 2f, 0f); uv[i * 2 + 1] = new Vector2(i / (float)seg * pieces * 2f, 1f);
                // Broken ring: leave gaps between the pieces.
                float piece = (a / (Mathf.PI * 2f)) * pieces;
                if (i == seg || piece - Mathf.Floor(piece) > span / (Mathf.PI * 2f) * 1.6f) continue;
                int k = i * 2; t.AddRange(new[] { k, k + 1, k + 3, k, k + 3, k + 2 });
            }
            var mesh = new Mesh { name = name, vertices = v, uv = uv };
            mesh.SetTriangles(t, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = Vfx.Mat("M_RuneGlow");
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Vfx.SetColor(r, CrackColor * 1.6f);
            return go.transform;
        }

        /// The boss being fought changed (a level's boss, or back to the arena guardian).
        public void SetBoss(ushort id, EG.Data.BossAsset asset)
        {
            if (id == _bossId) return;
            _bossId = id;
            if (_kit != null) Destroy(_kit);
            _kit = null; _halves.Clear(); _legs.Clear(); _shards.Clear(); _rings.Clear(); _kitCore = null;
            bool kit = asset != null && asset.Model != null;
            _body.gameObject.SetActive(!kit);
            if (!kit) return;
            _kit = Instantiate(asset.Model, transform);
            _kit.transform.localPosition = Vector3.zero;
            foreach (var t in _kit.GetComponentsInChildren<Transform>())
            {
                var entry = (t, t.localPosition, t.localRotation);
                if (t.name.StartsWith("Half.")) _halves.Add(entry);
                else if (t.name.StartsWith("Leg.")) _legs.Add(entry);
                else if (t.name.StartsWith("Shard.")) _shards.Add(entry);
                else if (t.name.StartsWith("Ring.")) _rings.Add(entry);
                else if (t.name == "Core") _kitCore = t;
            }
            _kit.AddComponent<Occluder>();   // it fades for itself (its materials keep their own glow)
        }

        void AnimateKit(float t, float stageT, float deathK)
        {
            var root = _kit.transform;
            root.localPosition = new Vector3(0f, 0.18f * Mathf.Sin(t * 1.1f) - _slump * 0.3f - deathK * 0.8f - _sink * 4.8f + _gait.Bob, 0f);
            root.rotation = _gait.Tilt * _turn;
            float part = _expand * 0.7f + (_phase >= 2 ? 0.12f : 0f);
            foreach (var (h, rest, rot) in _halves)
            {
                float side = Mathf.Sign(rest.x);
                h.localPosition = rest + new Vector3(side * part, Mathf.Sin(t * 1.6f + side) * 0.05f, 0f);
                h.localRotation = rot * Quaternion.Euler(0f, 0f, -side * (part * 6f + deathK * 35f));
            }
            foreach (var (leg, rest, rot) in _legs)   // T113: from the hip with the walk (its left at +X)
                leg.localRotation = rot * _gait.LegTurn(Mathf.Sign(rest.x));
            float ringSpeed = (_phase >= 2 ? 80f : 40f) * (_transition ? 4f : 1f) * (_dead ? 0f : 1f);
            for (int i = 0; i < _rings.Count; i++)
            {
                var (r, rest, rot) = _rings[i];
                float dir = i % 2 == 0 ? 1f : -0.8f;
                r.localRotation = Quaternion.Euler(i % 2 == 0 ? 18f : -24f, t * ringSpeed * dir, i % 2 == 0 ? 8f : -12f) * rot;
                r.localPosition = rest - Vector3.up * deathK * 2.4f;
            }
            float orbit = t * (_phase >= 2 ? 70f : 40f) * (_dead ? 0f : 1f);
            foreach (var (sh, rest, rot) in _shards)
            {
                sh.localPosition = Quaternion.Euler(0f, orbit, 0f) * rest + Vector3.up * Mathf.Sin(t * 2f + rest.x) * 0.15f - Vector3.up * deathK * 2f;
                sh.localRotation = rot * Quaternion.Euler(0f, t * 90f, 0f);
            }
            if (_kitCore != null)
            {
                float charge = _transition ? 1.6f : _attacking && _stage == AttackStage.Telegraph ? 1.25f + 0.2f * Mathf.Sin(stageT * 18f) : 1f;
                _kitCore.localScale = Vector3.one * charge * (1f - deathK);
                _kitCore.localRotation = Quaternion.Euler(0f, t * 60f, 0f);
            }
        }

        public void Handle(in NetEvent e)
        {
            switch (e.Kind)
            {
                case EvType.BossAttack:
                    _stage = (AttackStage)e.Code; _stageStart = Time.time; _attacking = _stage != AttackStage.Recovery;
                    if (_stage == AttackStage.Active && _c.Attack(e.Def) is { } attack)
                        foreach (var em in attack.Emitters)
                            if (em.Pattern == PatternKind.Burrow)
                            {
                                _burrowFrom = e.T1 * SimConstants.Dt + em.Delay; _burrowUntil = _burrowFrom + em.Duration;
                                Vfx.Burst(transform.position + Vector3.up * 0.5f, new Color(0.9f, 0.75f, 0.5f), 90, 6f, 0.5f, 1.2f);
                            }
                    var target = NetConvert.ToWorld(e.P) - transform.position; target.y = 0f;
                    if (target.sqrMagnitude > 0.01f) _face = target.normalized;
                    if (_stage == AttackStage.Active) Camera.main?.GetComponent<CameraRig>()?.Shake(0.12f);
                    break;
                case EvType.Damage when e.A == Actor.Boss:
                    _flash = 1f;
                    break;
                case EvType.Phase:
                    if (e.Code == 1) { _transition = true; _stageStart = Time.time; _burrowUntil = 0f; Camera.main?.GetComponent<CameraRig>()?.Shake(0.3f); }
                    else { _transition = false; _phase = e.Code; _phaseFrom = e.T1 * SimConstants.Dt; }
                    break;
                case EvType.Result:
                    if ((Outcome)e.Code == Outcome.Victory) { _dead = true; _deathTime = Time.time; Camera.main?.GetComponent<CameraRig>()?.Shake(0.35f); }
                    break;
            }
        }

        public void Sync(MatchServer match, float renderTime)
        {
            bool fresh = match.MatchState != MatchState.InBattle && match.MatchState != MatchState.Results;
            if (fresh && (_dead || _phase != 1)) { _dead = false; _phase = 1; _transition = false; _attacking = false; }
            if (fresh) _burrowUntil = 0f;   // a new sim's ticks start again
            _phase = Mathf.Max(_phase, match.BossPhase.Value);
            _transition = match.BossTransitioning.Value;
            // Burrowed: sink under the sand and rise again, a third of a second each way.
            float into = renderTime - _burrowFrom, left = _burrowUntil - renderTime;
            _sink = into > 0f && left > -SinkTime ? Mathf.Clamp01(Mathf.Min(into, left + SinkTime) / SinkTime) : 0f;
            Burrowing = _burrowUntil > 0f && left > -SinkTime;
            Sandstorm(match);
            FrozenGround(match);
            Lava(match, renderTime);
        }

        /// A phase with LavaSpeed (the Magma Titan's last): molten ground from the rim in to the sim's safe radius.
        void Lava(MatchServer match, float renderTime)
        {
            var rules = _c.BossOf(match.BossId.Value);
            var ph = match.MatchState == MatchState.InBattle && !_dead && !_transition && _phase - 1 < rules.Phases.Length ? rules.Phases[_phase - 1] : null;
            if (ph == null || ph.LavaSpeed <= 0f) { SafeRadius = float.PositiveInfinity; if (_lava != null) _lava.gameObject.SetActive(false); return; }
            if (_lava == null) _lava = LavaRing(transform.parent);
            _lava.gameObject.SetActive(true);
            float safe = SafeRadius = CombatSim.LavaRadius(ph, _c.Arena.Radius, renderTime - _phaseFrom);
            _lava.transform.position = new Vector3(0f, 0.04f, 0f);   // arenas are centred on the origin
            _lava.transform.localScale = new Vector3(safe / LavaInner, 1f, safe / LavaInner);
            if (Random.value < Time.deltaTime * 12f)   // embers spit from the lava's edge
            {
                float a = Random.value * Mathf.PI * 2f;
                Vfx.Burst(new Vector3(Mathf.Cos(a) * safe, 0.2f, Mathf.Sin(a) * safe), new Color(1f, 0.55f, 0.15f), 8, 2.5f, 0.15f, 0.6f);
            }
        }

        /// The lava's ring: from the safe radius (its inner edge, scaled to it) out past the arena's rim. T68: the Volcano's lava
        /// surface (EG/Surface), its creeping front crusting over, molten behind it (the heat in the vertex alpha).
        public static MeshRenderer LavaRing(Transform parent)
        {
            var ring = Vfx.BuildRing(LavaInner, 1f, 96);
            var heat = new Color[ring.vertexCount];
            for (int i = 0; i < heat.Length; i++) heat[i] = new Color(1f, 1f, 1f, i % 2 == 0 ? 0.6f : 1f);   // BuildRing: inner, outer, inner, ...
            ring.colors = heat;
            return Vfx.Ground("Lava", ring, Vfx.Mat("M_Volcano_Lava"), parent, 1f, 0.04f);
        }

        /// A phase with Ice (the Frost Giant's frozen ground): a sheet of ice over the arena, glassier when it is slicker.
        void FrozenGround(MatchServer match)
        {
            var rules = _c.BossOf(match.BossId.Value);
            float grip = match.MatchState == MatchState.InBattle && !_dead && _phase - 1 < rules.Phases.Length ? rules.Phases[_phase - 1].Ice : 0f;
            if (grip <= 0f) { if (_ice != null) _ice.gameObject.SetActive(false); return; }
            if (_ice == null)
            {
                _ice = Vfx.Ground("FrozenGround", Vfx.Disc, Vfx.Mat("M_Decal"), transform.parent, _c.Arena.Radius, 0.03f);
                _ice.transform.position = new Vector3(0f, 0.03f, 0f);   // arenas are centred on the origin
            }
            _ice.gameObject.SetActive(true);
            Vfx.SetColor(_ice, new Color(0.7f, 0.88f, 1f, Mathf.Clamp(0.55f - grip * 0.02f, 0.25f, 0.5f)));
        }

        /// A phase with Sight (the Sun Sphinx's sandstorm): blown sand closes in until the local player sees only that far.
        void Sandstorm(MatchServer match)
        {
            var rules = _c.BossOf(match.BossId.Value);
            float sight = match.MatchState == MatchState.InBattle && !_dead && _phase - 1 < rules.Phases.Length ? rules.Phases[_phase - 1].Sight : 0f;
            _stormRadius = Mathf.MoveTowards(_stormRadius, sight > 0f ? sight : StormClear, Time.deltaTime * 14f);
            bool on = _stormRadius < StormClear - 0.01f;
            if (!on) { if (_storm != null) _storm.gameObject.SetActive(false); return; }
            if (_storm == null)
            {
                _storm = Vfx.Ground("Sandstorm", Vfx.BuildRing(StormInner, 1f, 96), Vfx.Mat("M_Decal"), transform.parent, 1f, 2.4f);
                Vfx.SetColor(_storm, new Color(0.78f, 0.62f, 0.4f, 0.93f));
                Vfx.Trail(_storm.transform, new Color(0.95f, 0.82f, 0.6f, 0.5f), 60f, 0.5f, 1.6f, 2.5f);
            }
            _storm.gameObject.SetActive(true);
            var me = InputSender.Own();
            var at = me != null ? me.transform.position : transform.position;
            _storm.transform.position = new Vector3(at.x, 2.4f, at.z);
            _storm.transform.localScale = new Vector3(_stormRadius / StormInner, 1f, _stormRadius / StormInner);
        }

        /// Inside a sandstorm: telegraphs shrink to one mark.
        public bool InSandstorm => _stormRadius < StormClear - 0.01f;

        /// A foot comes down (T105): dust by it, left and right in turn, and a light shake (none with screen shake off).
        void Footfall()
        {
            var side = Vector3.Cross(Vector3.up, _gait.Heading) * (-0.8f * _gait.FootSide);   // the way it walks' right is its -X
            Vfx.Burst(transform.position + side + Vector3.up * 0.15f, new Color(0.5f, 0.46f, 0.42f), 24, 2.2f, 0.45f, 0.7f);
            Camera.main?.GetComponent<CameraRig>()?.Shake(0.04f);
        }

        void Update()
        {
            float t = Time.time;
            float stageT = t - _stageStart;
            float targetExpand = _transition ? 0.9f : _attacking && _stage == AttackStage.Telegraph ? 0.35f + 0.15f * Mathf.Sin(stageT * 14f) : 0f;
            float targetSlump = !_attacking && _stage == AttackStage.Recovery && stageT < 1.5f ? 1f : 0f;
            if (_dead) { targetExpand = 0f; targetSlump = 0f; }
            _expand = Mathf.Lerp(_expand, targetExpand, 1f - Mathf.Exp(-Time.deltaTime * 10f));
            _slump = Mathf.Lerp(_slump, targetSlump, 1f - Mathf.Exp(-Time.deltaTime * 5f));
            _flash = Mathf.Max(0f, _flash - Time.deltaTime * 6f);

            if (_gait.Step(transform.position, Time.deltaTime) && !_dead) Footfall();   // T105: the walk, from where it is drawn
            if (_gait.Speed > 0f) _face = _gait.Heading;   // it faces the way it walks (it never walks while it attacks)
            _turn = Quaternion.Slerp(_turn, Quaternion.LookRotation(-_face, Vector3.up), Time.deltaTime * (_kit != null ? 2f : 3f));

            float hover = 0.25f + Mathf.Sin(t * 1.3f) * 0.12f - _slump * 0.35f + _gait.Bob;
            _body.localPosition = new Vector3(0f, hover, 0f);
            _body.rotation = _gait.Tilt * _turn;

            float deathK = _dead ? Mathf.Clamp01((t - _deathTime) / 1.6f) : 0f;
            if (_kit != null) { AnimateKit(t, stageT, deathK); return; }
            foreach (var f in _frags)
            {
                Vector3 bob = new Vector3(0f, Mathf.Sin(t * 1.7f + f.Phase) * 0.05f, 0f);
                Vector3 pos = f.Rest + f.Out * _expand * 0.45f + bob - Vector3.up * _slump * 0.15f * (f.Rest.y / 3f);
                if (_dead) pos = Vector3.Lerp(pos, new Vector3(f.Rest.x * 1.6f, 0.25f, f.Rest.z * 1.6f), deathK * deathK);
                f.T.localPosition = pos;
                f.T.localRotation = f.RestRot * Quaternion.Euler(Mathf.Sin(t + f.Phase) * 4f + deathK * 60f, t * (_transition ? 90f : 6f), 0f);
            }

            float ringSpeed = (_phase >= 2 ? 70f : 35f) * (_transition ? 4f : 1f) * (_dead ? 0f : 1f);
            _ringA.localRotation = Quaternion.Euler(68f, t * ringSpeed, 12f);
            _ringB.localRotation = Quaternion.Euler(-60f, -t * ringSpeed * 0.8f, -20f);
            _core.localRotation = Quaternion.Euler(0f, t * 50f, 0f);
            _core.localScale = Vector3.one * (1f + _expand * 0.25f) * (1f - deathK);

            // Core brightness tells the story: charging (telegraph) > active > dim, exposed recovery window.
            float glow = _dead ? 0f : _transition ? 5f : _stage switch
            {
                AttackStage.Telegraph when _attacking => 3.5f + 1.5f * Mathf.Sin(stageT * 18f),
                AttackStage.Active when _attacking => 4f,
                _ => _slump > 0.5f ? 0.9f : 2f,
            };
            if (_phase >= 2) glow *= 1.3f;
            Vfx.SetColor(_coreRenderer, Color.white, 0f);
            var block = new MaterialPropertyBlock();
            block.SetColor("_EmissionColor", CrackColor * glow);
            block.SetFloat("_Fade", _occluder.Fade);
            _coreRenderer.SetPropertyBlock(block);
            _coreLight.intensity = 0.8f + glow * 0.4f;

            var stoneBlock = new MaterialPropertyBlock();
            stoneBlock.SetColor("_EmissionColor", CrackColor * (0.3f + glow * (_phase >= 2 ? 0.35f : 0.2f)));
            stoneBlock.SetColor("_RimColor", Color.white * (_flash * 0.9f) + CrackColor * 0.15f);
            stoneBlock.SetFloat("_Fade", _occluder.Fade);
            foreach (var f in _frags) f.T.GetComponent<MeshRenderer>().SetPropertyBlock(stoneBlock);
        }
    }
}
