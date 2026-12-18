using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>Draws the Project window badges and the Inspector header. Only uses cached state.</summary>
    [InitializeOnLoad]
    internal static class P4Gui
    {
        /// <summary>Badge size in grid view, in pixels.</summary>
        internal const float k_GridBadgeSize = 10;

        /// <summary>Badge size in list view, in pixels.</summary>
        internal const float k_ListBadgeSize = 7;

        /// <summary>Maximum number of tooltips cached per badge state.</summary>
        internal const int k_MaxCachedTooltips = 256;

        // Taller rows are grid items.
        private const float k_ListRowMaxHeight = 20;

        // Cached so repaints don't allocate. Indexed by P4BadgeKind.
        private static readonly Dictionary<string, GUIContent>[] s_Tooltips =
            new Dictionary<string, GUIContent>[System.Enum.GetValues(typeof(P4BadgeKind)).Length];

        // Created on first use, because EditorStyles isn't ready in the static constructor. Indexed by P4BadgeKind.
        private static readonly GUIStyle[] s_ActionStyles = new GUIStyle[s_Tooltips.Length];

        // Without Always Check the Server, a note that badges can be stale and actions may use them. Rebuilt when the
        // setting changes.
        private static string s_DisplayNote;
        private static bool s_DisplayNoteKnown;

        // Read-only flag of the asset in the Inspector, so we don't read the disk on every repaint.
        private static string s_ReadOnlyPath;
        private static bool s_ReadOnly;

        static P4Gui()
        {
            EditorApplication.projectWindowItemOnGUI += OnProjectItem;
            UnityEditor.Editor.finishedDefaultHeaderGUI += OnInspectorHeader;
            EditorApplication.projectChanged += ForgetReadOnly;
            P4Status.Changed += ForgetReadOnly;
            P4Settings.DisplayNoteChanged += ForgetTooltips;
        }

        // The note in every tooltip changed.
        private static void ForgetTooltips()
        {
            s_DisplayNoteKnown = false;
            for (int i = 0; i < s_Tooltips.Length; i++)
            {
                s_Tooltips[i]?.Clear();
            }
        }

        /// <summary>
        /// Gets the cached tooltip for a badge. Without <see cref="P4Settings.AlwaysCheckServer"/> it adds that the
        /// badge may be stale and that slow-server fallbacks use it.
        /// </summary>
        internal static GUIContent TooltipContent(P4BadgeKind kind, string detail)
        {
            if (!s_DisplayNoteKnown)
            {
                s_DisplayNote = !P4Settings.AlwaysCheckServer ? LiveCheck.TooltipNote(P4Settings.PeriodicRefreshSeconds) : null;
                s_DisplayNoteKnown = true;
            }
            var cache = s_Tooltips[(int)kind];
            if (cache == null)
            {
                cache = s_Tooltips[(int)kind] = new Dictionary<string, GUIContent>();
            }
            var key = detail ?? string.Empty;
            if (!cache.TryGetValue(key, out var content))
            {
                if (cache.Count >= k_MaxCachedTooltips)
                {
                    cache.Clear();
                }
                var tooltip = P4Colors.Tooltip(kind, detail);
                content = new GUIContent(string.Empty, s_DisplayNote == null ? tooltip : tooltip + "\n" + s_DisplayNote);
                cache.Add(key, content);
            }
            return content;
        }

        /// <summary>Label style for a p4 action, in its badge colour. Cached.</summary>
        internal static GUIStyle ActionStyle(string action)
        {
            var kind = P4Colors.KindForAction(action);
            var style = s_ActionStyles[(int)kind];
            if (style == null)
            {
                style = s_ActionStyles[(int)kind] = new GUIStyle(EditorStyles.miniBoldLabel);
                style.normal.textColor = P4Colors.For(kind);
            }
            return style;
        }

        private static void ForgetReadOnly() => s_ReadOnlyPath = null;

        private static bool IsReadOnlyCached(string assetPath)
        {
            if (assetPath != s_ReadOnlyPath)
            {
                s_ReadOnly = P4Ops.IsReadOnly(assetPath);
                s_ReadOnlyPath = assetPath;
            }
            return s_ReadOnly;
        }

        private static void OnProjectItem(string guid, Rect rect)
        {
            if (Event.current.type != EventType.Repaint || !P4Settings.ShowOverlays || !P4Settings.Active)
            {
                return;
            }
            var path = AssetDatabase.GUIDToAssetPath(guid);
            P4BadgeKind kind;
            string detail;
            if (!P4Status.TryGetAction(path, out var action))
            {
                if (P4Locks.LockedBy(path, out var who))
                {
                    kind = P4BadgeKind.LockedByOther;
                    detail = who;
                }
                else if (P4LocalOnly.IsLocalOnly(path))
                {
                    kind = P4BadgeKind.LocalOnly;
                    detail = null;
                }
                else
                {
                    return;
                }
            }
            else
            {
                kind = P4Colors.KindForAction(action);
                detail = action;
            }

            bool grid = rect.height > k_ListRowMaxHeight;
            float size = grid ? k_GridBadgeSize : k_ListBadgeSize;
            var badge = new Rect(rect.x, grid ? rect.y : rect.yMax - size, size, size);
            DrawBadge(badge, P4Colors.For(kind));
            // An invisible label provides the tooltip.
            GUI.Label(badge, TooltipContent(kind, detail), GUIStyle.none);
        }

        /// <summary>Draws a badge. Lower <paramref name="alpha"/> to dim it.</summary>
        internal static void DrawBadge(Rect rect, Color color, float alpha = 1f)
        {
            var border = P4Colors.BadgeBorder;
            border.a *= alpha;
            color.a *= alpha;
            EditorGUI.DrawRect(rect, border);
            EditorGUI.DrawRect(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2), color);
        }

        private static void OnInspectorHeader(UnityEditor.Editor editor)
        {
            if (editor.targets.Length != 1 || !P4Settings.Active)
            {
                return;
            }
            var path = AssetDatabase.GetAssetPath(editor.target);
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/"))
            {
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (P4Status.TryGetAction(path, out var action))
                {
                    EditorGUILayout.LabelField($"P4: opened for {action}", EditorStyles.miniLabel);
                }
                else if (P4Locks.LockedBy(path, out var who))
                {
                    EditorGUILayout.LabelField($"P4: locked by {who}", EditorStyles.miniLabel);
                }
                else if (P4LocalOnly.IsLocalOnly(path))
                {
                    EditorGUILayout.LabelField("P4: local-only (saved without checking out)", EditorStyles.miniLabel);
                    if (GUILayout.Button("Check Out", EditorStyles.miniButton, GUILayout.Width(80)))
                    {
                        EditorApplication.delayCall += () => P4LocalOnly.CheckOut(new List<string> { path });
                    }
                }
                else if (IsReadOnlyCached(path))
                {
                    EditorGUILayout.LabelField("P4: not checked out", EditorStyles.miniLabel);
                    if (GUILayout.Button("Check Out", EditorStyles.miniButton, GUILayout.Width(80)))
                    {
                        EditorApplication.delayCall += () => P4Ops.CheckOut(new[] { path });
                    }
                }
            }
        }
    }
}
