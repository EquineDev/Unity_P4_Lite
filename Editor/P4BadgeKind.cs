namespace P4Lite.Editor
{
    /// <summary>Badge states, in legend order.</summary>
    internal enum P4BadgeKind
    {
        /// <summary>Checked out by you.</summary>
        Edit,

        /// <summary>Marked for add.</summary>
        Add,

        /// <summary>Moved or renamed.</summary>
        Move,

        /// <summary>Marked for delete.</summary>
        Delete,

        /// <summary>Locked by someone else.</summary>
        LockedByOther,

        /// <summary>Any other action, e.g. integrate or branch.</summary>
        Other,

        /// <summary>In the local-only list.</summary>
        LocalOnly,
    }
}
