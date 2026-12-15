using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for the safety checks in <see cref="P4Context.Run"/>.</summary>
    internal class P4ContextTests
    {
        // Doesn't exist, so any attempt to start it fails with k_ExitCouldNotStart.
        private const string k_MissingExe = "p4lite-test-missing-executable";

        private static P4Context MissingExeContext() => new P4Context { Exe = k_MissingExe };

        [Test]
        public void Run_EmptyFileList_RunsNothing()
        {
            // Many p4 commands act on every file when given none.
            var result = MissingExeContext().Run("revert", new string[0]);

            Assert.AreEqual(0, result.ExitCode, "p4 was started, or tried to be");
            Assert.AreEqual("", result.Output);
            Assert.AreEqual("", result.Errors);
        }

        [Test]
        public void Run_FileListOfEmptyStrings_RunsNothing()
        {
            var result = MissingExeContext().Run("revert", new[] { "", null });

            Assert.AreEqual(0, result.ExitCode, "p4 was started, or tried to be");
        }

        [Test]
        public void KillProcessesForReload_WithNothingRunning_DoesNothing()
        {
            Assert.DoesNotThrow(P4Context.KillProcessesForReload);
        }

        [Test]
        public void CancelledResult_IsNeitherTimedOutNorSuccess()
        {
            var result = new P4Result { ExitCode = P4Result.k_ExitCancelled };

            Assert.IsTrue(result.Cancelled);
            Assert.IsFalse(result.TimedOut);
        }

        [Test]
        public void Run_MissingExecutable_ReportsCouldNotStart()
        {
            var result = MissingExeContext().Run("info");

            Assert.AreEqual(P4Result.k_ExitCouldNotStart, result.ExitCode);
            StringAssert.Contains(k_MissingExe, result.Errors);
            Assert.IsFalse(result.TimedOut);
        }
    }
}
