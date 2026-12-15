using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// Cache of the files open in this workspace. Refreshed after each operation, on focus and at a regular interval.
    /// </summary>
    [InitializeOnLoad]
    internal static class P4Status
    {
        private static Dictionary<string, OpenedFile> s_Opened = NewMap();
        private static volatile bool s_RefreshQueued;
        private static readonly P4RefreshThrottle s_Throttle = new P4RefreshThrottle();

        // Rechecks the login on focus while logged out.
        private static readonly P4RefreshThrottle s_LoginThrottle = new P4RefreshThrottle();

        /// <summary>Raised on the main thread when the cache changes.</summary>
        internal static event Action Changed;

        /// <summary>Files open in this workspace.</summary>
        internal static IEnumerable<OpenedFile> Opened => s_Opened.Values;

        /// <summary>Number of files open in this workspace.</summary>
        internal static int OpenedCount => s_Opened.Count;

        private static Dictionary<string, OpenedFile> NewMap() =>
            new Dictionary<string, OpenedFile>(StringComparer.OrdinalIgnoreCase);

        static P4Status()
        {
            // Refreshes status when it finishes.
            EditorApplication.delayCall += () =>
            {
                if (P4Settings.Enabled && !Application.isBatchMode)
                {
                    _ = P4.Available;
                }
            };

            // Runs on every editor update, so keep it cheap until a refresh is due.
            EditorApplication.update += () =>
            {
                if (P4.IsLoggedOut)
                {
                    // While logged out, only run a login recheck that's still pending.
                    if (s_LoginThrottle.Tick(EditorApplication.timeSinceStartup, P4Timeouts.k_LoginRetrySeconds, int.MaxValue) &&
                        UnityEditorInternal.InternalEditorUtility.isApplicationActive && P4Settings.Enabled &&
                        !Application.isBatchMode)
                    {
                        P4.RecheckLogin();
                    }
                    return;
                }
                if (!s_Throttle.Tick(EditorApplication.timeSinceStartup, P4Settings.FocusRefreshSeconds,
                        P4Settings.PeriodicRefreshSeconds))
                {
                    return;
                }
                if (UnityEditorInternal.InternalEditorUtility.isApplicationActive && P4Settings.Enabled &&
                    !Application.isBatchMode && P4.Available)
                {
                    Refresh();
                }
            };

            EditorApplication.focusChanged += focused =>
            {
                if (!focused)
                {
                    s_Throttle.OnFocusLost();
                    s_LoginThrottle.OnFocusLost();
                    return;
                }
                if (!P4Settings.Enabled || Application.isBatchMode)
                {
                    return;
                }
                if (P4.Available)
                {
                    // If the last refresh was too recent, this leaves one pending for the update handler.
                    if (s_Throttle.OnFocusGained(EditorApplication.timeSinceStartup, P4Settings.FocusRefreshSeconds))
                    {
                        Refresh();
                    }
                }
                // The user may have just logged in with P4V.
                else if (P4.IsLoggedOut)
                {
                    s_LoginThrottle.OnRefreshed(P4.LastCheckTime);
                    if (s_LoginThrottle.OnFocusGained(EditorApplication.timeSinceStartup, P4Timeouts.k_LoginRetrySeconds))
                    {
                        P4.RecheckLogin();
                    }
                }
                // Retry a failed connection.
                else if (P4.HasFailed &&
                         EditorApplication.timeSinceStartup - P4.LastCheckTime > P4Timeouts.k_ReconnectRetrySeconds)
                {
                    P4.Reconnect();
                }
            };
        }

        /// <summary>Gets the p4 action if the asset is open in this workspace.</summary>
        internal static bool TryGetAction(string assetPath, out string action)
        {
            action = null;
            if (string.IsNullOrEmpty(assetPath) || !s_Opened.TryGetValue(assetPath, out var f))
            {
                return false;
            }
            action = f.Action;
            return true;
        }

        /// <summary>Refreshes in the background. Not throttled, and repeated calls are merged into one.</summary>
        internal static void Refresh()
        {
            if (!P4Settings.Active)
            {
                if (s_Opened.Count > 0)
                {
                    Apply(NewMap());
                }
                return;
            }
            if (s_RefreshQueued)
            {
                return; // the queued refresh will pick this up
            }
            s_RefreshQueued = true;
            s_Throttle.OnRefreshed(EditorApplication.timeSinceStartup);

            Dictionary<string, OpenedFile> result = null;
            Dictionary<string, string> locks = null;
            Dictionary<string, string> others = null;
            var myClient = P4.MyClient;
            bool allCheckouts = P4Settings.SaveBlock == P4SaveBlockMode.AnyCheckout;

            P4Queue.Enqueue("Refresh status", ctx =>
            {
                s_RefreshQueued = false; // later changes need their own refresh

                // "Any checkout" needs all checkouts, which include the locks.
                var lr = ctx.Run((allCheckouts ? "opened -a " : "opened -x ") + P4.ProjectSpec, ztag: true);
                if (lr.Cancelled)
                {
                    return; // a reload started and will redo this
                }
                if (lr.ExitCode == 0 || P4.Problems(lr).Count == 0)
                {
                    if (allCheckouts)
                    {
                        P4Locks.ParseAll(lr.Output, myClient, out locks, out others);
                    }
                    else
                    {
                        locks = P4Locks.Parse(lr.Output, myClient);
                    }
                }

                var r = ctx.Run("fstat -Ro -T depotFile,clientFile,action,change,movedFile,haveRev,headRev " + P4.ProjectSpec, ztag: true);
                if (r.Cancelled || (r.ExitCode != 0 && r.Output.Length == 0))
                {
                    return; // keep the old state
                }

                var map = NewMap();
                foreach (var rec in P4.ParseZtag(r.Output))
                {
                    if (!rec.TryGetValue("clientFile", out var local) || !rec.TryGetValue("action", out var action))
                    {
                        continue;
                    }
                    var asset = P4.ToAssetPath(local);
                    if (asset == null)
                    {
                        continue;
                    }
                    rec.TryGetValue("depotFile", out var depot);
                    rec.TryGetValue("change", out var change);
                    rec.TryGetValue("movedFile", out var movedFile);
                    rec.TryGetValue("haveRev", out var haveRev);
                    rec.TryGetValue("headRev", out var headRev);
                    map[asset] = new OpenedFile
                    {
                        AssetPath = asset,
                        DepotFile = depot,
                        Action = action,
                        Change = change,
                        MovedFile = movedFile,
                        HaveRev = haveRev,
                        HeadRev = headRev,
                    };
                }
                result = map;
            }, () =>
            {
                if (locks != null)
                {
                    P4Locks.Apply(locks, others);
                }
                if (result != null)
                {
                    Apply(result);
                }
            }, holdReloads: false); // redone after a reload
        }

        private static void Apply(Dictionary<string, OpenedFile> map)
        {
            s_Opened = map;
            EditorApplication.RepaintProjectWindow();
            Changed?.Invoke();
        }
    }
}
