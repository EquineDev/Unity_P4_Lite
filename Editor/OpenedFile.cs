namespace P4Lite.Editor
{
    /// <summary>A file open in this workspace.</summary>
    internal class OpenedFile
    {
        /// <summary>Project-relative path, e.g. "Assets/Scenes/Main.unity".</summary>
        internal string AssetPath;

        /// <summary>Depot path, e.g. "//depot/Game/Assets/Scenes/Main.unity".</summary>
        internal string DepotFile;

        /// <summary>p4 action, e.g. "edit", "add" or "move/add".</summary>
        internal string Action;

        /// <summary>Changelist number, or "default".</summary>
        internal string Change;

        /// <summary>Depot path of the other half of a move, or null.</summary>
        internal string MovedFile;

        /// <summary>Revision in this workspace, or null for a new file.</summary>
        internal string HaveRev;

        /// <summary>Latest revision on the server, or null for a new file.</summary>
        internal string HeadRev;
    }
}
