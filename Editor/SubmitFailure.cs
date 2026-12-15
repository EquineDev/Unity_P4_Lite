using System.Collections.Generic;

namespace P4Lite.Editor
{
    /// <summary>A failed submit. The changelist stays pending.</summary>
    internal sealed class SubmitFailure
    {
        /// <summary>Changelist number.</summary>
        internal string Change;

        /// <summary>Depot paths of the files.</summary>
        internal List<string> DepotFiles = new List<string>();

        /// <summary>Reason shown to the user.</summary>
        internal string Message;

        /// <summary>Perforce's own output.</summary>
        internal string Details;
    }
}
