namespace P4Lite.Editor
{
    /// <summary>Result of a p4 command.</summary>
    internal class P4Result
    {
        /// <summary>p4 couldn't be started.</summary>
        internal const int k_ExitCouldNotStart = -1;

        /// <summary>p4 ran past its time limit and was killed.</summary>
        internal const int k_ExitTimedOut = -2;

        /// <summary>
        /// p4 was stopped by a script reload or by the user quitting. The output is incomplete, so don't use it.
        /// </summary>
        internal const int k_ExitCancelled = -3;

        /// <summary>p4 wasn't started because the user is logged out.</summary>
        internal const int k_ExitLoggedOut = -4;

        /// <summary>p4's exit code, or one of the <c>k_Exit</c> constants.</summary>
        internal int ExitCode;

        /// <summary>Output from stdout.</summary>
        internal string Output = "";

        /// <summary>Output from stderr, or our own message if p4 didn't finish.</summary>
        internal string Errors = "";

        /// <summary>
        /// The command failed or wasn't run because the user isn't logged in. <see
        /// cref="P4Context.Run"/> has already reported it.
        /// </summary>
        internal bool LoginError;

        /// <summary>True if p4 ran past its time limit.</summary>
        internal bool TimedOut => ExitCode == k_ExitTimedOut;

        /// <summary>True if p4 was stopped by a script reload or a quit.</summary>
        internal bool Cancelled => ExitCode == k_ExitCancelled;
    }
}
