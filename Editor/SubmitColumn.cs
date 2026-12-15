namespace P4Lite.Editor
{
    /// <summary>Columns of the check-in window's lists.</summary>
    internal enum SubmitColumn
    {
        /// <summary>Tick box.</summary>
        Tick,

        /// <summary>Changelist number. Only shown for failed submits.</summary>
        Changelist,

        /// <summary>p4 action.</summary>
        Action,

        /// <summary>Icon and path.</summary>
        File,

        /// <summary>Locks, newer versions and local-only.</summary>
        Status,
    }
}
