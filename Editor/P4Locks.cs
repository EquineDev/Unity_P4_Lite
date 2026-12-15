using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;

namespace P4Lite.Editor
{
    /// <summary>
    /// Tracks files that other users have locked. Asks the server within a time limit and falls back to a cache
    /// that's refreshed in the background.
    /// </summary>
    internal static class P4Locks
    {
        // Depot path to "user@workspace" for files locked by someone else.
        private static Dictionary<string, string> s_Cache = NewMap();

        // Same for every file open in another workspace. Only filled when the save setting is "Any checkout".
        private static Dictionary<string, string> s_Others = NewMap();

        // All assets in one move or delete share a time budget, which resets on the next editor tick.
        private static int s_BurstSpentMs;
        private static bool s_BurstResetScheduled;

        // The answer to the "couldn't check for locks" question, so it's asked once per operation.
        private static bool? s_BurstUnconfirmedChoice;

        /// <summary>
        /// The user's answer to going ahead without a lock check, or null if not asked yet.
        /// Resets on the next editor tick.
        /// </summary>
        internal static bool? BurstUnconfirmedChoice
        {
            get => s_BurstUnconfirmedChoice;
            set => s_BurstUnconfirmedChoice = value;
        }

        /// <summary>Time left for the current move or delete, in ms. Resets on the next editor tick.</summary>
        internal static int BurstRemainingMs(int budgetMs)
        {
            if (!s_BurstResetScheduled)
            {
                s_BurstResetScheduled = true;
                EditorApplication.delayCall += () =>
                {
                    s_BurstSpentMs = 0;
                    s_BurstUnconfirmedChoice = null;
                    s_BurstResetScheduled = false;
                };
            }
            return Math.Max(0, budgetMs - s_BurstSpentMs);
        }

        /// <summary>Takes time off the current operation's budget.</summary>
        internal static void SpendBurst(long elapsedMs)
        {
            s_BurstSpentMs += (int)elapsedMs;
        }

        private static Dictionary<string, string> NewMap() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Replaces the caches and repaints the Project window. Main thread only.</summary>
        internal static void Apply(Dictionary<string, string> map, Dictionary<string, string> others = null)
        {
            s_Cache = map;
            s_Others = others ?? NewMap();
            EditorApplication.RepaintProjectWindow();
        }

        /// <summary>
        /// Splits <c>p4 -ztag opened -a</c> output into locks and all checkouts, leaving out <paramref
        /// name="myClient"/>. Thread-safe.
        /// </summary>
        internal static void ParseAll(string output, string myClient, out Dictionary<string, string> locks,
            out Dictionary<string, string> others)
        {
            locks = NewMap();
            others = NewMap();
            foreach (var o in P4Ops.ParseOpenedByOthers(output, myClient))
            {
                var who = $"{o.User}@{o.Client}";
                if (o.ExclusiveLock)
                {
                    locks[o.DepotFile] = who;
                }
                others[o.DepotFile] = others.TryGetValue(o.DepotFile, out var earlier) ? earlier + ", " + who : who;
            }
        }

        /// <summary>
        /// Looks up who else has the asset open. Always false unless the save setting is "Any checkout".
        /// </summary>
        internal static bool OpenedByOthers(string assetPath, out string who)
        {
            who = null;
            var depot = ToDepot(assetPath);
            return depot != null && s_Others.TryGetValue(depot, out who);
        }

        /// <summary>
        /// Parses <c>p4 -ztag opened -x</c> output into depot path and "user@workspace", leaving out <paramref
        /// name="myClient"/>. Thread-safe.
        /// </summary>
        internal static Dictionary<string, string> Parse(string output, string myClient)
        {
            var map = NewMap();
            foreach (var rec in P4.ParseZtag(output))
            {
                if (!rec.TryGetValue("depotFile", out var depot))
                {
                    continue;
                }
                rec.TryGetValue("client", out var client);
                rec.TryGetValue("user", out var user);
                if (string.Equals(client, myClient, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                map[depot] = $"{user}@{client}";
            }
            return map;
        }

        /// <summary>Number of files locked by someone else.</summary>
        internal static int LockedCount => s_Cache.Count;

        /// <summary>Asset path to depot path, or null if the depot root is unknown.</summary>
        internal static string ToDepot(string assetPath) =>
            P4.DepotRoot == null ? null : P4.DepotRoot + "/" + P4.Escape(assetPath);

        /// <summary>Looks up who has the asset locked, from the cache.</summary>
        internal static bool LockedBy(string assetPath, out string who)
        {
            who = null;
            var depot = ToDepot(assetPath);
            return depot != null && s_Cache.TryGetValue(depot, out who);
        }

        /// <summary>
        /// Finds files in this asset (with its .meta and folder contents) that someone else has locked. If the server
        /// doesn't answer within the budget, <paramref name="confirmed"/> is false and the result comes from the cache,
        /// or is empty when <paramref name="useCache"/> is false (<see cref="P4Settings.AlwaysCheckServer"/>).
        /// </summary>
        internal static List<HeldFile> FindLocks(string assetPath, int budgetMs, out bool confirmed, bool useCache = true)
        {
            confirmed = false;
            var budget = BurstRemainingMs(budgetMs);
            if (budget >= P4Timeouts.k_LockCheckMinMs)
            {
                var clock = Stopwatch.StartNew();
                var r = P4.Run("opened -x", P4.Specs(new[] { assetPath }), ztag: true, timeoutMs: budget);
                SpendBurst(clock.ElapsedMilliseconds);

                if (LiveCheck.Answered(r) && P4.MyClient != null)
                {
                    confirmed = true;
                    return Describe(Parse(r.Output, P4.MyClient));
                }
            }
            return useCache ? FromCache(assetPath) : new List<HeldFile>(); // server too slow
        }

        /// <summary>
        /// Asks the server who else has these assets (and their .meta files) exclusively locked, waiting at most
        /// <paramref name="timeoutMs"/> on the calling thread. Returns asset path to "user@workspace", or null if the
        /// server didn't answer. Never uses the cache.
        /// </summary>
        internal static Dictionary<string, string> LiveLocks(IReadOnlyList<string> assetPaths, int timeoutMs)
        {
            var r = P4.Run("opened -x", P4.Specs(assetPaths), ztag: true, timeoutMs: timeoutMs);
            if (!LiveCheck.Answered(r) || P4.MyClient == null || P4.DepotRoot == null)
            {
                return null; // no answer, or no way to match the answer to the assets
            }
            var locks = Parse(r.Output, P4.MyClient);
            var held = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var asset in assetPaths)
            {
                var depot = ToDepot(asset);
                if (depot != null && (locks.TryGetValue(depot, out var who) || locks.TryGetValue(depot + ".meta", out who)))
                {
                    held[asset] = who;
                }
            }
            return held;
        }

        private static List<HeldFile> FromCache(string assetPath)
        {
            var depot = ToDepot(assetPath);
            if (depot == null)
            {
                return new List<HeldFile>();
            }
            var folderPrefix = depot + "/";
            return Describe(s_Cache
                .Where(kv => kv.Key.Equals(depot, StringComparison.OrdinalIgnoreCase) ||
                             kv.Key.Equals(depot + ".meta", StringComparison.OrdinalIgnoreCase) ||
                             kv.Key.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(kv => kv.Key, kv => kv.Value));
        }

        private static List<HeldFile> Describe(Dictionary<string, string> locks)
        {
            return locks
                .Select(kv => new HeldFile { AssetPath = P4.ShortName(kv.Key), Who = kv.Value, Exclusive = true })
                .OrderBy(f => f.AssetPath, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
