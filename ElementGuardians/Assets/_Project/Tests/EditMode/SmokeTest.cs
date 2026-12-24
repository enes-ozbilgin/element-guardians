using NUnit.Framework;

namespace EG.Tests
{
    public class SmokeTest
    {
        [Test]
        public void CoreAssemblyLoads() => Assert.AreEqual(30, EG.Core.SimConstants.TickRate);
    }
}
