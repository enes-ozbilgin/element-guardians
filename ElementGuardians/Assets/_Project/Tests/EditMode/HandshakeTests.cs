using System.Reflection;
using EG.Client;
using EG.Net;
using FishNet.Serializing;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// T3 (SPEC-v3 §3.3, AC-A5): the server's answer to a hello, and what the client shows for a refusal.
    public class HandshakeTests
    {
        [Test] public void TheSameVersionAndContentAreLetIn() => Assert.IsNull(Handshake.Check("1.0.0", 42u, "1.0.0", 42u));

        [Test] public void AnotherVersionIsRefusedAsAVersionMismatch()
        {
            Assert.AreEqual(RejectReason.version_mismatch, Handshake.Check("0.9.0", 42u, "1.0.0", 42u));
            // Two versions rarely share their content; the version is the one a player can act on.
            Assert.AreEqual(RejectReason.version_mismatch, Handshake.Check("0.9.0", 7u, "1.0.0", 42u));
            Assert.AreEqual(RejectReason.version_mismatch, Handshake.Check(null, 42u, "1.0.0", 42u));
        }

        [Test] public void TheSameVersionWithOtherContentIsAContentMismatch() =>
            Assert.AreEqual(RejectReason.content_mismatch, Handshake.Check("1.0.0", 7u, "1.0.0", 42u));

        // ---------- T10 (SPEC-v3 §3.3, AC-A8): which slot a name gets ----------

        /// Slot 0 is "ada"'s; slot 1 is free, "can"'s, or kept for "can" while the AI plays it.
        static (int held, RejectReason? refused) Seat(string name, bool taken, bool away) => Handshake.Seat(
            new[] { new EG.Core.LobbySlot { Connected = true }, new EG.Core.LobbySlot { Connected = taken, Away = away } },
            new[] { "ada", taken ? "can" : null }, name);

        [Test] public void ANewNameTakesAFreeSlot() => Assert.AreEqual((-1, (RejectReason?)null), Seat("efe", taken: false, away: false));

        [Test] public void ANameThatIsPlayingIsRefused() => Assert.AreEqual((-1, (RejectReason?)RejectReason.name_in_use), Seat("can", taken: true, away: false));

        [Test] public void TheNameASlotIsKeptForGetsThatSlotBack() => Assert.AreEqual((1, (RejectReason?)null), Seat("can", taken: true, away: true));

        [Test] public void AnotherNameCannotTakeASlotKeptForSomebody() =>
            Assert.AreEqual((-1, (RejectReason?)RejectReason.match_in_progress), Seat("efe", taken: true, away: true));

        [Test] public void WithEverybodyThereTheServerIsFull() => Assert.AreEqual((-1, (RejectReason?)RejectReason.server_full), Seat("efe", taken: true, away: false));

        [Test] public void TheServersVersionTravelsInsideTheReasonText()
        {
            string wire = Handshake.Wire(RejectReason.version_mismatch, "1.0.1");
            Assert.AreEqual("version_mismatch:1.0.1", wire);
            Assert.AreEqual(("version_mismatch", "1.0.1"), Handshake.Read(wire));
            Assert.AreEqual(("version_mismatch", "1.0.1:beta"), Handshake.Read("version_mismatch:1.0.1:beta"));
        }

        [Test] public void AReasonWithoutDetailIsItsName()
        {
            Assert.AreEqual("server_full", Handshake.Wire(RejectReason.server_full));
            Assert.AreEqual(("server_full", ""), Handshake.Read("server_full"));
            Assert.AreEqual(("", ""), Handshake.Read(null));
        }

        [Test] public void TheClientNamesBothVersions()
        {
            var (text, code) = ClientSession.RejectText("version_mismatch:1.0.1", "1.0.0");
            Assert.AreEqual("version_mismatch", code);
            StringAssert.Contains("1.0.0", text);
            StringAssert.Contains("1.0.1", text);
        }

        [Test] public void KnownReasonsKeepTheirText()
        {
            var (text, code) = ClientSession.RejectText("server_full", "1.0.0");
            Assert.AreEqual("server_full", code);
            StringAssert.Contains("Sunucu dolu", text);
        }

        /// A newer server may refuse for a reason this client has never heard of: show what came, whole.
        [Test] public void AnUnknownReasonIsShownAsItCame()
        {
            var (text, code) = ClientSession.RejectText("banned:cheating", "1.0.0");
            Assert.AreEqual("banned", code);
            StringAssert.Contains("banned:cheating", text);
        }
    }

    /// T126: an intent as FishNet carries it, through the serializer its code generator wrote for NetIntent (in EG.Net),
    /// brings the dash's way along, and the server's core intent has it.
    public class NetIntentWireTests
    {
        [Test] public void TheDashWayGoesOverTheWire()
        {
            foreach (var kind in new[] { "Writers", "Readers" })   // registered when a player starts (RuntimeInitializeOnLoadMethod), not in edit mode
                typeof(NetIntent).Assembly.GetType($"FishNet.Serializing.Generated.Generated{kind}___Internal", true)
                    .GetMethod("InitializeOnce", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, null);
            var sent = new NetIntent { Seq = 7, ClientTick = 90, Move = new Vector2(0f, 1f), Aim = new Vector2(3f, 4f), DashDir = new Vector2(0.6f, -0.8f), DashPresses = 2 };
            var writer = WriterPool.Retrieve();
            writer.Write(sent);
            var got = ReaderPool.Retrieve(writer.GetArraySegment(), null).Read<NetIntent>();
            Assert.AreEqual(sent.DashDir, got.DashDir);
            Assert.AreEqual(new System.Numerics.Vector2(0.6f, -0.8f), got.ToCore().DashDir);
            Assert.AreEqual((sent.Seq, sent.Move, sent.Aim, sent.DashPresses), (got.Seq, got.Move, got.Aim, got.DashPresses), "and the fields around it");
        }
    }
}
