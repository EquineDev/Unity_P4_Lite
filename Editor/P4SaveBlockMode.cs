namespace P4Lite.Editor
{
    /// <summary>
    /// Which checkouts by other users stop a save. Locked files are always refused. Stored in
    /// EditorPrefs, so don't change the values.
    /// </summary>
    internal enum P4SaveBlockMode
    {
        /// <summary>Only exclusive locks (+l).</summary>
        ExclusiveOnly = 0,

        /// <summary>Any checkout in another workspace.</summary>
        AnyCheckout = 1,

        // 2 was "Never (warn only)". It's been removed, and a stored 2 reads as ExclusiveOnly.
    }
}
