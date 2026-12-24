using EG.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace EG.Client
{
    /// Orthographic 2.5D camera: pitch 52, yaw 0, ortho size 9.2 (SPEC 3.1 values tuned for AC-V1 character size).
    /// In the v1 arena it holds still. On a level map (SPEC-v2 §6.1) it follows its own player, stops at the map's
    /// edge, and locks onto the boss arena during the battle.
    public sealed class CameraRig : MonoBehaviour
    {
        public const float Pitch = 52f, OrthoSize = 9.2f, Distance = 40f, FollowRate = 8f;
        public static readonly Vector3 LookAt = new(0f, 0f, -0.2f);

        /// The level being walked (set by the campaign flow, T32); null: the v1 arena.
        public MapDef Map;
        /// The boss battle has begun: the view locks onto the arena (AC-C1 holds there).
        public bool InArena;
        /// A capture tour's stop (T35, ScreenshotTool -tour): the view snaps there instead of following anyone.
        public Vector2? Tour;
        /// The menu is up (T39): the view drifts slowly over the arena behind it, or over the backdrop (T70).
        public bool Menu;
        /// Where the menu's backdrop is (T70, MenuBackdrop.Spot while it is up); null: there is none, the arena.
        public Vector3? Backdrop;

        Vector3 _basePos, _look = LookAt;
        Vector3? _backdropShown;
        bool _following;
        float _shake, _shakeTime;

        public static Camera Create()
        {
            var go = new GameObject("GameCamera");
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = OrthoSize;
            cam.nearClipPlane = 1f; cam.farClipPlane = 100f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.035f, 0.04f, 0.055f);
            go.tag = "MainCamera";
            go.transform.rotation = Quaternion.Euler(Pitch, 0f, 0f);
            go.transform.position = LookAt - go.transform.forward * Distance;
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            go.AddComponent<AudioListener>();
            var rig = go.AddComponent<CameraRig>();
            rig._basePos = go.transform.position;
            return cam;
        }

        /// Small, capped shake; disabled entirely when the player turns it off.
        public void Shake(float strength)
        {
            if (ClientApp.Instance != null && !ClientApp.Instance.Prefs.ScreenShake) return;
            _shake = Mathf.Min(0.35f, Mathf.Max(_shake, strength));
            _shakeTime = 0.25f;
        }

        /// The ground point the view centres on for a player at `player`: the player, pulled in so the view never shows
        /// past the map's bounding box; centred where the map is narrower than the view.
        public static Vector2 Focus(Vector2 player, Vector2 min, Vector2 max, float aspect)
        {
            float halfX = OrthoSize * aspect, halfZ = OrthoSize / Mathf.Sin(Pitch * Mathf.Deg2Rad);   // the screen's height lies along the ground
            return new Vector2(Fit(player.x, min.x, max.x, halfX), Fit(player.y, min.y, max.y, halfZ));
            static float Fit(float v, float lo, float hi, float half) => hi - lo <= 2f * half ? (lo + hi) * 0.5f : Mathf.Clamp(v, lo + half, hi - half);
        }

        /// T35: `n` points spread evenly by length along the map's main path, its start and its end (the arena gate) included.
        public static System.Numerics.Vector2[] TourStops(MapDef map, int n)
        {
            var path = map.MainPath;
            var stops = new System.Numerics.Vector2[n];
            if (path.Length == 0 || n <= 0) return stops;
            float length = 0f;
            for (int i = 1; i < path.Length; i++) length += System.Numerics.Vector2.Distance(path[i - 1], path[i]);
            for (int k = 0; k < n; k++)
            {
                float want = n == 1 ? 0f : length * k / (n - 1), walked = 0f;
                stops[k] = path[path.Length - 1];
                for (int i = 1; i < path.Length; i++)
                {
                    float seg = System.Numerics.Vector2.Distance(path[i - 1], path[i]);
                    if (walked + seg >= want && seg > 0f) { stops[k] = System.Numerics.Vector2.Lerp(path[i - 1], path[i], (want - walked) / seg); break; }
                    walked += seg;
                }
            }
            stops[0] = path[0];
            if (n > 1) stops[n - 1] = path[path.Length - 1];
            return stops;
        }

        /// The menu's drift from the arena's centre at time `t`: a slow figure of eight, 3 m to each side, round in 60 s.
        public static Vector3 Drift(float t)
        {
            float a = t * (2f * Mathf.PI / 60f);
            return new Vector3(Mathf.Sin(a) * 3f, 0f, Mathf.Sin(2f * a) * 1.2f);
        }

        /// The menu's view at time `t`: the drift round the backdrop's spot, or round the arena's centre while there is none.
        public static Vector3 MenuTarget(Vector3? backdrop, float t) => (backdrop ?? Vector3.zero) + LookAt + Drift(t);

        Vector3 Target()
        {
            if (Tour is { } stop) return Map == null || Map.Boundary.Length == 0 ? new Vector3(stop.x, 0f, stop.y) : Framed(stop);   // what a player there would see
            if (Map == null) return Menu ? MenuTarget(Backdrop, Time.unscaledTime) : LookAt;
            if (InArena) return new Vector3(Map.ArenaCenter.X, 0f, Map.ArenaCenter.Y) + LookAt;
            var own = InputSender.Own();
            if (own == null || Map.Boundary.Length == 0) return _look;
            var at = own.transform.position;
            return Framed(new Vector2(at.x, at.z));
        }

        /// The view's centre for a player at `at`: Focus within the map's bounding box.
        Vector3 Framed(Vector2 at)
        {
            Vector2 min = new(float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue);
            foreach (var p in Map.Boundary) { min = Vector2.Min(min, new Vector2(p.X, p.Y)); max = Vector2.Max(max, new Vector2(p.X, p.Y)); }
            var f = Focus(at, min, max, GetComponent<Camera>().aspect);
            return new Vector3(f.x, 0f, f.y);
        }

        void LateUpdate()
        {
            var target = Target();
            bool jump = Backdrop != _backdropShown;   // the backdrop came or went (T70): no glide across the map
            _backdropShown = Backdrop;
            bool ease = !jump && Tour == null && (Map == null || _following);   // the arena eases too (back from the menu's drift); a new map snaps
            _look = ease ? Vector3.Lerp(_look, target, 1f - Mathf.Exp(-FollowRate * Time.deltaTime)) : target;
            _following = Map != null;
            _basePos = _look - transform.forward * Distance;
            if (_shakeTime <= 0f) { transform.position = _basePos; return; }
            _shakeTime -= Time.deltaTime;
            float k = _shake * Mathf.Clamp01(_shakeTime / 0.25f);
            transform.position = _basePos + transform.right * (Mathf.PerlinNoise(Time.time * 40f, 0f) - 0.5f) * 2f * k
                                          + transform.up * (Mathf.PerlinNoise(0f, Time.time * 40f) - 0.5f) * 2f * k;
        }
    }
}
