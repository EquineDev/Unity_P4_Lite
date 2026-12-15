using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>User operations. They return immediately and run p4 on the background queue.</summary>
    internal static class P4Ops
    {
        /// <summary>Maximum number of files listed in a dialog.</summary>
        internal const int k_MaxDialogLines = 10;

        /// <summary>Maximum number of files listed in a Console message.</summary>
        internal const int k_MaxConsoleLines = 50;

        /// <summary>Failed submit dialog: opens the changelist in P4V.</summary>
        internal const string k_OpenP4VButton = "Open P4V, I'll Fix This";

        /// <summary>Failed submit dialog: closes it and leaves the changelist pending.</summary>
        internal const string k_KeepPendingButton = "OK, I Know What I'm Doing";

        // "//depot/x - must sync/resolve #N before submitting", from p4 edit on an older revision.
        private static readonly Regex s_MustSync = new Regex(@"(//[^\r\n]+?) - must sync/resolve #(\d+)", RegexOptions.Compiled);

        // A local path inside a p4 message: "C:\…", "C:/…" or "/…", but not "//depot".
        private static readonly Regex s_LocalPathInLine = new Regex(@"(?:\b[A-Za-z]:[\\/]|(?<=\s)/(?!/)).*$");

        // Files p4 sync left alone. The wording varies by server version, so match loosely.
        private static readonly Regex s_SyncSkipped = new Regex(
            @"is opened|can't clobber|can't be replaced|not being changed", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Checks files out. With <paramref name="checkLatest"/>, it first looks for newer versions and for checkouts
        /// by other users, and asks if it finds any. Files locked by someone else are never checked out.
        /// </summary>
        internal static void CheckOut(IEnumerable<string> assetPaths, bool includeMeta = true, string failHint = null,
            bool checkLatest = true)
        {
            var paths = assetPaths.ToList();
            var specs = P4.Specs(paths, includeMeta);
            if (!checkLatest)
            {
                P4Queue.Enqueue("Check out", ctx => Edit(ctx, specs, failHint), P4Status.Refresh, files: paths);
                return;
            }

            var myClient = P4.MyClient; // read on the main thread
            bool strict = P4Settings.AlwaysCheckServer;
            bool answered = false;
            List<StaleFile> stale = null;
            List<OtherOpen> others = null;
            P4Queue.Enqueue("Check out", ctx =>
            {
                answered = Check(ctx, specs, myClient, strict, out stale, out others);
                if (strict && !answered)
                {
                    return; // refused in onDone
                }
                if (stale.Count == 0 && others.Count == 0)
                {
                    Edit(ctx, specs, failHint);
                }
            }, () =>
            {
                if (strict && !answered)
                {
                    RefuseCheckOut(paths);
                    return;
                }
                stale = stale ?? new List<StaleFile>();
                others = others ?? new List<OtherOpen>();
                if (stale.Count == 0 && others.Count == 0)
                {
                    P4Status.Refresh();
                    return;
                }
                var locks = others.Where(o => o.ExclusiveLock)
                    .Select(o => new HeldFile { AssetPath = P4.ShortName(o.DepotFile), Who = $"{o.User}@{o.Client}", Exclusive = true })
                    .ToList();
                if (locks.Count == 0)
                {
                    AskBeforeCheckOut(specs, stale, others, failHint, lockedSection: null);
                    return;
                }
                CheckOutUnlocked(paths, includeMeta, stale, others, locks, failHint);
            }, files: paths);
        }

        /// <summary>
        /// Checks out a Timeline or prefab on its first change (<see cref="P4FirstEdit"/>). Same checks as Check Out, but the
        /// dialogs warn that getting latest discards the change.
        /// </summary>
        internal static void CheckOutOnFirstEdit(string assetPath)
        {
            var paths = new List<string> { assetPath };
            var specs = P4.Specs(paths, includeMeta: false); // an edit never changes the .meta
            var myClient = P4.MyClient; // read on the main thread
            bool strict = P4Settings.AlwaysCheckServer;
            bool answered = false;
            List<StaleFile> stale = null;
            List<OtherOpen> others = null;
            P4Queue.Enqueue("Check out", ctx =>
            {
                answered = Check(ctx, specs, myClient, strict, out stale, out others);
                if (strict && !answered)
                {
                    return;
                }
                if (stale.Count == 0 && others.Count == 0)
                {
                    Edit(ctx, specs, failHint: null);
                }
            }, () =>
            {
                // This check is only early warning: no dialog while editing, the save checks again.
                if (strict && !answered)
                {
                    Debug.LogWarning(LiveCheck.Line("Not checked out yet; saving checks again.", assetPath));
                    P4Status.Refresh();
                    return;
                }
                stale = stale ?? new List<StaleFile>();
                others = others ?? new List<OtherOpen>();
                switch (FirstEditCheckOut.Result(stale, others, IsReadOnly(assetPath)))
                {
                    case FirstEditResult.Locked:
                        var who = FirstEditCheckOut.LockHolder(others);
                        Debug.LogWarning(FirstEditCheckOut.LockedLine(assetPath, who));
                        P4LockNotice.MarkTold(new[] { assetPath }); // a later save won't repeat it
                        EditorUtility.DisplayDialog(FirstEditCheckOut.LockedTitle(assetPath, who),
                            FirstEditCheckOut.LockedMessage(assetPath, who), P4LockDialogs.k_OkButton);
                        break;
                    case FirstEditResult.Ask:
                        AskBeforeCheckOut(specs, stale, others, failHint: null, lockedSection: null,
                            staleNote: FirstEditCheckOut.StaleNote(assetPath));
                        return; // that job refreshes status
                }
                P4Status.Refresh();
            }, files: paths);
        }

        /// <summary>
        /// Runs Check Out's two server checks. Returns true if both answered. With <paramref name="strict"/> (<see
        /// cref="P4Settings.AlwaysCheckServer"/>) they get <see cref="P4Timeouts.k_LiveCheckOutMs"/>, and without a
        /// known workspace there's no answer, because our own checkouts couldn't be told apart. Thread-safe.
        /// </summary>
        private static bool Check(P4Context ctx, List<string> specs, string myClient, bool strict,
            out List<StaleFile> stale, out List<OtherOpen> others)
        {
            var timeoutMs = strict ? P4Timeouts.k_LiveCheckOutMs : P4Timeouts.k_DefaultCommandMs;
            stale = FindStale(ctx, specs, timeoutMs, out bool staleAnswered);
            if (strict && !staleAnswered)
            {
                others = new List<OtherOpen>();
                return false;
            }
            others = FindOpenedByOthers(ctx, specs, myClient, timeoutMs, out bool othersAnswered);
            return staleAnswered && othersAnswered && myClient != null;
        }

        // Always Check the Server: the checks didn't answer, so nothing is checked out.
        private static void RefuseCheckOut(List<string> paths)
        {
            foreach (var p in paths)
            {
                Debug.LogWarning(LiveCheck.Line(LiveCheck.k_NotCheckedOut, p));
            }
            EditorUtility.DisplayDialog(LiveCheck.k_Title,
                LiveCheck.Message(LiveCheck.k_NotCheckedOut, paths, P4.IsLoggedOut ? P4.LoggedOutReason() : null),
                P4LockDialogs.k_OkButton);
            P4Status.Refresh();
        }

        // Leaves out the locked files, says who has them and checks out the rest.
        private static void CheckOutUnlocked(List<string> paths, bool includeMeta, List<StaleFile> stale,
            List<OtherOpen> others, List<HeldFile> locks, string failHint)
        {
            foreach (var l in locks)
            {
                Debug.LogWarning(P4LockDialogs.CheckOutLine(l));
            }
            var leftOut = P4LockDialogs.LockedAssets(paths, P4Locks.ToDepot, AssetDatabase.IsValidFolder, others);
            var rest = paths.Where(p => !leftOut.Contains(p)).ToList();
            var leftOutDepots = new HashSet<string>(leftOut.Select(P4Locks.ToDepot).Where(d => d != null)
                .SelectMany(d => new[] { d, d + ".meta" }), StringComparer.OrdinalIgnoreCase);
            var restStale = stale.Where(s => !leftOutDepots.Contains(s.DepotFile)).ToList();
            var restOthers = others.Where(o => !o.ExclusiveLock && !leftOutDepots.Contains(o.DepotFile)).ToList();

            if (rest.Count > 0 && (restStale.Count > 0 || restOthers.Count > 0))
            {
                AskBeforeCheckOut(P4.Specs(rest, includeMeta), restStale, restOthers, failHint,
                    P4LockDialogs.LockedSection(locks, rest.Count));
                return;
            }

            if (EditorUtility.DisplayDialog(P4LockDialogs.Title("check out", locks), P4LockDialogs.CheckOutMessage(locks, rest.Count),
                    P4LockDialogs.k_CopyListButton, P4LockDialogs.k_OkButton))
            {
                EditorGUIUtility.systemCopyBuffer = P4LockDialogs.CopyText(locks);
            }
            if (rest.Count > 0)
            {
                var specs = P4.Specs(rest, includeMeta);
                P4Queue.Enqueue("Check out", ctx => Edit(ctx, specs, failHint), P4Status.Refresh, files: rest);
            }
            else
            {
                P4Status.Refresh();
            }
        }

        // Asks before checking out files that are out of date or open elsewhere. lockedSection lists the locked files
        // that were left out. staleNote is added to the out of date section.
        private static void AskBeforeCheckOut(List<string> specs, List<StaleFile> stale, List<OtherOpen> others, string failHint,
            string lockedSection, string staleNote = null)
        {
            var sections = new List<string>();
            if (lockedSection != null)
            {
                sections.Add(lockedSection);
            }
            if (stale.Count > 0)
            {
                sections.Add("Not the latest version (someone has submitted newer versions):\n\n" +
                             DescribeStale(stale) + "\n\n" +
                             "If you edit your older copy, you'll have to resolve at check-in. For scenes, prefabs and " +
                             "binaries that usually means throwing away one side's work." +
                             (staleNote != null ? "\n\n" + staleNote : ""));
            }
            if (others.Count > 0)
            {
                sections.Add("Checked out by someone else:\n\n" + DescribeOthers(others) + "\n\n" +
                             "If you both change the same file, one of you will have to merge (resolve) at check-in.");
            }
            var message = string.Join("\n\n", sections);

            bool getLatest;
            if (stale.Count > 0)
            {
                var title = others.Count > 0 ? "P4: before you check out" : "P4: not the latest version";
                var choice = EditorUtility.DisplayDialogComplex(title, message,
                    "Get Latest & Check Out", "Cancel", "Check Out Anyway");
                if (choice == 1)
                {
                    return;
                }
                getLatest = choice == 0;
            }
            else
            {
                if (!EditorUtility.DisplayDialog("P4: checked out by someone else", message, "Check Out Anyway", "Cancel"))
                {
                    return;
                }
                getLatest = false;
            }

            var staleDepot = stale.Select(s => s.DepotFile).ToList();
            if (getLatest)
            {
                AssetDatabase.DisallowAutoRefresh();
            }

            P4Queue.Enqueue(getLatest ? "Get latest & check out" : "Check out", ctx =>
            {
                // sync never overwrites writable files; it reports "can't clobber" instead.
                if (getLatest)
                {
                    P4.Report(ctx.Run("sync", staleDepot), "Get latest");
                }
                Edit(ctx, specs, failHint);
            }, () =>
            {
                if (getLatest)
                {
                    AssetDatabase.AllowAutoRefresh();
                    AssetDatabase.Refresh();
                }
                P4Status.Refresh();
            }, files: specs, onCancelled: () =>
            {
                if (getLatest)
                {
                    AssetDatabase.AllowAutoRefresh();
                }
            });
        }

        /// <summary>Runs p4 edit and warns about files checked out at an older revision. Thread-safe.</summary>
        private static void Edit(P4Context ctx, List<string> specs, string failHint)
        {
            var r = ctx.Run("edit", specs);
            // After a login error, P4Queue lists the files instead.
            if (!P4.Report(r, "Check out") && failHint != null && !r.LoginError)
            {
                Debug.LogError("[P4] " + failHint);
            }
            var behind = ParseMustSync(r);
            if (behind.Count > 0)
            {
                Debug.LogWarning("[P4] Checked out an older version; you'll need to resolve at check-in:\n" + DescribeStale(behind));
            }
        }

        // Out of date files

        /// <summary>Finds files with a newer revision on the server. Thread-safe.</summary>
        private static List<StaleFile> FindStale(P4Context ctx, List<string> specs, int timeoutMs, out bool answered)
        {
            var r = ctx.Run("fstat -T depotFile,haveRev,headRev,headAction,action", specs, ztag: true,
                timeoutMs: timeoutMs);
            answered = LiveCheck.Answered(r);
            var stale = new List<StaleFile>();
            foreach (var rec in P4.ParseZtag(r.Output))
            {
                if (rec.ContainsKey("action"))
                {
                    continue; // already checked out
                }
                if (!rec.TryGetValue("headRev", out var head))
                {
                    continue; // not in the depot
                }
                if (!rec.TryGetValue("depotFile", out var depot))
                {
                    continue;
                }
                rec.TryGetValue("haveRev", out var have);
                rec.TryGetValue("headAction", out var headAction);
                bool deleted = headAction != null && headAction.Contains("delete");
                if (have == head && !deleted)
                {
                    continue;
                }
                stale.Add(new StaleFile
                {
                    DepotFile = depot,
                    HaveRev = have,
                    HeadRev = head,
                    DeletedOnServer = deleted,
                    NotSynced = have == null,
                });
            }
            return stale;
        }

        /// <summary>
        /// Reads the "must sync/resolve #N" lines from p4 edit. The save hook uses this because it needs no
        /// extra server call. Thread-safe.
        /// </summary>
        internal static List<StaleFile> ParseMustSync(P4Result r)
        {
            return s_MustSync.Matches(r.Output + "\n" + r.Errors).Cast<Match>()
                .Select(m => new StaleFile { DepotFile = m.Groups[1].Value.Trim(), HeadRev = m.Groups[2].Value })
                .GroupBy(s => s.DepotFile).Select(g => g.First())
                .ToList();
        }

        /// <summary>One line per file, up to <see cref="k_MaxDialogLines"/>.</summary>
        internal static string DescribeStale(List<StaleFile> stale)
        {
            var lines = stale.Take(k_MaxDialogLines).Select(s =>
            {
                var name = P4.ShortName(s.DepotFile);
                if (s.DeletedOnServer)
                {
                    return $"{name}  —  deleted on the server";
                }
                if (s.NotSynced)
                {
                    return $"{name}  —  not synced on your machine (latest is #{s.HeadRev})";
                }
                return s.HaveRev != null ? $"{name}  —  you have #{s.HaveRev}, latest is #{s.HeadRev}"
                                         : $"{name}  —  latest is #{s.HeadRev}";
            });
            return string.Join("\n", lines) +
                   (stale.Count > k_MaxDialogLines ? $"\n… and {stale.Count - k_MaxDialogLines} more" : "");
        }

        // Files open in other workspaces

        /// <summary>
        /// Finds files that other workspaces have open. Errors just mean no warning, unless the caller refuses when
        /// <paramref name="answered"/> is false. Thread-safe, but read <paramref name="myClient"/> on the main thread.
        /// </summary>
        private static List<OtherOpen> FindOpenedByOthers(P4Context ctx, List<string> specs, string myClient,
            int timeoutMs, out bool answered)
        {
            var r = ctx.Run("opened -a", specs, ztag: true, timeoutMs: timeoutMs);
            answered = LiveCheck.Answered(r);
            return ParseOpenedByOthers(r.Output, myClient);
        }

        /// <summary>
        /// Parses <c>p4 -ztag opened -a</c>, leaving out <paramref name="myClient"/>. Exclusive locks come first, then
        /// depot path order. Thread-safe.
        /// </summary>
        internal static List<OtherOpen> ParseOpenedByOthers(string output, string myClient)
        {
            var list = new List<OtherOpen>();
            foreach (var rec in P4.ParseZtag(output))
            {
                if (!rec.TryGetValue("depotFile", out var depot))
                {
                    continue;
                }
                rec.TryGetValue("client", out var client);
                if (string.Equals(client, myClient, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                rec.TryGetValue("user", out var user);
                rec.TryGetValue("type", out var type);
                list.Add(new OtherOpen
                {
                    DepotFile = depot,
                    User = user,
                    Client = client,
                    ExclusiveLock = HasLockModifier(type),
                });
            }
            return list.OrderByDescending(o => o.ExclusiveLock).ThenBy(o => o.DepotFile, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>True for +l file types such as "binary+l" or "text+kl".</summary>
        internal static bool HasLockModifier(string type)
        {
            if (string.IsNullOrEmpty(type))
            {
                return false;
            }
            var plus = type.IndexOf('+');
            return plus >= 0 && type.IndexOf('l', plus + 1) >= 0; // only lowercase l locks
        }

        private static string DescribeOthers(List<OtherOpen> others)
        {
            var lines = others.Take(k_MaxDialogLines).Select(o =>
                $"{P4.ShortName(o.DepotFile)}  —  {o.User}@{o.Client}");
            return string.Join("\n", lines) +
                   (others.Count > k_MaxDialogLines ? $"\n… and {others.Count - k_MaxDialogLines} more" : "");
        }

        // Add and revert

        /// <summary>
        /// Marks assets for add, with .meta files and folder contents. <paramref name="skipLocalOnly"/> leaves
        /// out files in the local-only list.
        /// </summary>
        internal static void Add(IEnumerable<string> assetPaths, bool skipLocalOnly = true)
        {
            var paths = assetPaths.Distinct().ToList();
            var localOnly = skipLocalOnly ? P4LocalOnly.Matcher : LocalOnlyMatcher.Empty; // read on the main thread
            P4Queue.Enqueue("Mark for add", ctx =>
            {
                var files = new List<string>();
                foreach (var p in paths)
                {
                    var local = P4.ToLocal(p);
                    if (Directory.Exists(local))
                    {
                        files.AddRange(Directory.GetFiles(local, "*", SearchOption.AllDirectories));
                    }
                    else if (File.Exists(local))
                    {
                        files.Add(local);
                    }
                    if (P4.NeedsMeta(p) && File.Exists(local + ".meta"))
                    {
                        files.Add(local + ".meta");
                    }
                }
                if (!localOnly.IsEmpty)
                {
                    files.RemoveAll(f => localOnly.IsMatch(P4.ToAssetPath(f)));
                }
                // -f takes file names with @ # % * literally. P4IGNORE still applies.
                P4.Report(ctx.Run("add -f", files), "Mark for add");
            }, P4Status.Refresh, files: paths);
        }

        /// <summary>
        /// Reverts assets and their .meta files. Local changes are lost unless <paramref name="unchangedOnly"/> is
        /// set, so confirm first. <paramref name="then"/> runs on the main thread after the refresh.
        /// </summary>
        internal static void Revert(IEnumerable<string> assetPaths, bool unchangedOnly, Action then = null)
        {
            var paths = assetPaths.ToList();
            var specs = P4.Specs(paths);
            P4Queue.Enqueue("Revert", ctx => P4.Report(ctx.Run(unchangedOnly ? "revert -a" : "revert", specs), "Revert"),
                () =>
                {
                    AssetDatabase.Refresh();
                    P4Status.Refresh();
                    then?.Invoke();
                }, files: paths);
        }

        /// <summary>
        /// Runs <c>revert -a</c> on these assets and logs which ones had changes. Uses <c>fstat -Ro</c> to find those
        /// rather than p4's message text.
        /// </summary>
        internal static void RevertUnchangedFiles(IReadOnlyList<string> assetPaths)
        {
            var paths = assetPaths.Distinct().ToList();
            var specs = P4.Specs(paths);
            var wanted = new HashSet<string>(paths);
            var changed = new List<string>();
            P4Queue.Enqueue("Revert unchanged", ctx =>
            {
                P4.Report(ctx.Run("revert -a", specs), "Revert unchanged");
                var r = ctx.Run("fstat -Ro -T clientFile", specs, ztag: true);
                if (r.Cancelled)
                {
                    return;
                }
                foreach (var rec in P4.ParseZtag(r.Output))
                {
                    if (!rec.TryGetValue("clientFile", out var local))
                    {
                        continue;
                    }
                    var asset = P4.ToAssetPath(local);
                    var owner = asset == null ? null : P4Revert.AssetOf(asset);
                    if (owner != null && wanted.Contains(owner) && !changed.Contains(owner))
                    {
                        changed.Add(owner);
                    }
                }
            }, () =>
            {
                if (changed.Count > 0)
                {
                    Debug.Log("[P4] " + P4Revert.ChangedMessage(changed));
                }
                AssetDatabase.Refresh();
                P4Status.Refresh();
            }, files: paths);
        }

        /// <summary>Reverts every unchanged file in the project.</summary>
        internal static void RevertUnchangedInProject()
        {
            P4Queue.Enqueue("Revert unchanged", ctx => P4.Report(ctx.Run("revert -a " + P4.ProjectSpec), "Revert unchanged"),
                P4Status.Refresh, files: new[] { P4.ProjectFileSpec });
        }

        // Get latest

        /// <summary>Gets latest for the whole project.</summary>
        internal static void GetLatest() => Sync(new List<string> { P4.ProjectFileSpec }, force: false);

        /// <summary>Gets latest for these assets, with .meta files and folder contents.</summary>
        internal static void GetLatest(IEnumerable<string> assetPaths) => Sync(P4.Specs(assetPaths), force: false);

        /// <summary>
        /// Runs <c>p4 sync -f</c>, which overwrites local changes, so confirm first. Checked out files are skipped.
        /// </summary>
        internal static void ForceGetLatest(IEnumerable<string> assetPaths) => Sync(P4.Specs(assetPaths), force: true);

        /// <summary>True for p4 sync output that says a file was skipped.</summary>
        internal static bool IsSyncSkipLine(string line) => s_SyncSkipped.IsMatch(line);

        /// <summary>Saves, syncs with asset imports held off, then refreshes once.</summary>
        private static void Sync(List<string> specs, bool force)
        {
            var title = force ? "Force get latest" : "Get latest";
            // A normal sync is expected to skip writable local-only files.
            var localOnly = force ? LocalOnlyMatcher.Empty : P4LocalOnly.Matcher;
            var depotRoot = P4.DepotRoot;
            AssetDatabase.SaveAssets();
            AssetDatabase.DisallowAutoRefresh(); // import once at the end
            P4Queue.Enqueue(title, ctx =>
            {
                var r = ctx.Run(force ? "sync -f" : "sync", specs, timeoutMs: P4Timeouts.k_LongCommandMs);

                // Skipped files get their own message instead of a raw p4 error.
                var skipped = (r.Output + "\n" + r.Errors).Split('\n')
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0 && IsSyncSkipLine(l))
                    .Distinct().ToList();
                var localOnlySkipped = localOnly.IsEmpty
                    ? new List<string>()
                    : skipped.Where(l => localOnly.IsMatch(AssetPathOfSkipLine(l, depotRoot))).ToList();
                skipped = skipped.Except(localOnlySkipped).ToList();
                var rest = new P4Result
                {
                    ExitCode = r.ExitCode,
                    Output = r.Output,
                    Errors = string.Join("\n", r.Errors.Split('\n').Where(l => !IsSyncSkipLine(l))),
                    LoginError = r.LoginError,
                };
                bool ok = P4.Report(rest, title);

                if (skipped.Count > 0)
                {
                    var hint = force
                        ? "These are checked out, so p4 left them alone. Revert them first if you want the server's version."
                        : "These weren't updated. Files you changed without checking out can't be overwritten: check them out, " +
                          "or use Force Get Latest to replace them with the server's version.";
                    Debug.LogWarning($"[P4] {title}: {skipped.Count} file(s) skipped. {hint}\n" +
                                     string.Join("\n", skipped.Take(k_MaxConsoleLines)) +
                                     (skipped.Count > k_MaxConsoleLines ? $"\n… and {skipped.Count - k_MaxConsoleLines} more" : ""));
                }
                else if (ok)
                {
                    Debug.Log($"[P4] {title} done.");
                }
                if (localOnlySkipped.Count > 0)
                {
                    Debug.Log($"[P4] {title}: left {localOnlySkipped.Count} local-only file(s) as they are.");
                }
            },
            () =>
            {
                AssetDatabase.AllowAutoRefresh();
                AssetDatabase.Refresh();
                P4LocalOnly.MarkDirty(); // the sync may have changed the project's list choice
                P4Status.Refresh();
            }, showProgress: true, files: specs, onCancelled: AssetDatabase.AllowAutoRefresh);
        }

        /// <summary>
        /// Finds the asset path in a "skipped" line from either a local path or a depot path under <paramref
        /// name="depotRoot"/>. Returns null if there isn't one. Thread-safe.
        /// </summary>
        internal static string AssetPathOfSkipLine(string line, string depotRoot)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }
            var text = line.Trim();
            if (text.StartsWith("//", StringComparison.Ordinal))
            {
                var end = text.IndexOf(" - ", StringComparison.Ordinal);
                var depot = end < 0 ? text : text.Substring(0, end);
                var hash = depot.LastIndexOf('#');
                if (hash > 0)
                {
                    depot = depot.Substring(0, hash);
                }
                var prefix = depotRoot == null ? null : depotRoot + "/";
                return prefix != null && depot.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    ? P4.Unescape(depot.Substring(prefix.Length))
                    : null;
            }
            var local = s_LocalPathInLine.Match(text);
            return local.Success ? P4.ToAssetPath(local.Value.Trim()) : null;
        }

        // Move and delete

        /// <summary>Records a move with edit -k and move -k. Unity moves the files itself.</summary>
        internal static void RecordMove(string src, string dst)
        {
            bool isDir = Directory.Exists(P4.ToLocal(src)); // check before Unity moves it
            string s = P4.Escape(P4.ToLocal(src));
            string d = P4.Escape(P4.ToLocal(dst));

            var pairs = new List<(string from, string to)>
            {
                isDir ? (Path.Combine(s, "..."), Path.Combine(d, "...")) : (s, d),
            };
            if (P4.NeedsMeta(src))
            {
                pairs.Add((s + ".meta", d + ".meta"));
            }

            P4Queue.Enqueue("Move", ctx =>
            {
                bool ok = true;
                foreach (var (from, to) in pairs)
                {
                    P4.Report(ctx.Run("edit -k " + P4.Quote(from)), "Move (check out)");
                    ok &= P4.Report(ctx.Run($"move -k {P4.Quote(from)} {P4.Quote(to)}"), "Move");
                }
                if (!ok && !ctx.LoginFailed) // after a login error, P4Queue lists the files
                {
                    Debug.LogError($"[P4] '{src}' was moved to '{dst}' locally but Perforce didn't record it. " +
                                   "Run Reconcile Offline Work on it in P4V.");
                }
            }, P4Status.Refresh, files: new[] { src, dst });
        }

        /// <summary>
        /// Records a delete with delete -k, after reverting any pending change. Unity deletes the files itself.
        /// </summary>
        internal static void RecordDelete(string assetPath)
        {
            var specs = P4.Specs(new[] { assetPath }); // before Unity deletes it
            // So Unity can delete read-only files. The hook has just asked the server, so with Always Check the Server
            // the lock cache has no say.
            MakeWritable(assetPath, useLockCache: !P4Settings.AlwaysCheckServer);

            P4Queue.Enqueue("Delete", ctx =>
            {
                var recs = P4.ParseZtag(ctx.Run("fstat -T depotFile,action,movedFile", specs, ztag: true).Output);
                var opened = recs.Where(r => r.TryGetValue("action", out var a) && a != "delete" && a != "move/delete").ToList();
                var toRevert = opened.Select(r => r["depotFile"]).ToList();
                // Deleting a moved file also has to delete the original depot file.
                var movedFrom = opened.Where(r => r["action"] == "move/add" && r.ContainsKey("movedFile"))
                                      .Select(r => r["movedFile"]).ToList();

                if (toRevert.Count > 0)
                {
                    P4.Report(ctx.Run("revert -k", toRevert), "Delete (clear pending changes)");
                }
                if (!P4.Report(ctx.Run("delete -k", specs.Concat(movedFrom)), "Delete") && !ctx.LoginFailed)
                {
                    Debug.LogError($"[P4] '{assetPath}' was deleted locally but Perforce didn't record it. " +
                                   "Run Reconcile Offline Work on its folder in P4V.");
                }
            }, P4Status.Refresh, files: new[] { assetPath });
        }

        // Submit

        /// <summary>Moves the depot files into a new changelist and submits it.</summary>
        internal static void Submit(IList<string> depotFiles, string description, Action<bool> onFinished)
        {
            var files = depotFiles.ToList();
            SubmitOutcome outcome = null;

            P4Queue.Enqueue("Submit", ctx =>
            {
                // Start from the server's template, which already has Client and User.
                var template = ctx.Run("change -o");
                if (!P4.Report(template, "Submit (changelist template)"))
                {
                    return;
                }
                var head = template.Output.Replace("\r", "");
                var cut = head.IndexOf("\nDescription:", StringComparison.Ordinal);
                if (cut >= 0)
                {
                    head = head.Substring(0, cut + 1);
                }

                var spec = new StringBuilder(head);
                spec.Append("Description:\n");
                foreach (var line in description.Trim().Split('\n'))
                {
                    spec.Append('\t').Append(line.TrimEnd('\r')).Append('\n');
                }
                spec.Append("\nFiles:\n");
                foreach (var f in files)
                {
                    spec.Append('\t').Append(f).Append('\n');
                }

                var created = ctx.Run("change -i", stdin: spec.ToString());
                var m = Regex.Match(created.Output, @"Change (\d+) created");
                if (created.LoginError)
                {
                    return; // P4Queue lists the files
                }
                if (!m.Success)
                {
                    Debug.LogError("[P4] Couldn't create changelist:\n" + (created.Errors + created.Output).Trim());
                    return;
                }
                var change = m.Groups[1].Value;
                outcome = RunSubmit(ctx, change, files);
            },
            () => FinishSubmit(outcome, onFinished), showProgress: true, files: files);
        }

        /// <summary>
        /// Runs <c>p4 submit -c N</c> in the background. If it times out or the connection drops, asks the server with
        /// <c>p4 describe -s -O N</c> whether the submit went through. -O also finds renumbered changelists.
        /// </summary>
        private static SubmitOutcome RunSubmit(P4Context ctx, string change, IList<string> files)
        {
            var r = ctx.Run("submit -c " + change, timeoutMs: P4Timeouts.k_LongCommandMs);
            if (r.ExitCode == 0)
            {
                var last = r.Output.Trim().Split('\n').LastOrDefault();
                return new SubmitOutcome
                {
                    Change = change,
                    Submitted = true,
                    SuccessMessage = string.IsNullOrEmpty(last) ? $"Submitted change {change}." : last.Trim(),
                };
            }

            if (P4SubmitFailures.MaybeLostConnection(r))
            {
                var d = ctx.Run("describe -s -O " + change, ztag: true);
                P4SubmitFailures.ParseDescribe(d.Output, out var status, out var submittedAs);
                if (status == "submitted")
                {
                    return new SubmitOutcome
                    {
                        Change = change,
                        Submitted = true,
                        SuccessMessage = $"Change {submittedAs ?? change} submitted (confirmed with the server after the " +
                                         "connection dropped).",
                    };
                }
                return new SubmitOutcome
                {
                    Change = change,
                    Failure = P4SubmitFailures.MaybeNotSubmitted(change, files, r, stillPending: status == "pending"),
                };
            }

            return new SubmitOutcome { Change = change, Failure = P4SubmitFailures.Classify(change, files, r) };
        }

        // Main thread. Failed submits are remembered for the check-in window.
        private static void FinishSubmit(SubmitOutcome outcome, Action<bool> onFinished)
        {
            P4Status.Refresh();
            if (outcome == null)
            {
                onFinished?.Invoke(false); // no changelist was created, already logged
                return;
            }
            if (outcome.Submitted)
            {
                P4Settings.ForgetPendingSubmit(outcome.Change);
                Debug.Log("[P4] " + outcome.SuccessMessage);
                onFinished?.Invoke(true);
                return;
            }

            var failure = outcome.Failure;
            P4Settings.RememberPendingSubmit(failure.Change);
            Debug.LogError($"[P4] Submit of changelist {failure.Change} failed; it's left pending. {failure.Message}\n" +
                           failure.Details);
            onFinished?.Invoke(false);
            EditorApplication.delayCall += () => ShowSubmitFailed(failure); // let the check-in window update first
        }

        /// <summary>
        /// Shows why a submit failed and offers to open the changelist in P4V. Closing it
        /// leaves the changelist pending.
        /// </summary>
        internal static void ShowSubmitFailed(SubmitFailure failure)
        {
            var message = $"{failure.Message}\n\n" +
                          $"Changelist {failure.Change} is still pending, with:\n" +
                          P4SubmitFailures.FileList(failure.DepotFiles, "\n") +
                          "\n\nPerforce's full message is in the Console.";
            if (EditorUtility.DisplayDialog($"P4: Submit of changelist {failure.Change} failed", message,
                    k_OpenP4VButton, k_KeepPendingButton))
            {
                P4VLauncher.Open(failure.Change);
            }
        }

        // File helpers

        /// <summary>True if the asset's file exists and is read-only.</summary>
        internal static bool IsReadOnly(string assetPath)
        {
            var local = P4.ToLocal(assetPath);
            return File.Exists(local) && (File.GetAttributes(local) & FileAttributes.ReadOnly) != 0;
        }

        /// <summary>
        /// Clears the read-only flag on an asset, its .meta and any folder contents. Skips files the lock cache says
        /// someone else has locked, and returns false if there were any; pass <paramref name="useLockCache"/> false
        /// when the server has just been asked. Main thread only.
        /// </summary>
        internal static bool MakeWritable(string assetPath, bool useLockCache = true)
        {
            var local = P4.ToLocal(assetPath);
            var files = new List<string>();
            if (Directory.Exists(local))
            {
                files.AddRange(Directory.GetFiles(local, "*", SearchOption.AllDirectories));
            }
            else if (File.Exists(local))
            {
                files.Add(local);
            }
            if (File.Exists(local + ".meta"))
            {
                files.Add(local + ".meta");
            }

            bool all = true;
            foreach (var f in files)
            {
                var attr = File.GetAttributes(f);
                if ((attr & FileAttributes.ReadOnly) == 0)
                {
                    continue;
                }
                var asset = P4.ToAssetPath(f);
                if (useLockCache && asset != null && P4Locks.LockedBy(asset, out var who))
                {
                    Debug.LogWarning($"[P4] Left {asset} read-only: it's locked by {who}.");
                    all = false;
                    continue;
                }
                File.SetAttributes(f, attr & ~FileAttributes.ReadOnly);
            }
            return all;
        }
    }
}
