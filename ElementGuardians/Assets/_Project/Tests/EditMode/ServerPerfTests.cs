using System;
using System.Diagnostics;
using EG.Net;
using NUnit.Framework;

namespace EG.Tests
{
    /// T78 (AC-R2, AC-R3): the server's perf line carries its process's memory and CPU time, read in this runtime (Mono).
    public class ServerPerfTests
    {
        [Test] public void TheServerReadsItsOwnMemoryAndCpuTime()
        {
            var (mem0, cpu0) = MatchServer.ProcessUsage();
            double x = 0;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 100) x += Math.Sqrt(x + 1);
            var (mem1, cpu1) = MatchServer.ProcessUsage();
            Assert.That(mem0, Is.GreaterThan(10f).And.LessThan(64 * 1024f), "working set in MB");
            Assert.That(mem1, Is.GreaterThan(10f));
            Assert.That(cpu1 - cpu0, Is.GreaterThan(20.0), $"a busy 100 ms shows as CPU time ({x:0})");
        }
    }
}
