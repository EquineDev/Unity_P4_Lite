using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace P4Lite.Editor.Tests
{
    /// <summary>
    /// Tests the login handling against a script that stands in for p4. Not a substitute for testing with a real
    /// server. Windows and batch mode only, because it changes the editor's connection state.
    /// </summary>
    internal class P4LoginFlowTests
    {
        private const string k_Port = "ssl:p4.studio.example:1666";
        private const double k_TimeoutSeconds = 30;

        private string m_Folder;
        private readonly List<string> m_Messages = new List<string>();

        [SetUp]
        public void SetUp()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor || !Application.isBatchMode)
            {
                Assert.Ignore("Windows and batch mode only.");
            }
            m_Folder = Path.GetFullPath(FileUtil.GetUniqueTempPathInProject());
            if (m_Folder.Contains(" "))
            {
                Assert.Ignore("cmd.exe can't start the stand-in script from a path with spaces.");
            }
            Directory.CreateDirectory(m_Folder);
            File.WriteAllText(Path.Combine(m_Folder, "p4.cmd"), string.Join("\r\n",
                "@echo off",
                ">>\"%~dp0commands.log\" echo(%*",
                "echo(%* | findstr /C:\" -ztag info\" >nul && goto info",
                "echo(%* | findstr /C:\" set -q\" >nul && goto set",
                "if exist \"%~dp0expired\" goto expired",
                "echo(%* | findstr /C:\" login -s\" >nul && goto login",
                "echo(%* | findstr /C:\" where \" >nul && goto where",
                "exit /b 0",
                ":info",
                "echo ... userName bob",
                "echo ... clientName bob_ws",
                "echo ... clientRoot null",
                "echo ... serverAddress p4-internal:1666",
                "exit /b 0",
                ":set",
                "echo P4PORT=" + k_Port,
                "echo P4USER=bob",
                "exit /b 0",
                ":login",
                "echo User bob ticket expires in 11 hours 59 minutes.",
                "exit /b 0",
                ":where",
                "echo ... depotFile //depot/Game/...",
                "exit /b 0",
                ":expired",
                "echo Your session has expired, please login again.>&2",
                "exit /b 1",
                ""));
            m_Messages.Clear();
            P4Login.MarkFound();
            P4Context.SnapshotForTests = () => new P4Context { Exe = Path.Combine(m_Folder, "p4.cmd"), LoginLost = P4.OnLoginLost };
            Application.logMessageReceived += OnLog;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            P4Context.SnapshotForTests = null;
            P4Login.MarkFound();
            P4.ClearSession();
            if (m_Folder != null && Directory.Exists(m_Folder))
            {
                Directory.Delete(m_Folder, true);
            }
        }

        private void OnLog(string text, string stack, LogType type) => m_Messages.Add(text);

        private bool TicketExpired
        {
            set
            {
                var marker = Path.Combine(m_Folder, "expired");
                if (value)
                {
                    File.WriteAllText(marker, string.Empty);
                }
                else
                {
                    File.Delete(marker);
                }
            }
        }

        private string[] Commands()
        {
            var log = Path.Combine(m_Folder, "commands.log");
            if (!File.Exists(log))
            {
                return new string[0];
            }
            // The script may still be writing to it.
            using (var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            {
                return reader.ReadToEnd().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            }
        }

        private int LoginMessages() => m_Messages.Count(m => m.Contains(P4Login.k_Message));

        private static IEnumerator Until(Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                Assert.Less(clock.Elapsed.TotalSeconds, k_TimeoutSeconds, "timed out waiting");
                yield return null;
            }
        }

        // Lets queued callbacks and delayCall run, so nothing leaks into the next test.
        private static IEnumerator Settle()
        {
            for (int i = 0; i < 2; i++)
            {
                bool ran = false;
                P4Queue.OnMain(() => EditorApplication.delayCall += () => ran = true);
                yield return Until(() => ran);
            }
        }

        private static IEnumerator Connect()
        {
            P4.Reconnect();
            yield return Until(() => !P4.IsChecking);
        }

        [Test]
        public void Check_ValidTicket_IsConnected_AndAsksForTheLogin()
        {
            var info = P4.CheckConnection(P4Context.Snapshot());

            Assert.IsTrue(info.Ok, info.Summary);
            Assert.AreEqual("//depot/Game", info.DepotRoot);
            Assert.IsTrue(Commands().Any(c => c.EndsWith(" login -s")));
        }

        [Test]
        public void Check_ExpiredTicket_IsLoggedOut_EvenThoughInfoAnswers()
        {
            TicketExpired = true;

            var info = P4.CheckConnection(P4Context.Snapshot());

            Assert.IsFalse(info.Ok);
            Assert.IsTrue(info.LoggedOut);
            Assert.AreEqual(k_Port, info.Port, "must be the address p4 uses, not the one the server calls itself");
            Assert.AreEqual("bob", info.User);
        }

        [Test]
        public void Check_OurSettingsWinOverP4Set()
        {
            TicketExpired = true;
            var ctx = P4Context.Snapshot();
            ctx.Port = "other:1666";
            ctx.User = "alice";

            var info = P4.CheckConnection(ctx);

            Assert.AreEqual("other:1666", info.Port);
            Assert.AreEqual("alice", info.User);
        }

        [UnityTest]
        public IEnumerator MainThreadCommand_FindsExpiry_SwitchesAtOnce_ThenNothingRuns_UntilLoggedInAgain()
        {
            yield return Connect();
            Assert.IsTrue(P4.IsConnected, P4.ConnectionSummary);

            // Same call as the save hook.
            TicketExpired = true;
            var r = P4.Run("edit", new[] { "file" });
            Assert.IsTrue(r.LoginError);
            Assert.IsTrue(P4.IsLoggedOut, "must switch before the hook carries on");
            Assert.IsFalse(P4.IsConnected);
            int ran = Commands().Length;

            // Lock checks and background jobs shouldn't start p4.
            var clock = Stopwatch.StartNew();
            var locks = P4Locks.FindLocks("Assets/A.mat", P4Timeouts.k_MoveDeleteBudgetMs, out bool confirmed);
            Assert.Less(clock.ElapsedMilliseconds, 100);
            Assert.IsFalse(confirmed, "a lock check that couldn't run must not count as 'no locks'");
            Assert.IsEmpty(locks);

            bool done = false;
            P4Queue.Enqueue("Move", ctx => ctx.Run("move -k a b"), () => done = true, files: new[] { "Assets/A.mat" });
            P4Queue.Enqueue("Check out", ctx => ctx.Run("edit", new[] { "file" }), files: new[] { "Assets/B.mat" });
            yield return Until(() => done && P4Queue.Pending == 0);
            yield return Settle();

            Assert.AreEqual(ran, Commands().Length, "p4 was started while logged out");
            Assert.AreEqual(1, LoginMessages(), string.Join("\n---\n", m_Messages));
            Assert.AreEqual(1, m_Messages.Count(m => m.Contains("Move didn't finish") && m.Contains("Assets/A.mat")));
            Assert.AreEqual(1, m_Messages.Count(m => m.Contains("Check out didn't finish") && m.Contains("Assets/B.mat")));

            // Switch back to Unity without logging in.
            P4.RecheckLogin();
            Assert.IsTrue(P4.IsLoggedOut, "a recheck must not look like anything else meanwhile");
            yield return Until(() => Commands().Length >= ran + 3); // info, login -s, set
            var recheck = Stopwatch.StartNew();
            yield return Until(() => recheck.ElapsedMilliseconds > 500); // let the last one finish
            yield return Settle();
            Assert.IsTrue(P4.IsLoggedOut);
            Assert.AreEqual(1, LoginMessages());

            // Switch back after logging in.
            TicketExpired = false;
            P4.RecheckLogin();
            yield return Until(() => P4.IsConnected);
            Assert.IsFalse(P4Login.Required);
            Assert.AreEqual(0, P4.Run("edit", new[] { "file" }).ExitCode);
            yield return Settle();
        }

        [UnityTest]
        public IEnumerator BackgroundCommand_FindsExpiry_SwitchesToLoggedOut_AndTheNextLossIsShownAgain()
        {
            for (int i = 1; i <= 2; i++)
            {
                TicketExpired = false;
                yield return Connect();
                Assert.IsTrue(P4.IsConnected, P4.ConnectionSummary);

                TicketExpired = true;
                P4Queue.Enqueue("Refresh status", ctx => ctx.Run("opened -x"), holdReloads: false);
                yield return Until(() => P4.IsLoggedOut && P4Queue.Pending == 0);
                yield return Settle();

                Assert.AreEqual(k_Port, P4.Port);
                Assert.AreEqual("bob", P4.User);
                Assert.AreEqual(i, LoginMessages());
            }
            Assert.IsFalse(m_Messages.Any(m => m.Contains("didn't finish")), "a read-only job has nothing to redo");
        }

        [UnityTest]
        public IEnumerator FirstCheck_WithExpiredTicket_IsLoggedOut_NeverConnected()
        {
            TicketExpired = true;
            P4.Reconnect();
            yield return Until(() =>
            {
                Assert.IsFalse(P4.IsConnected);
                return !P4.IsChecking;
            });
            yield return Settle();

            Assert.IsTrue(P4.IsLoggedOut);
            Assert.AreEqual(1, LoginMessages());
            Assert.IsTrue(P4.LoadFromSession().LoggedOut, "must survive a script reload");
        }
    }
}
