using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for <see cref="P4Login"/>.</summary>
    internal class P4LoginTests
    {
        private const string k_Expired = "Your session has expired, please login again.\r\n";
        private const string k_MissingExe = "p4lite-test-missing-executable";

        private bool m_WasRequired;

        [SetUp]
        public void SetUp()
        {
            m_WasRequired = P4Login.Required;
            P4Login.MarkFound();
        }

        [TearDown]
        public void TearDown()
        {
            P4Login.MarkFound();
            if (m_WasRequired)
            {
                P4Login.MarkLost();
                P4Login.TakeMessage();
            }
        }

        private static P4Result Failed(string errors) => new P4Result { ExitCode = 1, Errors = errors };

        [TestCase("Your session has expired, please login again.")]
        [TestCase("Your session was logged out, please login again.")]
        [TestCase("Perforce password (P4PASSWD) invalid or unset.")]
        [TestCase("Perforce password (%'P4PASSWD'%) invalid or unset.")]
        [TestCase("User bob session has expired.")]
        [TestCase("'bob' is not currently logged in to 'p4:1666'")]
        [TestCase("Your password has expired, please change your password.")]
        [TestCase("Multi factor authentication required! Run 'p4 login2'.")]
        public void IsLoginError_RecognisesPerforcesMessages(string line)
        {
            Assert.IsTrue(P4Login.IsLoginError(Failed(line + "\r\n")));
            Assert.AreEqual(LoginCheck.LoggedOut, P4Login.ReadStatus(Failed(line)));
        }

        [TestCase("//depot/Assets/A.unity - can't edit exclusive file already opened")]
        [TestCase("//depot/Assets/Your session has expired.txt - no such file(s).")]
        [TestCase("'check' validation failed: Your session has expired, please login again.")]
        [TestCase("Connect to server failed; check $P4PORT.")]
        [TestCase("")]
        public void IsLoginError_IgnoresOtherErrors(string line)
        {
            Assert.IsFalse(P4Login.IsLoginError(Failed(line)));
        }

        [Test]
        public void IsLoginError_IgnoresSuccessAndOurOwnExitCodes()
        {
            Assert.IsFalse(P4Login.IsLoginError(new P4Result { ExitCode = 0, Errors = k_Expired }));
            Assert.IsFalse(P4Login.IsLoginError(new P4Result { ExitCode = P4Result.k_ExitTimedOut, Errors = k_Expired }));
        }

        [Test]
        public void ReadStatus_ValidTicket_OrNoPasswordNeeded_IsLoggedIn()
        {
            Assert.AreEqual(LoginCheck.LoggedIn,
                P4Login.ReadStatus(new P4Result { Output = "User bob ticket expires in 11 hours 59 minutes.\r\n" }));
            Assert.AreEqual(LoginCheck.LoggedIn,
                P4Login.ReadStatus(Failed("'login' not necessary, no password set for this user.\r\n")));
        }

        [Test]
        public void ReadStatus_AnythingElse_IsNeverLoggedIn()
        {
            Assert.AreEqual(LoginCheck.Unknown, P4Login.ReadStatus(Failed("Something new went wrong.")));
            Assert.AreEqual(LoginCheck.Unknown, P4Login.ReadStatus(new P4Result { ExitCode = P4Result.k_ExitTimedOut }));
            Assert.AreEqual(LoginCheck.Unknown, P4Login.ReadStatus(new P4Result { ExitCode = P4Result.k_ExitCouldNotStart }));
        }

        [Test]
        public void Message_IsTakenOnce_UntilTheLoginIsBack()
        {
            P4Login.MarkLost();
            Assert.IsTrue(P4Login.TakeMessage());
            Assert.IsFalse(P4Login.TakeMessage());

            P4Login.MarkLost(); // a second error for the same lost login
            Assert.IsFalse(P4Login.TakeMessage());

            P4Login.MarkFound();
            P4Login.MarkLost();
            Assert.IsTrue(P4Login.TakeMessage());
        }

        [Test]
        public void Run_WhileLoggedOut_StartsNoP4()
        {
            P4Login.MarkLost();
            var ctx = new P4Context { Exe = k_MissingExe }; // starting it would give k_ExitCouldNotStart

            var result = ctx.Run("edit", new[] { "file" });

            Assert.AreEqual(P4Result.k_ExitLoggedOut, result.ExitCode);
            Assert.IsTrue(result.LoginError);
            Assert.IsTrue(ctx.LoginFailed);
            Assert.IsFalse(result.TimedOut || result.Cancelled);
        }

        [Test]
        public void Run_WhileLoggedOut_StillRunsTheCheckItself()
        {
            P4Login.MarkLost();
            var ctx = new P4Context { Exe = k_MissingExe };

            Assert.AreEqual(P4Result.k_ExitCouldNotStart, ctx.Run("login -s", needsLogin: false).ExitCode);
            Assert.IsFalse(ctx.LoginFailed);
        }

        [Test]
        public void Report_LoginError_IsNotSuccess_AndLogsNothing()
        {
            Assert.IsFalse(P4.Report(P4Login.BlockedResult("edit"), "Check out")); // a logged error would fail the test
        }

        [Test]
        public void Summary_HasTheMessage_AndTheServerAndUserIfKnown()
        {
            StringAssert.Contains("bob @ ssl:p4:1666", P4Login.Summary("ssl:p4:1666", "bob"));
            StringAssert.Contains(P4Login.k_Message, P4Login.Summary("ssl:p4:1666", "bob"));
            StringAssert.Contains(P4Login.k_Message, P4Login.Summary(null, null));
        }

        [Test]
        public void NotDoneMessage_ListsTheFiles()
        {
            var text = P4Login.NotDoneMessage("Move", new[] { "Assets/A.mat", "Assets/B.mat" });

            StringAssert.Contains("Move didn't finish", text);
            StringAssert.Contains("Assets/A.mat\nAssets/B.mat", text);
        }

        [Test]
        public void UnconfirmedMessage_WhileLoggedOut_SaysSo_NotThatPerforceWasSlow()
        {
            var text = P4LockDialogs.UnconfirmedMessage("move", "Assets/Main.unity", "You're logged out of Perforce.");

            StringAssert.StartsWith("You're logged out of Perforce.", text);
            StringAssert.DoesNotContain("in time", text);
            StringAssert.Contains("won't record this move", text);
        }

        [Test]
        public void FocusRecheck_AtMostEveryTenSeconds_AndATooEarlyFocusIsFollowedUp()
        {
            // Same settings as P4Status.
            var throttle = new P4RefreshThrottle();
            throttle.OnRefreshed(100);
            Assert.IsFalse(throttle.OnFocusGained(104, P4Timeouts.k_LoginRetrySeconds));
            Assert.IsFalse(throttle.Tick(109.9, P4Timeouts.k_LoginRetrySeconds, int.MaxValue));
            Assert.IsTrue(throttle.Tick(110, P4Timeouts.k_LoginRetrySeconds, int.MaxValue));
            Assert.IsFalse(throttle.Tick(100000, P4Timeouts.k_LoginRetrySeconds, int.MaxValue));

            throttle.OnRefreshed(110);
            Assert.IsTrue(throttle.OnFocusGained(120, P4Timeouts.k_LoginRetrySeconds));
            Assert.AreEqual(10, P4Timeouts.k_LoginRetrySeconds);
        }
    }
}
