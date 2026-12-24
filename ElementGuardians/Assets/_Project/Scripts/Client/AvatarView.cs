using System.Collections.Generic;
using EG.Core;
using EG.Data;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// Client-side look of a networked player: element mage model, player marker, aim guide (own player), animation from
    /// server motion/events, status effects. Purely cosmetic.
    public sealed class AvatarView : MonoBehaviour
    {
        /// The ring, pointer and rim of this computer's own character, and of the other's. T88 (SPEC-v4 §9.1): no label over
        /// the head ("P1 · SEN"); the own character is the gold one in every seat, the host's or the friend's.
        static readonly Color OwnColor = new(1f, 0.78f, 0.3f), OtherColor = new(0.78f, 0.86f, 1f);

        WorldView _w;
        PlayerAvatar _a;
        Transform _visual;
        MageAnimator _anim;
        MageRig _rig;
        byte _element = 255;
        Vector3 _lastPos; float _speed;
        MeshRenderer _marker, _pointer, _aimLine, _reticle;
        readonly Dictionary<ushort, GameObject> _statusFx = new();
        bool _wasAlive = true;
        float _hitFlash;
        ParticleSystem _afterimage;
        ushort _weapon = ushort.MaxValue;
        GameObject _weaponGo;
        readonly CastEcho _echo = new();

        public void Init(WorldView w, PlayerAvatar a)
        {
            _w = w; _a = a;
            _lastPos = transform.position;
            var c = a.IsOwner ? OwnColor : OtherColor;
            _marker = Vfx.Ground("Marker", Vfx.Ring, Vfx.Mat("M_DecalAdd"), transform, 0.75f, 0.03f);
            Vfx.SetColor(_marker, c * 1.2f);
            _pointer = Vfx.Ground("Pointer", a.IsOwner ? TriangleMesh() : DiamondMesh(), Vfx.Mat("M_DecalAdd"), transform, 1f, 0.035f);
            Vfx.SetColor(_pointer, c * 1.6f);

            if (a.IsOwner)
            {
                _aimLine = Vfx.StripRenderer("AimLine", w.Root, Vfx.Mat("M_Line"));
                Vfx.SetColor(_aimLine, c * 0.7f);
                _reticle = Vfx.Ground("Reticle", Vfx.Ring, Vfx.Mat("M_DecalAdd"), w.Root, 0.35f, 0.04f);
                Vfx.SetColor(_reticle, c * 1.5f);
            }
            _afterimage = Vfx.Trail(transform, c, 0f, 0.5f, 0.25f, 0f);
            _afterimage.transform.localPosition = Vector3.up * 1f;
        }

        void OnDestroy()
        {
            _anim?.Dispose();
            if (_aimLine != null) Destroy(_aimLine.gameObject);
            if (_reticle != null) Destroy(_reticle.gameObject);
        }

        void LoadVisual(byte element)
        {
            _element = element;
            if (_visual != null) Destroy(_visual.gameObject);
            _anim?.Dispose(); _anim = null; _rig = null;
            _weapon = ushort.MaxValue;   // the held weapon hangs off the old skeleton: re-attach
            var e = (Element)element;
            if (e == Element.None) e = Element.Fire;
            var prefab = Resources.Load<GameObject>($"Mages/Mage_{e}");
            GameObject go = prefab != null ? Instantiate(prefab, transform) : FallbackMage.Build(transform, _w.ColorOf(e));
            go.name = "Visual";
            go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity;
            _visual = go.transform;
            _rig = go.GetComponent<MageRig>();
            _anim = new MageAnimator(go.GetComponentInChildren<Animator>(), _rig);
        }

        void Update()
        {
            if (_a == null) return;
            if (_a.Element.Value != _element) LoadVisual(_a.Element.Value);
            if (_a.Weapon.Value != _weapon) AttachWeapon(_a.Weapon.Value);

            Vector3 pos = transform.position;
            float instant = (pos - _lastPos).magnitude / Mathf.Max(1e-4f, Time.deltaTime);
            _lastPos = pos;
            _speed = Mathf.Lerp(_speed, instant, 1f - Mathf.Exp(-Time.deltaTime * 10f));
            _anim?.Update(Mathf.Clamp01(_speed / 5f));

            bool alive = _a.Alive.Value;
            if (!alive && _wasAlive) { _anim?.Die(); }
            if (alive && !_wasAlive) { _anim?.Revive(); if (_visual != null) LoadVisual(_a.Element.Value); }
            _wasAlive = alive;
            _marker.gameObject.SetActive(alive); _pointer.gameObject.SetActive(alive);

            // The pointer shows the facing sent by the server.
            _pointer.transform.localRotation = Quaternion.identity;

            uint serverTick = WorldView.ServerTickEstimate;
            bool invulnerable = alive && serverTick < _a.InvulnerableEnd.Value;
            var em = _afterimage.emission; em.rateOverTime = invulnerable ? 90f : 0f;

            _hitFlash = Mathf.Max(0f, _hitFlash - Time.deltaTime * 5f);
            if (_rig != null && _rig.Renderers != null)
            {
                var block = new MaterialPropertyBlock();
                var rim = (_a.IsOwner ? OwnColor : OtherColor) * 0.35f + Color.white * _hitFlash * 1.5f;
                if (!alive) rim = Color.black;
                foreach (var r in _rig.Renderers) { if (r == null) continue; r.GetPropertyBlock(block); block.SetColor("_RimColor", rim); r.SetPropertyBlock(block); }
            }

            UpdateStatuses(alive ? _a.StatusMask.Value : (ushort)0);

            if (_a.IsOwner && _aimLine != null)
            {
                var app = ClientApp.Instance;
                Vector2 aim = app.Local.AimPoint;
                bool show = alive && MatchServer.Instance != null && MatchServer.Instance.MatchState == MatchState.InBattle;
                _aimLine.gameObject.SetActive(show); _reticle.gameObject.SetActive(show);
                if (show)
                {
                    Vector3 from = new(pos.x, 0.05f, pos.z), to = new(aim.x, 0.05f, aim.y);
                    Vector3 dir = to - from; dir.y = 0f;
                    float len = Mathf.Min(dir.magnitude, 3f);
                    if (dir.sqrMagnitude > 0.01f) Vfx.Strip(_aimLine.transform, from + dir.normalized * 0.8f, from + dir.normalized * Mathf.Max(0.9f, len), 0.06f);
                    _reticle.transform.position = to;
                }
            }
        }

        void UpdateStatuses(ushort mask)
        {
            foreach (var s in _w.Content.Statuses.Values)
            {
                bool on = (mask & (1 << (s.Id - 1))) != 0;
                bool has = _statusFx.TryGetValue(s.Id, out var fx);
                if (on && !has) _statusFx[s.Id] = StatusFx.Create(transform, s, _w);
                else if (!on && has) { Destroy(fx); _statusFx.Remove(s.Id); }
            }
        }

        /// T77: the own character's cast pose and sound the moment the press is sent, when the server will likely take it (alive,
        /// not held, nothing channelled, the spell's cooldown over, mana enough). The projectile still comes from its event.
        public void CastNow(ushort spell)
        {
            var match = MatchServer.Instance;
            var s = _w.Content.Spell(spell);
            if (s == null || match == null || match.Paused.Value || !_a.Alive.Value || _a.ChannelSpell.Value != 0) return;
            var v = _a.Character.Value;
            var (left, right) = _w.Content.MouseSpells(_a.Weapon.Value, (Element)_a.Element.Value);
            uint end = spell == left ? _a.Cooldown0End.Value : spell == right ? _a.Cooldown1End.Value
                : spell == v.SpellE ? _a.Cooldown2End.Value : spell == v.SpellR ? _a.Cooldown3End.Value : uint.MaxValue;
            float needed = s.Family == SpellFamily.Beam ? s.ManaPerSecond * 0.25f : s.ManaCost;   // as the sim's TryCast
            if (end > match.SimTick.Value || _a.Mana.Value < needed) return;
            _anim?.Trigger("cast");
            Sfx.Cast(s.Element);
            _echo.Shown(spell, Time.unscaledTime);
        }

        /// True when the event's sound was already played (the own cast, at its press).
        public bool Handle(in NetEvent e)
        {
            if (_a == null || e.A != _a.Slot.Value) return false;
            switch (e.Kind)
            {
                case EvType.Revive:   // a burst where the player stands up: embers for the Phoenix Rune, pale green for a teammate's hand
                    Vfx.Burst(transform.position + Vector3.up * 0.8f, e.Code == 1 ? new Color(0.6f, 1f, 0.7f) : new Color(1f, 0.6f, 0.2f), 70, 6f, 0.3f, 0.9f);
                    break;
                case EvType.Cast:
                    bool shown = _a.IsOwner && _echo.Echo(e.Def, Time.unscaledTime);
                    if (!shown) _anim?.Trigger("cast");
                    var s = _w.Content.Spell(e.Def);
                    if (s != null)
                    {
                        var color = _w.ColorOf(s.Element == Element.None ? (Element)_a.Element.Value : s.Element);   // weapon spells: caster's element
                        if (s.Family == SpellFamily.Melee) WeaponViews.Slash(_w.Root, s, e.P, e.V, color);
                        else
                        {
                            var at = _rig != null && _rig.CastPoint != null ? _rig.CastPoint.position : transform.position + Vector3.up * 1.2f;
                            Vfx.Burst(at, color, 12, 3f, 0.15f, 0.35f);
                        }
                    }
                    return shown;
                case EvType.Dash: _anim?.Trigger("dash"); break;
                case EvType.Damage:
                    _anim?.Trigger("hit"); _hitFlash = 1f;
                    if (_a.IsOwner) Camera.main?.GetComponent<CameraRig>()?.Shake(Mathf.Clamp(e.F1 / 60f, 0.05f, 0.25f));
                    break;
            }
            return false;
        }

        /// Sword or staff in the right hand (arm.R bone, grip at the hand, pointing forward and down); grimoire floating at the chest.
        void AttachWeapon(ushort id)
        {
            _weapon = id;
            if (_weaponGo != null) Destroy(_weaponGo);
            _weaponGo = null;
            var w = _w.Content.Weapon(id);
            if (w == null || _visual == null) return;
            var rune = _w.ColorOf((Element)_a.Element.Value);
            if (w.Kind == WeaponKind.Sword || w.Kind == WeaponKind.Staff)
            {
                var hand = FindDeep(_visual, "arm.R") ?? _visual;
                _weaponGo = w.Kind == WeaponKind.Sword ? WeaponViews.Sword(hand, rune) : WeaponViews.Staff(hand, rune);
                _weaponGo.transform.SetPositionAndRotation(_visual.TransformPoint(new Vector3(0.36f, 0.95f, 0.08f)),
                    _visual.rotation * Quaternion.FromToRotation(Vector3.up, new Vector3(0.1f, -0.35f, 1f)));
                _weaponGo.transform.localScale = Vector3.one * 1.3f;   // top-down readability
            }
            else
            {
                _weaponGo = WeaponViews.Book(_visual, rune);
                _weaponGo.transform.localPosition = new Vector3(-0.42f, 1.6f, 0.5f);   // floats at the front-left of the chest so the body never hides it
                _weaponGo.transform.localRotation = Quaternion.Euler(-60f, 15f, 0f);   // cover tilted up toward the camera
                _weaponGo.transform.localScale = Vector3.one * 1.4f;
            }
            if (w.Tier > 1) _weaponGo.transform.localScale *= 1f + (w.Tier - 1) * 0.08f;   // higher tiers read a little larger
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var f = FindDeep(c, name); if (f != null) return f; }
            return null;
        }

        static Mesh TriangleMesh()
        {
            var m = new Mesh { name = "TrianglePointer" };
            m.vertices = new[] { new Vector3(0f, 0f, 1.25f), new Vector3(0.28f, 0f, 0.85f), new Vector3(-0.28f, 0f, 0.85f) };
            m.uv = new[] { new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f) };
            m.triangles = new[] { 0, 1, 2 };
            m.RecalculateNormals(); return m;
        }

        static Mesh DiamondMesh()
        {
            var m = new Mesh { name = "DiamondPointer" };
            m.vertices = new[] { new Vector3(0f, 0f, 1.3f), new Vector3(0.22f, 0f, 1.05f), new Vector3(0f, 0f, 0.8f), new Vector3(-0.22f, 0f, 1.05f) };
            m.uv = new[] { new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f) };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.RecalculateNormals(); return m;
        }
    }

    /// T77: the own cast is posed and heard at its press; the server's Cast event for it, back an RTT later, then makes no second
    /// pose or sound (once). A press the server never took is forgotten after Window.
    public sealed class CastEcho
    {
        public const float Window = 1f;
        ushort _spell;
        float _at = float.NegativeInfinity;

        public void Shown(ushort spell, float now) { _spell = spell; _at = now; }

        public bool Echo(ushort spell, float now)
        {
            if (spell != _spell || now - _at > Window) return false;
            _at = float.NegativeInfinity;
            return true;
        }
    }

    public static class StatusFx
    {
        public static GameObject Create(Transform parent, StatusDef s, WorldView w)
        {
            Color c = new(0.9f, 0.9f, 0.9f);
            foreach (var sp in w.Content.Spells.Values)
                if (sp.StatusId == s.Id || sp.SecondaryStatusId == s.Id) { c = w.ColorOf(sp.Element); break; }
            var go = new GameObject($"Status_{s.Key}");
            go.transform.SetParent(parent, false);
            switch (s.Kind)
            {
                case StatusKind.DamageOverTime:
                    go.transform.localPosition = Vector3.up * 0.9f;
                    var embers = Vfx.Trail(go.transform, c, 30f, 0.18f, 0.6f, 1.4f);
                    var shape = embers.shape; shape.radius = 0.35f;
                    break;
                case StatusKind.Absorb:
                    go.transform.localPosition = Vector3.up * 1f;
                    Vfx.Glow(go.transform, c, 2.6f, 0.45f);
                    var ring = Vfx.Ground("Shield", Vfx.Ring, Vfx.Mat("M_DecalAdd"), go.transform, 0.95f, -0.95f);
                    Vfx.SetColor(ring, c * 1.4f);
                    break;
                case StatusKind.MoveSpeedMultiplier:
                    go.transform.localPosition = Vector3.up * 0.3f;
                    var drops = Vfx.Trail(go.transform, c, s.Magnitude < 1f ? 16f : 24f, 0.14f, 0.5f, s.Magnitude < 1f ? 0.2f : 2f);
                    var main = drops.main; main.gravityModifier = s.Magnitude < 1f ? 1.5f : -0.2f;
                    break;
            }
            return go;
        }
    }

    /// Stand-in shown only if a mage prefab is missing from Resources/Mages (never used by the shipped build).
    public static class FallbackMage
    {
        public static GameObject Build(Transform parent, Color c)
        {
            var mb = new MeshBuilder();
            Shapes.Lathe(mb, Vector3.zero, new[] { new Vector2(0.42f, 0f), new Vector2(0.36f, 0.5f), new Vector2(0.25f, 1.2f), new Vector2(0.3f, 1.45f), new Vector2(0.16f, 1.55f), new Vector2(0.01f, 1.62f) }, 10, c * 0.8f);
            Shapes.Rock(mb, new Vector3(0f, 1.72f, 0f), new Vector3(0.17f, 0.2f, 0.17f), 5, 0.05f, new Color(0.9f, 0.88f, 0.8f));
            var go = Shapes.Spawn("FallbackMage", mb.Build("FallbackMage"), Vfx.Mat("M_Stone"), parent);
            return go;
        }
    }
}
