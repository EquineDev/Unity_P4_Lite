using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace P4Lite.Editor.Tests
{
    /// <summary>
    /// Runs the save, move and check out decisions with Always Check the Server on, against a script that stands in
    /// for p4. The lock cache is left empty (stale) while the stand-in says the file is locked, slow or unreachable.
    /// Windows and batch mode only, because it changes the editor's connection state.
    /// </summary>
    internal class AlwaysCheckServerFlowTests
    {
        private const double k_TimeoutSeconds = 30;

        // Room above the 3 s limit for starting cmd.exe and the test's own work.
        private const int k_SlackMs = 500;

        private string m_Folder;
        private string m_AssetPath;
        private bool m_OldAlwaysCheck;
        private bool m_OldCheckoutOnSave;
        private readonly List<string> m_Messages = new List<string>();

        [SetUp]
        public void SetUp()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor || !Application.isBatchMode)
            {
                Assert.Ignore("Windows and batch mode only.");
            }
            var relative = FileUtil.GetUniqueTempPathInProject().Replace('\\', '/');
            m_Folder = Path.GetFullPath(relative);
            if (m_Folder.Contains(" "))
            {
                Assert.Ignore("cmd.exe can't start the stand-in script from a path with spaces.");
            }
            Directory.CreateDirectory(m_Folder);

            // A read-only file outside Assets, so Unity never imports it.
            m_AssetPath = relative + "/Strict.txt";
            var local = P4.ToLocal(m_AssetPath);
            File.WriteAllText(local, "x");
            File.SetAttributes(local, FileAttributes.ReadOnly);

            var depot = "//depot/Game/" + m_AssetPath;
            File.WriteAllText(Path.Combine(m_Folder, "p4.cmd"), string.Join("\r\n",
                "@echo off",
                ">>\"%~dp0commands.log\" echo(%*",
                "echo(%* | findstr /C:\" -ztag info\" >nul && goto info",
                "echo(%* | findstr /C:\" set -q\" >nul && goto set",
                "echo(%* | findstr /C:\" login -s\" >nul && goto login",
                "echo(%* | findstr /C:\" where \" >nul && goto where",
                "if exist \"%~dp0unreachable\" goto unreachable",
                "if exist \"%~dp0slow\" goto slow",
                "echo(%* | findstr /C:\" opened \" >nul && goto opened",
                "echo(%* | findstr /C:\" edit \" >nul && goto edit",
                "exit /b 0",
                ":info",
                "echo ... userName bob",
                "echo ... clientName bob_ws",
                "echo ... clientRoot null",
                "exit /b 0",
                ":set",
                "echo P4PORT=ssl:p4.example:1666",
                "echo P4USER=bob",
                "exit /b 0",
                ":login",
                "echo User bob ticket expires in 11 hours 59 minutes.",
                "exit /b 0",
                ":where",
                "echo ... depotFile //depot/Game/...",
                "exit /b 0",
                ":slow",
                "ping -n 8 127.0.0.1 >nul",
                "exit /b 0",
                ":unreachable",
                "echo Perforce client error:>&2",
                "echo     " + LiveCheck.k_ConnectFailed + "; check $P4PORT.>&2",
                "exit /b 1",
                ":opened",
                "if not exist \"%~dp0locked\" exit /b 0",
                "echo ... depotFile " + depot,
                "echo ... client amy_ws",
                "echo ... user amy",
                "echo ... type binary+l",
                "exit /b 0",
                ":edit",
                "if not exist \"%~dp0locked\" exit /b 0",
                "echo " + depot + " - can't edit " + P4Messages.k_ExclusiveAlreadyOpened + ".>&2",
                "exit /b 1",
                ""));

            m_Messages.Clear();
            m_OldAlwaysCheck = P4Settings.AlwaysCheckServer;
            m_OldCheckoutOnSave = P4Settings.CheckoutOnSave;
            P4Settings.AlwaysCheckServer = true;
            P4Settings.CheckoutOnSave = true;
            P4Locks.Apply(new Dictionary<string, string>()); // a cache that knows of no locks
            P4Login.MarkFound();
            P4Context.SnapshotForTests = () => new P4Context { Exe = Path.Combine(m_Folder, "p4.cmd"), LoginLost = P4.OnLoginLost };
            Application.logMessageReceived += OnLog;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            P4Context.SnapshotForTests = null;
            P4Settings.AlwaysCheckServer = m_OldAlwaysCheck;
            P4Settings.CheckoutOnSave = m_OldCheckoutOnSave;
            P4Locks.Apply(new Dictionary<string, string>());
            P4Login.MarkFound();
            P4.ClearSession();
            if (m_Folder != null && Directory.Exists(m_Folder))
            {
                foreach (var f in Directory.GetFiles(m_Folder))
                {
                    File.SetAttributes(f, FileAttributes.Normal);
                }
                Directory.Delete(m_Folder, true);
            }
        }

        private void OnLog(string text, string stack, LogType type) => m_Messages.Add(text);

        private void Mark(string name) => File.WriteAllText(Path.Combine(m_Folder, name), string.Empty);

        private bool IsReadOnly => (File.GetAttributes(P4.ToLocal(m_AssetPath)) & FileAttributes.ReadOnly) != 0;

        private string[] Commands()
        {
            var log = Path.Combine(m_Folder, "commands.log");
            if (!File.Exists(log))
            {
                return new string[0];
            }
            using (var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            {
                return reader.ReadToEnd().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            }
        }

        private static string[] PrepareSave(string path)
        {
            var method = typeof(P4AssetHooks).GetMethod("PrepareSave", BindingFlags.Static | BindingFlags.NonPublic);
            return (string[])method.Invoke(null, new object[] { new[] { path } });
        }

        private static bool ConfirmNotLocked(string verb, string path)
        {
            var method = typeof(P4AssetHooks).GetMethod("ConfirmNotLocked", BindingFlags.Static | BindingFlags.NonPublic);
            return (bool)method.Invoke(null, new object[] { verb, path });
        }

        private static IEnumerator Until(Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                Assert.Less(clock.Elapsed.TotalSeconds, k_TimeoutSeconds, "timed out waiting");
                yield return null;
            }
        }

        // Lets queued callbacks and delayCall run, which also resets the per-action budgets.
        private static IEnumerator Settle()
        {
            for (int i = 0; i < 2; i++)
            {
                bool ran = false;
                P4Queue.OnMain(() => EditorApplication.delayCall += () => ran = true);
                yield return Until(() => ran);
            }
        }

        // Every test starts here. Batch mode answers every dialog with Cancel and logs it as an assert, and the test
        // runner resets this flag when the test body starts, so SetUp is too early.
        private static IEnumerator Connect()
        {
            LogAssert.ignoreFailingMessages = true;
            P4.Reconnect();
            yield return Until(() => !P4.IsChecking);
            Assert.IsTrue(P4.IsConnected, P4.ConnectionSummary);
            yield return Settle();
        }

        private bool Said(string text) => m_Messages.Any(m => m.Contains(text));

        [UnityTest]
        public IEnumerator Save_LockedElsewhere_WithAStaleCache_IsRefusedByTheLiveCheck()
        {
            yield return Connect();
            Mark("locked");

            var saved = PrepareSave(m_AssetPath);

            CollectionAssert.DoesNotContain(saved, m_AssetPath);
            Assert.IsTrue(IsReadOnly, "nothing may be made writable");
            Assert.IsTrue(Commands().Any(c => c.Contains(" edit")), "the save must ask the server");
            yield return Settle();
        }

        [UnityTest]
        public IEnumerator Save_SlowServer_IsRefusedInTime_AndNothingIsSavedWithoutACheckout()
        {
            yield return Connect();
            Mark("slow");

            var clock = Stopwatch.StartNew();
            var saved = PrepareSave(m_AssetPath);
            clock.Stop();

            CollectionAssert.DoesNotContain(saved, m_AssetPath);
            Assert.IsTrue(IsReadOnly, "no 'save now, check out later'");
            Assert.Less(clock.ElapsedMilliseconds, P4Timeouts.k_MaxMainThreadWaitMs + k_SlackMs);
            Assert.IsTrue(Said(LiveCheck.k_NoAnswer), "the Console says why");
            yield return Settle();
            Assert.IsFalse(Commands().Count(c => c.Contains(" edit")) > 1, "no background check out afterwards");
        }

        [UnityTest]
        public IEnumerator Save_UnreachableServer_IsRefused()
        {
            yield return Connect();
            Mark("unreachable");

            var saved = PrepareSave(m_AssetPath);

            CollectionAssert.DoesNotContain(saved, m_AssetPath);
            Assert.IsTrue(IsReadOnly);
            Assert.IsTrue(Said(LiveCheck.k_NoAnswer));
            yield return Settle();
        }

        [UnityTest]
        public IEnumerator Move_LockedElsewhere_WithAStaleCache_IsRefusedByTheLiveCheck()
        {
            yield return Connect();
            Mark("locked");

            Assert.IsFalse(ConfirmNotLocked("move", m_AssetPath));
            Assert.IsTrue(Commands().Any(c => c.Contains(" opened -x")));
            yield return Settle();
        }

        [UnityTest]
        public IEnumerator Move_SlowServer_IsRefusedWithinTheBudget()
        {
            yield return Connect();
            Mark("slow");

            var clock = Stopwatch.StartNew();
            bool allowed = ConfirmNotLocked("move", m_AssetPath);
            clock.Stop();

            Assert.IsFalse(allowed, "no answer must cancel the move, not ask to go ahead");
            Assert.Less(clock.ElapsedMilliseconds, P4Timeouts.k_MaxMainThreadWaitMs + k_SlackMs);
            Assert.IsTrue(Said(LiveCheck.k_NotMoved));

            // The rest of the operation is refused without asking the server again.
            int asked = Commands().Length;
            Assert.IsFalse(ConfirmNotLocked("move", m_AssetPath));
            Assert.AreEqual(asked, Commands().Length);
            yield return Settle();
        }

        [UnityTest]
        public IEnumerator Delete_UnreachableServer_IsRefused()
        {
            yield return Connect();
            Mark("unreachable");

            Assert.IsFalse(ConfirmNotLocked("delete", m_AssetPath));
            Assert.IsTrue(Said(LiveCheck.k_NotDeleted));
            yield return Settle();
        }

        [UnityTest]
        public IEnumerator Move_WithTheOptionOff_SlowServer_StillUsesTheCache()
        {
            P4Settings.AlwaysCheckServer = false;
            yield return Connect();
            P4Locks.Apply(new Dictionary<string, string> { { "//depot/Game/" + m_AssetPath, "amy@amy_ws" } });
            Mark("slow");

            Assert.IsFalse(ConfirmNotLocked("move", m_AssetPath), "the cached lock still refuses it");
            Assert.IsFalse(Said(LiveCheck.k_NoAnswer));
            yield return Settle();
        }

        [UnityTest]
        public IEnumerator CheckOut_LockedElsewhere_WithAStaleCache_IsNotCheckedOut()
        {
            yield return Connect();
            Mark("locked");

            P4Ops.CheckOut(new[] { m_AssetPath });
            yield return Until(() => P4Queue.Pending == 0);
            yield return Settle();

            Assert.IsTrue(Commands().Any(c => c.Contains(" opened -a")));
            Assert.IsFalse(Commands().Any(c => c.Contains(" edit")));
        }

        [UnityTest]
        public IEnumerator CheckOut_UnreachableServer_IsRefused()
        {
            yield return Connect();
            Mark("unreachable");

            P4Ops.CheckOut(new[] { m_AssetPath });
            yield return Until(() => P4Queue.Pending == 0);
            yield return Settle();

            Assert.IsFalse(Commands().Any(c => c.Contains(" edit")));
            Assert.IsTrue(Said(LiveCheck.k_NotCheckedOut));
        }
    }
}
