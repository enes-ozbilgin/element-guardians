using System.Collections;
using System.IO;
using EG.Net;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace EG.Client
{
    /// -screenshot path [-screenshot-delay s] [-screenshot-every s -screenshot-count n] : captures the real game camera
    /// at the window resolution. F12 also saves a capture next to the build.
    /// -tour n (T35): once the level is up, the camera stops at n points along its main path (CameraRig.TourStops) and
    /// takes one capture at each; -void-check makes those captures with post-processing off and a magenta background, so
    /// Tools/capture.py can count the pixels where no world was drawn.
    public sealed class ScreenshotTool : MonoBehaviour
    {
        IEnumerator Start()
        {
            string path = GameArgs.Get("-screenshot");
            if (path == null) yield break;
            yield return new WaitForSecondsRealtime(GameArgs.GetFloat("-screenshot-delay", 3f));
            int tour = GameArgs.GetInt("-tour", 0);
            if (tour > 0) { yield return Tour(path, tour, GameArgs.Has("-void-check")); yield break; }
            int count = GameArgs.GetInt("-screenshot-count", 1);
            float every = GameArgs.GetFloat("-screenshot-every", 2f);
            for (int i = 0; i < count; i++)
            {
                string file = count == 1 ? path : Path.Combine(Path.GetDirectoryName(path) ?? ".", $"{Path.GetFileNameWithoutExtension(path)}_{i:00}.png");
                yield return Capture(file);
                if (i + 1 < count) yield return new WaitForSecondsRealtime(every);
            }
        }

        /// The void colour of -void-check: nothing in the game is this pure magenta.
        public static readonly Color Void = new(1f, 0f, 1f, 1f);

        static IEnumerator Tour(string path, int n, bool voidCheck)
        {
            CameraRig rig = null;
            for (float waited = 0f; waited < 60f && (rig == null || rig.Map == null); waited += 0.5f)
            {
                rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
                if (rig == null || rig.Map == null) yield return new WaitForSecondsRealtime(0.5f);
            }
            if (rig == null || rig.Map == null) { EventLog.Begin("tour_failed", 0).Add("reason", "no level").End(); yield break; }
            var cam = rig.GetComponent<Camera>();
            var data = cam.GetComponent<UniversalAdditionalCameraData>();
            var (background, post) = (cam.backgroundColor, data.renderPostProcessing);
            if (voidCheck) { cam.backgroundColor = Void; data.renderPostProcessing = false; }
            var stops = CameraRig.TourStops(rig.Map, n);
            string dir = Path.GetDirectoryName(path) ?? ".", name = Path.GetFileNameWithoutExtension(path);
            for (int i = 0; i < stops.Length; i++)
            {
                rig.Tour = new Vector2(stops[i].X, stops[i].Y);
                yield return new WaitForSecondsRealtime(1f);   // the view settles (decor fades, streaming)
                string file = Path.Combine(dir, $"{name}_{i:00}.png");
                yield return Capture(file);
                EventLog.Begin("tour_stop", 0).Add("i", i).Add("x", stops[i].X).Add("z", stops[i].Y).Add("map", rig.Map.Key).Add("voidCheck", voidCheck).End();
            }
            rig.Tour = null;
            cam.backgroundColor = background; data.renderPostProcessing = post;
        }

        void Update()
        {
            if (UnityEngine.InputSystem.Keyboard.current?.f12Key.wasPressedThisFrame == true)
                StartCoroutine(Capture(Path.Combine(Application.dataPath, "..", $"capture_{System.DateTime.Now:HHmmss}.png")));
        }

        public static IEnumerator Capture(string file)
        {
            FrameRecorder.Hold = true;   // one screen capture a frame (see FrameRecorder.Hold), whichever coroutine runs first
            yield return new WaitForEndOfFrame();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)) ?? ".");
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Destroy(tex);
            EventLog.Begin("screenshot", 0).Add("file", file).Add("w", Screen.width).Add("h", Screen.height).End();
            LogScreenSizes();
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            Ui.UiAudit.Run(file);   // T48 (AC-U2): the UI in this image, checked
#endif
            yield return null;   // this frame is over: the recorder may capture again
            FrameRecorder.Hold = false;
        }

        /// AC-V1 evidence: on-screen height (pixels, share of screen) of each mage and of the guardian.
        static void LogScreenSizes()
        {
            var cam = Camera.main;
            if (cam == null) return;
            foreach (var a in PlayerAvatar.All)
            {
                var rs = a.GetComponentsInChildren<SkinnedMeshRenderer>();
                if (rs.Length == 0) continue;
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                Log($"mage_slot{a.Slot.Value}", cam, b);
            }
            var boss = GameObject.Find("Guardian");
            if (boss != null)
            {
                var rs = boss.GetComponentsInChildren<MeshRenderer>();
                var b = rs[0].bounds; foreach (var r in rs) if (r.name != "HitRadius" && r.name != "Glow") b.Encapsulate(r.bounds);
                Log("guardian", cam, b);
            }
        }

        static void Log(string what, Camera cam, Bounds b)
        {
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                float y = cam.WorldToScreenPoint(c).y;
                min = Mathf.Min(min, y); max = Mathf.Max(max, y);
            }
            // Bounds are an upper estimate on depth; the vertical extent (height * cos(pitch)) is the honest lower estimate.
            float px = (max - min), heightOnly = b.size.y * Mathf.Cos(CameraRig.Pitch * Mathf.Deg2Rad) * Screen.height / (2f * cam.orthographicSize);
            EventLog.Begin("screen_size", 0).Add("what", what).Add("boundsPx", px).Add("heightPx", heightOnly)
                .Add("heightShare", heightOnly / Screen.height).Add("screenH", Screen.height).End();
        }
    }
}
