using System;
using System.Collections.Generic;
using System.Linq;

namespace P4Lite.Editor
{
    /// <summary>Works out which assets to revert from the check-in window, and the confirmation text.</summary>
    internal static class P4Revert
    {
        /// <summary>Added when an open scene has unsaved changes.</summary>
        internal const string k_SceneNote = "Unsaved changes in the open scene will also be lost.";

        private const string k_MetaSuffix = ".meta";

        /// <summary>
        /// Gets the assets to revert for these rows. A .meta row counts as its asset, and a move includes its other
        /// half, found in <paramref name="opened"/>.
        /// </summary>
        internal static List<RevertTarget> Targets(IEnumerable<OpenedFile> rows, IEnumerable<OpenedFile> opened)
        {
            var byDepot = new Dictionary<string, OpenedFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in opened)
            {
                if (f.DepotFile != null)
                {
                    byDepot[f.DepotFile] = f;
                }
            }

            var targets = new List<RevertTarget>();
            var byAsset = new Dictionary<string, RevertTarget>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                var asset = AssetOf(row.AssetPath);
                bool isMeta = asset != row.AssetPath;
                string other = null;
                if (row.MovedFile != null && byDepot.TryGetValue(row.MovedFile, out var partner))
                {
                    other = AssetOf(partner.AssetPath);
                }

                if (byAsset.TryGetValue(asset, out var existing))
                {
                    if (!isMeta)
                    {
                        existing.Action = row.Action;
                        existing.OtherPath = other ?? existing.OtherPath;
                    }
                    continue;
                }
                var target = new RevertTarget { AssetPath = asset, Action = row.Action, OtherPath = other };
                byAsset[asset] = target;
                targets.Add(target);
            }
            return targets;
        }

        /// <summary>All the paths to revert, including the other half of each move.</summary>
        internal static List<string> PathsToRevert(IEnumerable<RevertTarget> targets) =>
            targets.SelectMany(t => t.OtherPath == null ? new[] { t.AssetPath } : new[] { t.AssetPath, t.OtherPath })
                .Distinct()
                .ToList();

        /// <summary>Confirmation text. A move is listed once, even if both halves are selected.</summary>
        internal static string ConfirmMessage(IList<RevertTarget> targets, int dirtyScenes)
        {
            var listed = new HashSet<string>(targets.Select(t => t.AssetPath));
            var lines = targets
                .Where(t => !(t.Action == "move/delete" && t.OtherPath != null && listed.Contains(t.OtherPath)))
                .Select(Consequence)
                .ToList();

            string message;
            if (lines.Count == 1)
            {
                message = lines[0];
            }
            else
            {
                message = $"Revert {lines.Count} files?\n\n" +
                          string.Join("\n", lines.Take(P4Ops.k_MaxDialogLines).Select(l => "• " + l)) +
                          (lines.Count > P4Ops.k_MaxDialogLines ? $"\n… and {lines.Count - P4Ops.k_MaxDialogLines} more" : "");
            }
            if (dirtyScenes > 0)
            {
                message += "\n\n" + (dirtyScenes == 1
                    ? k_SceneNote
                    : "Unsaved changes in the open scenes will also be lost.");
            }
            return message;
        }

        /// <summary>Describes what reverting a file does.</summary>
        internal static string Consequence(RevertTarget t)
        {
            switch (t.Action)
            {
                case "edit":
                    return $"Your changes to {t.AssetPath} will be lost.";
                case "add":
                    return $"{t.AssetPath} will no longer be tracked (the file stays on disk).";
                case "delete":
                    return $"{t.AssetPath} will be restored.";
                case "move/add":
                    return t.OtherPath != null
                        ? $"{t.AssetPath} will move back to {t.OtherPath}."
                        : $"{t.AssetPath} will move back to where it was.";
                case "move/delete":
                    return t.OtherPath != null
                        ? $"{t.OtherPath} will move back to {t.AssetPath}."
                        : $"{t.AssetPath} will be restored.";
                default:
                    return $"{t.AssetPath} will be reverted ({t.Action}).";
            }
        }

        /// <summary>False for adds, because reverting one leaves the file alone.</summary>
        internal static bool ChangesFileOnDisk(string action) => action != "add";

        /// <summary>True if <c>p4 revert -a</c> applies. It ignores adds, deletes and moves.</summary>
        internal static bool CanRevertUnchanged(string action) => action == "edit" || action == "integrate";

        /// <summary>Console line for files that Revert Unchanged left alone.</summary>
        internal static string ChangedMessage(IList<string> assetPaths) =>
            assetPaths.Count == 1
                ? $"{assetPaths[0]} has changes, not reverted."
                : $"{assetPaths.Count} files have changes, not reverted: {string.Join(", ", assetPaths)}";

        /// <summary>Strips ".meta" from a path.</summary>
        internal static string AssetOf(string path) =>
            path.EndsWith(k_MetaSuffix, StringComparison.OrdinalIgnoreCase)
                ? path.Substring(0, path.Length - k_MetaSuffix.Length)
                : path;
    }
}
