namespace P4Lite.Editor
{
    /// <summary>Result of the check on a Timeline's first edit.</summary>
    internal enum FirstEditResult
    {
        /// <summary>The file was checked out.</summary>
        CheckedOut,

        /// <summary>A save has already checked it out.</summary>
        AlreadyWritable,

        /// <summary>Someone else has it locked.</summary>
        Locked,

        /// <summary>It's out of date or open elsewhere, so ask.</summary>
        Ask,
    }
}
