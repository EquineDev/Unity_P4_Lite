using System;
using System.Collections.Generic;
using System.Linq;

namespace P4Lite.Editor
{
    /// <summary>
    /// Decides when a changed Timeline or prefab should be checked out, and what to tell the user.
    /// Used by <see cref="P4FirstEdit"/>.
    /// </summary>
    internal static class FirstEditCheckOut
    {
        /// <summary>Timeline assets.</summary>
        internal const string k_TimelineExtension = ".playable";

        /// <summary>The file types checked out on their first edit.</summary>
        internal static readonly string[] k_Extensions = { k_TimelineExtension, P4SaveBlock.k_PrefabExtension };

        /// <summary>True for a Timeline or prefab path.</summary>
        internal static bool IsWatched(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return false;
            }
            foreach (var extension in k_Extensions)
            {
                if (assetPath.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>"Prefab" or "Timeline", for the dialog title.</summary>
        internal static string Kind(string assetPath)
        {
            return P4SaveBlock.IsPrefab(assetPath) ? "Prefab" : "Timeline";
        }

        /// <summary>
        /// Decides what to do about a change to an asset. <paramref name="isReadOnly"/> reads the disk, so it's only
        /// called if everything else passes.
        /// </summary>
        internal static FirstEditStep Decide(string assetPath, bool seen, bool localOnly, bool connected,
            Func<string, bool> isReadOnly)
        {
            if (!IsWatched(assetPath) || seen || localOnly)
            {
                return FirstEditStep.Ignore;
            }
            if (!connected)
            {
                return FirstEditStep.Later;
            }
            return isReadOnly(assetPath) ? FirstEditStep.CheckOut : FirstEditStep.Ignore;
        }

        /// <summary>
        /// Decides what to tell the user once the check is done. If <paramref name="stillReadOnly"/> is false, a save
        /// has already checked the file out.
        /// </summary>
        internal static FirstEditResult Result(IReadOnlyCollection<StaleFile> stale, IReadOnlyCollection<OtherOpen> others,
            bool stillReadOnly)
        {
            if (others.Any(o => o.ExclusiveLock))
            {
                return FirstEditResult.Locked;
            }
            if (stale.Count > 0 || others.Count > 0)
            {
                return stillReadOnly ? FirstEditResult.Ask : FirstEditResult.AlreadyWritable;
            }
            return FirstEditResult.CheckedOut;
        }

        /// <summary>The lock holder as "user@workspace", or "someone else".</summary>
        internal static string LockHolder(IEnumerable<OtherOpen> others)
        {
            var holders = others.Where(o => o.ExclusiveLock)
                .Select(o => o.Client != null ? $"{o.User}@{o.Client}" : o.User)
                .Where(w => w != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return holders.Count > 0 ? string.Join(", ", holders) : P4LockDialogs.k_Someone;
        }

        /// <summary>Title of the locked dialog.</summary>
        internal static string LockedTitle(string assetPath, string who)
        {
            return $"{Kind(assetPath)} locked by {who}";
        }

        /// <summary>Message for the locked dialog.</summary>
        internal static string LockedMessage(string assetPath, string who)
        {
            var advice = P4SaveBlock.IsPrefab(assetPath)
                ? P4SaveBlock.k_PrefabAdvice + " Saving will be refused until they submit or revert it."
                : "Your changes stay in the editor, but saving will be refused until they submit or revert it.";
            return $"{assetPath} is locked by {who} – you won't be able to save your changes.\n\n{advice} " +
                   "You won't be told again this session.";
        }

        /// <summary>Console line for a locked Timeline or prefab.</summary>
        internal static string LockedLine(string assetPath, string who)
        {
            return $"[P4] {assetPath} is locked by {who} – you won't be able to save your changes.";
        }

        /// <summary>Warns that getting latest reloads the asset and discards the change.</summary>
        internal static string StaleNote(string assetPath)
        {
            return $"You've already changed {assetPath} in the editor. Get Latest & Check Out reloads it from the new " +
                   "version and discards that change.";
        }

        /// <summary>Parses the paths saved in SessionState, one per line.</summary>
        internal static HashSet<string> ParseSeen(string stored)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(stored))
            {
                foreach (var line in stored.Split('\n'))
                {
                    if (line.Length > 0)
                    {
                        set.Add(line);
                    }
                }
            }
            return set;
        }

        /// <summary>Formats paths for SessionState, one per line.</summary>
        internal static string FormatSeen(IEnumerable<string> seen)
        {
            return string.Join("\n", seen);
        }
    }
}
