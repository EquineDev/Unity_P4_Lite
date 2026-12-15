using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace P4Lite.Editor
{
    /// <summary>
    /// Keeps Perforce in sync when Unity saves, creates, moves or deletes assets. These hooks wait for p4 on the main
    /// thread, within the limits in <see cref="P4Timeouts"/>.
    /// </summary>
    internal class P4AssetHooks : AssetModificationProcessor
    {
        private static bool Enabled => P4Settings.Enabled && !Application.isBatchMode;

        // Time the save hooks have spent waiting for p4 during the current action. One action can call both hooks,
        // and more than once (applying to a nested prefab saves two prefabs), so they share one budget. It resets on
        // the next editor tick.
        private static int s_SaveSpentMs;
        private static bool s_SaveResetScheduled;

        // Set once this action has shown the "couldn't confirm" dialog, so a nested prefab doesn't show it twice.
        private static bool s_RefusalShown;

        // Save. Leaving a path out of the returned array stops Unity writing it, and the asset stays dirty.
        private static string[] OnWillSaveAssets(string[] paths)
        {
            return Enabled ? PrepareSave(paths) : paths;
        }

        // Unity asks this before Prefab Mode saves and before applying overrides to a prefab. Returning false cancels
        // the save or apply, keeps the changes in the editor, and Unity says the prefab couldn't be checked out.
        // Prefabs only: other callers (the Inspector's Open button, the script updater) keep Unity's default.
        private static bool MakeEditable(string[] paths, string prompt, List<string> outNotEditablePaths)
        {
            if (!Enabled)
            {
                return true;
            }
            var prefabs = paths.Where(P4SaveBlock.IsPrefab).ToArray();
            if (prefabs.Length == 0)
            {
                return true;
            }
            var allowed = new HashSet<string>(PrepareSave(prefabs), StringComparer.OrdinalIgnoreCase);
            var refused = prefabs.Where(p => !allowed.Contains(p)).ToList();
            outNotEditablePaths?.AddRange(refused);
            return refused.Count == 0;
        }

        /// <summary>
        /// Gets files ready to be written: makes local-only files writable and checks out the rest, refusing files
        /// someone else has. Returns the paths that may be saved. Shared by both save hooks. Waits for p4 on the main
        /// thread, at most the save budget per action.
        /// </summary>
        private static string[] PrepareSave(string[] paths)
        {
            // With Always Check the Server, every decision below comes from a p4 call made for this save, and no
            // answer in time means no save.
            bool strict = P4Settings.AlwaysCheckServer;

            // Local-only files are made writable instead of being checked out, unless someone else has them locked.
            var localOnly = paths.Where(p => P4LocalOnly.IsLocalOnly(p) && P4Ops.IsReadOnly(p)).ToList();
            if (localOnly.Count > 0)
            {
                paths = strict ? PrepareLocalOnlyLive(paths, localOnly) : PrepareLocalOnlyFromCache(paths, localOnly);
            }

            if (!P4Settings.CheckoutOnSave)
            {
                return paths;
            }

            // Local-only files are already dealt with.
            var readOnly = paths.Where(P4Ops.IsReadOnly).ToList();
            if (readOnly.Count == 0)
            {
                return paths;
            }
            var mode = P4Settings.SaveBlock;

            // The save has dealt with these, so a first-edit check would only ask again.
            foreach (var p in readOnly.Where(FirstEditCheckOut.IsWatched))
            {
                P4FirstEdit.MarkHandled(p);
            }

            // Everything below shares the action's save budget, and p4 edit always gets at least k_SaveMinEditMs of
            // it. If an earlier save in the same action used it up, the caches decide instead.
            var budget = SaveBudgetLeftMs();
            if (budget < P4Timeouts.k_SaveMinEditMs)
            {
                if (strict)
                {
                    return RefuseNoAnswer(paths, readOnly);
                }
                return P4.IsConnected || P4.IsChecking
                    ? SaveNowCheckOutLater(paths, readOnly, mode)
                    : SaveWithoutPerforce(paths, readOnly, mode);
            }
            var clock = Stopwatch.StartNew();
            bool connected = P4.WaitForConnection(
                Mathf.Min(P4Timeouts.k_ConnectionWaitMs, budget - P4Timeouts.k_SaveMinEditMs));

            if (!connected)
            {
                s_SaveSpentMs += (int)clock.ElapsedMilliseconds;
                if (strict)
                {
                    return RefuseNoAnswer(paths, readOnly);
                }
                return P4.IsChecking
                    ? SaveNowCheckOutLater(paths, readOnly, mode) // no answer yet
                    : SaveWithoutPerforce(paths, readOnly, mode);
            }

            var remaining = budget - (int)clock.ElapsedMilliseconds;
            var r = P4.Run("edit", P4.Specs(readOnly, includeMeta: false),
                timeoutMs: Mathf.Max(P4Timeouts.k_SaveMinEditMs, remaining));
            s_SaveSpentMs += (int)clock.ElapsedMilliseconds;
            if (r.TimedOut)
            {
                return strict ? RefuseNoAnswer(paths, readOnly) : SaveNowCheckOutLater(paths, readOnly, mode);
            }
            if (r.LoginError)
            {
                // P4.Run has already switched to logged out.
                return strict ? RefuseNoAnswer(paths, readOnly) : SaveWithoutPerforce(paths, readOnly, mode);
            }

            // p4 edit's output says who else has the file open.
            var blocked = new List<HeldFile>();
            var savedAnyway = new List<HeldFile>();
            var handledDepots = FindOtherCheckouts(r, readOnly, mode, blocked, savedAnyway, strict);
            P4.Report(P4SaveBlock.WithoutLinesFor(r, handledDepots), "Check out");

            // Also check the lock cache in case p4 words the error differently. Not with Always Check the Server: a file
            // that's still read-only is refused below anyway.
            bool fromCache = false;
            var stillReadOnly = readOnly.Where(P4Ops.IsReadOnly).ToList();
            foreach (var p in stillReadOnly.Where(p => !strict && blocked.All(b => b.AssetPath != p)))
            {
                P4Locks.LockedBy(p, out var lockedBy);
                var cached = P4SaveBlock.FromCache(p, mode, lockedBy, null);
                if (cached != null)
                {
                    blocked.Add(cached);
                    fromCache = true;
                }
            }

            var blockedPaths = new HashSet<string>(blocked.Select(b => b.AssetPath), StringComparer.OrdinalIgnoreCase);
            if (blocked.Count > 0)
            {
                paths = paths.Where(p => !blockedPaths.Contains(p)).ToArray();
                ShowBlocked(blocked, fromCache);

                // Our edit may have checked out a file we're not going to save, so undo that. This runs after the
                // dialog, so it doesn't add to the edit's wait.
                var ours = blocked.Where(b => !P4Ops.IsReadOnly(b.AssetPath)).Select(b => b.AssetPath).ToList();
                if (ours.Count > 0)
                {
                    UndoCheckout(ours);
                }
            }
            foreach (var b in savedAnyway)
            {
                Debug.LogWarning(P4SaveBlock.SavedAnywayLine(b));
            }

            // p4 edit also says if we checked out an older revision.
            var blockedDepots = new HashSet<string>(blocked.Select(b => P4Locks.ToDepot(b.AssetPath)).Where(d => d != null),
                StringComparer.OrdinalIgnoreCase);
            var behind = P4Ops.ParseMustSync(r)
                .Where(s => !blockedDepots.Contains(P4SaveBlock.StripRev(s.DepotFile)))
                .ToList();
            if (behind.Count > 0)
            {
                paths = AskSaveOverOlder(paths, readOnly.Where(p => !blockedPaths.Contains(p)).ToList(), behind);
            }

            P4Status.Refresh();

            var failed = stillReadOnly.Where(p => !blockedPaths.Contains(p)).Intersect(paths).ToList(); // other errors
            if (failed.Count == 0)
            {
                return paths;
            }
            if (strict)
            {
                // Nothing is saved without a checkout.
                return LiveCheck.ConnectionFailed(r) ? RefuseNoAnswer(paths, failed) : RefuseNotCheckedOut(paths, failed);
            }
            return AskMakeWritable(paths, failed, "See the Console for details.");
        }

        // Makes local-only files writable, refusing those the lock cache shows locked by someone else.
        private static string[] PrepareLocalOnlyFromCache(string[] paths, List<string> files)
        {
            var locked = new List<HeldFile>();
            foreach (var p in files)
            {
                if (P4Locks.LockedBy(p, out var holder))
                {
                    locked.Add(new HeldFile { AssetPath = p, Who = holder, Exclusive = true });
                }
                else
                {
                    P4Ops.MakeWritable(p);
                }
            }
            if (locked.Count == 0)
            {
                return paths;
            }
            ShowBlocked(locked, fromCache: true);
            return paths.Where(p => locked.All(b => b.AssetPath != p)).ToArray();
        }

        // Always Check the Server: asks the server who has the local-only files locked, within the save budget. No
        // answer, no save.
        private static string[] PrepareLocalOnlyLive(string[] paths, List<string> files)
        {
            var held = LiveLocksInSaveBudget(files);
            if (held == null)
            {
                return RefuseNoAnswer(paths, files);
            }
            foreach (var p in files.Where(p => !held.ContainsKey(p)))
            {
                P4Ops.MakeWritable(p, useLockCache: false);
            }
            if (held.Count == 0)
            {
                return paths;
            }
            ShowBlocked(held.Select(kv => new HeldFile { AssetPath = kv.Key, Who = kv.Value, Exclusive = true }).ToList(),
                fromCache: false);
            return paths.Where(p => !held.ContainsKey(p)).ToArray();
        }

        // Waits for the connection and asks for locks, within the action's save budget. Null if there's no answer.
        private static Dictionary<string, string> LiveLocksInSaveBudget(List<string> files)
        {
            var budget = SaveBudgetLeftMs();
            if (budget < P4Timeouts.k_LockCheckMinMs)
            {
                return null;
            }
            var clock = Stopwatch.StartNew();
            Dictionary<string, string> held = null;
            if (P4.WaitForConnection(Mathf.Min(P4Timeouts.k_ConnectionWaitMs, budget - P4Timeouts.k_LockCheckMinMs)))
            {
                held = P4Locks.LiveLocks(files,
                    Mathf.Max(P4Timeouts.k_LockCheckMinMs, budget - (int)clock.ElapsedMilliseconds));
            }
            s_SaveSpentMs += (int)clock.ElapsedMilliseconds;
            return held;
        }

        // Always Check the Server: no answer in time, so these files aren't saved and stay dirty. One dialog per action,
        // one Console line per file.
        private static string[] RefuseNoAnswer(string[] paths, List<string> files)
        {
            SaveBudgetLeftMs(); // makes sure s_RefusalShown is reset after this action
            foreach (var p in files)
            {
                Debug.LogWarning(LiveCheck.Line(LiveCheck.k_NotSaved, p));
            }
            if (!s_RefusalShown)
            {
                s_RefusalShown = true;
                EditorUtility.DisplayDialog(LiveCheck.k_Title,
                    LiveCheck.Message(LiveCheck.k_NotSaved, files, P4.IsLoggedOut ? P4.LoggedOutReason() : null),
                    P4LockDialogs.k_OkButton);
            }
            var refused = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            return paths.Where(p => !refused.Contains(p)).ToArray();
        }

        // Always Check the Server: the server answered but the check out failed, so there's no "make writable" offer.
        private static string[] RefuseNotCheckedOut(string[] paths, List<string> files)
        {
            EditorUtility.DisplayDialog("P4: check out failed", LiveCheck.NotCheckedOutMessage(files),
                P4LockDialogs.k_OkButton);
            return paths.Except(files).ToArray();
        }

        // Time left for p4 in the current action, in ms. Resets on the next editor tick.
        private static int SaveBudgetLeftMs()
        {
            if (!s_SaveResetScheduled)
            {
                s_SaveResetScheduled = true;
                EditorApplication.delayCall += () =>
                {
                    s_SaveSpentMs = 0;
                    s_RefusalShown = false;
                    s_SaveResetScheduled = false;
                };
            }
            return Math.Max(0, P4Settings.SaveBudgetMs - s_SaveSpentMs);
        }

        /// <summary>
        /// Finds other checkouts in p4 edit's output and sorts the files into <paramref name="blocked"/> and <paramref
        /// name="savedAnyway"/>. Returns the depot paths it handled, so they aren't reported twice. With <paramref
        /// name="strict"/>, a lock holder p4 doesn't name isn't looked up in the cache.
        /// </summary>
        private static HashSet<string> FindOtherCheckouts(P4Result r, List<string> readOnly, P4SaveBlockMode mode,
            List<HeldFile> blocked, List<HeldFile> savedAnyway, bool strict)
        {
            var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var others = P4SaveBlock.ParseEdit(r.Output, r.Errors);
            if (others.Count == 0)
            {
                return handled;
            }

            foreach (var asset in readOnly)
            {
                // If the depot root is unknown, a single file can still be matched.
                var depot = P4Locks.ToDepot(asset);
                var mine = others.Where(o => depot != null
                    ? string.Equals(o.DepotFile, depot, StringComparison.OrdinalIgnoreCase)
                    : readOnly.Count == 1).ToList();
                if (mine.Count == 0)
                {
                    continue;
                }

                bool exclusive = mine.Any(o => o.ExclusiveLock);
                var named = mine.Where(o => o.User != null)
                    .Select(o => o.Client != null ? $"{o.User}@{o.Client}" : o.User)
                    .Distinct().ToList();
                string who = named.Count > 0 ? string.Join(", ", named) : null;
                if (who == null && !strict)
                {
                    P4Locks.LockedBy(asset, out who); // p4 doesn't say who holds an exclusive lock
                }

                var b = new HeldFile { AssetPath = asset, Who = who, Exclusive = exclusive };
                (P4SaveBlock.Blocks(mode, exclusive) ? blocked : savedAnyway).Add(b);
                foreach (var o in mine)
                {
                    handled.Add(o.DepotFile);
                }
            }
            return handled;
        }

        /// <summary>
        /// Used when p4 can't answer. Refuses files that are locked or checked out according to the cache and returns
        /// the paths to save. <paramref name="notBlocked"/> gets the rest of <paramref name="files"/>.
        /// </summary>
        private static string[] BlockFromCache(string[] paths, List<string> files, P4SaveBlockMode mode,
            out List<string> notBlocked)
        {
            var blocked = new List<HeldFile>();
            foreach (var p in files)
            {
                P4Locks.LockedBy(p, out var lockedBy);
                P4Locks.OpenedByOthers(p, out var openedBy);
                var b = P4SaveBlock.FromCache(p, mode, lockedBy, openedBy);
                if (b != null)
                {
                    blocked.Add(b);
                }
            }
            if (blocked.Count == 0)
            {
                notBlocked = files;
                return paths;
            }

            var blockedPaths = new HashSet<string>(blocked.Select(b => b.AssetPath), StringComparer.OrdinalIgnoreCase);
            ShowBlocked(blocked, fromCache: true);
            notBlocked = files.Where(p => !blockedPaths.Contains(p)).ToList();
            return paths.Where(p => !blockedPaths.Contains(p)).ToArray();
        }

        // "Copy List" is the first button because ✕ and Esc pick the second one. A prefab gets the dialog once per
        // session: Prefab Mode's Auto Save and the prefab Inspector save on every change.
        private static void ShowBlocked(List<HeldFile> blocked, bool fromCache)
        {
            foreach (var b in blocked)
            {
                Debug.LogWarning(P4SaveBlock.BlockedLine(b, fromCache));
            }
            if (!P4SaveBlock.NeedsDialog(blocked, P4LockNotice.Told))
            {
                return;
            }
            P4LockNotice.MarkTold(blocked.Select(b => b.AssetPath));
            if (EditorUtility.DisplayDialog(P4SaveBlock.DialogTitle(blocked), P4SaveBlock.DialogMessage(blocked, fromCache),
                    P4LockDialogs.k_CopyListButton, P4LockDialogs.k_OkButton))
            {
                EditorGUIUtility.systemCopyBuffer = P4SaveBlock.CopyText(blocked);
            }
        }

        /// <summary>
        /// Asks whether to save over an older version. Getting latest isn't offered because it
        /// would discard the unsaved changes.
        /// </summary>
        private static string[] AskSaveOverOlder(string[] paths, List<string> checkedOut, List<StaleFile> behind)
        {
            bool saveAnyway = EditorUtility.DisplayDialog("P4: saving over an older version",
                "Someone has submitted newer versions of:\n\n" + P4Ops.DescribeStale(behind) + "\n\n" +
                "If you save, you'll have to resolve at check-in. For scenes, prefabs and binaries that usually " +
                "means throwing away one side's work. Your changes stay open in the editor either way.",
                "Save anyway", "Don't save");
            if (saveAnyway)
            {
                return paths;
            }

            // If the depot root is unknown, treat everything we just checked out as out of date.
            var staleDepot = new HashSet<string>(behind.Select(b => b.DepotFile), StringComparer.OrdinalIgnoreCase);
            var skip = P4.DepotRoot == null
                ? checkedOut
                : checkedOut.Where(p => staleDepot.Contains(P4Locks.ToDepot(p))).ToList();
            if (skip.Count == 0)
            {
                skip = checkedOut;
            }

            UndoCheckout(skip);
            return paths.Except(skip).ToArray();
        }

        // Not queued, because a late revert could wipe a newer save. Nothing has been written to disk yet, so nothing
        // is lost. If p4 is too slow, the file stays checked out.
        private static void UndoCheckout(List<string> files)
        {
            var undo = P4.Run("revert", P4.Specs(files, includeMeta: false), timeoutMs: P4Settings.UndoCheckoutMs);
            if (undo.TimedOut || !P4.Report(undo, "Undo check out"))
            {
                Debug.LogWarning("[P4] Couldn't undo the checkout; these files are still checked out " +
                                 "(revert them in P4V if you don't need them):\n" + string.Join("\n", files));
            }
        }

        // Offline or logged out, so only the caches can say who has a file.
        private static string[] SaveWithoutPerforce(string[] paths, List<string> files, P4SaveBlockMode mode)
        {
            paths = BlockFromCache(paths, files, mode, out files);
            if (files.Count == 0)
            {
                return paths;
            }
            return AskMakeWritable(paths, files, P4.IsLoggedOut ? P4.LoggedOutReason() : P4.ConnectionSummary);
        }

        // p4 was too slow: save now and check out in the background.
        private static string[] SaveNowCheckOutLater(string[] paths, List<string> files, P4SaveBlockMode mode)
        {
            paths = BlockFromCache(paths, files, mode, out files);
            if (files.Count == 0)
            {
                return paths;
            }
            // BlockFromCache has already removed locked files, but MakeWritable checks again.
            var refused = files.Where(p => !P4Ops.MakeWritable(p)).ToList();
            if (refused.Count > 0)
            {
                paths = paths.Except(refused).ToArray();
                files = files.Except(refused).ToList();
                if (files.Count == 0)
                {
                    return paths;
                }
            }
            Debug.LogWarning("[P4] Perforce was slow; saved first, checking out in the background:\n" +
                             string.Join("\n", files));
            // The file is already saved, so don't ask about older versions. Edit() still logs them.
            P4Ops.CheckOut(files, includeMeta: false, checkLatest: false,
                failHint: "These files were saved without a checkout; reconcile them in P4V:\n" + string.Join("\n", files));
            return paths;
        }

        // For failures that aren't a lock, e.g. offline or not in the workspace.
        private static string[] AskMakeWritable(string[] paths, List<string> files, string reason)
        {
            if (files.Count == 0)
            {
                return paths;
            }
            var list = string.Join("\n", files.Take(P4Ops.k_MaxDialogLines)) +
                       (files.Count > P4Ops.k_MaxDialogLines ? "\n…" : "");
            bool makeWritable = EditorUtility.DisplayDialog("P4: check out failed",
                $"These files couldn't be checked out:\n\n{list}\n\n{reason}\n\n" +
                "Make them writable and save anyway? You'll need to reconcile them in P4V later.",
                "Make writable & save", "Don't save them");

            if (!makeWritable)
            {
                return paths.Except(files).ToArray();
            }
            var refused = files.Where(p => !P4Ops.MakeWritable(p)).ToList();
            return refused.Count == 0 ? paths : paths.Except(refused).ToArray();
        }

        // Create. Adds are batched until the next editor tick, once the files exist.
        private static readonly HashSet<string> s_PendingAdds = new HashSet<string>();

        private static void OnWillCreateAsset(string assetName)
        {
            // While logged out, the add is still queued so P4Queue can list it as not done.
            if (!P4Settings.AutoAdd || !(P4Settings.Active || (Enabled && P4.IsLoggedOut)))
            {
                return;
            }
            var path = assetName.EndsWith(".meta") ? assetName.Substring(0, assetName.Length - 5) : assetName;
            if (s_PendingAdds.Count == 0)
            {
                EditorApplication.delayCall += FlushAdds;
            }
            s_PendingAdds.Add(path);
        }

        private static void FlushAdds()
        {
            var paths = s_PendingAdds.Where(p => !P4LocalOnly.IsLocalOnly(p)).ToList();
            s_PendingAdds.Clear();
            if (paths.Count > 0)
            {
                P4Ops.Add(paths, skipLocalOnly: true);
            }
        }

        // Move and rename. Unity moves the files and p4 records it in the background. While logged out, the lock cache
        // decides and P4Queue lists the files as not recorded.
        private static AssetMoveResult OnWillMoveAsset(string sourcePath, string destinationPath)
        {
            if (!Enabled || !P4Settings.HandleMoveDelete)
            {
                return AssetMoveResult.DidNotMove;
            }
            if (!WaitForConnectionInBudget() && !P4.IsLoggedOut)
            {
                if (!P4Settings.AlwaysCheckServer)
                {
                    return AssetMoveResult.DidNotMove;
                }
                RefuseMoveDelete("move", sourcePath);
                return AssetMoveResult.FailedMove;
            }

            if (!ConfirmNotLocked("move", sourcePath))
            {
                return AssetMoveResult.FailedMove;
            }
            P4Ops.RecordMove(sourcePath, destinationPath);
            return AssetMoveResult.DidNotMove;
        }

        // Delete
        private static AssetDeleteResult OnWillDeleteAsset(string assetPath, RemoveAssetOptions options)
        {
            if (!Enabled || !P4Settings.HandleMoveDelete)
            {
                return AssetDeleteResult.DidNotDelete;
            }
            if (!WaitForConnectionInBudget() && !P4.IsLoggedOut)
            {
                if (!P4Settings.AlwaysCheckServer)
                {
                    return AssetDeleteResult.DidNotDelete;
                }
                RefuseMoveDelete("delete", assetPath);
                return AssetDeleteResult.FailedDelete;
            }

            if (!ConfirmNotLocked("delete", assetPath))
            {
                return AssetDeleteResult.FailedDelete;
            }
            P4Ops.RecordDelete(assetPath);
            return AssetDeleteResult.DidNotDelete;
        }

        // Counts towards the operation's move/delete budget.
        private static bool WaitForConnectionInBudget()
        {
            var clock = Stopwatch.StartNew();
            var wait = Mathf.Min(P4Timeouts.k_ConnectionWaitMs, P4Locks.BurstRemainingMs(P4Settings.MoveDeleteBudgetMs));
            bool connected = P4.WaitForConnection(wait);
            P4Locks.SpendBurst(clock.ElapsedMilliseconds);
            return connected;
        }

        /// <summary>
        /// Returns false if someone else has the asset, its .meta or anything in the folder locked. If the server
        /// doesn't answer and the cache shows no lock, the user decides. With Always Check the Server, only the server
        /// decides, and no answer refuses the whole operation.
        /// </summary>
        private static bool ConfirmNotLocked(string verb, string assetPath)
        {
            bool strict = P4Settings.AlwaysCheckServer;
            if (strict && (P4.IsLoggedOut || P4Locks.BurstUnconfirmedChoice == false))
            {
                RefuseMoveDelete(verb, assetPath);
                return false;
            }
            var locks = P4Locks.FindLocks(assetPath, P4Settings.MoveDeleteBudgetMs, out bool confirmed, useCache: !strict);
            if (locks.Count == 0)
            {
                if (confirmed)
                {
                    return true;
                }
                if (strict)
                {
                    RefuseMoveDelete(verb, assetPath);
                    return false;
                }
                return AskUnconfirmed(verb, assetPath);
            }

            Debug.LogWarning(P4LockDialogs.MoveDeleteLine(verb, assetPath, locks));
            if (EditorUtility.DisplayDialog(P4LockDialogs.Title(verb, locks),
                    P4LockDialogs.MoveDeleteMessage(verb, assetPath, locks),
                    P4LockDialogs.k_CopyListButton, P4LockDialogs.k_OkButton))
            {
                EditorGUIUtility.systemCopyBuffer = P4LockDialogs.CopyText(locks);
            }
            return false;
        }

        // Always Check the Server: no answer, so the move or delete is cancelled. One dialog per operation (the rest of
        // its assets are refused without asking again), one Console line per asset.
        private static void RefuseMoveDelete(string verb, string assetPath)
        {
            var outcome = LiveCheck.MoveDeleteOutcome(verb);
            Debug.LogWarning(LiveCheck.Line(outcome, assetPath));
            P4Locks.BurstRemainingMs(P4Settings.MoveDeleteBudgetMs); // makes sure the choice is reset after this operation
            if (P4Locks.BurstUnconfirmedChoice == false)
            {
                return;
            }
            P4Locks.BurstUnconfirmedChoice = false;
            EditorUtility.DisplayDialog(LiveCheck.k_Title,
                LiveCheck.Message(outcome, new[] { assetPath }, P4.IsLoggedOut ? P4.LoggedOutReason() : null),
                P4LockDialogs.k_OkButton);
        }

        // Asks once per operation, so moving 20 assets shows one dialog. Closing it cancels.
        private static bool AskUnconfirmed(string verb, string assetPath)
        {
            if (P4Locks.BurstUnconfirmedChoice.HasValue)
            {
                return P4Locks.BurstUnconfirmedChoice.Value;
            }
            bool goAhead = EditorUtility.DisplayDialog(P4LockDialogs.k_UnconfirmedTitle,
                P4LockDialogs.UnconfirmedMessage(verb, assetPath, P4.IsLoggedOut ? P4.LoggedOutReason() : null),
                P4LockDialogs.UnconfirmedButton(verb), "Cancel");
            P4Locks.BurstUnconfirmedChoice = goAhead;
            return goAhead;
        }
    }
}
