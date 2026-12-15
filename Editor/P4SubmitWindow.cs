using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace P4Lite.Editor
{
    /// <summary>
    /// Check-in window for the default changelist. Changelists from failed submits are listed below it until they're
    /// fixed in P4V. Only shows cached state.
    /// </summary>
    internal class P4SubmitWindow : EditorWindow
    {
        private const string k_DefaultListKey = "SubmitDefault";
        private const string k_FailedListKey = "SubmitFailed";
        private const int k_MaxFailedRowsShown = 8;

        private P4FileListView m_DefaultList;
        private P4FileListView m_FailedList;
        private List<SubmitRow> m_Rows = new List<SubmitRow>();
        private int m_TickedCount;

        // Row ids by asset path, so files keep their selection across refreshes.
        private readonly Dictionary<string, int> m_Ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Changelists from failed submits, with the number of files still open in each.
        private List<KeyValuePair<string, int>> m_FailedSubmits = new List<KeyValuePair<string, int>>();
        private bool m_FailedExpanded;
        private HashSet<string> m_Preselect; // null ticks everything
        private int m_InOtherChangelists;
        private string m_Description = "";
        private bool m_Submitting;

        /// <summary>
        /// Opens the window with the files under <paramref name="preselectAssetPaths"/>
        /// ticked, or all files if it's null.
        /// </summary>
        internal static void Open(IEnumerable<string> preselectAssetPaths)
        {
            var window = GetWindow<P4SubmitWindow>("P4 Check In");
            window.minSize = new Vector2(520, 360);
            window.m_Preselect = preselectAssetPaths == null ? null : new HashSet<string>(preselectAssetPaths);
            window.m_Rows.Clear(); // so the old ticks aren't kept
            window.Reload();
        }

        private void OnEnable()
        {
            wantsMouseMove = true; // for the hover highlight
            m_FailedExpanded = P4Settings.FailedSubmitsExpanded;

            m_DefaultList = P4FileListView.Create(tickable: true, k_DefaultListKey);
            m_DefaultList.RowsContextClicked += ShowDefaultRowMenu;
            m_DefaultList.EmptyContextClicked += ShowDefaultEmptyMenu;
            m_DefaultList.RowsActivated += ShowInProject;
            m_DefaultList.TicksChanged += OnTicksChanged;

            m_FailedList = P4FileListView.Create(tickable: false, k_FailedListKey);
            m_FailedList.RowsContextClicked += ShowFailedRowMenu;
            m_FailedList.EmptyContextClicked += ShowFailedEmptyMenu;
            m_FailedList.RowsActivated += ShowInProject;

            P4Status.Changed += Rebuild;
            Rebuild(); // show cached rows while Reload fetches new ones
        }

        private void OnDisable()
        {
            P4Status.Changed -= Rebuild;
            m_DefaultList?.SaveLayout();
            m_FailedList?.SaveLayout();
        }

        private void Reload()
        {
            AssetDatabase.SaveAssets();
            P4Status.Refresh(); // calls Rebuild when done
        }

        // Builds the rows. Called when the cached state changes, not while drawing.
        private void Rebuild()
        {
            if (m_DefaultList == null)
            {
                return;
            }
            var previous = m_Rows.ToDictionary(r => r.File.AssetPath, r => r.Ticked, StringComparer.OrdinalIgnoreCase);
            var all = P4Status.Opened.ToList();

            // A changelist with no open files left was submitted or emptied in P4V. Only check while connected,
            // because the cache is empty otherwise.
            var failed = new List<KeyValuePair<string, int>>();
            var failedRows = new List<SubmitRow>();
            foreach (var change in P4Settings.PendingSubmits)
            {
                var files = all.Where(f => f.Change == change).ToList();
                if (files.Count > 0)
                {
                    failed.Add(new KeyValuePair<string, int>(change, files.Count));
                    failedRows.AddRange(files.Select(f => NewRow(f, ticked: false)));
                }
                else if (P4Settings.Active)
                {
                    P4Settings.ForgetPendingSubmit(change);
                }
            }
            m_FailedSubmits = failed;
            var shownElsewhere = new HashSet<string>(failed.Select(c => c.Key));
            m_InOtherChangelists = all.Count(f => f.Change != "default" && !shownElsewhere.Contains(f.Change));

            m_Rows = all.Where(f => f.Change == "default")
                .Select(f => NewRow(f, previous.TryGetValue(f.AssetPath, out var t) ? t : IsPreselected(f.AssetPath)))
                .ToList();
            m_DefaultList.SetRows(m_Rows);
            m_FailedList.SetRows(failedRows);
            OnTicksChanged();
        }

        private SubmitRow NewRow(OpenedFile f, bool ticked)
        {
            if (!m_Ids.TryGetValue(f.AssetPath, out var id))
            {
                id = m_Ids.Count + 1;
                m_Ids[f.AssetPath] = id;
            }
            P4Locks.LockedBy(f.AssetPath, out var lockedBy);
            P4Locks.OpenedByOthers(f.AssetPath, out var openedBy);
            return new SubmitRow
            {
                Id = id,
                File = f,
                Ticked = ticked,
                Status = SubmitList.Status(P4LocalOnly.IsLocalOnly(f.AssetPath), lockedBy, openedBy, f.HaveRev, f.HeadRev),
            };
        }

        private bool IsPreselected(string assetPath)
        {
            if (m_Preselect == null)
            {
                return true;
            }
            // Selecting an asset includes its .meta, and a folder includes its contents.
            return m_Preselect.Any(p => assetPath == p || assetPath == p + ".meta" || assetPath.StartsWith(p + "/"));
        }

        private void OnTicksChanged()
        {
            m_TickedCount = m_Rows.Count(r => r.Ticked);
            Repaint();
        }

        private void OnGUI()
        {
            if (!P4Settings.Active)
            {
                EditorGUILayout.HelpBox(P4.IsChecking ? P4.ConnectionSummary : "P4 Lite is inactive. " + P4.ConnectionSummary,
                    P4.IsChecking ? MessageType.Info : MessageType.Warning);
                if (GUILayout.Button("Settings…"))
                {
                    SettingsService.OpenUserPreferences(P4SettingsProvider.k_PreferencesPath);
                }
                return;
            }
            if (Event.current.type == EventType.MouseMove)
            {
                Repaint();
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(60)))
                {
                    Reload();
                }
                if (GUILayout.Button("Tick All", EditorStyles.toolbarButton, GUILayout.Width(60)))
                {
                    m_DefaultList.SetTicks(m_Rows, true);
                }
                if (GUILayout.Button("Untick All", EditorStyles.toolbarButton, GUILayout.Width(70)))
                {
                    m_DefaultList.SetTicks(m_Rows, false);
                }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Revert Unchanged", EditorStyles.toolbarButton))
                {
                    P4Ops.RevertUnchangedInProject();
                }
            }

            EditorGUILayout.LabelField($"Default changelist: {m_Rows.Count} file(s), {m_TickedCount} ticked",
                EditorStyles.miniLabel);
            var listRect = GUILayoutUtility.GetRect(0, 100000, 80, 100000);
            m_DefaultList.OnGUI(listRect);
            if (m_Rows.Count == 0)
            {
                var empty = new Rect(listRect.x + 8, listRect.y + m_DefaultList.multiColumnHeader.height + 4, listRect.width - 16,
                    EditorGUIUtility.singleLineHeight);
                GUI.Label(empty, "No opened files in the default changelist.", EditorStyles.miniLabel);
            }

            DrawFailedSubmits();

            if (m_InOtherChangelists > 0)
            {
                EditorGUILayout.HelpBox($"{m_InOtherChangelists} opened file(s) in numbered changelists aren't shown; submit those from P4V.", MessageType.Info);
            }

            EditorGUILayout.LabelField("Description");
            m_Description = EditorGUILayout.TextArea(m_Description, GUILayout.MinHeight(60));

            using (new EditorGUI.DisabledScope(m_Submitting || m_TickedCount == 0 || string.IsNullOrWhiteSpace(m_Description)))
            {
                var label = m_Submitting ? "Submitting… (runs in the background)" : $"Submit {m_TickedCount} file(s)";
                if (GUILayout.Button(label, GUILayout.Height(28)))
                {
                    Submit();
                }
            }
        }

        // One row per failed changelist with a button to open it in P4V, then their files.
        private void DrawFailedSubmits()
        {
            if (m_FailedSubmits.Count == 0)
            {
                return;
            }
            EditorGUILayout.Space();
            var expanded = EditorGUILayout.Foldout(m_FailedExpanded,
                $"Pending from failed submits ({m_FailedSubmits.Count} changelist(s))", true);
            if (expanded != m_FailedExpanded)
            {
                m_FailedExpanded = expanded;
                P4Settings.FailedSubmitsExpanded = expanded;
            }
            if (!expanded)
            {
                return;
            }
            EditorGUILayout.LabelField("These didn't submit and are still pending. Fix and submit them in P4V.",
                EditorStyles.wordWrappedMiniLabel);
            foreach (var pending in m_FailedSubmits)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label($"Changelist {pending.Key} ({pending.Value} file(s))", EditorStyles.label);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Open in P4V", EditorStyles.miniButton, GUILayout.Width(90)))
                    {
                        P4VLauncher.Open(pending.Key);
                    }
                }
            }
            var height = m_FailedList.PreferredHeight(k_MaxFailedRowsShown);
            m_FailedList.OnGUI(GUILayoutUtility.GetRect(0, 100000, height, height));
        }

        // Context menus

        // Acts on the selection. P4FileListView has already selected the clicked row.
        private void ShowDefaultRowMenu(List<SubmitRow> rows)
        {
            var menu = new GenericMenu();
            AddFileItems(menu, rows);
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Tick"), false, () => m_DefaultList.SetTicks(rows, true));
            menu.AddItem(new GUIContent("Untick"), false, () => m_DefaultList.SetTicks(rows, false));
            menu.ShowAsContext();
        }

        private void ShowDefaultEmptyMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Select All"), false, () => m_DefaultList.SelectAllRows());
            menu.AddItem(new GUIContent("Tick All"), false, () => m_DefaultList.SetTicks(m_Rows, true));
            menu.AddItem(new GUIContent("Untick All"), false, () => m_DefaultList.SetTicks(m_Rows, false));
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Refresh"), false, Reload);
            menu.ShowAsContext();
        }

        private void ShowFailedRowMenu(List<SubmitRow> rows)
        {
            var menu = new GenericMenu();
            AddFileItems(menu, rows);
            menu.AddSeparator(string.Empty);
            foreach (var change in rows.Select(r => r.File.Change).Distinct())
            {
                menu.AddItem(new GUIContent($"Open Changelist {change} in P4V"), false, () => P4VLauncher.Open(change));
            }
            menu.ShowAsContext();
        }

        private void ShowFailedEmptyMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Select All"), false, () => m_FailedList.SelectAllRows());
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Refresh"), false, Reload);
            menu.ShowAsContext();
        }

        // Menu items used by both lists.
        private void AddFileItems(GenericMenu menu, List<SubmitRow> rows)
        {
            var targets = P4Revert.Targets(rows.Select(r => r.File), P4Status.Opened);
            menu.AddItem(new GUIContent("Revert…"), false, () => ConfirmAndRevert(targets));
            var unchanged = targets.Where(t => P4Revert.CanRevertUnchanged(t.Action)).Select(t => t.AssetPath).ToList();
            if (unchanged.Count > 0)
            {
                menu.AddItem(new GUIContent("Revert Unchanged"), false, () => P4Ops.RevertUnchangedFiles(unchanged));
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("Revert Unchanged")); // p4 only checks edited files for changes
            }
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Show in Project"), false, () => ShowInProject(rows));
            menu.AddItem(new GUIContent(SubmitList.CopyPathsLabel(rows.Count)), false,
                () => EditorGUIUtility.systemCopyBuffer = SubmitList.PathsText(rows));
        }

        // Scenes with unsaved changes are closed before the revert and reopened after it, so
        // Unity doesn't ask to reload them.
        private static void ConfirmAndRevert(List<RevertTarget> targets)
        {
            var scenes = DirtyScenes(targets);
            if (!EditorUtility.DisplayDialog("P4: Revert", P4Revert.ConfirmMessage(targets, scenes.Count), "Revert", "Cancel"))
            {
                return;
            }
            var reopen = CloseScenes(scenes);
            P4Ops.Revert(P4Revert.PathsToRevert(targets), unchangedOnly: false, then: reopen);
        }

        // Open scenes with unsaved changes that the revert will touch, with the path to reopen each from.
        private static List<KeyValuePair<Scene, string>> DirtyScenes(IEnumerable<RevertTarget> targets)
        {
            var scenes = new List<KeyValuePair<Scene, string>>();
            foreach (var t in targets)
            {
                if (!P4Revert.ChangesFileOnDisk(t.Action))
                {
                    continue;
                }
                // For a move, the scene is open at its new path.
                var openPath = t.Action == "move/delete" ? t.OtherPath : t.AssetPath;
                var reopenPath = t.Action == "move/add" && t.OtherPath != null ? t.OtherPath : t.AssetPath;
                if (openPath == null || !openPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var scene = SceneManager.GetSceneByPath(openPath);
                if (scene.IsValid() && scene.isLoaded && scene.isDirty && scenes.All(s => s.Key != scene))
                {
                    scenes.Add(new KeyValuePair<Scene, string>(scene, reopenPath));
                }
            }
            return scenes;
        }

        // Closes the scenes without saving. Returns an action that reopens them, or null if there are none.
        private static Action CloseScenes(List<KeyValuePair<Scene, string>> scenes)
        {
            if (scenes.Count == 0)
            {
                return null;
            }
            var activePath = SceneManager.GetActiveScene().path;
            var makeActive = scenes.Where(s => s.Key.path == activePath).Select(s => s.Value).FirstOrDefault();
            var paths = scenes.Select(s => s.Value).ToList();

            // Unity needs at least one loaded scene, so open an empty one if we're closing them all.
            int loaded = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).isLoaded)
                {
                    loaded++;
                }
            }
            bool all = scenes.Count >= loaded;
            if (all)
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
            else
            {
                foreach (var s in scenes)
                {
                    EditorSceneManager.CloseScene(s.Key, removeScene: true);
                }
            }

            return () =>
            {
                bool first = all;
                foreach (var path in paths)
                {
                    if (!File.Exists(P4.ToLocal(path)))
                    {
                        Debug.LogWarning($"[P4] {path} wasn't found after the revert, so it wasn't reopened.");
                        continue;
                    }
                    var opened = EditorSceneManager.OpenScene(path, first ? OpenSceneMode.Single : OpenSceneMode.Additive);
                    first = false;
                    if (path == makeActive)
                    {
                        SceneManager.SetActiveScene(opened);
                    }
                }
            };
        }

        // Selects the assets and pings the last one. Deleted files are skipped.
        private static void ShowInProject(List<SubmitRow> rows)
        {
            var objects = rows.Select(r => AssetDatabase.LoadMainAssetAtPath(r.File.AssetPath)).Where(o => o != null).ToArray();
            if (objects.Length == 0)
            {
                return;
            }
            Selection.objects = objects;
            EditorGUIUtility.PingObject(objects[objects.Length - 1]);
        }

        private void Submit()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }
            AssetDatabase.SaveAssets();

            var files = m_Rows.Where(r => r.Ticked).Select(r => r.File.DepotFile).ToList();
            if (!EditorUtility.DisplayDialog("P4 Check In", $"Submit {files.Count} file(s)?", "Submit", "Cancel"))
            {
                return;
            }

            m_Submitting = true;
            GUI.FocusControl(null);
            P4Ops.Submit(files, m_Description, ok =>
            {
                if (this == null)
                {
                    return; // window was closed
                }
                m_Submitting = false;
                if (ok)
                {
                    m_Description = "";
                }
                Repaint();
            });
        }
    }
}
