using System;
using System.Collections.Generic;
using System.Linq;

namespace P4Lite.Editor
{
    /// <summary>
    /// Decides which saves to refuse because someone else has the file checked out, and builds the messages.
    /// </summary>
    internal static class P4SaveBlock
    {
        /// <summary>Title of the blocked save dialog.</summary>
        internal const string k_DialogTitle = "Can't save – checked out by someone else";

        /// <summary>Says the changes are safe.</summary>
        internal const string k_Kept = "Your changes are still in the editor and haven't been lost.";

        /// <summary>What to do once the file is free.</summary>
        internal const string k_NextSteps =
            "Ask them to submit or revert, then Get Latest and redo or merge your changes. You can also save a copy with " +
            "Save As.";

        /// <summary>Tells the user what to do next.</summary>
        internal const string k_Advice = k_Kept + " " + k_NextSteps;

        /// <summary>Replaces <see cref="k_Kept"/> for a blocked prefab, since Prefab Mode can save on every change.</summary>
        internal const string k_PrefabAdvice =
            "Turn off Auto Save in Prefab Mode or exit without saving. Your changes are still in the editor.";

        /// <summary>Prefabs, which can be saved on every change.</summary>
        internal const string k_PrefabExtension = ".prefab";

        /// <summary>Unity asks to save again when quitting, and that gets blocked too.</summary>
        internal const string k_QuitWarning = "If you quit Unity without saving, your changes to these files are discarded.";

        /// <summary>Added when the decision came from the cache.</summary>
        internal const string k_CacheNote =
            "Perforce didn't answer in time or didn't say who, so this is based on P4 Lite's last background refresh " +
            "and may be a little out of date.";

        private const string k_Unknown = "someone else";

        /// <summary>
        /// Finds other users' checkouts in <c>p4 edit</c> output. User and client are null for exclusive locks,
        /// because p4 doesn't say who has them.
        /// </summary>
        internal static List<OtherOpen> ParseEdit(string output, string errors)
        {
            var list = new List<OtherOpen>();
            foreach (var line in Lines(output).Concat(Lines(errors)))
            {
                if (TryParseLine(line, out var other))
                {
                    list.Add(other);
                }
            }
            return list;
        }

        /// <summary>
        /// Removes the lines about <paramref name="depotFiles"/>, so <see cref="P4.Report"/> doesn't repeat them.
        /// </summary>
        internal static P4Result WithoutLinesFor(P4Result r, ICollection<string> depotFiles)
        {
            if (depotFiles.Count == 0)
            {
                return r;
            }
            bool Keep(string line) => !(TryParseLine(line.Trim(), out var o) && depotFiles.Contains(o.DepotFile));
            return new P4Result
            {
                ExitCode = r.ExitCode,
                Output = string.Join("\n", Lines(r.Output, trim: false).Where(Keep)),
                Errors = string.Join("\n", Lines(r.Errors, trim: false).Where(Keep)),
                LoginError = r.LoginError,
            };
        }

        /// <summary>True if the save should be refused. Exclusive locks always are.</summary>
        internal static bool Blocks(P4SaveBlockMode mode, bool exclusive)
        {
            return exclusive || mode == P4SaveBlockMode.AnyCheckout;
        }

        /// <summary>Dialog title. Names the lock holder if every file is locked.</summary>
        internal static string DialogTitle(IReadOnlyList<HeldFile> blocked)
        {
            return blocked.All(b => b.Exclusive) ? P4LockDialogs.Title("save", blocked) : k_DialogTitle;
        }

        /// <summary>Decides from the cache when p4 can't answer. Returns null if the save can go ahead.</summary>
        internal static HeldFile FromCache(string assetPath, P4SaveBlockMode mode, string lockedBy, string openedBy)
        {
            if (lockedBy != null && Blocks(mode, exclusive: true))
            {
                return new HeldFile { AssetPath = assetPath, Who = lockedBy, Exclusive = true };
            }
            if (openedBy != null && Blocks(mode, exclusive: false))
            {
                return new HeldFile { AssetPath = assetPath, Who = openedBy, Exclusive = false };
            }
            return null;
        }

        /// <summary>Path, holder and whether it's an exclusive lock.</summary>
        internal static string Describe(HeldFile b)
        {
            return $"{b.AssetPath}  —  {b.Who ?? k_Unknown}{(b.Exclusive ? " (exclusive lock)" : "")}";
        }

        /// <summary>Dialog text: the files, then what to do.</summary>
        internal static string DialogMessage(IReadOnlyList<HeldFile> blocked, bool fromCache)
        {
            var lines = string.Join("\n", blocked.Take(P4Ops.k_MaxDialogLines).Select(Describe)) +
                        (blocked.Count > P4Ops.k_MaxDialogLines ? $"\n… and {blocked.Count - P4Ops.k_MaxDialogLines} more" : "");
            var advice = blocked.Any(b => IsPrefab(b.AssetPath)) ? $"{k_PrefabAdvice}\n\n{k_NextSteps}" : k_Advice;
            return $"{lines}\n\n{advice}\n\n{k_QuitWarning}" + (fromCache ? $"\n\n{k_CacheNote}" : "");
        }

        /// <summary>True for a prefab path.</summary>
        internal static bool IsPrefab(string assetPath)
        {
            return assetPath != null && assetPath.EndsWith(k_PrefabExtension, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// False if every blocked file is a prefab the user was already told about this session. Prefab Mode's Auto
        /// Save and the prefab Inspector save on every change, so the dialog would otherwise keep coming back.
        /// </summary>
        internal static bool NeedsDialog(IEnumerable<HeldFile> blocked, ICollection<string> told)
        {
            return blocked.Any(b => !IsPrefab(b.AssetPath) || !told.Contains(b.AssetPath));
        }

        /// <summary>Every file, one per line, for the clipboard.</summary>
        internal static string CopyText(IEnumerable<HeldFile> blocked)
        {
            return string.Join("\n", blocked.Select(Describe));
        }

        /// <summary>Console line for a blocked save.</summary>
        internal static string BlockedLine(HeldFile b, bool fromCache)
        {
            return $"[P4] Didn't save {b.AssetPath}: checked out by {b.Who ?? k_Unknown}" +
                   $"{(b.Exclusive ? " (exclusive lock)" : "")}. Your changes are still in the editor." +
                   (fromCache ? " (Based on cached information.)" : "");
        }

        /// <summary>Console line for a file that was saved even though someone else has it open.</summary>
        internal static string SavedAnywayLine(HeldFile b)
        {
            return $"[P4] Saved {b.AssetPath}, which {b.Who ?? k_Unknown} also has checked out. Talk to them before " +
                   "either of you submits: one of you may have to redo your changes.";
        }

        private static bool TryParseLine(string line, out OtherOpen other)
        {
            other = null;
            int also = line.IndexOf(P4Messages.k_AlsoOpenedBy, StringComparison.Ordinal);
            if (also > 0)
            {
                var who = line.Substring(also + P4Messages.k_AlsoOpenedBy.Length).Trim();
                int at = who.IndexOf('@');
                other = new OtherOpen
                {
                    DepotFile = DepotPart(line.Substring(0, also)),
                    User = at > 0 ? who.Substring(0, at) : who,
                    Client = at > 0 ? who.Substring(at + 1) : null,
                    ExclusiveLock = false,
                };
                return other.DepotFile.StartsWith("//", StringComparison.Ordinal);
            }

            int exclusive = line.IndexOf(P4Messages.k_ExclusiveAlreadyOpened, StringComparison.OrdinalIgnoreCase);
            int dash = exclusive > 0 ? line.LastIndexOf(" - ", exclusive, StringComparison.Ordinal) : -1;
            if (dash > 0)
            {
                other = new OtherOpen { DepotFile = DepotPart(line.Substring(0, dash)), ExclusiveLock = true };
                return other.DepotFile.StartsWith("//", StringComparison.Ordinal);
            }
            return false;
        }

        // "... //depot/a.unity#3" to "//depot/a.unity".
        private static string DepotPart(string text)
        {
            var t = text.Trim();
            if (t.StartsWith("...", StringComparison.Ordinal))
            {
                t = t.Substring(3).TrimStart();
            }
            return StripRev(t);
        }

        /// <summary>Removes "#rev" from a depot path. A literal # is escaped as %23, so it's safe.</summary>
        internal static string StripRev(string depotFile)
        {
            int hash = depotFile.IndexOf('#');
            return hash >= 0 ? depotFile.Substring(0, hash) : depotFile;
        }

        private static IEnumerable<string> Lines(string text, bool trim = true)
        {
            return (text ?? "").Split('\n').Select(l => trim ? l.Trim() : l.TrimEnd('\r')).Where(l => l.Trim().Length > 0);
        }
    }
}
