namespace P4Lite.Editor
{
    /// <summary>A file open in another workspace.</summary>
    internal class OtherOpen
    {
        /// <summary>Depot path.</summary>
        internal string DepotFile;

        /// <summary>User who has it open.</summary>
        internal string User;

        /// <summary>Workspace it's open in.</summary>
        internal string Client;

        /// <summary>True for +l file types, which only one workspace can open.</summary>
        internal bool ExclusiveLock;
    }
}
