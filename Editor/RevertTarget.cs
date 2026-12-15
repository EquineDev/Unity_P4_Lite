namespace P4Lite.Editor
{
    /// <summary>An asset to revert, along with its .meta.</summary>
    internal sealed class RevertTarget
    {
        /// <summary>Asset path, never the .meta.</summary>
        internal string AssetPath;

        /// <summary>p4 action, e.g. "edit" or "move/add".</summary>
        internal string Action;

        /// <summary>Asset path of the other half of a move, or null.</summary>
        internal string OtherPath;
    }
}
