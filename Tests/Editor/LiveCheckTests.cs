using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for the Always Check the Server wording and for what counts as an answer from the server.</summary>
    internal class LiveCheckTests
    {
        [Test]
        public void Answered_SuccessAndHarmlessErrors_CountAsAnAnswer()
        {
            Assert.IsTrue(LiveCheck.Answered(new P4Result { ExitCode = 0 }));
            Assert.IsTrue(LiveCheck.Answered(new P4Result { ExitCode = 1, Errors = "//depot/a.txt - no such file(s)." }),
                "a file that isn't in the depot is still an answer");
        }

        [Test]
        public void Answered_TimeoutFailedStartLoginAndConnectionErrors_AreNoAnswer()
        {
            Assert.IsFalse(LiveCheck.Answered(null));
            Assert.IsFalse(LiveCheck.Answered(new P4Result { ExitCode = P4Result.k_ExitTimedOut }));
            Assert.IsFalse(LiveCheck.Answered(new P4Result { ExitCode = P4Result.k_ExitCouldNotStart }));
            Assert.IsFalse(LiveCheck.Answered(new P4Result { ExitCode = P4Result.k_ExitCancelled }));
            Assert.IsFalse(LiveCheck.Answered(new P4Result { ExitCode = P4Result.k_ExitLoggedOut }));
            Assert.IsFalse(LiveCheck.Answered(new P4Result { ExitCode = 1, LoginError = true }));
            Assert.IsFalse(LiveCheck.Answered(new P4Result
            {
                ExitCode = 1,
                Errors = "Perforce client error:\n\tConnect to server failed; check $P4PORT.",
            }));
        }

        [Test]
        public void ConnectionFailed_TellsNoAnswerFromARefusal()
        {
            Assert.IsTrue(LiveCheck.ConnectionFailed(new P4Result { ExitCode = P4Result.k_ExitTimedOut }));
            Assert.IsTrue(LiveCheck.ConnectionFailed(new P4Result { ExitCode = 1, Errors = "Connect to server failed; check $P4PORT." }));
            Assert.IsFalse(LiveCheck.ConnectionFailed(new P4Result { ExitCode = 1, Errors = "//depot/a.txt - file(s) not in client view." }));
        }

        [Test]
        public void Message_ForASave_IsTheAgreedWording_ThenTheFiles()
        {
            var text = LiveCheck.Message(LiveCheck.k_NotSaved, new[] { "Assets/A.unity" });

            StringAssert.StartsWith("Couldn't confirm with the Perforce server in time. Not saved, your changes are " +
                                    "still in the editor. Try again.", text);
            StringAssert.EndsWith("Assets/A.unity", text);
        }

        [Test]
        public void Message_ForCheckOutMoveAndDelete_SaysWhatDidntHappen()
        {
            StringAssert.Contains("Not checked out. Try again.", LiveCheck.Message(LiveCheck.k_NotCheckedOut, null));
            StringAssert.Contains("Not moved.", LiveCheck.Message(LiveCheck.MoveDeleteOutcome("move"), null));
            StringAssert.Contains("Not deleted.", LiveCheck.Message(LiveCheck.MoveDeleteOutcome("delete"), null));
            StringAssert.EndsWith("Log in with P4V.", LiveCheck.Message(LiveCheck.k_NotSaved, null, "Log in with P4V."));
        }

        [Test]
        public void DisplayNote_SaysHowOldBadgesCanBe()
        {
            Assert.AreEqual("Display may be up to 120 s old; actions always check the server.", LiveCheck.DisplayNote(120));
        }

        [Test]
        public void Preferences_HelpText_IsTheAgreedWording()
        {
            Assert.AreEqual("Always check the server (don't use cached answers)", LiveCheck.k_Label);
            Assert.AreEqual("Safer on a slow server you can't trust, but actions may be refused when the server is " +
                            "slow to answer.", LiveCheck.k_Help);
        }
    }
}
