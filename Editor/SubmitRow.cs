namespace P4Lite.Editor
{
    /// <summary>A file in the check-in window.</summary>
    internal class SubmitRow
    {
        /// <summary>Row id. Stays the same for a file while the window is open.</summary>
        internal int Id;

        /// <summary>The opened file.</summary>
        internal OpenedFile File;

        /// <summary>Include it in the submit.</summary>
        internal bool Ticked;

        /// <summary>Text for the Status column.</summary>
        internal string Status = string.Empty;
    }
}
