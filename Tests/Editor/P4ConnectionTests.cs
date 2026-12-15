using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for saving the connection result across script reloads.</summary>
    internal class P4ConnectionTests
    {
        private P4.ConnInfo m_Before;

        [SetUp]
        public void SetUp()
        {
            m_Before = P4.LoadFromSession();
            P4.ClearSession();
        }

        [TearDown]
        public void TearDown()
        {
            P4.ClearSession();
            if (m_Before != null)
            {
                P4.SaveToSession(m_Before);
            }
        }

        [Test]
        public void Load_WithNothingSaved_ReturnsNull()
        {
            Assert.IsNull(P4.LoadFromSession());
        }

        [Test]
        public void Connected_RoundTrips()
        {
            var saved = new P4.ConnInfo
            {
                Ok = true,
                Summary = "Connected: bob @ ssl:p4:1666, workspace bob_ws",
                Client = "bob_ws",
                DepotRoot = "//depot/Game",
            };

            P4.SaveToSession(saved);
            var loaded = P4.LoadFromSession();

            Assert.IsTrue(saved.SameAs(loaded));
        }

        [Test]
        public void Failed_RoundTrips_WithNullsKept()
        {
            var saved = new P4.ConnInfo { Ok = false, Summary = "Can't reach Perforce." };

            P4.SaveToSession(saved);
            var loaded = P4.LoadFromSession();

            Assert.IsFalse(loaded.Ok);
            Assert.IsNull(loaded.Client);
            Assert.IsNull(loaded.DepotRoot);
            Assert.IsTrue(saved.SameAs(loaded));
        }

        [Test]
        public void LoggedOut_RoundTrips_AndIsNotConnected()
        {
            var saved = new P4.ConnInfo
            {
                LoggedOut = true,
                Summary = P4Login.Summary("ssl:p4:1666", "bob"),
                Client = "bob_ws",
                DepotRoot = "//depot/Game",
                Port = "ssl:p4:1666",
                User = "bob",
            };

            P4.SaveToSession(saved);
            var loaded = P4.LoadFromSession();

            Assert.IsTrue(loaded.LoggedOut);
            Assert.IsFalse(loaded.Ok);
            Assert.IsTrue(saved.SameAs(loaded));
        }

        [Test]
        public void SameAs_NoticesAnyDifference()
        {
            var a = new P4.ConnInfo { Ok = true, Summary = "s", Client = "ws", DepotRoot = "//depot/Game" };

            Assert.IsFalse(a.SameAs(null));
            Assert.IsFalse(a.SameAs(new P4.ConnInfo { Ok = false, Summary = "s", Client = "ws", DepotRoot = "//depot/Game" }));
            Assert.IsFalse(a.SameAs(new P4.ConnInfo { Ok = true, Summary = "s", Client = "other", DepotRoot = "//depot/Game" }));
            Assert.IsFalse(a.SameAs(new P4.ConnInfo { Ok = true, Summary = "s", Client = "ws", DepotRoot = null }));
        }
    }
}
