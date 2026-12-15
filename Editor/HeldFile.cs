namespace P4Lite.Editor
{
    /// <summary>A file someone else has checked out or locked.</summary>
    internal class HeldFile
    {
        /// <summary>Asset path, or the path under the project's depot folder.</summary>
        internal string AssetPath;

        /// <summary>"user@workspace", comma-separated if there are several. Null if unknown.</summary>
        internal string Who;

        /// <summary>True for an exclusive lock (+l).</summary>
        internal bool Exclusive;
    }
}
