using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>
    /// Tests for <see cref="P4SubmitFailures"/>. The p4 messages used here haven't been checked against a real server.
    /// </summary>
    internal class P4SubmitFailuresTests
    {
        private static readonly List<string> s_Files = new List<string> { "//depot/Game/Assets/A.prefab", "//depot/Game/Assets/B.unity" };

        private static P4Result Failed(string errors, string output = "") =>
            new P4Result { ExitCode = 1, Errors = errors, Output = output };

        [Test]
        public void MustResolve_NamesTheOutOfDateFiles()
        {
            var r = Failed("Submit aborted -- fix problems then use 'p4 submit -c 42'.\n" +
                           "//depot/Game/Assets/A.prefab - must resolve #3 before submitting\n",
                           "Change 42 created.\nLocking 2 files ...\n");

            var f = P4SubmitFailures.Classify("42", s_Files, r);

            Assert.AreEqual("Someone submitted a newer version of: //depot/Game/Assets/A.prefab. Resolve in P4V, then submit.",
                f.Message);
            Assert.AreEqual("42", f.Change);
            CollectionAssert.AreEqual(s_Files, f.DepotFiles);
        }

        [Test]
        public void MustResolve_WithoutFileNames_ListsTheChangelistsFiles()
        {
            var f = P4SubmitFailures.Classify("42", s_Files, Failed("Out of date files must be resolved or reverted.\n"));

            StringAssert.StartsWith("Someone submitted a newer version of:", f.Message);
            StringAssert.Contains("//depot/Game/Assets/A.prefab, //depot/Game/Assets/B.unity", f.Message);
        }

        [Test]
        public void Locked_NamesFileAndUser()
        {
            var f = P4SubmitFailures.Classify("42", s_Files,
                Failed("//depot/Game/Assets/B.unity - locked by bob@bob_ws\nFile(s) couldn't be locked.\n"));

            Assert.AreEqual("//depot/Game/Assets/B.unity is locked by bob@bob_ws.", f.Message);
        }

        [Test]
        public void Trigger_ShowsTheTriggersMessageAsIs()
        {
            var f = P4SubmitFailures.Classify("42", s_Files,
                Failed("Submit validation failed -- fix problems then use 'p4 submit -c 42'.\n" +
                       "'check-jira' validation failed: Description must start with a JIRA key, e.g. GAME-123.\n"));

            Assert.AreEqual("'check-jira' validation failed: Description must start with a JIRA key, e.g. GAME-123.", f.Message);
        }

        [Test]
        public void Trigger_WinsOverWordsInItsOwnMessage()
        {
            var f = P4SubmitFailures.Classify("42", s_Files,
                Failed("Submit validation failed -- fix problems then use 'p4 submit -c 42'.\n" +
                       "'no-binaries' validation failed: //depot/Game/Assets/B.unity - locked by policy\n"));

            Assert.AreEqual("'no-binaries' validation failed: //depot/Game/Assets/B.unity - locked by policy", f.Message,
                "shown as-is, not reworded as a lock");
        }

        [Test]
        public void Other_ShowsPerforcesMessage()
        {
            var f = P4SubmitFailures.Classify("42", s_Files, Failed("Some new error nobody expected.\n"));

            Assert.AreEqual("Some new error nobody expected.", f.Message);
            Assert.AreEqual("Some new error nobody expected.", f.Details);
        }

        [Test]
        public void MaybeLostConnection_OnTimeoutOrDroppedConnection_NotOnOrdinaryErrors()
        {
            Assert.IsTrue(P4SubmitFailures.MaybeLostConnection(new P4Result { ExitCode = P4Result.k_ExitTimedOut, Errors = "" }));
            Assert.IsTrue(P4SubmitFailures.MaybeLostConnection(Failed("TCP receive failed.\nread: socket: WSAECONNRESET\n")));
            Assert.IsTrue(P4SubmitFailures.MaybeLostConnection(Failed("Perforce client error:\n\tConnect to server failed; check $P4PORT.\n")));
            Assert.IsFalse(P4SubmitFailures.MaybeLostConnection(Failed("//depot/a - must resolve #2 before submitting\n")));
        }

        [Test]
        public void MaybeNotSubmitted_SaysSoAndKeepsTheFiles()
        {
            var timedOut = new P4Result { ExitCode = P4Result.k_ExitTimedOut, Errors = "p4 submit timed out" };

            var pending = P4SubmitFailures.MaybeNotSubmitted("42", s_Files, timedOut, stillPending: true);
            var unknown = P4SubmitFailures.MaybeNotSubmitted("42", s_Files, timedOut, stillPending: false);

            StringAssert.StartsWith("The submit may not have reached the server.", pending.Message);
            StringAssert.Contains("still pending", pending.Message);
            StringAssert.Contains("couldn't check", unknown.Message);
            Assert.AreEqual(2, pending.DepotFiles.Count);
        }

        [Test]
        public void ParseDescribe_ReadsStatusAndRenumberedChange()
        {
            P4SubmitFailures.ParseDescribe("... change 57\n... user bob\n... status submitted\n... oldChange 42\n",
                out var status, out var change);
            Assert.AreEqual("submitted", status);
            Assert.AreEqual("57", change);

            P4SubmitFailures.ParseDescribe("... change 42\n... status pending\n", out status, out change);
            Assert.AreEqual("pending", status);

            P4SubmitFailures.ParseDescribe("", out status, out change);
            Assert.IsNull(status);
            Assert.IsNull(change);
        }

        [Test]
        public void FileList_ShowsTenThenHowManyMore()
        {
            var files = Enumerable.Range(1, 13).Select(i => $"//depot/f{i}").ToList();

            var text = P4SubmitFailures.FileList(files, "\n");

            var lines = text.Split('\n');
            Assert.AreEqual(P4Ops.k_MaxDialogLines + 1, lines.Length);
            Assert.AreEqual("… and 3 more", lines.Last());
            Assert.AreEqual("//depot/a, //depot/b", P4SubmitFailures.FileList(new[] { "//depot/a", "//depot/b" }, ", "));
        }
    }
}
