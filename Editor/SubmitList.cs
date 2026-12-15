using System;
using System.Collections.Generic;
using System.Linq;

namespace P4Lite.Editor
{
    /// <summary>Sorting, ticking and text for the check-in window's lists.</summary>
    internal static class SubmitList
    {
        /// <summary>Text for the Status column.</summary>
        internal static string Status(bool localOnly, string lockedBy, string openedBy, string haveRev, string headRev)
        {
            var parts = new List<string>(3);
            if (lockedBy != null)
            {
                parts.Add($"locked by {lockedBy}");
            }
            else if (openedBy != null)
            {
                parts.Add($"also checked out by {openedBy}");
            }
            if (IsBehind(haveRev, headRev))
            {
                parts.Add($"newer version on server (#{headRev}, you have #{haveRev})");
            }
            if (localOnly)
            {
                parts.Add("local-only");
            }
            return string.Join("; ", parts);
        }

        private static bool IsBehind(string haveRev, string headRev)
        {
            return int.TryParse(haveRev, out var have) && int.TryParse(headRev, out var head) && head > have;
        }

        /// <summary>Sorts by a column, then by path.</summary>
        internal static void Sort(List<SubmitRow> rows, SubmitColumn column, bool ascending)
        {
            Comparison<SubmitRow> byColumn = Comparer(column);
            int sign = ascending ? 1 : -1;
            // List.Sort isn't stable, so break ties by path.
            rows.Sort((a, b) =>
            {
                int c = byColumn(a, b) * sign;
                return c != 0 ? c : string.Compare(a.File.AssetPath, b.File.AssetPath, StringComparison.OrdinalIgnoreCase);
            });
        }

        private static Comparison<SubmitRow> Comparer(SubmitColumn column)
        {
            switch (column)
            {
                case SubmitColumn.Tick:
                    return (a, b) => b.Ticked.CompareTo(a.Ticked);
                case SubmitColumn.Changelist:
                    return (a, b) => ChangeNumber(a).CompareTo(ChangeNumber(b));
                case SubmitColumn.Action:
                    return (a, b) => string.Compare(a.File.Action, b.File.Action, StringComparison.OrdinalIgnoreCase);
                case SubmitColumn.Status:
                    return (a, b) =>
                    {
                        bool aEmpty = string.IsNullOrEmpty(a.Status), bEmpty = string.IsNullOrEmpty(b.Status);
                        return aEmpty != bEmpty ? (aEmpty ? -1 : 1) : string.Compare(a.Status, b.Status, StringComparison.OrdinalIgnoreCase);
                    };
                default:
                    return (a, b) => string.Compare(a.File.AssetPath, b.File.AssetPath, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static long ChangeNumber(SubmitRow row)
        {
            return long.TryParse(row.File.Change, out var n) ? n : long.MaxValue;
        }

        /// <summary>
        /// Rows a right-click acts on: the selection if <paramref name="clicked"/> is part
        /// of it, otherwise just that row.
        /// </summary>
        internal static List<int> MenuTargets(int clicked, IList<int> selection, out bool reselect)
        {
            reselect = selection == null || !selection.Contains(clicked);
            return reselect ? new List<int> { clicked } : selection.ToList();
        }

        /// <summary>
        /// Ticks all the rows, or unticks them if they're all ticked. Returns the new
        /// state, or null if there are no rows.
        /// </summary>
        internal static bool? ToggleTicks(IReadOnlyCollection<SubmitRow> selected)
        {
            if (selected.Count == 0)
            {
                return null;
            }
            bool tick = selected.Any(r => !r.Ticked);
            foreach (var r in selected)
            {
                r.Ticked = tick;
            }
            return tick;
        }

        /// <summary>"Copy Path" or "Copy Paths".</summary>
        internal static string CopyPathsLabel(int count)
        {
            return count == 1 ? "Copy Path" : "Copy Paths";
        }

        /// <summary>The paths, one per line.</summary>
        internal static string PathsText(IEnumerable<SubmitRow> rows)
        {
            return string.Join("\n", rows.Select(r => r.File.AssetPath));
        }
    }
}
