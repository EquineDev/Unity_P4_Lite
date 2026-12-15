using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// The local-only list in use: the one chosen for the project in <see cref="P4ProjectSettings"/>, or, if none is
    /// chosen, the first <see cref="P4LiteLocalOnlyList"/> in the project. Results are cached until
    /// <see cref="MarkDirty"/>, so checks are cheap enough for GUI code. Main thread only.
    /// </summary>
    internal static class P4LocalOnly
    {
        /// <summary>Suggested name for a new list.</summary>
        internal const string k_NewListPath = "Assets/P4LiteLocalOnlyList.asset";

        private const string k_WarnedSeveralKey = "P4Lite.LocalOnly.WarnedSeveral";
        private const string k_WarnedMissingKey = "P4Lite.LocalOnly.WarnedMissing";
        private const int k_MaxCachedResults = 10000;

        private static bool s_Dirty = true;
        private static string s_ListPath;
        private static P4LiteLocalOnlyList s_List;
        private static bool s_ChosenForProject;
        private static string s_MissingGuid;
        private static LocalOnlyMatcher s_Matcher = LocalOnlyMatcher.Empty;

        // Answers already worked out for the current matcher (cleared when it's rebuilt).
        private static readonly Dictionary<string, bool> s_Results = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Re-reads the list on the next check. Cheap: call it on any change that might matter.</summary>
        internal static void MarkDirty()
        {
            s_Dirty = true;
        }

        /// <summary>Path of the list in use, or null if the project has none.</summary>
        internal static string ListPath
        {
            get
            {
                EnsureFresh();
                return s_ListPath;
            }
        }

        /// <summary>The list in use, or null.</summary>
        internal static P4LiteLocalOnlyList List
        {
            get
            {
                EnsureFresh();
                return s_List;
            }
        }

        /// <summary>
        /// True if the project settings choose the list (or choose none). False if the first list found is used
        /// because nothing is chosen.
        /// </summary>
        internal static bool ChosenForProject
        {
            get
            {
                EnsureFresh();
                return s_ChosenForProject;
            }
        }

        /// <summary>The GUID the project settings name if that asset can't be found, otherwise null.</summary>
        internal static string MissingListGuid
        {
            get
            {
                EnsureFresh();
                return s_MissingGuid;
            }
        }

        /// <summary>
        /// Makes <paramref name="list"/> the project's list (null for none) and saves it in the project settings, so the
        /// whole team uses it once that file is submitted.
        /// </summary>
        internal static void SetList(P4LiteLocalOnlyList list)
        {
            var guid = list == null ? string.Empty : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(list));
            if (P4ProjectSettings.WriteLocalOnlyList(guid))
            {
                MarkDirty();
                EditorApplication.RepaintProjectWindow();
            }
        }

        /// <summary>The current matcher. Immutable: capture it on the main thread to use in a background job.</summary>
        internal static LocalOnlyMatcher Matcher
        {
            get
            {
                EnsureFresh();
                return s_Matcher;
            }
        }

        /// <summary>True if this asset path (or, for a .meta, its asset) is in the local-only list.</summary>
        internal static bool IsLocalOnly(string assetPath)
        {
            EnsureFresh();
            if (s_Matcher.IsEmpty || string.IsNullOrEmpty(assetPath))
            {
                return false;
            }
            if (!s_Results.TryGetValue(assetPath, out var result))
            {
                if (s_Results.Count >= k_MaxCachedResults)
                {
                    s_Results.Clear();
                }
                result = s_Matcher.IsMatch(assetPath);
                s_Results[assetPath] = result;
            }
            return result;
        }

        /// <summary>
        /// Explicit Check Out (menu, Inspector): if any of these files are local-only, asks first. Checks out what the
        /// user agreed to, in the background as usual.
        /// </summary>
        internal static void CheckOut(List<string> assetPaths)
        {
            var proceed = Confirm(assetPaths, "Check out", "Check Out");
            if (proceed != null && proceed.Count > 0)
            {
                P4Ops.CheckOut(proceed);
            }
        }

        /// <summary>
        /// Explicit Mark for Add (menu): asks first for local-only files, like <see cref="CheckOut"/>. Local-only files
        /// inside a selected folder are skipped, unless the user chose to add local-only files anyway.
        /// </summary>
        internal static void Add(List<string> assetPaths)
        {
            var proceed = Confirm(assetPaths, "Mark for add", "Mark for Add");
            if (proceed != null && proceed.Count > 0)
            {
                P4Ops.Add(proceed, skipLocalOnly: !proceed.Any(IsLocalOnly));
            }
        }

        /// <summary>
        /// Asks where to save a new, empty list, creates it, makes it the project's list and selects it. Does nothing if
        /// the user cancels.
        /// </summary>
        internal static void CreateList()
        {
            var suggested = AssetDatabase.GenerateUniqueAssetPath(k_NewListPath);
            var path = EditorUtility.SaveFilePanelInProject("Create Local-Only Files List",
                Path.GetFileNameWithoutExtension(suggested), "asset",
                "Files in this list are saved without checking out and never marked for add.",
                Path.GetDirectoryName(suggested));
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            var list = ScriptableObject.CreateInstance<P4LiteLocalOnlyList>();
            AssetDatabase.CreateAsset(list, path);
            AssetDatabase.SaveAssets();
            SetList(list);
            Selection.activeObject = list;
            EditorGUIUtility.PingObject(list);
        }

        // The paths to go ahead with, or null if the user cancelled.
        private static List<string> Confirm(List<string> assetPaths, string verb, string buttonVerb)
        {
            var listed = assetPaths.Where(IsLocalOnly).ToList();
            if (listed.Count == 0)
            {
                return assetPaths;
            }

            var what = listed.Count == 1
                ? $"{listed[0]} is in the local-only list."
                : $"{listed.Count} files are in the local-only list:\n\n" +
                  string.Join("\n", listed.Take(P4Ops.k_MaxDialogLines)) +
                  (listed.Count > P4Ops.k_MaxDialogLines ? $"\n… and {listed.Count - P4Ops.k_MaxDialogLines} more" : "") + "\n\n";

            if (listed.Count == assetPaths.Count)
            {
                return EditorUtility.DisplayDialog("P4: Local-only", what + $" {verb} anyway?", buttonVerb + " Anyway", "Cancel")
                    ? assetPaths
                    : null;
            }

            switch (EditorUtility.DisplayDialogComplex("P4: Local-only", what + $" {verb} them anyway?",
                buttonVerb + " All", "Cancel", "Skip Local-Only"))
            {
                case 0:
                    return assetPaths;
                case 2:
                    return assetPaths.Except(listed).ToList();
                default:
                    return null;
            }
        }

        private static void EnsureFresh()
        {
            if (!s_Dirty)
            {
                return;
            }
            s_Dirty = false;
            s_Results.Clear();
            s_List = null;
            s_ListPath = null;
            s_MissingGuid = null;
            s_Matcher = LocalOnlyMatcher.Empty;

            P4ProjectSettings.ReadLocalOnlyList(out s_ChosenForProject, out var chosenGuid);
            var list = s_ChosenForProject ? LoadChosen(chosenGuid) : FindFirst();
            if (list == null)
            {
                return;
            }

            var files = new List<string>();
            var folders = new List<string>();
            var patterns = new List<string>();
            foreach (var entry in list.Entries)
            {
                if (entry == null)
                {
                    continue;
                }
                if (entry.Asset != null)
                {
                    var assetPath = AssetDatabase.GetAssetPath(entry.Asset);
                    if (!string.IsNullOrEmpty(assetPath))
                    {
                        (AssetDatabase.IsValidFolder(assetPath) ? folders : files).Add(assetPath);
                    }
                }
                if (!string.IsNullOrWhiteSpace(entry.Pattern))
                {
                    patterns.Add(entry.Pattern);
                }
            }
            s_List = list;
            s_ListPath = AssetDatabase.GetAssetPath(list);
            s_Matcher = new LocalOnlyMatcher(files, folders, patterns);
        }

        // The list the project settings name, or null for none or if it's missing.
        private static P4LiteLocalOnlyList LoadChosen(string guid)
        {
            if (string.IsNullOrEmpty(guid))
            {
                return null;
            }
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var list = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<P4LiteLocalOnlyList>(path);
            if (list == null)
            {
                s_MissingGuid = guid;
                if (!SessionState.GetBool(k_WarnedMissingKey, false))
                {
                    SessionState.SetBool(k_WarnedMissingKey, true);
                    Debug.LogWarning($"[P4] {P4ProjectSettings.k_Path} names a local-only list that isn't in the project " +
                                     $"(GUID {guid}), so no files are local-only. Get Latest, or pick the list again in " +
                                     "Preferences → P4 Lite.");
                }
            }
            return list;
        }

        // Nothing chosen: the first list by path, with a warning if there are several.
        private static P4LiteLocalOnlyList FindFirst()
        {
            var paths = AssetDatabase.FindAssets("t:" + nameof(P4LiteLocalOnlyList))
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !string.IsNullOrEmpty(p))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
            var list = paths.Count == 0 ? null : AssetDatabase.LoadAssetAtPath<P4LiteLocalOnlyList>(paths[0]);
            if (list != null && paths.Count > 1 && !SessionState.GetBool(k_WarnedSeveralKey, false))
            {
                SessionState.SetBool(k_WarnedSeveralKey, true);
                Debug.LogWarning($"[P4] There are {paths.Count} local-only lists and none is chosen for the project, " +
                                 $"so the first is used ({paths[0]}). Choose one in Preferences → P4 Lite:\n" +
                                 string.Join("\n", paths));
            }
            return list;
        }
    }
}
