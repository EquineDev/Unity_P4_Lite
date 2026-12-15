using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for P4V's command lines and the remembered changelists.</summary>
    internal class P4VLauncherTests
    {
        [Test]
        public void BuiltInP4vc_OpensTheSubmitDialogForTheChangelist()
        {
            Assert.AreEqual("-p4vc -p \"ssl:p4:1666\" -u \"bob\" -c \"bob_ws\" submit -c 42",
                P4VLauncher.BuildArguments(P4VLauncher.Mode.BuiltInP4vc, "ssl:p4:1666", "bob", "bob_ws", "42"));
        }

        [Test]
        public void SeparateP4vc_HasNoP4vcFlag()
        {
            Assert.AreEqual("-p \"p4:1666\" submit -c 42",
                P4VLauncher.BuildArguments(P4VLauncher.Mode.SeparateP4vc, "p4:1666", null, "", "42"));
        }

        [Test]
        public void PendingTab_ForOldP4V()
        {
            Assert.AreEqual("-u \"bob\" -c \"bob ws\" -t pending",
                P4VLauncher.BuildArguments(P4VLauncher.Mode.PendingTab, "", "bob", "bob ws", "42"));
        }

        [Test]
        public void ParseSet_ReadsVariables()
        {
            var vars = P4VLauncher.ParseSet("P4CLIENT=bob_ws\r\nP4PORT=ssl:p4:1666\r\nP4USER=bob\r\n\r\n");

            Assert.AreEqual("ssl:p4:1666", vars["P4PORT"]);
            Assert.AreEqual("bob", vars["p4user"]);
            Assert.AreEqual("bob_ws", vars["P4CLIENT"]);
            Assert.AreEqual(0, P4VLauncher.ParseSet(null).Count);
        }

        [Test]
        public void ParseChangeNumbers_KeepsValidNumbersOnce()
        {
            CollectionAssert.AreEqual(new[] { "42", "57" }, P4Settings.ParseChangeNumbers(" 42,57,,abc,42,-1 "));
            CollectionAssert.IsEmpty(P4Settings.ParseChangeNumbers(null));
        }
    }
}
