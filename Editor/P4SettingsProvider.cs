using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// The Preferences > P4 Lite page. Shows cached state only; the only p4 it starts is the connection check
    /// behind Apply &amp; Test Connection.
    /// </summary>
    internal static class P4SettingsProvider
    {
        /// <summary>Path of the page, for <see cref="SettingsService.OpenUserPreferences"/>.</summary>
        internal const string k_PreferencesPath = "Preferences/P4 Lite";

        // Space for the "from p4 set" text beside the server and user.
        private const float k_SourceWidth = 130;
        private const float k_LegendLabelGap = 6;
        private const float k_DisabledSwatchAlpha = 0.4f;
        private const float k_ApplyButtonWidth = 180;
        private const float k_TickWidth = 16;
        private const float k_ListButtonWidth = 60;
        private const float k_ButtonGap = 4;
        private const float k_ResetButtonWidth = 140;
        private const float k_SliderStepSeconds = 0.1f;

        // Kept for the editor session.
        private const string k_AdvancedOpenKey = "P4Lite.Preferences.AdvancedOpen";

        // The "badges may be old and actions may use them" note, shown while the option is off. Rebuilt when the
        // refresh interval changes.
        private static int s_DisplayNoteSeconds = -1;
        private static string s_DisplayNote;

        // Set while work is running, so the final state gets one more repaint.
        private static bool s_WasBusy;

        // Label column widths, worked out from the labels on first draw.
        private static float s_LabelWidth;
        private static float s_AdvancedLabelWidth;

        // Width the save-block label needs; below it, the dropdown goes on its own line.
        private static float s_SaveBlockLabelWidth;

        // The page's width at the last repaint. Used from the next frame, so layout and repaint always agree.
        private static float s_PageWidth = float.MaxValue;

        // Status

        private static readonly GUIContent s_ConnectionLabel = new GUIContent("Connection",
            "What P4 Lite last found out about the server. Opening this page never contacts the server; Apply & Test " +
            "Connection checks again.");

        private static readonly GUIContent s_JobsLabel = new GUIContent("Background p4 jobs",
            "Perforce commands queued or running in the background. Unity doesn't wait for them.");

        private static readonly GUIContent s_CheckedOutLabel = new GUIContent("Checked out by you",
            "Files opened in this workspace under the project (edit, add, move, delete), including .meta files. " +
            "Cached: refreshed after each operation, when Unity regains focus, and periodically (see Advanced).");

        private static readonly GUIContent s_LockedLabel = new GUIContent("Locked by others",
            "Files under the project that someone else has exclusively locked (+l file types). " +
            "Cached: refreshed after each operation, when Unity regains focus, and periodically (see Advanced).");

        private static readonly GUIContent s_ServerAndUserLabel = new GUIContent("Server and user",
            "The server address and user p4 uses. A login in P4V only counts for the same two values.");

        private static readonly GUIContent s_InUsePortLabel = new GUIContent("Server (P4PORT)",
            "The server address p4 uses, and where it comes from. Your login ticket is stored under this exact address, " +
            "so P4V must use the same one.");

        private static readonly GUIContent s_InUseUserLabel = new GUIContent("User (P4USER)",
            "The user p4 uses, and where it comes from. P4V must log in as the same user.");

        // Settings

        private static readonly GUIContent s_EnabledLabel = new GUIContent("Enabled",
            "Turns P4 Lite on or off for this project on this computer. Off, it runs no p4 commands and changes nothing. " +
            "It's always off in batch mode.");

        private static readonly GUIContent s_ExecutableLabel = new GUIContent("p4 executable",
            "Path to p4 (p4.exe on Windows). Leave blank to use the one on the PATH Unity was started with.");

        private static readonly GUIContent s_PortLabel = new GUIContent("Server (P4PORT)",
            "The Perforce server address, e.g. ssl:perforce.example.com:1666. Leave blank to use P4CONFIG, the " +
            "environment or p4 set.");

        private static readonly GUIContent s_UserLabel = new GUIContent("User (P4USER)",
            "Your Perforce user name. Leave blank to use P4CONFIG, the environment or p4 set.");

        private static readonly GUIContent s_ClientLabel = new GUIContent("Workspace (P4CLIENT)",
            "The Perforce workspace that contains this project. Leave blank to use P4CONFIG, the environment or p4 set.");

        private static readonly GUIContent s_ApplyButton = new GUIContent("Apply & Test Connection",
            "Uses the settings above and checks the connection again, in the background.");

        private static readonly GUIContent s_ConnectedTick = new GUIContent("✓", "Connected.");

        private static readonly GUIContent s_CheckoutOnSaveLabel = new GUIContent("Check out on save",
            "When you save a read-only file, P4 Lite checks it out first. Files someone else has locked aren't saved. " +
            "Also needed for the check out on first edit of Timelines and prefabs.");

        private static readonly GUIContent s_SaveBlockLabel = new GUIContent("Block saves if others have it checked out",
            "When you save a file someone else has checked out, P4 Lite doesn't write it and tells you who has it. Your " +
            "changes stay in the editor. Exclusive locks are always refused. 'Any checkout by someone else' also refuses " +
            "ordinary checkouts, and reads everyone's checkouts in the background refresh, so it still works when " +
            "Perforce is slow to answer.");

        // Indexed by P4SaveBlockMode.
        private static readonly GUIContent[] s_SaveBlockOptions =
        {
            new GUIContent("Exclusive locks only"),
            new GUIContent("Any checkout by someone else"),
        };

        private static readonly GUIContent s_AutoAddLabel = new GUIContent("Mark new assets for add",
            "Assets created in Unity are marked for add in the background. Files in the local-only list are left out.");

        private static readonly GUIContent s_MoveDeleteLabel = new GUIContent("p4 move / delete with Unity",
            "When you move, rename or delete assets in Unity, Perforce records it in the background. Files someone else " +
            "has locked can't be moved or deleted.");

        private static readonly GUIContent s_AlwaysCheckLabel = new GUIContent(LiveCheck.k_Label,
            "Saves, check outs, moves, renames and deletes decide only from answers the server gives for that action, " +
            "never from the cached lock and status lists. If the server doesn't answer within the time limit (see " +
            "Advanced), the action is refused: nothing is saved without a checkout. Badges and the Inspector line still " +
            "come from the background refresh.");

        private static readonly GUIContent s_BadgesLabel = new GUIContent("Project window badges",
            "Shows a coloured mark on files you've checked out, marked for add or delete, moved, or that someone else " +
            "has locked. The legend below lists them.");

        private static readonly GUIContent s_VerboseLabel = new GUIContent("Log every p4 command",
            "Writes each p4 command, how long it took and its output to the Console. For tracking down problems.");

        private const string k_ConnectionHelp =
            "Leave these blank to use P4CONFIG, the environment or p4 set, like P4V does.";

        private const string k_PasswordHelp =
            "Passwords aren't stored: log in with 'p4 login' or P4V and the ticket is reused. It only counts for the " +
            "same server address and user.";

        // Local-only files

        private static readonly GUIContent s_ListLabel = new GUIContent("List",
            "The local-only list the whole project uses: files in it are saved without checking out and never marked " +
            "for add. The choice is stored in " + P4ProjectSettings.k_Path + ", so submit that file too. Click to show " +
            "the list in the Project window, double-click to open it in the Inspector.");

        private static readonly GUIContent s_CreateButton = new GUIContent("Create…",
            "Creates a new, empty local-only list and uses it for this project.");

        private static readonly GUIContent s_EditButton = new GUIContent("Edit",
            "Selects the list, so you can edit it in the Inspector.");

        private const string k_ListHelp =
            "Files in this list are saved without checking out and never marked for add. Submit the list and " +
            P4ProjectSettings.k_Path + " so the whole team uses it.";

        private const string k_FirstFoundHelp =
            "No list is chosen for the project, so P4 Lite uses the first one it found. Pick one here, or click Use " +
            "This List in its Inspector, to save the choice for the whole team.";

        private const string k_MissingListHelp =
            "The list chosen in " + P4ProjectSettings.k_Path + " isn't in the project, so no files are local-only. " +
            "Get Latest, or pick the list again.";

        // Advanced

        private static readonly string s_TimeLimitsHelp =
            "How long Unity waits for Perforce before carrying on without it. Shorter keeps Unity responsive on a slow " +
            "connection or VPN; longer lets more checks finish. None can be set above " +
            $"{Seconds(P4Timeouts.k_MaxMainThreadWaitMs)} s, so Perforce can't freeze the editor for long.";

        private const string k_RefreshHelp =
            "Badges, lock warnings and the check-in list come from a cached status that P4 Lite refreshes in the " +
            "background. Unity never waits for it; these only set how often it asks the server. Changes you make in " +
            "Unity always refresh straight away.";

        private static readonly GUIContent s_SaveLimitLabel = TimeLimitLabel("Save: wait for check out",
            P4Timeouts.k_SaveBudgetMs,
            "When you save a file that isn't checked out, Unity waits up to this long for Perforce to check it out. If " +
            "Perforce is slower, the file is saved anyway and checked out in the background.");

        private static readonly GUIContent s_MoveDeleteLimitLabel = TimeLimitLabel("Move/delete: lock check",
            P4Timeouts.k_MoveDeleteBudgetMs,
            "Before you move, rename or delete assets, P4 Lite asks Perforce whether someone else has them exclusively " +
            "locked. If Perforce is slower, it uses the lock list from the last refresh instead (as old as the " +
            "background refresh interval below). One move or delete shares this time across all its assets.");

        private static readonly GUIContent s_UndoLimitLabel = TimeLimitLabel("Don't save: undo check out",
            P4Timeouts.k_UndoCheckoutMs,
            "If you pick Don't save in the out-of-date warning, P4 Lite undoes the checkout straight away. If Perforce " +
            "is slower, the file stays checked out and the Console says so.");

        private static readonly GUIContent s_FocusRefreshLabel = IntervalLabel("Refresh on focus, at most every (s)",
            P4Timeouts.k_DefaultFocusRefreshSeconds, P4Timeouts.k_MinFocusRefreshSeconds,
            "When you switch back to Unity, P4 Lite checks for changes made outside it, for example in P4V. If it " +
            "checked less than this long ago, it waits until this much time has passed and then checks once, so " +
            "alt-tabbing back and forth doesn't query the server every time.");

        private static readonly GUIContent s_PeriodicRefreshLabel = IntervalLabel("Background refresh interval (s)",
            P4Timeouts.k_DefaultPeriodicRefreshSeconds, P4Timeouts.k_MinPeriodicRefreshSeconds,
            "While Unity is in front, P4 Lite also refreshes this often, so badges and the lock list used for " +
            "move/delete warnings stay current. Longer means fewer server queries but staler badges.");

        private static readonly GUIContent s_ResetButton = new GUIContent("Reset to Defaults",
            "Puts every time limit and refresh interval above back to its default.");

        // Legend rows: the text is also the tooltip, in case a narrow window cuts it off.
        private static readonly GUIContent[] s_LegendLabels = P4Colors.All
            .Select(k => new GUIContent(P4Colors.Label(k), P4Colors.Label(k))).ToArray();

        [SettingsProvider]
        private static SettingsProvider Create() => new SettingsProvider(k_PreferencesPath, SettingsScope.User)
        {
            label = "P4 Lite",
            guiHandler = _ => Draw(),
            keywords = new HashSet<string>
            {
                "Perforce", "P4", "checkout", "version control", "badges", "colours", "colors", "advanced", "timeout",
                "time limit", "VPN", "local-only",
            },
        };

        private static GUIContent TimeLimitLabel(string label, int defaultMs, string explanation)
        {
            return new GUIContent(label, $"{explanation} Default: {Seconds(defaultMs)} s.");
        }

        private static GUIContent IntervalLabel(string label, int defaultSeconds, int minSeconds, string explanation)
        {
            return new GUIContent(label, $"{explanation} Minimum {minSeconds} s. Default: {defaultSeconds} s.");
        }

        // The widest label sets the label column, within limits. Labels don't change, so this runs once.
        private static void EnsureLabelWidths()
        {
            if (s_LabelWidth > 0)
            {
                return;
            }
            var style = EditorStyles.label;
            var main = new[]
            {
                (s_ConnectionLabel, 0), (s_JobsLabel, 0), (s_CheckedOutLabel, 0), (s_LockedLabel, 0),
                (s_ServerAndUserLabel, 1), (s_InUsePortLabel, 1), (s_InUseUserLabel, 1),
                (s_EnabledLabel, 0), (s_ExecutableLabel, 0), (s_PortLabel, 0), (s_UserLabel, 0), (s_ClientLabel, 0),
                (s_CheckoutOnSaveLabel, 0), (s_SaveBlockLabel, 1), (s_AutoAddLabel, 0), (s_MoveDeleteLabel, 0),
                (s_BadgesLabel, 0), (s_VerboseLabel, 0), (s_ListLabel, 0),
            };
            s_LabelWidth = PreferencesLayout.LabelWidth(
                main.Select(l => PreferencesLayout.WithIndent(style.CalcSize(l.Item1).x, l.Item2)));
            s_SaveBlockLabelWidth = PreferencesLayout.WithIndent(style.CalcSize(s_SaveBlockLabel).x, 1) +
                PreferencesLayout.k_LabelGap;

            var advanced = new[]
            {
                s_SaveLimitLabel, s_MoveDeleteLimitLabel, s_UndoLimitLabel, s_FocusRefreshLabel, s_PeriodicRefreshLabel,
            };
            s_AdvancedLabelWidth = PreferencesLayout.LabelWidth(
                advanced.Select(l => PreferencesLayout.WithIndent(style.CalcSize(l).x, 1)));
        }

        // Only writes EditorPrefs when the value changes.
        private static void Toggle(GUIContent label, Func<bool> get, Action<bool> set)
        {
            var oldValue = get();
            var newValue = EditorGUILayout.Toggle(label, oldValue);
            if (newValue != oldValue)
            {
                set(newValue);
            }
        }

        private static void Text(GUIContent label, Func<string> get, Action<string> set)
        {
            var oldValue = get();
            var newValue = EditorGUILayout.DelayedTextField(label, oldValue);
            if (newValue != oldValue)
            {
                set(newValue);
            }
        }

        // Refreshes status on change, because "Any checkout" needs everyone's checkouts. On a narrow page the dropdown
        // goes under its label, so the label isn't cut off.
        private static void DrawSaveBlock()
        {
            using (new EditorGUI.DisabledScope(!P4Settings.CheckoutOnSave))
            {
                EditorGUI.indentLevel++;
                var mode = P4Settings.SaveBlock;
                P4SaveBlockMode newMode;
                if (s_SaveBlockLabelWidth <= EditorGUIUtility.labelWidth)
                {
                    newMode = (P4SaveBlockMode)EditorGUILayout.Popup(s_SaveBlockLabel, (int)mode, s_SaveBlockOptions);
                }
                else
                {
                    EditorGUILayout.LabelField(s_SaveBlockLabel);
                    EditorGUI.indentLevel++;
                    newMode = (P4SaveBlockMode)EditorGUILayout.Popup(GUIContent.none, (int)mode, s_SaveBlockOptions);
                    EditorGUI.indentLevel--;
                }
                if (newMode != mode)
                {
                    P4Settings.SaveBlock = newMode;
                    if (P4.IsConnected)
                    {
                        P4Status.Refresh();
                    }
                }
                EditorGUI.indentLevel--;
            }
        }

        private static void Draw()
        {
            EnsureLabelWidths();
            var labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = PreferencesLayout.FitLabelWidth(s_LabelWidth, s_PageWidth);

            // Fills the window like Unity's own pages; the margin lines it up with the title.
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(PreferencesLayout.k_PageMargin);
                using (new EditorGUILayout.VerticalScope())
                {
                    MeasurePageWidth();
                    DrawStatus();

                    EditorGUILayout.Space();
                    Toggle(s_EnabledLabel, () => P4Settings.Enabled, v => P4Settings.Enabled = v);

                    EditorGUILayout.Space();
                    DrawConnection();

                    EditorGUILayout.Space();
                    DrawBehaviour();

                    EditorGUILayout.Space();
                    DrawLocalOnly();

                    EditorGUILayout.Space();
                    DrawAdvanced();

                    if (Application.isBatchMode)
                    {
                        EditorGUILayout.HelpBox("Batch mode: P4 Lite is disabled.", MessageType.Info);
                    }
                }
            }
            EditorGUIUtility.labelWidth = labelWidth;

            // Repaint while work is running, and once more when it finishes.
            bool busy = P4.IsChecking || P4Queue.Pending > 0;
            if (busy || s_WasBusy)
            {
                SettingsService.RepaintAllSettingsWindow();
            }
            s_WasBusy = busy;
        }

        // Takes no space. Only a repaint has real rects, so a new width is used from the next frame.
        private static void MeasurePageWidth()
        {
            var rect = GUILayoutUtility.GetRect(0, 0, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint && Mathf.Abs(rect.width - s_PageWidth) >= 1)
            {
                s_PageWidth = rect.width;
                SettingsService.RepaintAllSettingsWindow();
            }
        }

        private static void DrawConnection()
        {
            EditorGUILayout.LabelField("Connection", EditorStyles.boldLabel);
            Explain(k_ConnectionHelp);
            Text(s_ExecutableLabel, () => P4Settings.Executable, v => P4Settings.Executable = v);
            Text(s_PortLabel, () => P4Settings.Port, v => P4Settings.Port = v);
            Text(s_UserLabel, () => P4Settings.User, v => P4Settings.User = v);
            Text(s_ClientLabel, () => P4Settings.Client, v => P4Settings.Client = v);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(P4.IsChecking))
                {
                    if (GUILayout.Button(s_ApplyButton, GUILayout.Width(k_ApplyButtonWidth)))
                    {
                        P4.Reconnect();
                    }
                }
                if (P4.IsConnected)
                {
                    GUILayout.Label(s_ConnectedTick, GUILayout.Width(k_TickWidth));
                }
            }
            EditorGUILayout.HelpBox(k_PasswordHelp, MessageType.None);
        }

        private static void DrawBehaviour()
        {
            EditorGUILayout.LabelField("Behaviour", EditorStyles.boldLabel);
            Toggle(s_CheckoutOnSaveLabel, () => P4Settings.CheckoutOnSave, v => P4Settings.CheckoutOnSave = v);
            DrawSaveBlock();
            Toggle(s_AutoAddLabel, () => P4Settings.AutoAdd, v => P4Settings.AutoAdd = v);
            Toggle(s_MoveDeleteLabel, () => P4Settings.HandleMoveDelete, v => P4Settings.HandleMoveDelete = v);
            DrawAlwaysCheckServer();
            Toggle(s_BadgesLabel, () => P4Settings.ShowOverlays, v =>
            {
                P4Settings.ShowOverlays = v;
                EditorApplication.RepaintProjectWindow();
            });
            DrawLegend(P4Settings.ShowOverlays);
            Toggle(s_VerboseLabel, () => P4Settings.Verbose, v => P4Settings.Verbose = v);
        }

        // A long label, so the checkbox goes on the left like Unity's own long options.
        private static void DrawAlwaysCheckServer()
        {
            var oldValue = P4Settings.AlwaysCheckServer;
            var newValue = EditorGUILayout.ToggleLeft(s_AlwaysCheckLabel, oldValue);
            if (newValue != oldValue)
            {
                P4Settings.AlwaysCheckServer = newValue;
            }
            Explain(LiveCheck.k_Help);
            if (!newValue)
            {
                var seconds = P4Settings.PeriodicRefreshSeconds;
                if (seconds != s_DisplayNoteSeconds)
                {
                    s_DisplayNoteSeconds = seconds;
                    s_DisplayNote = LiveCheck.PreferencesNote(seconds);
                }
                Explain(s_DisplayNote);
            }
        }

        // The project's list as an object field: click pings, double-click opens, the picker and drag and drop work.
        private static void DrawLocalOnly()
        {
            EditorGUILayout.LabelField("Local-only files", EditorStyles.boldLabel);
            var list = P4LocalOnly.List;

            // One row split in two, so the button never makes the page wider than the window.
            var field = EditorGUILayout.GetControlRect();
            var button = new Rect(field.xMax - k_ListButtonWidth, field.y, k_ListButtonWidth, field.height);
            field.xMax = button.x - k_ButtonGap;

            EditorGUI.BeginChangeCheck();
            var picked = (P4LiteLocalOnlyList)EditorGUI.ObjectField(field, s_ListLabel, list,
                typeof(P4LiteLocalOnlyList), false);
            if (EditorGUI.EndChangeCheck() && picked != list)
            {
                P4LocalOnly.SetList(picked);
            }

            if (list == null)
            {
                if (GUI.Button(button, s_CreateButton))
                {
                    P4LocalOnly.CreateList();
                    GUIUtility.ExitGUI(); // the save dialog ran inside this GUI pass
                }
            }
            else if (GUI.Button(button, s_EditButton))
            {
                Selection.activeObject = list;
                EditorGUIUtility.PingObject(list);
            }

            if (P4LocalOnly.MissingListGuid != null)
            {
                EditorGUILayout.HelpBox(k_MissingListHelp, MessageType.Warning);
            }
            else if (list != null && !P4LocalOnly.ChosenForProject)
            {
                EditorGUILayout.HelpBox(k_FirstFoundHelp, MessageType.Info);
            }
            EditorGUILayout.HelpBox(k_ListHelp, MessageType.None);
        }

        /// <summary>Connection state, running jobs and file counts.</summary>
        private static void DrawStatus()
        {
            EditorGUILayout.LabelField("Status", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(s_ConnectionLabel, new GUIContent(ConnectionText()), EditorStyles.wordWrappedLabel);
            if (P4.IsLoggedOut && P4Settings.Enabled && !Application.isBatchMode)
            {
                DrawLoggedOut();
            }

            var pending = P4Queue.Pending;
            EditorGUILayout.LabelField(s_JobsLabel, new GUIContent(pending == 0 ? "None" : $"{pending} running"));

            bool active = P4Settings.Enabled && !Application.isBatchMode && P4.IsConnected;
            EditorGUILayout.LabelField(s_CheckedOutLabel, new GUIContent(active ? FileCount(P4Status.OpenedCount) : "—"));
            EditorGUILayout.LabelField(s_LockedLabel, new GUIContent(active ? FileCount(P4Locks.LockedCount) : "—"));
        }

        // Tickets are stored per server address, so logging in to the same server under another name doesn't count.
        private static void DrawLoggedOut()
        {
            EditorGUI.indentLevel++;
            if (P4.User == null)
            {
                EditorGUILayout.LabelField(s_ServerAndUserLabel, new GUIContent("Checking…"));
            }
            else
            {
                DrawInUse(s_InUsePortLabel, P4.Port, P4Settings.Port, P4Login.k_DefaultPortText);
                DrawInUse(s_InUseUserLabel, P4.User, P4Settings.User, string.Empty);
            }
            EditorGUI.indentLevel--;
            EditorGUILayout.HelpBox($"{P4Login.k_Message}.\n{P4Login.k_MismatchHint}", MessageType.Warning);
        }

        // The value is selectable so it can be copied into P4V. The source text gets at most half the field.
        private static void DrawInUse(GUIContent label, string value, string setting, string unsetText)
        {
            var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), label);
            var source = value == null ? string.Empty : value == setting ? "from the setting below" : "from p4 set";
            var sourceWidth = Mathf.Min(k_SourceWidth, rect.width / 2f);
            var sourceRect = new Rect(rect.xMax - sourceWidth, rect.y, sourceWidth, rect.height);
            rect.width = Mathf.Max(0, rect.width - sourceWidth);

            var indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0; // already applied by PrefixLabel
            EditorGUI.SelectableLabel(rect, value ?? unsetText);
            EditorGUI.LabelField(sourceRect, source, EditorStyles.miniLabel);
            EditorGUI.indentLevel = indent;
        }

        private static string ConnectionText()
        {
            if (Application.isBatchMode)
            {
                return "Inactive: batch mode";
            }
            if (!P4Settings.Enabled)
            {
                return "Inactive: turned off (see Enabled below)";
            }
            if (P4.IsChecking)
            {
                return "Checking connection…";
            }
            if (P4.IsConnected)
            {
                return P4.ConnectionSummary;
            }
            if (!P4.HasFailed && !P4.IsLoggedOut)
            {
                return "Not checked yet. Click Apply & Test Connection.";
            }
            return "Inactive: " + P4.ConnectionSummary;
        }

        private static string FileCount(int count) => count == 1 ? "1 file" : $"{count} files";

        /// <summary>The Advanced section: time limits and refresh intervals.</summary>
        private static void DrawAdvanced()
        {
            var open = SessionState.GetBool(k_AdvancedOpenKey, false);
            var nowOpen = EditorGUILayout.Foldout(open, "Advanced", true);
            if (nowOpen != open)
            {
                SessionState.SetBool(k_AdvancedOpenKey, nowOpen);
            }
            if (!nowOpen)
            {
                return;
            }

            var labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = PreferencesLayout.FitLabelWidth(s_AdvancedLabelWidth, s_PageWidth);
            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField("Time limits", EditorStyles.boldLabel);
            Explain(s_TimeLimitsHelp);
            TimeLimit(s_SaveLimitLabel, () => P4Settings.SaveBudgetMs, v => P4Settings.SaveBudgetMs = v);
            TimeLimit(s_MoveDeleteLimitLabel, () => P4Settings.MoveDeleteBudgetMs, v => P4Settings.MoveDeleteBudgetMs = v);
            TimeLimit(s_UndoLimitLabel, () => P4Settings.UndoCheckoutMs, v => P4Settings.UndoCheckoutMs = v);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Status refresh", EditorStyles.boldLabel);
            Explain(k_RefreshHelp);
            IntervalField(s_FocusRefreshLabel, () => P4Settings.FocusRefreshSeconds,
                v => P4Settings.FocusRefreshSeconds = v);
            IntervalField(s_PeriodicRefreshLabel, () => P4Settings.PeriodicRefreshSeconds,
                v => P4Settings.PeriodicRefreshSeconds = v);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(EditorGUI.indentLevel * PreferencesLayout.k_IndentWidth);
                if (GUILayout.Button(s_ResetButton, GUILayout.Width(k_ResetButtonWidth)))
                {
                    P4Settings.ResetAdvanced();
                    GUI.FocusControl(null); // so a field being edited shows the new value
                }
            }
            EditorGUI.indentLevel--;
            EditorGUIUtility.labelWidth = labelWidth;
        }

        // Applied on Enter or when the field loses focus. P4Settings enforces the minimum.
        private static void IntervalField(GUIContent label, Func<int> get, Action<int> set)
        {
            var oldValue = get();
            var newValue = EditorGUILayout.DelayedIntField(label, oldValue);
            if (newValue != oldValue)
            {
                set(newValue);
            }
            Explain(label.tooltip);
        }

        private static void TimeLimit(GUIContent label, Func<int> get, Action<int> set)
        {
            var oldMs = get();
            var seconds = EditorGUILayout.Slider(label, oldMs / 1000f,
                P4Timeouts.k_MinUserBudgetMs / 1000f, P4Timeouts.k_MaxMainThreadWaitMs / 1000f);
            var newMs = Mathf.RoundToInt(Mathf.Round(seconds / k_SliderStepSeconds) * k_SliderStepSeconds * 1000f);
            if (newMs != oldMs)
            {
                set(newMs);
            }
            Explain(label.tooltip);
        }

        private static void Explain(string text)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);
            EditorGUI.indentLevel--;
            EditorGUILayout.Space(2);
        }

        private static string Seconds(int ms) =>
            (ms / 1000f).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Draws the badge legend.</summary>
        private static void DrawLegend(bool badgesOn)
        {
            using (new EditorGUI.DisabledScope(!badgesOn))
            {
                EditorGUI.indentLevel++;
                for (int i = 0; i < P4Colors.All.Count; i++)
                {
                    var row = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
                    var size = P4Gui.k_GridBadgeSize;
                    var swatch = new Rect(row.x, row.y + (row.height - size) / 2f, size, size);
                    P4Gui.DrawBadge(swatch, P4Colors.For(P4Colors.All[i]), badgesOn ? 1f : k_DisabledSwatchAlpha);

                    var labelX = swatch.xMax + k_LegendLabelGap;
                    GUI.Label(new Rect(labelX, row.y, row.xMax - labelX, row.height), s_LegendLabels[i],
                        EditorStyles.label);
                }
                EditorGUI.indentLevel--;
            }
        }
    }
}
