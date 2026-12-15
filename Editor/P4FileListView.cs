using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
#if UNITY_6000_2_OR_NEWER
// The non-generic TreeView is obsolete from 6000.2, and TreeView<int> doesn't exist in 2021.3.
using TreeView = UnityEditor.IMGUI.Controls.TreeView<int>;
using TreeViewItem = UnityEditor.IMGUI.Controls.TreeViewItem<int>;
using TreeViewState = UnityEditor.IMGUI.Controls.TreeViewState<int>;
#endif

namespace P4Lite.Editor
{
    /// <summary>
    /// File list in the check-in window, with tick boxes and sortable columns. Space ticks the selected rows.
    /// Double-click or Enter shows them in the Project window.
    /// </summary>
    internal sealed class P4FileListView : TreeView
    {
        private sealed class RowItem : TreeViewItem
        {
            internal readonly SubmitRow Row;
            internal readonly GUIContent PathTip;
            internal readonly GUIContent StatusTip;
            internal Texture Icon;
            internal bool IconLoaded;

            internal RowItem(SubmitRow row)
                : base(row.Id, 0, row.File.AssetPath)
            {
                Row = row;
                PathTip = new GUIContent(string.Empty, row.File.AssetPath);
                StatusTip = new GUIContent(string.Empty, row.Status);
            }
        }

        private const float k_MarkerSize = 8f;
        private const float k_IconSize = 16f;

        private readonly SubmitColumn[] m_Columns;
        private readonly string m_LayoutKey;
        private List<SubmitRow> m_Rows = new List<SubmitRow>();
        private Dictionary<int, SubmitRow> m_ById = new Dictionary<int, SubmitRow>();

        /// <summary>Raised when rows are right-clicked, with the rows to act on.</summary>
        internal event Action<List<SubmitRow>> RowsContextClicked;

        /// <summary>Raised when empty space is right-clicked.</summary>
        internal event Action EmptyContextClicked;

        /// <summary>Raised on double-click or Enter.</summary>
        internal event Action<List<SubmitRow>> RowsActivated;

        /// <summary>Raised when a tick box changes.</summary>
        internal event Action TicksChanged;

        /// <summary>
        /// Creates a list with tick boxes, or with a Changelist column if <paramref name="tickable"/> is false. The
        /// column layout is saved under <paramref name="layoutKey"/> unless it's null.
        /// </summary>
        internal static P4FileListView Create(bool tickable, string layoutKey)
        {
            var columns = tickable
                ? new[] { SubmitColumn.Tick, SubmitColumn.Action, SubmitColumn.File, SubmitColumn.Status }
                : new[] { SubmitColumn.Changelist, SubmitColumn.Action, SubmitColumn.File, SubmitColumn.Status };
            var header = new MultiColumnHeader(new MultiColumnHeaderState(columns.Select(HeaderColumn).ToArray()));
            return new P4FileListView(new TreeViewState(), header, columns, layoutKey);
        }

        private P4FileListView(TreeViewState state, MultiColumnHeader header, SubmitColumn[] columns, string layoutKey)
            : base(state, header)
        {
            m_Columns = columns;
            m_LayoutKey = layoutKey;
            showAlternatingRowBackgrounds = true;
            showBorder = true;
            RestoreLayout();
            header.sortingChanged += OnSortingChanged;
            Reload();
        }

        private static MultiColumnHeaderState.Column HeaderColumn(SubmitColumn column)
        {
            var c = new MultiColumnHeaderState.Column
            {
                canSort = true,
                allowToggleVisibility = false,
                autoResize = column == SubmitColumn.File,
                headerTextAlignment = TextAlignment.Left,
                sortingArrowAlignment = TextAlignment.Right,
            };
            switch (column)
            {
                case SubmitColumn.Tick:
                    c.headerContent = new GUIContent(string.Empty, "Included in the submit. Space ticks or unticks the selected rows.");
                    c.width = c.minWidth = c.maxWidth = 30f;
                    break;
                case SubmitColumn.Changelist:
                    c.headerContent = new GUIContent("Changelist");
                    c.width = 80f;
                    c.minWidth = 50f;
                    break;
                case SubmitColumn.Action:
                    c.headerContent = new GUIContent("Action");
                    c.width = 95f;
                    c.minWidth = 60f;
                    break;
                case SubmitColumn.File:
                    c.headerContent = new GUIContent("File");
                    c.width = 320f;
                    c.minWidth = 120f;
                    break;
                default:
                    c.headerContent = new GUIContent("Status");
                    c.width = 200f;
                    c.minWidth = 60f;
                    break;
            }
            return c;
        }

        /// <summary>Height that fits the header and up to <paramref name="maxRows"/> rows.</summary>
        internal float PreferredHeight(int maxRows)
        {
            return multiColumnHeader.height + Mathf.Clamp(m_Rows.Count, 1, maxRows) * rowHeight + 4f;
        }

        /// <summary>Height of one row.</summary>
        internal float RowHeight => rowHeight;

        /// <summary>The rows in display order.</summary>
        internal IReadOnlyList<SubmitRow> Rows => m_Rows;

        /// <summary>Replaces the rows, keeping the sort order and selection.</summary>
        internal void SetRows(List<SubmitRow> rows)
        {
            m_Rows = rows;
            m_ById = rows.ToDictionary(r => r.Id);
            ApplySort();
            Reload();
            var kept = GetSelection().Where(m_ById.ContainsKey).ToList();
            if (kept.Count != GetSelection().Count)
            {
                SetSelection(kept);
            }
        }

        /// <summary>The selected rows in display order.</summary>
        internal List<SubmitRow> SelectedRows()
        {
            var selected = new HashSet<int>(GetSelection());
            return m_Rows.Where(r => selected.Contains(r.Id)).ToList();
        }

        /// <summary>Sorts by a column.</summary>
        internal void SortBy(SubmitColumn column, bool ascending)
        {
            var index = Array.IndexOf(m_Columns, column);
            if (index >= 0)
            {
                multiColumnHeader.SetSorting(index, ascending);
            }
        }

        /// <summary>
        /// Handles a right-click on a row. Selects the row if it wasn't selected, and
        /// returns the rows the menu acts on.
        /// </summary>
        internal List<SubmitRow> PrepareContextMenu(int id)
        {
            var targets = SubmitList.MenuTargets(id, GetSelection(), out bool reselect);
            if (reselect)
            {
                SetSelection(targets);
            }
            return SelectedRows();
        }

        /// <summary>Ticks the selected rows, or unticks them if they're all ticked.</summary>
        internal void ToggleSelectedTicks()
        {
            if (SubmitList.ToggleTicks(SelectedRows()).HasValue)
            {
                TicksChanged?.Invoke();
                Repaint();
            }
        }

        /// <summary>Ticks or unticks rows.</summary>
        internal void SetTicks(IEnumerable<SubmitRow> rows, bool ticked)
        {
            foreach (var r in rows)
            {
                r.Ticked = ticked;
            }
            TicksChanged?.Invoke();
            Repaint();
        }

        /// <summary>Saves the column widths and sort order.</summary>
        internal void SaveLayout()
        {
            if (m_LayoutKey == null)
            {
                return;
            }
            var state = multiColumnHeader.state;
            var layout = new ListLayout
            {
                Widths = state.columns.Select(c => c.width).ToArray(),
                SortColumn = state.sortedColumnIndex,
                Ascending = state.sortedColumnIndex < 0 || multiColumnHeader.IsSortedAscending(state.sortedColumnIndex),
            };
            P4Settings.SetListLayout(m_LayoutKey, JsonUtility.ToJson(layout));
        }

        private void RestoreLayout()
        {
            if (m_LayoutKey == null)
            {
                return;
            }
            var json = P4Settings.GetListLayout(m_LayoutKey);
            if (string.IsNullOrEmpty(json))
            {
                return;
            }
            var layout = new ListLayout();
            try
            {
                JsonUtility.FromJsonOverwrite(json, layout);
            }
            catch (ArgumentException)
            {
                return; // unreadable, keep the defaults
            }
            var columns = multiColumnHeader.state.columns;
            if (layout.Widths != null && layout.Widths.Length == columns.Length)
            {
                for (int i = 0; i < columns.Length; i++)
                {
                    columns[i].width = Mathf.Max(columns[i].minWidth, layout.Widths[i]);
                }
            }
            if (layout.SortColumn >= 0 && layout.SortColumn < columns.Length)
            {
                columns[layout.SortColumn].sortedAscending = layout.Ascending;
                multiColumnHeader.state.sortedColumnIndex = layout.SortColumn;
            }
        }

        private void OnSortingChanged(MultiColumnHeader header)
        {
            ApplySort();
            Reload();
            SaveLayout();
        }

        private void ApplySort()
        {
            var index = multiColumnHeader.sortedColumnIndex;
            if (index < 0 || index >= m_Columns.Length)
            {
                SubmitList.Sort(m_Rows, SubmitColumn.File, ascending: true);
                return;
            }
            SubmitList.Sort(m_Rows, m_Columns[index], multiColumnHeader.IsSortedAscending(index));
        }

        /// <inheritdoc/>
        protected override TreeViewItem BuildRoot()
        {
            var root = new TreeViewItem(-1, -1, "Root");
            var items = new List<TreeViewItem>(m_Rows.Count);
            foreach (var row in m_Rows)
            {
                items.Add(new RowItem(row));
            }
            if (items.Count == 0)
            {
                root.children = items;
                return root;
            }
            SetupParentsAndChildrenFromDepths(root, items);
            return root;
        }

        /// <inheritdoc/>
        protected override bool CanMultiSelect(TreeViewItem item) => true;

        /// <inheritdoc/>
        protected override void RowGUI(RowGUIArgs args)
        {
            var item = (RowItem)args.item;
            var evt = Event.current;
            if (evt.type == EventType.Repaint && !args.selected && args.rowRect.Contains(evt.mousePosition))
            {
                EditorGUI.DrawRect(args.rowRect, HoverColor);
            }
            for (int i = 0; i < args.GetNumVisibleColumns(); i++)
            {
                CellGUI(args.GetCellRect(i), item, m_Columns[args.GetColumn(i)], args.selected, args.focused);
            }
        }

        // IMGUI has no public colour for Unity's hover highlight.
        private static Color HoverColor => EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.06f) : new Color(0f, 0f, 0f, 0.06f);

        private void CellGUI(Rect rect, RowItem item, SubmitColumn column, bool selected, bool focused)
        {
            CenterRectUsingSingleLineHeight(ref rect);
            var file = item.Row.File;
            switch (column)
            {
                case SubmitColumn.Tick:
                    var box = new Rect(rect.x + (rect.width - k_IconSize) * 0.5f, rect.y, k_IconSize, rect.height);
                    EditorGUI.BeginChangeCheck();
                    var ticked = EditorGUI.Toggle(box, item.Row.Ticked);
                    if (EditorGUI.EndChangeCheck())
                    {
                        item.Row.Ticked = ticked;
                        TicksChanged?.Invoke();
                    }
                    break;
                case SubmitColumn.Changelist:
                    DefaultGUI.Label(rect, file.Change, selected, focused);
                    break;
                case SubmitColumn.Action:
                    if (Event.current.type == EventType.Repaint)
                    {
                        var marker = new Rect(rect.x + 2f, rect.y + (rect.height - k_MarkerSize) * 0.5f, k_MarkerSize, k_MarkerSize);
                        P4Gui.DrawBadge(marker, P4Colors.For(P4Colors.KindForAction(file.Action)));
                    }
                    rect.xMin += k_MarkerSize + 6f;
                    GUI.Label(rect, file.Action, P4Gui.ActionStyle(file.Action));
                    break;
                case SubmitColumn.File:
                    if (!item.IconLoaded)
                    {
                        item.Icon = AssetDatabase.GetCachedIcon(file.AssetPath); // once per row
                        item.IconLoaded = true;
                    }
                    if (item.Icon != null)
                    {
                        GUI.DrawTexture(new Rect(rect.x, rect.y, k_IconSize, k_IconSize), item.Icon, ScaleMode.ScaleToFit);
                    }
                    rect.xMin += k_IconSize + 2f;
                    DefaultGUI.Label(rect, file.AssetPath, selected, focused);
                    GUI.Label(rect, item.PathTip, GUIStyle.none);
                    break;
                default:
                    DefaultGUI.Label(rect, item.Row.Status, selected, focused);
                    if (item.Row.Status.Length > 0)
                    {
                        GUI.Label(rect, item.StatusTip, GUIStyle.none);
                    }
                    break;
            }
        }

        /// <inheritdoc/>
        protected override void KeyEvent()
        {
            var evt = Event.current;
            if (evt.type != EventType.KeyDown || !HasFocus())
            {
                return;
            }
            if (evt.keyCode == KeyCode.Space && m_Columns[0] == SubmitColumn.Tick)
            {
                ToggleSelectedTicks();
                evt.Use();
            }
            else if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
            {
                var rows = SelectedRows();
                if (rows.Count > 0)
                {
                    RowsActivated?.Invoke(rows);
                }
                evt.Use();
            }
        }

        /// <inheritdoc/>
        protected override void DoubleClickedItem(int id)
        {
            if (m_ById.TryGetValue(id, out var row))
            {
                RowsActivated?.Invoke(new List<SubmitRow> { row });
            }
        }

        /// <inheritdoc/>
        protected override void ContextClickedItem(int id)
        {
            var rows = PrepareContextMenu(id);
            Event.current?.Use(); // so ContextClicked doesn't run too
            RowsContextClicked?.Invoke(rows);
        }

        /// <inheritdoc/>
        protected override void ContextClicked()
        {
            EmptyContextClicked?.Invoke();
        }
    }
}
