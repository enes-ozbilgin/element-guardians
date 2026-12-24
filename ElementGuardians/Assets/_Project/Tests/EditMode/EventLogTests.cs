using System.IO;
using EG.Net;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// T79 (AC-R9): every error, exception and failed assert Unity logs becomes one "log_error" line of the event log (the
    /// soak counts them); a message over several lines stays one JSON line.
    public class EventLogTests
    {
        [Test] public void UnityErrorsBecomeOneLineEachAndNothingElseDoes()
        {
            Assume.That(EventLog.Current, Is.Null, "another log is open");
            string path = Path.Combine(Path.GetTempPath(), "eg-eventlog-test.jsonl");
            EventLog.Open(path);
            try
            {
                EventLog.OnUnityLog("NullReferenceException: \"x\"\r\n\tat Foo()", "stack", LogType.Exception);
                EventLog.OnUnityLog("bad", "", LogType.Error);
                EventLog.OnUnityLog("assert", "", LogType.Assert);
                EventLog.OnUnityLog("fine", "", LogType.Log);
                EventLog.OnUnityLog("careful", "", LogType.Warning);
            }
            finally { EventLog.Current.Dispose(); }
            var lines = File.ReadAllLines(path);
            Assert.AreEqual(3, lines.Length, string.Join("\n", lines));
            StringAssert.Contains("\"type\":\"log_error\",\"kind\":\"Exception\",\"text\":\"NullReferenceException: \\\"x\\\"\\r\\n\\tat Foo()\"", lines[0]);
            StringAssert.Contains("\"kind\":\"Error\"", lines[1]);
            StringAssert.Contains("\"kind\":\"Assert\"", lines[2]);
        }
    }
}
