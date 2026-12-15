using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor.Tests
{
    /// <summary>
    /// Shows a <see cref="P4FileListView"/> that tests can send events to. The empty strip above the list is used to
    /// measure how far the window frame shifts them.
    /// </summary>
    internal class ListTestWindow : EditorWindow
    {
        /// <summary>Top of the list.</summary>
        internal const float k_Top = 100f;

        /// <summary>The list being tested.</summary>
        internal P4FileListView View;

        /// <summary>Where the last click in the strip arrived.</summary>
        internal Vector2? StripClick;

        private void OnGUI()
        {
            var evt = Event.current;
            if (evt.type == EventType.MouseDown && evt.mousePosition.y < k_Top)
            {
                StripClick = evt.mousePosition;
                evt.Use();
                return;
            }
            View?.OnGUI(new Rect(0f, k_Top, position.width, position.height - k_Top));
        }
    }
}
