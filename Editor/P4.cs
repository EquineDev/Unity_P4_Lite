using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>Path helpers, result reporting and the connection check.</summary>
    [InitializeOnLoad]
    internal static class P4
    {
        /// <summary>Full local path of the project folder. Set at load so background jobs can read it.</summary>
        internal static string ProjectRoot { get; }

        static P4()
        {
            ProjectRoot = Path.GetFullPath(Path.GetDirectoryName(Application.dataPath));
            RestoreAfterReload();
        }

        // Harmless p4 messages, e.g. reverting a file that isn't open.
        private static readonly string[] s_BenignMessages =
        {
            "file(s) not opened on this client",
            "file(s) not on client",
            "no such file(s)",
            "file(s) up-to-date",
            "currently opened for",
            "already opened for",
            "can't add existing file",
            "file(s) not opened for edit",
            "file(s) not opened anywhere",
        };

        /// <summary>
        /// Runs p4 on the main thread. Only for the few hook calls that have a time limit.
        /// </summary>
        internal static P4Result Run(string command, IEnumerable<string> fileArgs = null, string stdin = null,
            bool ztag = false, int timeoutMs = P4Timeouts.k_DefaultCommandMs)
        {
            var r = P4Context.Snapshot().Run(command, fileArgs, stdin, ztag, timeoutMs);
            if (r.LoginError)
            {
                ApplyLoginLost(); // now, so the calling hook sees IsLoggedOut
            }
            return r;
        }

        /// <summary>
        /// Logs warnings and errors. Returns false if the command failed. Cancelled commands and login errors
        /// aren't logged here. Thread-safe.
        /// </summary>
        internal static bool Report(P4Result r, string what)
        {
            if (r.Cancelled)
            {
                return false; // whoever cancelled it does the reporting
            }
            if (r.LoginError)
            {
                return false;
            }
            var problems = Problems(r);
            if (problems.Count == 0)
            {
                return true;
            }
            var msg = $"[P4] {what}:\n{string.Join("\n", problems)}";
            if (r.ExitCode != 0)
            {
                Debug.LogError(msg);
                return false;
            }
            Debug.LogWarning(msg); // e.g. "also opened by ..."
            return true;
        }

        /// <summary>The stderr lines that are real errors.</summary>
        internal static List<string> Problems(P4Result r) => r.Errors
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !s_BenignMessages.Any(b => l.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0))
            .ToList();

        /// <summary>Parses <c>p4 -ztag</c> output, one dictionary per record. Thread-safe.</summary>
        internal static List<Dictionary<string, string>> ParseZtag(string output)
        {
            var records = new List<Dictionary<string, string>>();
            Dictionary<string, string> current = null;
            foreach (var raw in output.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length == 0)
                {
                    current = null;
                    continue;
                }
                if (!line.StartsWith("... "))
                {
                    continue;
                }
                var body = line.Substring(4);
                var sp = body.IndexOf(' ');
                var key = sp < 0 ? body : body.Substring(0, sp);
                var val = sp < 0 ? "" : body.Substring(sp + 1);
                if (current == null)
                {
                    current = new Dictionary<string, string>();
                    records.Add(current);
                }
                current[key] = val;
            }
            return records;
        }

        // Paths

        /// <summary>Wraps a string in double quotes.</summary>
        internal static string Quote(string s) => "\"" + s + "\"";

        /// <summary>Escapes Perforce wildcards in a file name. Don't use with "add -f".</summary>
        internal static string Escape(string path) =>
            path.Replace("%", "%25").Replace("@", "%40").Replace("#", "%23").Replace("*", "%2A");

        /// <summary>Asset path to full local path.</summary>
        internal static string ToLocal(string assetPath) => Path.GetFullPath(Path.Combine(ProjectRoot, assetPath));

        /// <summary>Local path to asset path, or null if it's outside the project.</summary>
        internal static string ToAssetPath(string localPath)
        {
            var full = Path.GetFullPath(localPath).Replace('\\', '/');
            var root = ProjectRoot.Replace('\\', '/').TrimEnd('/') + "/";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : null;
        }

        /// <summary>True for anything under Assets/ or Packages/, where Unity keeps a .meta file.</summary>
        internal static bool NeedsMeta(string assetPath) =>
            !assetPath.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) &&
            (assetPath.StartsWith("Assets/") || assetPath.StartsWith("Packages/"));

        /// <summary>Asset paths to escaped p4 file specs, with .meta files. Folders become "folder/...".</summary>
        internal static List<string> Specs(IEnumerable<string> assetPaths, bool includeMeta = true)
        {
            var specs = new List<string>();
            foreach (var p in assetPaths.Distinct())
            {
                var local = ToLocal(p);
                specs.Add(Directory.Exists(local) ? Path.Combine(Escape(local), "...") : Escape(local));
                if (includeMeta && NeedsMeta(p))
                {
                    specs.Add(Escape(local + ".meta"));
                }
            }
            return specs.Distinct().ToList();
        }

        /// <summary>Reverses <see cref="Escape"/>.</summary>
        internal static string Unescape(string path) =>
            path.Replace("%40", "@").Replace("%23", "#").Replace("%2A", "*").Replace("%25", "%");

        /// <summary>Shortens a depot path to "Assets/…" for messages, if the depot root is known.</summary>
        internal static string ShortName(string depotFile)
        {
            var prefix = DepotRoot == null ? null : DepotRoot + "/";
            var name = prefix != null && depotFile.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? depotFile.Substring(prefix.Length) : depotFile;
            return Unescape(name);
        }

        /// <summary>File spec for the whole project, unquoted (for file lists).</summary>
        internal static string ProjectFileSpec => Path.Combine(Escape(ProjectRoot), "...");

        /// <summary>File spec for the whole project, quoted (for command lines).</summary>
        internal static string ProjectSpec => Quote(ProjectFileSpec);

        // Connection

        private enum ConnState
        {
            Unknown,
            Checking,
            Ok,
            Failed,
            LoggedOut,
        }

        private static ConnState s_State = ConnState.Unknown;

        // The running check, or null once its result has been applied.
        private static Task<ConnInfo> s_CheckTask;

        // Last applied result, or the one restored after a script reload.
        private static ConnInfo s_Current;

        // Set for a quiet recheck. If the new result matches it, nothing is logged or refreshed.
        private static ConnInfo s_Baseline;

        // SessionState survives script reloads but not editor restarts.
        private const string k_SessionKey = "P4Lite.Connection.";
        private const string k_SessionStateKey = k_SessionKey + "State";
        private const string k_SessionSummaryKey = k_SessionKey + "Summary";
        private const string k_SessionClientKey = k_SessionKey + "Client";
        private const string k_SessionDepotRootKey = k_SessionKey + "DepotRoot";
        private const string k_SessionPortKey = k_SessionKey + "Port";
        private const string k_SessionUserKey = k_SessionKey + "User";
        private const int k_SessionNone = 0;
        private const int k_SessionOk = 1;
        private const int k_SessionFailed = 2;
        private const int k_SessionLoggedOut = 3;

        /// <summary>Result of a connection check.</summary>
        internal sealed class ConnInfo
        {
            /// <summary>p4 answered, the user is logged in and the project is in the workspace.</summary>
            internal bool Ok;

            /// <summary>The user isn't logged in. Never set together with <see cref="Ok"/>.</summary>
            internal bool LoggedOut;

            /// <summary>The P4PORT in use (our setting or <c>p4 set</c>), or null if unknown.</summary>
            internal string Port;

            /// <summary>The P4USER in use, or null if unknown.</summary>
            internal string User;

            /// <summary>One line for the user: "Connected: user @ server, workspace ws", or what went wrong.</summary>
            internal string Summary;

            /// <summary>Workspace name, or null if the check failed.</summary>
            internal string Client;

            /// <summary>Depot path of the project folder without a trailing slash, or null if unknown.</summary>
            internal string DepotRoot;

            /// <summary>True if both describe the same connection.</summary>
            internal bool SameAs(ConnInfo other) =>
                other != null && Ok == other.Ok && LoggedOut == other.LoggedOut && Summary == other.Summary &&
                Client == other.Client && DepotRoot == other.DepotRoot && Port == other.Port && User == other.User;
        }

        /// <summary>Saves a result in <see cref="SessionState"/> so it survives script reloads.</summary>
        internal static void SaveToSession(ConnInfo info)
        {
            SessionState.SetInt(k_SessionStateKey,
                info.Ok ? k_SessionOk : info.LoggedOut ? k_SessionLoggedOut : k_SessionFailed);
            SessionState.SetString(k_SessionSummaryKey, info.Summary ?? string.Empty);
            SessionState.SetString(k_SessionClientKey, info.Client ?? string.Empty);
            SessionState.SetString(k_SessionDepotRootKey, info.DepotRoot ?? string.Empty);
            SessionState.SetString(k_SessionPortKey, info.Port ?? string.Empty);
            SessionState.SetString(k_SessionUserKey, info.User ?? string.Empty);
        }

        /// <summary>Loads the result saved by <see cref="SaveToSession"/>, or null.</summary>
        internal static ConnInfo LoadFromSession()
        {
            var state = SessionState.GetInt(k_SessionStateKey, k_SessionNone);
            if (state != k_SessionOk && state != k_SessionFailed && state != k_SessionLoggedOut)
            {
                return null;
            }
            string Get(string key)
            {
                var value = SessionState.GetString(key, string.Empty);
                return value.Length == 0 ? null : value;
            }
            return new ConnInfo
            {
                Ok = state == k_SessionOk,
                LoggedOut = state == k_SessionLoggedOut,
                Summary = Get(k_SessionSummaryKey),
                Client = Get(k_SessionClientKey),
                DepotRoot = Get(k_SessionDepotRootKey),
                Port = Get(k_SessionPortKey),
                User = Get(k_SessionUserKey),
            };
        }

        /// <summary>Clears the saved result. Tests only.</summary>
        internal static void ClearSession()
        {
            SessionState.EraseInt(k_SessionStateKey);
            SessionState.EraseString(k_SessionSummaryKey);
            SessionState.EraseString(k_SessionClientKey);
            SessionState.EraseString(k_SessionDepotRootKey);
            SessionState.EraseString(k_SessionPortKey);
            SessionState.EraseString(k_SessionUserKey);
        }

        // Reuse the last result after a script reload so hooks and badges don't wait for a new check, then recheck
        // quietly. Nothing is saved after an editor start.
        private static void RestoreAfterReload()
        {
            if (Application.isBatchMode)
            {
                return;
            }
            var saved = LoadFromSession();
            if (saved == null)
            {
                return;
            }
            SetCurrent(saved);
            if (saved.LoggedOut)
            {
                P4Login.TakeMessage(); // already shown before the reload
            }

            EditorApplication.delayCall += () =>
            {
                if (P4Settings.Enabled && s_State != ConnState.Checking)
                {
                    StartCheck(showChecking: false);
                    if (s_State == ConnState.Ok)
                    {
                        P4Status.Refresh(); // the status cache is lost on reload
                    }
                }
            };
        }

        // Applies a result and keeps P4Login in step with it.
        private static void SetCurrent(ConnInfo info)
        {
            s_Current = info;
            s_State = info.Ok ? ConnState.Ok : info.LoggedOut ? ConnState.LoggedOut : ConnState.Failed;
            ConnectionSummary = info.Summary ?? string.Empty;
            MyClient = info.Client;
            DepotRoot = info.DepotRoot;
            if (info.LoggedOut)
            {
                P4Login.MarkLost();
            }
            else if (info.Ok)
            {
                P4Login.MarkFound();
            }
        }

        /// <summary>Name of this workspace, used to tell our own locks from other people's.</summary>
        internal static string MyClient { get; private set; }

        /// <summary>Depot path of the project folder, e.g. //depot/Game, or null if unknown.</summary>
        internal static string DepotRoot { get; private set; }

        /// <summary>Connection state as one line of text.</summary>
        internal static string ConnectionSummary { get; private set; } = "Not checked yet.";

        /// <summary>True while a connection check is running.</summary>
        internal static bool IsChecking => s_State == ConnState.Checking;

        /// <summary>True if the last connection check failed.</summary>
        internal static bool HasFailed => s_State == ConnState.Failed;

        /// <summary>
        /// True if the user isn't logged in. Only the connection check and Open in P4V run p4 in this state.
        /// </summary>
        internal static bool IsLoggedOut => s_State == ConnState.LoggedOut;

        /// <summary>The P4PORT found by the last check, or null.</summary>
        internal static string Port => s_Current?.Port;

        /// <summary>The P4USER found by the last check, or null.</summary>
        internal static string User => s_Current?.User;

        /// <summary>
        /// True if the last check succeeded. Unlike <see cref="Available"/>, reading this never starts a check.
        /// </summary>
        internal static bool IsConnected => s_State == ConnState.Ok;

        /// <summary><see cref="EditorApplication.timeSinceStartup"/> when the last check started.</summary>
        internal static double LastCheckTime { get; private set; } = -1000;

        /// <summary>True if connected. Starts a background check on first use and never blocks.</summary>
        internal static bool Available
        {
            get
            {
                if (s_State == ConnState.Unknown)
                {
                    Reconnect();
                }
                return s_State == ConnState.Ok;
            }
        }

        /// <summary>Checks the connection again, then refreshes status.</summary>
        internal static void Reconnect() => StartCheck(showChecking: true);

        /// <summary>
        /// Checks quietly whether the user has logged in again. The state stays logged out until the answer
        /// arrives, so hooks don't wait for it.
        /// </summary>
        internal static void RecheckLogin()
        {
            if (IsLoggedOut && s_CheckTask == null)
            {
                StartCheck(showChecking: false);
            }
        }

        // With showChecking false the current state stays in effect until the result arrives.
        private static void StartCheck(bool showChecking)
        {
            s_Baseline = showChecking ? null : s_Current;
            if (showChecking)
            {
                s_State = ConnState.Checking;
                ConnectionSummary = "Checking connection…";
            }
            LastCheckTime = EditorApplication.timeSinceStartup;
            var ctx = P4Context.Snapshot();
            ctx.KillOnReload = true; // the check is redone after a reload
            var task = Task.Run(() => CheckConnection(ctx));
            s_CheckTask = task;
            task.ContinueWith(_ => P4Queue.OnMain(() => ApplyCheck(task)));
        }

        /// <summary>
        /// Waits up to <paramref name="timeoutMs"/> for a running check. For hooks that need an answer now.
        /// </summary>
        internal static bool WaitForConnection(int timeoutMs)
        {
            if (s_State == ConnState.Unknown)
            {
                Reconnect();
            }
            if (s_State == ConnState.Checking && s_CheckTask.Wait(Math.Max(0, timeoutMs)))
            {
                ApplyCheck(s_CheckTask);
            }
            return s_State == ConnState.Ok;
        }

        private static void ApplyCheck(Task<ConnInfo> task)
        {
            if (task != s_CheckTask)
            {
                return; // superseded or already applied
            }
            s_CheckTask = null;
            var info = task.Result;
            if (info == null)
            {
                // Killed by a script reload. That's not a failure, so save nothing and let the new domain recheck.
                if (s_State == ConnState.Checking)
                {
                    s_State = ConnState.Unknown;
                }
                return;
            }
            if (info.LoggedOut && s_Current != null && info.Port == s_Current.Port)
            {
                // Looking up the depot root needs a login. Keep the old one so the lock cache still works.
                info.Client = info.Client ?? s_Current.Client;
                info.DepotRoot = info.DepotRoot ?? s_Current.DepotRoot;
            }
            SetCurrent(info);
            SaveToSession(info);

            // Nothing changed. After a reload, RestoreAfterReload has already started the refresh.
            var baseline = s_Baseline;
            s_Baseline = null;
            if (info.SameAs(baseline))
            {
                return;
            }
            InternalEditorUtility.RepaintAllViews();

            if (info.LoggedOut && !P4Login.MessageShown)
            {
                EditorApplication.delayCall += ShowLoginMessage; // may be inside a save hook, so no dialog yet
            }
            else if (!info.Ok)
            {
                Debug.LogWarning("[P4] P4 Lite is inactive: " + info.Summary);
            }
            else if (VersionControlSettings.mode == "Perforce")
            {
                Debug.LogWarning("[P4] Unity's built-in Perforce integration is also enabled. " +
                                 "Set Project Settings > Version Control > Mode to 'Visible Meta Files' to avoid double handling.");
            }

            P4Status.Refresh();
        }

        // Login

        /// <summary>
        /// Called by <see cref="P4Context.Run"/> when a command fails with a login error, on any thread. Blocks
        /// further p4 commands right away and switches the state on the main thread.
        /// </summary>
        internal static void OnLoginLost()
        {
            P4Login.MarkLost();
            P4Queue.OnMain(ApplyLoginLost);
        }

        // Main thread. Drops any running check, since it may have read the login before it was lost.
        private static void ApplyLoginLost()
        {
            if (IsLoggedOut)
            {
                return;
            }
            s_CheckTask = null;
            s_Baseline = null;
            var info = new ConnInfo
            {
                LoggedOut = true,
                Summary = P4Login.Summary(Port, User),
                Client = MyClient,
                DepotRoot = DepotRoot,
                Port = Port,
                User = User,
            };
            SetCurrent(info);
            SaveToSession(info);
            EditorApplication.delayCall += ShowLoginMessage; // may be inside a save hook, so no dialog yet
            InternalEditorUtility.RepaintAllViews();
            P4Status.Refresh(); // clears the badges and the check-in list

            if (info.User == null)
            {
                RecheckLogin(); // no check has finished yet, and Preferences needs the server and user
            }
        }

        // Skipped if a hook has already shown the message in its own dialog, or if the login is back.
        private static void ShowLoginMessage()
        {
            if (!IsLoggedOut || !P4Login.TakeMessage())
            {
                return;
            }
            Debug.LogWarning("[P4] " + ConnectionSummary);
            if (!Application.isBatchMode)
            {
                EditorUtility.DisplayDialog(P4Login.k_DialogTitle, ConnectionSummary + "\n\n" +
                    "Until then, P4 Lite's menus are greyed out and it runs no Perforce commands. It reconnects when you " +
                    "switch back to Unity.", "OK");
            }
        }

        /// <summary>
        /// Explains why a save, move or delete hook is asking while logged out. Includes the login message if it
        /// hasn't been shown yet, and marks it as shown. Main thread.
        /// </summary>
        internal static string LoggedOutReason()
        {
            if (!P4Login.TakeMessage())
            {
                return "You're logged out of Perforce.";
            }
            Debug.LogWarning("[P4] " + ConnectionSummary);
            return ConnectionSummary;
        }

        // Connection check (background)

        private static ConnInfo Fail(string why) => new ConnInfo { Ok = false, Summary = why };

        /// <summary>
        /// Runs the check. <c>p4 info</c> works without a login, so <c>p4 login -s</c> is needed too. Returns
        /// null if a script reload killed p4.
        /// </summary>
        internal static ConnInfo CheckConnection(P4Context ctx)
        {
            try
            {
                var info = CheckServerAndLogin(ctx);
                return info == null || info.User == null || AddEffectiveSettings(ctx, info) ? info : null;
            }
            catch (Exception e)
            {
                return Fail("Connection check failed: " + e.Message);
            }
        }

        // A ticket is only valid for one server address and user, so read the exact values p4 uses. p4 set is local
        // and works offline. Returns false if a script reload killed p4.
        private static bool AddEffectiveSettings(P4Context ctx, ConnInfo info)
        {
            var set = ctx.Run("set -q", timeoutMs: P4Timeouts.k_ConnectionCheckMs, needsLogin: false);
            if (set.Cancelled)
            {
                return false;
            }
            var vars = P4VLauncher.ParseSet(set.Output);
            string Effective(string setting, string name)
            {
                if (!string.IsNullOrEmpty(setting))
                {
                    return setting;
                }
                return vars.TryGetValue(name, out var value) && value.Length > 0 ? value : null;
            }
            info.Port = Effective(ctx.Port, "P4PORT");
            info.User = Effective(ctx.User, "P4USER") ?? info.User;
            if (info.LoggedOut)
            {
                info.Summary = P4Login.Summary(info.Port, info.User);
            }
            return true;
        }

        // Background. User is only null in a failed result.
        private static ConnInfo CheckServerAndLogin(P4Context ctx)
        {
            var r = ctx.Run("info", ztag: true, timeoutMs: P4Timeouts.k_ConnectionCheckMs, needsLogin: false);
            if (r.Cancelled)
            {
                return null;
            }
            var info = ParseZtag(r.Output).FirstOrDefault();
            if (r.LoginError)
            {
                return new ConnInfo { LoggedOut = true, User = Environment.UserName };
            }
            if (r.ExitCode != 0 || info == null)
            {
                return Fail($"Can't reach Perforce. {r.Errors.Trim()}");
            }

            info.TryGetValue("userName", out var user);
            info.TryGetValue("clientName", out var client);
            info.TryGetValue("clientRoot", out var root);
            info.TryGetValue("serverAddress", out var server);

            // Check the workspace before the login, so a project that isn't in Perforce never asks anyone to log in.
            const string noWorkspace =
                "No P4 workspace (client) set. Set it in Preferences > P4 Lite, or via P4CONFIG/P4CLIENT.";
            if (client == "*unknown*")
            {
                return Fail(noWorkspace);
            }

            if (!string.IsNullOrEmpty(root) && root != "null")
            {
                var normRoot = Path.GetFullPath(root).Replace('\\', '/').TrimEnd('/') + "/";
                var normProj = ProjectRoot.Replace('\\', '/').TrimEnd('/') + "/";
                if (!normProj.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return Fail($"Project isn't under workspace '{client}' root ({root}).");
                }
            }

            // p4 info succeeds without a valid login.
            var loggedOut = new ConnInfo { LoggedOut = true, Client = client, User = user ?? Environment.UserName };
            var login = ctx.Run("login -s", timeoutMs: P4Timeouts.k_ConnectionCheckMs, needsLogin: false);
            if (login.Cancelled)
            {
                return null;
            }
            switch (P4Login.ReadStatus(login))
            {
                case LoginCheck.LoggedOut:
                    return loggedOut;
                case LoginCheck.Unknown:
                    return Fail($"Couldn't check your Perforce login. {(login.Errors + login.Output).Trim()}");
            }
            if (string.IsNullOrEmpty(client))
            {
                return Fail(noWorkspace); // some servers hide details until you're logged in
            }

            // The depot root lets us match cached locks to assets. p4 where needs a
            // login, so it also confirms login -s.
            string depotRoot = null;
            var wr = ctx.Run("where " + ProjectSpec, ztag: true, timeoutMs: P4Timeouts.k_ConnectionCheckMs,
                needsLogin: false);
            if (wr.Cancelled)
            {
                return null;
            }
            if (wr.LoginError)
            {
                return loggedOut;
            }
            var where = ParseZtag(wr.Output).FirstOrDefault(w => !w.ContainsKey("unmap") && w.ContainsKey("depotFile"));
            if (where != null && where["depotFile"].EndsWith("/..."))
            {
                depotRoot = where["depotFile"].Substring(0, where["depotFile"].Length - 4);
            }

            return new ConnInfo
            {
                Ok = true,
                Summary = $"Connected: {user} @ {server}, workspace {client}",
                Client = client,
                DepotRoot = depotRoot,
                User = user ?? Environment.UserName,
            };
        }
    }
}
