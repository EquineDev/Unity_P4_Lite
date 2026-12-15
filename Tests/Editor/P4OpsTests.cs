using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>
    /// Tests for the parsing in <see cref="P4Ops"/>. The p4 messages used here haven't been
    /// checked against a real server.
    /// </summary>
    internal class P4OpsTests
    {
        [Test]
        public void ParseMustSync_ReadsFileAndHeadRevision()
        {
            var result = new P4Result
            {
                Output = "//test/Game/Assets/Main.unity#3 - opened for edit\n" +
                         "... //test/Game/Assets/Main.unity - must sync/resolve #5 before submitting\n",
            };

            var stale = P4Ops.ParseMustSync(result);

            Assert.AreEqual(1, stale.Count);
            Assert.AreEqual("//test/Game/Assets/Main.unity", stale[0].DepotFile);
            Assert.AreEqual("5", stale[0].HeadRev);
        }

        [Test]
        public void ParseMustSync_ReadsStderrAndRemovesDuplicates()
        {
            var result = new P4Result
            {
                Output = "//test/a.txt - must sync/resolve #2 before submitting\n",
                Errors = "//test/a.txt - must sync/resolve #2 before submitting\n",
            };

            Assert.AreEqual(1, P4Ops.ParseMustSync(result).Count);
        }

        [Test]
        public void ParseMustSync_NothingStale_ReturnsEmpty()
        {
            Assert.AreEqual(0, P4Ops.ParseMustSync(new P4Result { Output = "//test/a.txt#5 - opened for edit\n" }).Count);
        }

        [TestCase("binary+l", true)]
        [TestCase("text+kl", true)]
        [TestCase("binary+Sl", true)]
        [TestCase("binary", false)]
        [TestCase("text+k", false)]
        [TestCase("ltext", false)] // old name for text+F
        [TestCase("binary+L", false)] // modifiers are case-sensitive
        [TestCase("", false)]
        [TestCase(null, false)]
        public void HasLockModifier(string type, bool expected)
        {
            Assert.AreEqual(expected, P4Ops.HasLockModifier(type));
        }

        [Test]
        public void ParseOpenedByOthers_LeavesOutOwnWorkspace_AndPutsLocksFirst()
        {
            var output =
                "... depotFile //test/b.txt\n... client alice_ws\n... user alice\n... action edit\n... type text\n\n" +
                "... depotFile //test/a.unity\n... client MY_WS\n... user me\n... action edit\n... type binary+l\n\n" +
                "... depotFile //test/c.unity\n... client bob_ws\n... user bob\n... action edit\n... type binary+l\n\n";

            var others = P4Ops.ParseOpenedByOthers(output, "my_ws");

            Assert.AreEqual(2, others.Count, "own workspace (case-insensitive) should be left out");
            Assert.AreEqual("//test/c.unity", others[0].DepotFile);
            Assert.IsTrue(others[0].ExclusiveLock);
            Assert.AreEqual("bob", others[0].User);
            Assert.AreEqual("bob_ws", others[0].Client);
            Assert.AreEqual("//test/b.txt", others[1].DepotFile);
            Assert.IsFalse(others[1].ExclusiveLock);
        }

        [TestCase("//test/a.txt#3 - is opened and not being changed", true)]
        [TestCase("Can't clobber writable file C:\\ws\\a.txt", true)]
        [TestCase("//test/a.txt#3 - is opened for edit and can't be replaced", true)]
        [TestCase("//test/a.txt#3 - updating C:\\ws\\a.txt", false)]
        [TestCase("//test/a.txt#3 - added as C:\\ws\\a.txt", false)]
        [TestCase("//test/... - file(s) up-to-date.", false)]
        public void IsSyncSkipLine(string line, bool expected)
        {
            Assert.AreEqual(expected, P4Ops.IsSyncSkipLine(line));
        }

        [Test]
        public void DescribeStale_ListsAtMostTheDialogLimit()
        {
            var stale = Enumerable.Range(1, P4Ops.k_MaxDialogLines + 2)
                .Select(i => new StaleFile { DepotFile = $"//test/file{i}.txt", HaveRev = "1", HeadRev = "2" })
                .ToList();

            var lines = P4Ops.DescribeStale(stale).Split('\n');

            Assert.AreEqual(P4Ops.k_MaxDialogLines + 1, lines.Length);
            StringAssert.Contains("//test/file1.txt", lines[0]);
            StringAssert.Contains("you have #1, latest is #2", lines[0]);
            Assert.AreEqual("… and 2 more", lines.Last());
        }

        [Test]
        public void DescribeStale_DescribesDeletedAndUnsyncedFiles()
        {
            var stale = new List<StaleFile>
            {
                new StaleFile { DepotFile = "//test/gone.txt", HeadRev = "4", DeletedOnServer = true },
                new StaleFile { DepotFile = "//test/new.txt", HeadRev = "1", NotSynced = true },
            };

            var text = P4Ops.DescribeStale(stale);

            StringAssert.Contains("//test/gone.txt  —  deleted on the server", text);
            StringAssert.Contains("//test/new.txt  —  not synced on your machine (latest is #1)", text);
        }
    }
}
