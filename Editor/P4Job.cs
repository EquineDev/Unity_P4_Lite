using System.Collections.Generic;

namespace P4Lite.Editor
{
    /// <summary>A queued or running job in <see cref="P4Queue"/>.</summary>
    internal sealed class P4Job
    {
        /// <summary>What the job does, e.g. "Check out".</summary>
        internal string Title;

        /// <summary>Asset or depot paths it acts on. May be empty.</summary>
        internal IReadOnlyList<string> Files;

        /// <summary>
        /// True if it changes something in Perforce. These jobs hold up script reloads and quitting.
        /// </summary>
        internal bool ChangesState;

        /// <summary>Settings the job runs with.</summary>
        internal P4Context Context;

        /// <summary>True once it's running.</summary>
        internal volatile bool Started;
    }
}
