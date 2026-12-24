using EG.Client;
using EG.Client.Ui;
using NUnit.Framework;

namespace EG.Tests
{
    /// T77 (AC-R8): the F3 layer's text is rebuilt once a second (between, the frame costs nothing), with the frame rate counted
    /// over that second. The own cast shows at once; the server's event for it, back an RTT later, makes no second pose or sound.
    public class NetOverlayTests
    {
        [Test] public void TheTextIsDueAtOnceThenOnceASecondWithTheFrameRateOfThatSecond()
        {
            var o = new NetOverlay();
            Assert.IsTrue(o.Frame(10f), "shown: built at once");
            int due = 0;
            for (int i = 1; i < 60; i++) if (o.Frame(10f + i / 60f)) due++;
            Assert.AreEqual(0, due, "not again within the second");
            Assert.IsTrue(o.Frame(11f), "a second later");
            Assert.AreEqual(60f, o.Fps, 0.01f);
            o.Reset();
            Assert.IsTrue(o.Frame(11.1f), "hidden and shown again: at once");
        }

        [Test] public void TheLineCarriesTheFourNumbers()
        {
            var was = Strings.Current;
            Strings.Current = Strings.Lang.En;
            try { Assert.AreEqual("RTT 42 ms · down 3.6 KB/s · server tick 0.52 ms · 144 FPS", NetOverlay.Line(42, 3.61f, 0.523f, 143.6f)); }
            finally { Strings.Current = was; }
        }

        [Test] public void TheServersCastForTheOneShownMakesNoSecondPoseButOthersDo()
        {
            var echo = new CastEcho();
            Assert.IsFalse(echo.Echo(7, 1f), "nothing shown: the server's cast is posed");
            echo.Shown(7, 2f);
            Assert.IsFalse(echo.Echo(8, 2.2f), "another spell: posed");
            Assert.IsTrue(echo.Echo(7, 2.3f), "the one shown, an RTT later: already posed");
            Assert.IsFalse(echo.Echo(7, 2.4f), "only once: the next cast is posed");
            echo.Shown(7, 3f);
            Assert.IsFalse(echo.Echo(7, 3f + CastEcho.Window + 0.01f), "the server never took it: a later cast is posed");
        }
    }
}
