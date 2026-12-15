using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// Per-user, per-project settings, stored in EditorPrefs. Main thread only; background jobs
    /// use a <see cref="P4Context"/>.
    /// </summary>
    internal static class P4Settings
    {
        private static string Key(string name) => "P4Lite." + P4.ProjectRoot + "." + name;

        private static string GetString(string name, string defaultValue) => EditorPrefs.GetString(Key(name), defaultValue);
        private static void SetString(string name, string value) => EditorPrefs.SetString(Key(name), value ?? "");
        private static bool GetBool(string name, bool defaultValue) => EditorPrefs.GetBool(Key(name), defaultValue);
        private static void SetBool(string name, bool value) => EditorPrefs.SetBool(Key(name), value);
        private static int GetInt(string name, int defaultValue) => EditorPrefs.GetInt(Key(name), defaultValue);
        private static void SetInt(string name, int value) => EditorPrefs.SetInt(Key(name), value);
        private static void DeleteKey(string name) => EditorPrefs.DeleteKey(Key(name));

        /// <summary>Turns P4 Lite on or off for this project.</summary>
        internal static bool Enabled
        {
            get => GetBool("Enabled", true);
            set => SetBool("Enabled", value);
        }

        /// <summary>The p4 executable, as a name on PATH or a full path.</summary>
        internal static string Executable
        {
            get => GetString("Exe", "p4");
            set => SetString("Exe", string.IsNullOrWhiteSpace(value) ? "p4" : value.Trim());
        }

        /// <summary>P4PORT override. If empty, p4 uses its own settings.</summary>
        internal static string Port
        {
            get => GetString("Port", "");
            set => SetString("Port", value?.Trim());
        }

        /// <summary>P4USER override. If empty, p4 uses its own settings.</summary>
        internal static string User
        {
            get => GetString("User", "");
            set => SetString("User", value?.Trim());
        }

        /// <summary>P4CLIENT override. If empty, p4 uses its own settings.</summary>
        internal static string Client
        {
            get => GetString("Client", "");
            set => SetString("Client", value?.Trim());
        }

        /// <summary>Saved column layout of a check-in window list, as JSON. Empty if there is none.</summary>
        internal static string GetListLayout(string list) => GetString("Layout." + list, "");

        /// <summary>Saves the column layout of a check-in window list.</summary>
        internal static void SetListLayout(string list, string json) => SetString("Layout." + list, json);

        /// <summary>Whether "Pending from failed submits" is expanded.</summary>
        internal static bool FailedSubmitsExpanded
        {
            get => GetBool("FailedSubmitsExpanded", true);
            set => SetBool("FailedSubmitsExpanded", value);
        }

        /// <summary>Check out read-only files when they're saved.</summary>
        internal static bool CheckoutOnSave
        {
            get => GetBool("CheckoutOnSave", true);
            set => SetBool("CheckoutOnSave", value);
        }

        /// <summary>
        /// Which checkouts by other users stop a save. Locked files are always refused. Falls back to the default if
        /// the stored value is no longer valid.
        /// </summary>
        internal static P4SaveBlockMode SaveBlock
        {
            get
            {
                var value = GetInt("SaveBlock", (int)P4SaveBlockMode.ExclusiveOnly);
                return Enum.IsDefined(typeof(P4SaveBlockMode), value) ? (P4SaveBlockMode)value : P4SaveBlockMode.ExclusiveOnly;
            }
            set => SetInt("SaveBlock", (int)value);
        }

        /// <summary>Mark new assets for add.</summary>
        internal static bool AutoAdd
        {
            get => GetBool("AutoAdd", true);
            set => SetBool("AutoAdd", value);
        }

        /// <summary>Record Unity's moves and deletes in Perforce.</summary>
        internal static bool HandleMoveDelete
        {
            get => GetBool("MoveDelete", true);
            set => SetBool("MoveDelete", value);
        }

        /// <summary>Show badges in the Project window.</summary>
        internal static bool ShowOverlays
        {
            get => GetBool("Overlays", true);
            set => SetBool("Overlays", value);
        }

        // Cached because the badges read it on every repaint. Null means not loaded.
        private static bool? s_AlwaysCheckServer;

        /// <summary>
        /// Raised on the main thread when a setting the badge tooltips show changes: <see cref="AlwaysCheckServer"/>
        /// or <see cref="PeriodicRefreshSeconds"/>.
        /// </summary>
        internal static event Action DisplayNoteChanged;

        /// <summary>
        /// Decide with live server answers only: no lock or status cache for saves, check outs, moves and deletes, and
        /// refuse when the server doesn't answer in time. Off by default.
        /// </summary>
        internal static bool AlwaysCheckServer
        {
            get
            {
                if (!s_AlwaysCheckServer.HasValue)
                {
                    s_AlwaysCheckServer = GetBool("AlwaysCheckServer", false);
                }
                return s_AlwaysCheckServer.Value;
            }
            set
            {
                s_AlwaysCheckServer = value;
                SetBool("AlwaysCheckServer", value);
                DisplayNoteChanged?.Invoke();
            }
        }

        /// <summary>
        /// True if actions may be tried: P4 Lite is enabled, not in batch mode, and either connected or set to
        /// <see cref="AlwaysCheckServer"/>, where the action's own live check decides instead of the cached state.
        /// </summary>
        internal static bool ActionsAllowed => Enabled && !Application.isBatchMode && (AlwaysCheckServer || P4.Available);

        /// <summary>Log every p4 command and its output to the Console.</summary>
        internal static bool Verbose
        {
            get => GetBool("Verbose", false);
            set => SetBool("Verbose", value);
        }

        /// <summary>
        /// Longest a save may wait for Perforce, in ms. Clamped by <see cref="P4Timeouts.ClampUserBudget"/>.
        /// </summary>
        internal static int SaveBudgetMs
        {
            get => P4Timeouts.ClampUserBudget(GetInt("SaveBudgetMs", P4Timeouts.k_SaveBudgetMs));
            set => SetInt("SaveBudgetMs", P4Timeouts.ClampUserBudget(value));
        }

        /// <summary>
        /// Longest a move or delete may wait for Perforce, in ms, however many assets it includes. Clamped
        /// like <see cref="SaveBudgetMs"/>.
        /// </summary>
        internal static int MoveDeleteBudgetMs
        {
            get => P4Timeouts.ClampUserBudget(GetInt("MoveDeleteBudgetMs", P4Timeouts.k_MoveDeleteBudgetMs));
            set => SetInt("MoveDeleteBudgetMs", P4Timeouts.ClampUserBudget(value));
        }

        /// <summary>Longest to wait when undoing a checkout, in ms. Clamped like <see cref="SaveBudgetMs"/>.</summary>
        internal static int UndoCheckoutMs
        {
            get => P4Timeouts.ClampUserBudget(GetInt("UndoCheckoutMs", P4Timeouts.k_UndoCheckoutMs));
            set => SetInt("UndoCheckoutMs", P4Timeouts.ClampUserBudget(value));
        }

        // Cached because they're read on every editor update. -1 means not loaded.
        private static int s_FocusRefreshSeconds = -1;
        private static int s_PeriodicRefreshSeconds = -1;

        /// <summary>Minimum time between refreshes when Unity regains focus, in seconds.</summary>
        internal static int FocusRefreshSeconds
        {
            get
            {
                if (s_FocusRefreshSeconds < 0)
                {
                    s_FocusRefreshSeconds = Math.Max(P4Timeouts.k_MinFocusRefreshSeconds,
                        GetInt("FocusRefreshSeconds", P4Timeouts.k_DefaultFocusRefreshSeconds));
                }
                return s_FocusRefreshSeconds;
            }
            set
            {
                s_FocusRefreshSeconds = Math.Max(P4Timeouts.k_MinFocusRefreshSeconds, value);
                SetInt("FocusRefreshSeconds", s_FocusRefreshSeconds);
            }
        }

        /// <summary>Time between background refreshes while Unity is focused, in seconds.</summary>
        internal static int PeriodicRefreshSeconds
        {
            get
            {
                if (s_PeriodicRefreshSeconds < 0)
                {
                    s_PeriodicRefreshSeconds = Math.Max(P4Timeouts.k_MinPeriodicRefreshSeconds,
                        GetInt("PeriodicRefreshSeconds", P4Timeouts.k_DefaultPeriodicRefreshSeconds));
                }
                return s_PeriodicRefreshSeconds;
            }
            set
            {
                s_PeriodicRefreshSeconds = Math.Max(P4Timeouts.k_MinPeriodicRefreshSeconds, value);
                SetInt("PeriodicRefreshSeconds", s_PeriodicRefreshSeconds);
                DisplayNoteChanged?.Invoke();
            }
        }

        /// <summary>Resets the Advanced settings to their defaults.</summary>
        internal static void ResetAdvanced()
        {
            DeleteKey("SaveBudgetMs");
            DeleteKey("MoveDeleteBudgetMs");
            DeleteKey("UndoCheckoutMs");
            DeleteKey("FocusRefreshSeconds");
            DeleteKey("PeriodicRefreshSeconds");
            s_FocusRefreshSeconds = -1;
            s_PeriodicRefreshSeconds = -1;
            DisplayNoteChanged?.Invoke();
        }

        /// <summary>Changelists whose submit failed, oldest first.</summary>
        internal static List<string> PendingSubmits => ParseChangeNumbers(GetString("PendingSubmits", ""));

        /// <summary>Remembers a changelist whose submit failed.</summary>
        internal static void RememberPendingSubmit(string change)
        {
            var changes = PendingSubmits;
            if (!changes.Contains(change))
            {
                changes.Add(change);
                SetString("PendingSubmits", string.Join(",", ParseChangeNumbers(string.Join(",", changes))));
            }
        }

        /// <summary>Forgets a changelist.</summary>
        internal static void ForgetPendingSubmit(string change)
        {
            var changes = PendingSubmits;
            if (changes.Remove(change))
            {
                SetString("PendingSubmits", string.Join(",", changes));
            }
        }

        /// <summary>
        /// Parses a comma-separated list of changelist numbers, skipping duplicates and anything invalid.
        /// </summary>
        internal static List<string> ParseChangeNumbers(string value)
        {
            return (value ?? string.Empty).Split(',')
                .Select(c => c.Trim())
                .Where(c => c.Length > 0 && c.All(char.IsDigit))
                .Distinct()
                .ToList();
        }

        /// <summary>True if P4 Lite is enabled and connected. Always false in batch mode.</summary>
        internal static bool Active => Enabled && !Application.isBatchMode && P4.Available;
    }
}
