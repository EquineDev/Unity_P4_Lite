using System.Collections.Generic;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// Files that P4 Lite never checks out or adds. Submit it like any other asset to share it with the team. Only the
    /// first list in the project is used.
    /// </summary>
    [CreateAssetMenu(menuName = "P4 Lite/Local-Only Files List", fileName = "P4LiteLocalOnlyList")]
    internal sealed class P4LiteLocalOnlyList : ScriptableObject
    {
        [SerializeField]
        private List<LocalOnlyEntry> m_Entries = new List<LocalOnlyEntry>();

        /// <summary>The entries, in Inspector order.</summary>
        internal IReadOnlyList<LocalOnlyEntry> Entries => m_Entries;

        private void OnValidate() => P4LocalOnly.MarkDirty();
    }
}
