namespace P4Lite.Editor
{
    /// <summary>A file with a newer revision on the server.</summary>
    internal class StaleFile
    {
        /// <summary>Depot path.</summary>
        internal string DepotFile;

        /// <summary>Revision in this workspace, or null if unknown.</summary>
        internal string HaveRev;

        /// <summary>Latest revision on the server.</summary>
        internal string HeadRev;

        /// <summary>True if the latest revision is a delete.</summary>
        internal bool DeletedOnServer;

        /// <summary>True if this workspace doesn't have the file.</summary>
        internal bool NotSynced;
    }
}
