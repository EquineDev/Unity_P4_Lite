using System;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>Saved column widths and sort order of a check-in window list.</summary>
    [Serializable]
    internal class ListLayout
    {
        /// <summary>Widths in column order.</summary>
        [SerializeField]
        internal float[] Widths = new float[0];

        /// <summary>Index of the sorted column, or -1.</summary>
        [SerializeField]
        internal int SortColumn = -1;

        /// <summary>Sort direction.</summary>
        [SerializeField]
        internal bool Ascending = true;
    }
}
