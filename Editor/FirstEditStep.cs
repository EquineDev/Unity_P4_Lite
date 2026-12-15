namespace P4Lite.Editor
{
    /// <summary>What to do when a Timeline changes.</summary>
    internal enum FirstEditStep
    {
        /// <summary>Nothing to do.</summary>
        Ignore,

        /// <summary>Not connected. Try again on the next change.</summary>
        Later,

        /// <summary>Start the checkout.</summary>
        CheckOut,
    }
}
