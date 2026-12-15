using System.Collections.Generic;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for quitting with pending operations.</summary>
    internal class P4QuitGuardTests
    {
        [Test]
        public void CancelledContext_RunsNoMoreCommands()
        {
            var ctx = new P4Context { Exe = "p4-that-does-not-exist" };

            ctx.Cancel();
            var r = ctx.Run("info");

            Assert.IsTrue(ctx.Cancelled);
            Assert.IsTrue(r.Cancelled, "p4 must not even be started");
            Assert.IsFalse(P4.Report(r, "test"), "a cancelled command isn't a success");
        }

        [Test]
        public void Cancel_WithNothingRunning_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => new P4Context().Cancel());
        }

        [Test]
        public void ReconcileList_HasOnePathPerFile()
        {
            var jobs = new List<P4Job>
            {
                new P4Job { Title = "Move", Files = new[] { "Assets/Old.prefab", "Assets/New.prefab" }, ChangesState = true },
                new P4Job { Title = "Submit", Files = new[] { "//depot/Game/Assets/A.unity" }, ChangesState = true },
                new P4Job { Title = "Check out", Files = new[] { "Assets/Old.prefab" }, ChangesState = true },
            };

            var paths = P4QuitGuard.ReconcileList(jobs);

            CollectionAssert.AreEqual(new[]
            {
                P4.ToLocal("Assets/Old.prefab"),
                P4.ToLocal("Assets/Old.prefab") + ".meta",
                P4.ToLocal("Assets/New.prefab"),
                P4.ToLocal("Assets/New.prefab") + ".meta",
                "//depot/Game/Assets/A.unity",
            }, paths, "asset paths become local paths with their .meta, depot paths stay, duplicates go");
        }

        [Test]
        public void ReconcileList_UnescapesLocalSpecs_AndFlagsUnknownFiles()
        {
            var spec = P4.ToLocal("Assets/50%25 off.png");
            var jobs = new List<P4Job>
            {
                new P4Job { Title = "Get latest", Files = new[] { spec }, ChangesState = true },
                new P4Job { Title = "Mystery", Files = new string[0], ChangesState = true },
            };

            var paths = P4QuitGuard.ReconcileList(jobs);

            Assert.AreEqual(P4.ToLocal("Assets/50% off.png"), paths[0]);
            StringAssert.Contains("'Mystery'", paths[1]);
        }

        [Test]
        public void QuitAnywayButton_SaysTheConsequence()
        {
            StringAssert.Contains("Quit Anyway", P4QuitWindow.k_QuitAnywayButton);
            StringAssert.Contains("Reconcile in P4V", P4QuitWindow.k_QuitAnywayButton);
            StringAssert.StartsWith("Quit with unfinished Perforce operations.", P4QuitGuard.k_ReconcileWarning);
        }
    }
}
