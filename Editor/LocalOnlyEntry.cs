using System;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// An entry in a <see cref="P4LiteLocalOnlyList"/>: a file or folder, a path pattern, or both. Assets are stored
    /// by GUID, so they can be moved and renamed.
    /// </summary>
    [Serializable]
    internal sealed class LocalOnlyEntry
    {
        [SerializeField, Tooltip("A file or folder. Stored by GUID, so it still matches after a move or rename.")]
        private UnityEngine.Object m_Asset;

        [SerializeField, Tooltip("A path pattern relative to the project, with * (within a folder), ? (one character) and " +
                                 "** (any depth), e.g. \"ProjectSettings/*.asset\" or \"Assets/Generated/**\".")]
        private string m_Pattern;

        [SerializeField, Tooltip("Why it's here (optional).")]
        private string m_Note;

        /// <summary>The file or folder, or null.</summary>
        internal UnityEngine.Object Asset => m_Asset;

        /// <summary>The path pattern. May be empty.</summary>
        internal string Pattern => m_Pattern;

        /// <summary>Optional note about why it's listed.</summary>
        internal string Note => m_Note;
    }
}
