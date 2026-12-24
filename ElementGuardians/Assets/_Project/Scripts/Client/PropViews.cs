using System.Collections.Generic;
using EG.Data;
using UnityEngine;

namespace EG.Client
{
    /// A level's breakable props and chests (SPEC-v2 §13.3–13.4), drawn from the map the server plays on. The sim gives
    /// props ids 1, 2, … in map order and chests their MapAsset.ChestKey, so events find their views without a lookup table.
    public sealed class PropViews
    {
        public const float LidOpenDeg = 105f, LidSeconds = 0.6f;

        public sealed class ChestView
        {
            public int Key; public Transform Root, Lid; public bool Opened; public float Swing;   // 0 shut .. 1 open
        }

        readonly Transform _parent;
        Transform _root;
        readonly List<(PropAsset asset, Transform view)> _props = new();
        readonly Dictionary<int, ChestView> _chests = new();
        public MapAsset Map { get; private set; }

        public PropViews(Transform parent) { _parent = parent; }

        public void Build(MapAsset map)
        {
            Clear();
            Map = map;
            _root = new GameObject("Props").transform;
            _root.SetParent(_parent, false);
            for (int i = 0; i < map.Props.Length; i++)
            {
                var place = map.Props[i];
                var at = new Vector3(place.Pos.x, 0f, place.Pos.y);
                var yaw = Quaternion.Euler(0f, (i * 37) % 50 - 25f, 0f);   // some variety, rune side still toward the camera
                var view = place.Prop != null && place.Prop.Model != null ? Object.Instantiate(place.Prop.Model, at, yaw, _root).transform : new GameObject("Prop").transform;
                if (view.parent != _root) { view.SetParent(_root, false); view.SetPositionAndRotation(at, yaw); }
                _props.Add((place.Prop, view));
            }
            for (int i = 0; i < map.Chests.Length; i++)
            {
                var place = map.Chests[i];
                var model = place.Chest != null ? place.Chest.Model : null;
                var root = model != null ? Object.Instantiate(model, new Vector3(place.Pos.x, 0f, place.Pos.y), Quaternion.identity, _root).transform : new GameObject("Chest").transform;
                if (root.parent != _root) { root.SetParent(_root, false); root.position = new Vector3(place.Pos.x, 0f, place.Pos.y); }
                int key = MapAsset.ChestKey(map.Id, i);
                _chests[key] = new ChestView { Key = key, Root = root, Lid = root.Find("Lid") };
            }
        }

        public void Clear()
        {
            if (_root != null) Object.DestroyImmediate(_root.gameObject);
            _root = null; Map = null;
            _props.Clear(); _chests.Clear();
        }

        /// The view of sim prop `id` (1-based, map order), or null.
        public Transform PropAt(uint id) => id >= 1 && id <= _props.Count ? _props[(int)id - 1].view : null;

        public ChestView ChestFor(int key) => _chests.TryGetValue(key, out var c) ? c : null;

        /// The props still standing, as (position, radius) on the plane (the smoke bot shoots the ones in its way).
        public List<(System.Numerics.Vector2, float)> Standing()
        {
            var standing = new List<(System.Numerics.Vector2, float)>();
            foreach (var (asset, view) in _props)
                if (asset != null && view != null && !view.name.EndsWith("_Broken")) standing.Add((new System.Numerics.Vector2(view.position.x, view.position.z), asset.Def.Radius));
            return standing;
        }

        /// PropBroken: the standing piece gives way to its broken one. True when something changed (play the effect).
        public bool Break(uint id)
        {
            if (id < 1 || id > _props.Count) return false;
            var (asset, view) = _props[(int)id - 1];
            if (view == null || view.name.EndsWith("_Broken") || asset == null || asset.Broken == null) return false;
            var broken = Object.Instantiate(asset.Broken, view.position, view.rotation, _root).transform;
            broken.name = asset.Broken.name;
            Object.DestroyImmediate(view.gameObject);
            _props[(int)id - 1] = (asset, broken);
            return true;
        }

        /// ChestOpened: the lid starts its swing (or is simply open, `instant`). True the first time.
        public bool Open(int key, bool instant = false)
        {
            if (!_chests.TryGetValue(key, out var c) || c.Opened) return false;
            c.Opened = true;
            if (instant) { c.Swing = 1f; Pose(c); }
            return true;
        }

        /// Chests the saves already opened come up open (a new sim after a respawn, or a late view).
        public void SyncOpened(int[] keys)
        {
            if (keys == null) return;
            foreach (var k in keys) Open(k, instant: true);
        }

        public void Update(float dt)
        {
            foreach (var c in _chests.Values)
                if (c.Opened && c.Swing < 1f) { c.Swing = Mathf.Min(1f, c.Swing + dt / LidSeconds); Pose(c); }
        }

        static void Pose(ChestView c)
        {
            if (c.Lid == null) return;
            float e = 1f - (1f - c.Swing) * (1f - c.Swing) * (1f - c.Swing);   // fast out, settling at the top
            c.Lid.localRotation = Quaternion.Euler(LidOpenDeg * e, 0f, 0f);   // hinge on the back edge: the front rises
        }

        /// The closest chest still shut within `reach` of `at` (the E prompt and the open intent), or null.
        public ChestView NearestClosed(Vector3 at, float reach)
        {
            ChestView best = null; float bestD = reach;
            foreach (var c in _chests.Values)
            {
                if (c.Opened) continue;
                var p = c.Root.position;
                float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(at.x, at.z));
                if (d <= bestD) { best = c; bestD = d; }
            }
            return best;
        }
    }
}
