using UnityEngine;

namespace EG.Client.Ui
{
    /// The F3 layer (T77, AC-R8): RTT, download, the server's tick time, the frame rate. Its text is due once a second (the
    /// server's tick time changes no faster), so the frames between build no string.
    public sealed class NetOverlay
    {
        float _start = float.NaN;
        int _frames;
        public float Fps { get; private set; }

        /// Counts this frame. True when the text is due: at once after Reset, then once a second, with Fps over that second.
        public bool Frame(float now)
        {
            if (float.IsNaN(_start)) { _start = now; _frames = 0; return true; }
            _frames++;
            if (now - _start < 1f) return false;
            Fps = _frames / (now - _start);
            _start = now; _frames = 0;
            return true;
        }

        public void Reset() => _start = float.NaN;

        public static string Line(long rttMs, float downKBps, float tickMs, float fps) => Strings.T("net.rtt", rttMs, downKBps, tickMs, Mathf.RoundToInt(fps));
    }
}
