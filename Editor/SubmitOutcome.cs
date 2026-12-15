namespace P4Lite.Editor
{
    /// <summary>Result of a submit.</summary>
    internal sealed class SubmitOutcome
    {
        /// <summary>Changelist number.</summary>
        internal string Change;

        /// <summary>True if it was submitted.</summary>
        internal bool Submitted;

        /// <summary>Message to log on success.</summary>
        internal string SuccessMessage;

        /// <summary>What went wrong, or null.</summary>
        internal SubmitFailure Failure;
    }
}
