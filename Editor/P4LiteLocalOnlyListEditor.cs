using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditorInternal;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// Inspector for <see cref="P4LiteLocalOnlyList"/>. Shows what each entry covers and any problems with it. The
    /// entry text is cached until the entries or the project change.
    /// </summary>
    [CustomEditor(typeof(P4LiteLocalOnlyList))]
    internal sealed class P4LiteLocalOnlyListEditor : UnityEditor.Editor
    {
        private const string k_ShowBehaviourKey = "P4Lite.LocalOnlyList.ShowBehaviour";
        private const string k_ShowMatchesKey = "P4Lite.LocalOnlyList.ShowMatches";
        private const int k_MaxShownMatches = 100;
        private const float k_IconSize = 16f;
        private const float k_ElementPadding = 4f;

        private const string k_Behaviour =
            "• Saving: made writable on disk and saved, without checking out. No p4 call, no dialog.\n" +
            "• New files: never marked for add.\n" +
            "• Check Out / Mark for Add: asks first.\n" +
            "• Get Latest: your copy is left as it is. Force Get Latest still overwrites it.\n" +
            "• Move, rename, delete: still recorded in Perforce.\n" +
            "• Project window: dark grey badge.";

        private const string k_PlusW =
            "Tip: also give these files the +w (always writable) file type in Perforce, so they're writable for " +
            "everyone after a sync, including P4V users and build machines.";

        private const string k_PatternHelp =
            "Patterns are relative to the project folder: * matches within one folder, ? one character, ** any " +
            "number of folders, and a trailing /** also covers the folder itself. A .meta always follows its asset, " +
            "and case is ignored. Examples: ProjectSettings/*.asset, Assets/Generated/**, **/*.local.asset";

        private const string k_SearchHelp =
            "Lists the project files this list covers. It searches every asset path, so it runs only when you click.";

        private static readonly GUIContent s_AssetLabel = new GUIContent("File or folder",
            "A file or folder. Stored by GUID, so it still matches after a move or rename. A folder covers everything in it.");

        private static readonly GUIContent s_PatternLabel = new GUIContent("Pattern",
            "A path pattern relative to the project, with * (within a folder), ? (one character) and ** (any depth), " +
            "e.g. \"ProjectSettings/*.asset\" or \"Assets/Generated/**\". For things that aren't assets or don't exist yet.");

        private static readonly GUIContent s_NoteLabel = new GUIContent("Note", "Why it's here (optional).");

        private static readonly GUIContent s_Header = new GUIContent("Entries",
            "Each entry is a file or folder, a pattern, or both, with an optional note.");

        // Double-clicking a list (in the Project window or an object field) selects it, so it shows in the Inspector.
        [OnOpenAsset]
        private static bool OnOpenAsset(int instanceId, int line)
        {
            var list = EditorUtility.InstanceIDToObject(instanceId) as P4LiteLocalOnlyList;
            if (list == null)
            {
                return false;
            }
            Selection.activeObject = list;
            return true;
        }

        private static GUIStyle s_InfoStyle;
        private static GUIStyle s_ProblemStyle;
        private static GUIContent s_WarnIcon;

        private SerializedProperty m_Entries;
        private ReorderableList m_List;
        private EntryView[] m_Views = Array.Empty<EntryView>();
        private float m_TextWidth = 300f;

        // This list's path, and the warning shown if P4 Lite uses a different list.
        private string m_ThisPath;
        // The status text, rebuilt only when what it depends on changes.
        private string m_StatusInUse;
        private bool m_StatusChosen;
        private string m_StatusText;

        // Last search result. Cleared when the entries or the project change.
        private Scan m_Scan;
        private Vector2 m_MatchesScroll;

        // Text drawn under an entry.
        private sealed class EntryView
        {
            internal string AssetPath;
            internal bool IsFolder;
            internal string Pattern;
            internal readonly List<GUIContent> Info = new List<GUIContent>();
            internal readonly List<GUIContent> Problems = new List<GUIContent>();
        }

        // Files found by a search, with a count per entry.
        private sealed class Scan
        {
            internal int[] FolderCounts;
            internal int[] PatternCounts;
            internal List<string> Matches;
            internal GUIContent[] Shown;
            internal string Summary;
            internal string More;
        }

        private void OnEnable()
        {
            m_Entries = serializedObject.FindProperty("m_Entries");
            m_List = new ReorderableList(serializedObject, m_Entries, true, true, true, true)
            {
                drawHeaderCallback = rect => EditorGUI.LabelField(rect, s_Header),
                drawElementCallback = DrawElement,
                elementHeightCallback = ElementHeight,
                onAddCallback = AddEntry,
                onChangedCallback = _ => OnEntriesChanged(),
            };
            Undo.undoRedoPerformed += OnEntriesChanged;
            EditorApplication.projectChanged += OnEntriesChanged;
            Rebuild();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnEntriesChanged;
            EditorApplication.projectChanged -= OnEntriesChanged;
        }

        /// <summary>Draws the Inspector.</summary>
        public override void OnInspectorGUI()
        {
            InitStyles();
            serializedObject.Update();
            if (m_Views.Length != m_Entries.arraySize)
            {
                Rebuild();
            }

            DrawStatus();
            DrawBehaviour();
            EditorGUILayout.Space();

            EditorGUI.BeginChangeCheck();
            m_List.DoLayoutList();
            bool changed = EditorGUI.EndChangeCheck();
            if (serializedObject.ApplyModifiedProperties() || changed)
            {
                OnEntriesChanged();
            }
            EditorGUILayout.LabelField(k_PatternHelp, EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.Space();
            DrawMatches();
        }

        // P4 Lite uses the list chosen for the project, or the first one found, which may not be this one.
        private void DrawStatus()
        {
            var inUse = P4LocalOnly.ListPath;
            var chosen = P4LocalOnly.ChosenForProject;
            if (!string.Equals(inUse, m_StatusInUse, StringComparison.Ordinal) || chosen != m_StatusChosen ||
                m_StatusText == null)
            {
                m_StatusInUse = inUse;
                m_StatusChosen = chosen;
                m_StatusText = LocalOnlyEntryInfo.ListStatus(m_ThisPath, inUse, chosen);
            }

            bool isThis = string.Equals(inUse, m_ThisPath, StringComparison.OrdinalIgnoreCase);
            EditorGUILayout.HelpBox(m_StatusText, isThis && chosen ? MessageType.Info : MessageType.Warning);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!(isThis && chosen) && GUILayout.Button("Use This List"))
                {
                    P4LocalOnly.SetList((P4LiteLocalOnlyList)target);
                }
                if (!string.IsNullOrEmpty(inUse) && !isThis && GUILayout.Button("Select List in Use"))
                {
                    var list = P4LocalOnly.List;
                    Selection.activeObject = list;
                    EditorGUIUtility.PingObject(list);
                }
            }

            if (!P4Settings.Enabled)
            {
                EditorGUILayout.HelpBox("P4 Lite is turned off in Preferences → P4 Lite, so this list has no effect " +
                                        "right now.", MessageType.None);
            }
        }

        private static void DrawBehaviour()
        {
            bool show = SessionState.GetBool(k_ShowBehaviourKey, true);
            bool next = EditorGUILayout.Foldout(show, "What happens to listed files", true);
            if (next != show)
            {
                SessionState.SetBool(k_ShowBehaviourKey, next);
            }
            if (next)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.LabelField(k_Behaviour, EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField(k_PlusW, EditorStyles.wordWrappedMiniLabel);
                EditorGUI.indentLevel--;
            }
        }

        private void DrawElement(Rect rect, int index, bool isActive, bool isFocused)
        {
            if (index >= m_Views.Length)
            {
                return;
            }
            var element = m_Entries.GetArrayElementAtIndex(index);
            float line = EditorGUIUtility.singleLineHeight;
            float step = line + EditorGUIUtility.standardVerticalSpacing;
            var row = new Rect(rect.x, rect.y + k_ElementPadding / 2f, rect.width, line);

            EditorGUI.PropertyField(row, element.FindPropertyRelative("m_Asset"), s_AssetLabel);
            row.y += step;
            EditorGUI.PropertyField(row, element.FindPropertyRelative("m_Pattern"), s_PatternLabel);
            row.y += step;
            EditorGUI.PropertyField(row, element.FindPropertyRelative("m_Note"), s_NoteLabel);
            row.y += step;

            // ElementHeight isn't given the width, so keep it.
            m_TextWidth = Mathf.Max(50f, rect.width - k_IconSize - 2f);
            var view = m_Views[index];
            foreach (var info in view.Info)
            {
                float h = s_InfoStyle.CalcHeight(info, m_TextWidth);
                GUI.Label(new Rect(rect.x + k_IconSize + 2f, row.y, m_TextWidth, h), info, s_InfoStyle);
                row.y += h;
            }
            foreach (var problem in view.Problems)
            {
                float h = Mathf.Max(k_IconSize, s_ProblemStyle.CalcHeight(problem, m_TextWidth));
                GUI.Label(new Rect(rect.x, row.y, k_IconSize, k_IconSize), s_WarnIcon);
                GUI.Label(new Rect(rect.x + k_IconSize + 2f, row.y, m_TextWidth, h), problem, s_ProblemStyle);
                row.y += h;
            }
        }

        private float ElementHeight(int index)
        {
            InitStyles();
            float height = 3f * (EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing) +
                           k_ElementPadding;
            if (index >= m_Views.Length)
            {
                return height;
            }
            foreach (var info in m_Views[index].Info)
            {
                height += s_InfoStyle.CalcHeight(info, m_TextWidth);
            }
            foreach (var problem in m_Views[index].Problems)
            {
                height += Mathf.Max(k_IconSize, s_ProblemStyle.CalcHeight(problem, m_TextWidth));
            }
            return height;
        }

        private void DrawMatches()
        {
            EditorGUILayout.LabelField("Matching files", EditorStyles.boldLabel);
            if (m_Scan == null)
            {
                EditorGUILayout.LabelField(k_SearchHelp, EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("Find Matching Files"))
                {
                    m_Scan = FindMatches();
                    Rebuild();
                    GUIUtility.ExitGUI();
                }
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(m_Scan.Summary, EditorStyles.miniLabel);
                if (GUILayout.Button("Copy List", EditorStyles.miniButtonLeft, GUILayout.Width(70f)))
                {
                    EditorGUIUtility.systemCopyBuffer = string.Join("\n", m_Scan.Matches);
                }
                if (GUILayout.Button("Search Again", EditorStyles.miniButtonRight, GUILayout.Width(80f)))
                {
                    m_Scan = FindMatches();
                    Rebuild();
                    GUIUtility.ExitGUI();
                }
            }
            if (m_Scan.Matches.Count == 0)
            {
                return;
            }

            bool show = SessionState.GetBool(k_ShowMatchesKey, true);
            bool next = EditorGUILayout.Foldout(show, "Files (click to show in the Project window)", true);
            if (next != show)
            {
                SessionState.SetBool(k_ShowMatchesKey, next);
            }
            if (!next)
            {
                return;
            }
            m_MatchesScroll = EditorGUILayout.BeginScrollView(m_MatchesScroll, GUILayout.MaxHeight(240f));
            foreach (var shown in m_Scan.Shown)
            {
                if (GUILayout.Button(shown, EditorStyles.miniLabel))
                {
                    var asset = AssetDatabase.LoadMainAssetAtPath(shown.text);
                    if (asset != null)
                    {
                        EditorGUIUtility.PingObject(asset);
                    }
                }
            }
            if (m_Scan.More != null)
            {
                EditorGUILayout.LabelField(m_Scan.More, EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();
        }

        // ReorderableList would copy the last entry, so add an empty one instead.
        private void AddEntry(ReorderableList list)
        {
            int index = m_Entries.arraySize;
            m_Entries.InsertArrayElementAtIndex(index);
            var element = m_Entries.GetArrayElementAtIndex(index);
            element.FindPropertyRelative("m_Asset").objectReferenceValue = null;
            element.FindPropertyRelative("m_Pattern").stringValue = string.Empty;
            element.FindPropertyRelative("m_Note").stringValue = string.Empty;
            serializedObject.ApplyModifiedProperties();
            list.index = index;
            OnEntriesChanged();
        }

        // Also called on Undo.
        private void OnEntriesChanged()
        {
            m_Scan = null;
            Rebuild();
            Repaint();
        }

        // Builds the text under each entry.
        private void Rebuild()
        {
            if (m_Entries == null)
            {
                return;
            }
            serializedObject.Update();
            m_ThisPath = AssetDatabase.GetAssetPath(target);
            int count = m_Entries.arraySize;
            var views = new EntryView[count];
            for (int i = 0; i < count; i++)
            {
                var element = m_Entries.GetArrayElementAtIndex(i);
                var assetProp = element.FindPropertyRelative("m_Asset");
                var asset = assetProp.objectReferenceValue;
                var assetPath = asset != null ? AssetDatabase.GetAssetPath(asset) : null;
                views[i] = new EntryView
                {
                    AssetPath = string.IsNullOrEmpty(assetPath) ? null : assetPath,
                    IsFolder = !string.IsNullOrEmpty(assetPath) && AssetDatabase.IsValidFolder(assetPath),
                    Pattern = element.FindPropertyRelative("m_Pattern").stringValue,
                };
                bool missing = asset == null && assetProp.objectReferenceInstanceIDValue != 0;
                foreach (var problem in LocalOnlyEntryInfo.Problems(views[i].AssetPath, missing, views[i].Pattern))
                {
                    views[i].Problems.Add(new GUIContent(problem));
                }
            }

            var repeatedAssets = LocalOnlyEntryInfo.RepeatsEarlier(views.Select(v => v.AssetPath).ToList());
            var repeatedPatterns = LocalOnlyEntryInfo.RepeatsEarlier(views.Select(v => v.Pattern).ToList());
            var scan = m_Scan != null && m_Scan.FolderCounts.Length == count ? m_Scan : null;
            for (int i = 0; i < count; i++)
            {
                var v = views[i];
                var covers = LocalOnlyEntryInfo.Covers(v.AssetPath, v.IsFolder, scan?.FolderCounts[i]);
                if (covers != null)
                {
                    v.Info.Add(new GUIContent(covers, v.AssetPath));
                }
                if (scan != null && !string.IsNullOrWhiteSpace(v.Pattern))
                {
                    v.Info.Add(new GUIContent(LocalOnlyEntryInfo.PatternMatches(scan.PatternCounts[i])));
                }
                if (repeatedAssets[i])
                {
                    v.Problems.Add(new GUIContent(LocalOnlyEntryInfo.k_DuplicateAsset));
                }
                if (repeatedPatterns[i])
                {
                    v.Problems.Add(new GUIContent(LocalOnlyEntryInfo.k_DuplicatePattern));
                }
            }
            m_Views = views;
        }

        // Searches every asset path in the project.
        private Scan FindMatches()
        {
            Rebuild();
            int count = m_Views.Length;
            var folderMatchers = new LocalOnlyMatcher[count];
            var patternMatchers = new LocalOnlyMatcher[count];
            for (int i = 0; i < count; i++)
            {
                var v = m_Views[i];
                if (v.AssetPath != null)
                {
                    folderMatchers[i] = v.IsFolder
                        ? new LocalOnlyMatcher(null, new[] { v.AssetPath }, null)
                        : new LocalOnlyMatcher(new[] { v.AssetPath }, null, null);
                }
                if (!string.IsNullOrWhiteSpace(v.Pattern))
                {
                    patternMatchers[i] = new LocalOnlyMatcher(null, null, new[] { v.Pattern });
                }
            }

            var scan = new Scan
            {
                FolderCounts = new int[count],
                PatternCounts = new int[count],
                Matches = new List<string>(),
            };
            var hitsFolder = new bool[count];
            var hitsPattern = new bool[count];
            int searched = 0;
            foreach (var path in AssetDatabase.GetAllAssetPaths())
            {
                bool any = false;
                for (int i = 0; i < count; i++)
                {
                    hitsFolder[i] = folderMatchers[i] != null && folderMatchers[i].IsMatch(path);
                    hitsPattern[i] = patternMatchers[i] != null && patternMatchers[i].IsMatch(path);
                    any |= hitsFolder[i] || hitsPattern[i];
                }
                if (AssetDatabase.IsValidFolder(path))
                {
                    continue;
                }
                searched++;
                if (!any)
                {
                    continue;
                }
                scan.Matches.Add(path);
                for (int i = 0; i < count; i++)
                {
                    scan.FolderCounts[i] += hitsFolder[i] ? 1 : 0;
                    scan.PatternCounts[i] += hitsPattern[i] ? 1 : 0;
                }
            }
            scan.Matches.Sort(StringComparer.OrdinalIgnoreCase);
            scan.Shown = scan.Matches.Take(k_MaxShownMatches).Select(p => new GUIContent(p)).ToArray();
            scan.Summary = $"{LocalOnlyEntryInfo.Files(scan.Matches.Count)} of {searched} in the project";
            scan.More = scan.Matches.Count > scan.Shown.Length
                ? $"… and {scan.Matches.Count - scan.Shown.Length} more (Copy List has them all)"
                : null;
            return scan;
        }

        private static void InitStyles()
        {
            if (s_InfoStyle != null)
            {
                return;
            }
            s_InfoStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
            s_ProblemStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
            s_WarnIcon = EditorGUIUtility.IconContent("console.warnicon.sml");
        }
    }
}
