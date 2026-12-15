using System;
using System.Collections.Generic;
using System.Linq;

namespace P4Lite.Editor
{
    /// <summary>Text for the dialogs about locked files, and which files Check Out leaves out.</summary>
    internal static class P4LockDialogs
    {
        /// <summary>Used when we don't know who holds the lock.</summary>
        internal const string k_Someone = "someone else";

        /// <summary>Copies the file list. Must be the first button, because ✕ and Esc pick the second.</summary>
        internal const string k_CopyListButton = "Copy List";

        /// <summary>Closes the dialog.</summary>
        internal const string k_OkButton = "OK";

        /// <summary>
        /// "Can't check out – locked by bob@bob-pc", or "someone else" if several people hold locks.
        /// </summary>
        internal static string Title(string verb, IEnumerable<HeldFile> locked)
        {
            var holders = locked.Select(l => l.Who).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var who = holders.Count == 1 && holders[0] != null ? holders[0] : k_Someone;
            return $"Can't {verb} – locked by {who}";
        }

        /// <summary>One line per file: path and lock holder.</summary>
        internal static string Describe(HeldFile f)
        {
            return $"{f.AssetPath}  —  {f.Who ?? k_Someone}";
        }

        /// <summary>The files, one per line, up to <see cref="P4Ops.k_MaxDialogLines"/>.</summary>
        internal static string List(IReadOnlyList<HeldFile> files)
        {
            return string.Join("\n", files.Take(P4Ops.k_MaxDialogLines).Select(Describe)) +
                   (files.Count > P4Ops.k_MaxDialogLines ? $"\n… and {files.Count - P4Ops.k_MaxDialogLines} more" : "");
        }

        /// <summary>Every file, one per line, for the clipboard.</summary>
        internal static string CopyText(IEnumerable<HeldFile> files)
        {
            return string.Join("\n", files.Select(Describe));
        }

        /// <summary>
        /// Message when some of the selected files are locked. <paramref name="otherCount"/> is the
        /// number being checked out anyway.
        /// </summary>
        internal static string CheckOutMessage(IReadOnlyList<HeldFile> locked, int otherCount)
        {
            var text = $"{List(locked)}\n\nAsk them to submit or revert, then check out again.";
            if (otherCount > 0)
            {
                text += $"\n\nThe other {Items(otherCount)} you selected {(otherCount == 1 ? "is" : "are")} being checked out.";
            }
            return text;
        }

        /// <summary>Added to the Check Out question when some of the files are locked.</summary>
        internal static string LockedSection(IReadOnlyList<HeldFile> locked, int otherCount)
        {
            return $"Locked by someone else, so these won't be checked out:\n\n{List(locked)}\n\n" +
                   $"The buttons below apply only to the other {Items(otherCount)} you selected.";
        }

        /// <summary>Message for a refused move or delete.</summary>
        internal static string MoveDeleteMessage(string verb, string assetPath, IReadOnlyList<HeldFile> locked)
        {
            return $"{assetPath} can't be {Past(verb)}, because someone else has an exclusive lock on:\n\n{List(locked)}\n\n" +
                   $"Nothing was {Past(verb)}. Ask them to submit or revert, then try again.";
        }

        /// <summary>Title of the dialog shown when locks couldn't be checked.</summary>
        internal const string k_UnconfirmedTitle = "P4: couldn't check for locks";

        /// <summary>
        /// Asks whether to go ahead without a lock check. <paramref name="loggedOutReason"/> is
        /// null if Perforce was just slow.
        /// </summary>
        internal static string UnconfirmedMessage(string verb, string assetPath, string loggedOutReason = null)
        {
            if (loggedOutReason != null)
            {
                return $"{loggedOutReason}\n\n" +
                       $"P4 Lite can't check whether someone else has {assetPath} locked. Its last background refresh " +
                       "showed no lock.\n\n" +
                       $"Perforce won't record this {verb}: if you go ahead, reconcile in P4V after logging in.\n\n" +
                       $"Your answer applies to everything in this {verb}.";
            }
            return $"Perforce didn't answer in time, so P4 Lite couldn't confirm that no one else has {assetPath} locked. " +
                   "Its last background refresh showed no lock.\n\n" +
                   $"If someone does have it locked, Perforce won't record the {verb}, and you'll need to reconcile in P4V " +
                   "once they release it.\n\n" +
                   $"Your answer applies to everything in this {verb}.";
        }

        /// <summary>"Move Locally Anyway" or "Delete Locally Anyway".</summary>
        internal static string UnconfirmedButton(string verb)
        {
            return char.ToUpperInvariant(verb[0]) + verb.Substring(1) + " Locally Anyway";
        }

        /// <summary>Console line for a file that wasn't checked out.</summary>
        internal static string CheckOutLine(HeldFile f)
        {
            return $"[P4] Didn't check out {f.AssetPath}: locked by {f.Who ?? k_Someone}.";
        }

        /// <summary>Console line for a refused move or delete.</summary>
        internal static string MoveDeleteLine(string verb, string assetPath, IReadOnlyList<HeldFile> locked)
        {
            return $"[P4] Didn't {verb} {assetPath}: locked by " +
                   string.Join(", ", locked.Select(l => l.Who ?? k_Someone).Distinct()) + ".";
        }

        /// <summary>
        /// Selected files to leave out of a checkout because they or their .meta are locked. Folders are
        /// kept, since p4 skips the locked files in them. If the depot root is unknown and anything is
        /// locked, every file is left out.
        /// </summary>
        internal static HashSet<string> LockedAssets(IEnumerable<string> assets, Func<string, string> depotOf,
            Func<string, bool> isFolder, IEnumerable<OtherOpen> others)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var locked = new HashSet<string>(others.Where(o => o.ExclusiveLock).Select(o => o.DepotFile),
                StringComparer.OrdinalIgnoreCase);
            if (locked.Count == 0)
            {
                return result;
            }
            foreach (var asset in assets)
            {
                if (isFolder(asset))
                {
                    continue;
                }
                var depot = depotOf(asset);
                if (depot == null || locked.Contains(depot) || locked.Contains(depot + ".meta"))
                {
                    result.Add(asset);
                }
            }
            return result;
        }

        private static string Items(int count) => count == 1 ? "item" : $"{count} items";

        private static string Past(string verb) => verb == "move" ? "moved" : verb == "delete" ? "deleted" : verb + "ed";
    }
}
