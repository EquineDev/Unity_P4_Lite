using System;
using System.Linq;
using UnityEditor;

namespace P4Lite.Editor
{
    /// <summary>
    /// Calls <see cref="P4LocalOnly.MarkDirty"/> when a .asset is imported or anything is moved or deleted, and when
    /// Unity regains focus (P4V may have synced a new list choice in ProjectSettings, which Unity doesn't import).
    /// </summary>
    internal sealed class P4LocalOnlyWatcher : AssetPostprocessor
    {
        [InitializeOnLoadMethod]
        private static void Init()
        {
            EditorApplication.focusChanged += focused =>
            {
                if (focused)
                {
                    P4LocalOnly.MarkDirty();
                }
            };
        }

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (deleted.Length > 0 || moved.Length > 0 ||
                imported.Any(p => p.EndsWith(".asset", StringComparison.OrdinalIgnoreCase)))
            {
                P4LocalOnly.MarkDirty();
                EditorApplication.RepaintProjectWindow();
            }
        }
    }
}
