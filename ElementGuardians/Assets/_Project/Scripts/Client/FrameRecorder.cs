using System.Collections;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using EG.Net;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace EG.Client
{
    /// -record seconds [-record-delay s] -record-dir path : records ONLY this game's rendered frames (never the desktop)
    /// as 1280x720 JPEGs at 30 fps using async GPU readback; Tools/capture.py turns them into an mp4 with ffmpeg.
    public sealed class FrameRecorder : MonoBehaviour
    {
        const int W = 1280, H = 720, Fps = 30;
        readonly ConcurrentQueue<(int index, byte[] rgba)> _pending = new();
        RenderTexture _full, _small;
        string _dir;
        int _written;
        volatile bool _done;

        /// A still is being taken this frame (ScreenshotTool): the recorder skips it. Two screen captures in one frame left
        /// the still fully transparent (T35: 6 of 20 stills during a recording, 0 of 20 without; the "white" t49 frames).
        public static bool Hold;

        IEnumerator Start()
        {
            float seconds = GameArgs.GetFloat("-record", 0f);
            _dir = GameArgs.Get("-record-dir");
            if (seconds <= 0f || string.IsNullOrEmpty(_dir)) yield break;
            Directory.CreateDirectory(_dir);
            var worker = new Thread(Encode) { IsBackground = true };
            worker.Start();
            yield return new WaitForSecondsRealtime(GameArgs.GetFloat("-record-delay", 5f));
            _full = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            _small = new RenderTexture(W, H, 0, RenderTextureFormat.ARGB32);
            float start = Time.unscaledTime;
            int frame = 0;
            while (Time.unscaledTime - start < seconds)
            {
                yield return new WaitForEndOfFrame();
                if (Hold) continue;   // the frame index catches up next frame; capture.py renumbers the gap away
                int due = Mathf.FloorToInt((Time.unscaledTime - start) * Fps);
                if (due < frame) continue;
                ScreenCapture.CaptureScreenshotIntoRenderTexture(_full);
                Graphics.Blit(_full, _small, new Vector2(1f, -1f), new Vector2(0f, 1f));   // capture is upside down
                int index = frame;
                AsyncGPUReadback.Request(_small, 0, TextureFormat.RGBA32, req => { if (!req.hasError) _pending.Enqueue((index, req.GetData<byte>().ToArray())); });
                frame = due + 1;
            }
            AsyncGPUReadback.WaitAllRequests();
            _done = true;
            EventLog.Begin("recording", 0).Add("frames", frame).Add("dir", _dir).End();
        }

        void Encode()
        {
            while (!_done || !_pending.IsEmpty)
            {
                if (!_pending.TryDequeue(out var item)) { Thread.Sleep(5); continue; }
                var jpg = ImageConversion.EncodeArrayToJPG(item.rgba, GraphicsFormat.R8G8B8A8_SRGB, W, H, 0, 88);
                File.WriteAllBytes(Path.Combine(_dir, $"f_{item.index:00000}.jpg"), jpg);
                Interlocked.Increment(ref _written);
            }
        }

        void OnDestroy()
        {
            if (_full != null) _full.Release();
            if (_small != null) _small.Release();
        }
    }
}
