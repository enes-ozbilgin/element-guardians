using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace EG.Net
{
    /// Append-only JSON Lines log used as evidence by Tools/check_events.py. Invariant culture everywhere
    /// (the host locale may be tr-TR, which writes decimal commas).
    public sealed class EventLog : IDisposable
    {
        public static EventLog Current { get; private set; }

        readonly StreamWriter _writer;
        readonly StringBuilder _sb = new(256);
        readonly DateTime _start = DateTime.UtcNow;

        EventLog(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
            _writer = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
        }

        public static void Open(string path)
        {
            if (string.IsNullOrEmpty(path) || Current != null) return;
            Current = new EventLog(path);
        }

        public static Line Begin(string type, uint tick)
        {
            var log = Current;
            if (log == null) return default;
            var sb = log._sb; sb.Clear();
            sb.Append("{\"t\":").Append(((DateTime.UtcNow - log._start).TotalMilliseconds).ToString("F1", CultureInfo.InvariantCulture))
              .Append(",\"tick\":").Append(tick).Append(",\"type\":\"").Append(type).Append('"');
            return new Line(log);
        }

        public void Dispose() { _writer.Dispose(); if (Current == this) Current = null; }

        /// T79 (AC-R9): Application.logMessageReceived's handler. Every error, exception and failed assert Unity logs is a
        /// "log_error" line (Tools/check_events.py counts them; the soak must have none).
        public static void OnUnityLog(string text, string stack, UnityEngine.LogType type)
        {
            if (type is UnityEngine.LogType.Error or UnityEngine.LogType.Exception or UnityEngine.LogType.Assert)
                Begin("log_error", 0).Add("kind", type.ToString()).Add("text", text).End();
        }

        public readonly struct Line
        {
            readonly EventLog _log;
            public Line(EventLog log) => _log = log;

            public Line Add(string key, long value) { _log?._sb.Append(",\"").Append(key).Append("\":").Append(value); return this; }
            public Line Add(string key, float value)
            {
                _log?._sb.Append(",\"").Append(key).Append("\":").Append(float.IsFinite(value) ? value.ToString("0.###", CultureInfo.InvariantCulture) : "null");
                return this;
            }
            public Line Add(string key, bool value) { _log?._sb.Append(",\"").Append(key).Append("\":").Append(value ? "true" : "false"); return this; }
            public Line Add(string key, string value)
            {
                _log?._sb.Append(",\"").Append(key).Append("\":\"").Append((value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"")
                    .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t")).Append('"');   // T79: one line, whatever the text
                return this;
            }
            public void End()
            {
                if (_log == null) return;
                _log._sb.Append('}');
                _log._writer.WriteLine(_log._sb.ToString());
            }
        }
    }
}
