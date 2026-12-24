using EG.Net;
using NUnit.Framework;

namespace EG.Tests
{
    /// T2 (SPEC-v3 §3.1): the flags the game passes to the server it starts for itself.
    public class ServerOptionsTests
    {
        const string Default = @"C:\Users\x\AppData\LocalLow\EG";

        static ServerOptions Parse(params string[] flags)
        {
            var args = new string[flags.Length + 1];
            args[0] = "ElementGuardians.exe";
            flags.CopyTo(args, 1);
            return ServerOptions.Parse(args, Default);
        }

        [Test] public void WithoutFlagsTheServerListensEverywhereAndKeepsItsDataInTheDefaultRoot()
        {
            var o = Parse("-batchmode", "-port", "7770");
            Assert.IsNull(o.BindV4); Assert.IsNull(o.BindV6); Assert.IsNull(o.BindRejected);
            Assert.AreEqual(0, o.ParentPid);
            Assert.AreEqual(Default, o.DataRoot);
            Assert.AreEqual(Default, o.SavesRoot);
        }

        [Test] public void ALoopbackBindClosesBothAddressFamilies()
        {
            var o = Parse("-bind", "127.0.0.1");
            Assert.AreEqual("127.0.0.1", o.BindV4);
            Assert.AreEqual("::1", o.BindV6);   // Tugboat listens on IPv6 too: left alone it would take every interface
            Assert.IsNull(o.BindRejected);
        }

        [Test] public void ABindInOneFamilyLeavesTheOtherOnLoopback()
        {
            var v4 = Parse("-bind", "192.168.1.20");
            Assert.AreEqual("192.168.1.20", v4.BindV4); Assert.AreEqual("::1", v4.BindV6);
            var v6 = Parse("-bind", "fe80::1");
            Assert.AreEqual("127.0.0.1", v6.BindV4); Assert.AreEqual("fe80::1", v6.BindV6);
        }

        /// A typo must not open the server to the network: anything that is not an address means loopback.
        [TestCase("localhost")] [TestCase("300.1.1.1")] [TestCase("-port")] [TestCase("")]
        public void ABindThatIsNotAnAddressStaysOnLoopback(string text)
        {
            var o = Parse("-bind", text);
            Assert.AreEqual("127.0.0.1", o.BindV4); Assert.AreEqual("::1", o.BindV6);
            Assert.AreEqual(text, o.BindRejected);
        }

        [Test] public void ABindWithNothingAfterItStaysOnLoopback()
        {
            var o = Parse("-bind");
            Assert.AreEqual("127.0.0.1", o.BindV4); Assert.AreEqual("::1", o.BindV6);
            Assert.AreEqual("", o.BindRejected);
        }

        [TestCase("4321", 4321)] [TestCase("abc", 0)] [TestCase("0", 0)] [TestCase("-4", 0)] [TestCase("12.5", 0)] [TestCase("99999999999", 0)] [TestCase("", 0)]
        public void OnlyAPositiveNumberIsAParentPid(string text, int expected) => Assert.AreEqual(expected, Parse("-parent-pid", text).ParentPid);

        [Test] public void APathWithSpacesIsTakenWhole()
        {
            const string root = @"C:\Kullanıcılar\Öğrenci Ö\Oyun Verisi";
            var o = Parse("-data-root", root, "-port", "7771");
            Assert.AreEqual(root, o.DataRoot);
            Assert.AreEqual(root, o.SavesRoot);
        }

        [Test] public void TheSavesFlagMovesOnlyTheSaves()
        {
            var o = Parse("-data-root", @"D:\data", "-saves", @"D:\test saves");
            Assert.AreEqual(@"D:\data", o.DataRoot);
            Assert.AreEqual(@"D:\test saves", o.SavesRoot);
        }

        /// An empty path would mean the working directory: that is how bot saves ended up in the repository.
        [TestCase("-data-root")] [TestCase("-saves")]
        public void AnEmptyPathFallsBackToTheDefaultRoot(string flag)
        {
            var o = Parse(flag, " ");
            Assert.AreEqual(Default, o.DataRoot); Assert.AreEqual(Default, o.SavesRoot);
        }
    }
}
