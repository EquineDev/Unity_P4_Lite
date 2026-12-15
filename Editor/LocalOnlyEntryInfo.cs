using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace P4Lite.Editor
{
    /// <summary>Text and warnings for the entries in the local-only list's Inspector.</summary>
    internal static class LocalOnlyEntryInfo
    {
        /// <summary>The entry has no asset and no pattern.</summary>
        internal const string k_Empty = "Empty: this entry matches nothing. Pick a file or folder, or type a pattern.";

        /// <summary>The asset no longer exists.</summary>
        internal const string k_Missing = "The file or folder this pointed to was deleted, so that part matches nothing.";

        /// <summary>The entry covers everything under Assets.</summary>
        internal const string k_WholeAssets = "This covers everything under Assets: nothing there would ever be checked " +
                                              "out or added.";

        /// <summary>The pattern is a full path.</summary>
        internal const string k_Rooted = "Patterns are relative to the project folder (e.g. Assets/…), not full paths, " +
                                         "so this one matches nothing.";

        /// <summary>The pattern contains "..".</summary>
        internal const string k_DotDot = "'..' can't leave the project folder, so this pattern matches nothing.";

        /// <summary>The pattern ends in a slash.</summary>
        internal const string k_TrailingSlash = "A pattern ending in '/' matches nothing. Use 'Folder/**' for a folder " +
                                                "and everything in it.";

        /// <summary>The pattern has no folder.</summary>
        internal const string k_NoFolder = "No folder in this pattern, so it only matches files in the project folder " +
                                           "itself. Use '**/' in front for any folder, or start with 'Assets/'.";

        /// <summary>An earlier entry has the same asset.</summary>
        internal const string k_DuplicateAsset = "Same file or folder as an entry above.";

        /// <summary>An earlier entry has the same pattern.</summary>
        internal const string k_DuplicatePattern = "Same pattern as an entry above.";

        // Two unrelated paths. A pattern that matches both covers nearly everything.
        private static readonly string[] s_WholeAssetsProbes = { "Assets/Q7Folder/Q7File.prefab", "Assets/Z9File.mat" };

        private static readonly Regex s_Rooted = new Regex(@"^(?:[A-Za-z]:|//|\\\\)", RegexOptions.CultureInvariant);

        /// <summary>
        /// Describes what the asset covers, or null if there isn't one. <paramref
        /// name="fileCount"/> comes from a project search.
        /// </summary>
        internal static string Covers(string assetPath, bool isFolder, int? fileCount = null)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return null;
            }
            var text = isFolder
                ? $"Folder: {assetPath} and everything in it"
                : $"File: {assetPath} (and its .meta)";
            return fileCount.HasValue && isFolder ? $"{text} · {Files(fileCount.Value)}" : text;
        }

        /// <summary>"Pattern matches 3 files".</summary>
        internal static string PatternMatches(int fileCount)
        {
            return fileCount == 0 ? "Pattern matches no files yet" : $"Pattern matches {Files(fileCount)}";
        }

        /// <summary>"no files", "1 file" or "N files".</summary>
        internal static string Files(int count)
        {
            return count == 0 ? "no files" : count == 1 ? "1 file" : $"{count} files";
        }

        /// <summary>
        /// Problems with an entry, in display order. <paramref name="assetMissing"/> is true if the
        /// reference is set but the asset is gone.
        /// </summary>
        internal static List<string> Problems(string assetPath, bool assetMissing, string pattern)
        {
            var problems = new List<string>();
            bool hasPattern = !string.IsNullOrWhiteSpace(pattern);
            if (string.IsNullOrEmpty(assetPath) && !assetMissing && !hasPattern)
            {
                problems.Add(k_Empty);
                return problems;
            }

            if (assetMissing)
            {
                problems.Add(k_Missing);
            }
            else if (!string.IsNullOrEmpty(assetPath))
            {
                if (!IsProjectPath(assetPath))
                {
                    problems.Add($"{assetPath} is built into Unity, not a file in this project, so that part matches nothing.");
                }
                else if (string.Equals(assetPath.TrimEnd('/'), "Assets", StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add(k_WholeAssets);
                }
            }

            if (hasPattern)
            {
                var problem = PatternProblem(pattern);
                if (problem != null)
                {
                    problems.Add(problem);
                }
            }
            return problems;
        }

        /// <summary>Flags keys that repeat an earlier one, ignoring case and slash direction.</summary>
        internal static bool[] RepeatsEarlier(IReadOnlyList<string> keys)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var repeats = new bool[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(keys[i]))
                {
                    continue;
                }
                repeats[i] = !seen.Add(keys[i].Trim().Replace('\\', '/'));
            }
            return repeats;
        }

        private static string PatternProblem(string pattern)
        {
            var p = pattern.Trim();
            if (s_Rooted.IsMatch(p))
            {
                return k_Rooted;
            }
            var normalized = p.Replace('\\', '/');
            if (Array.IndexOf(normalized.Split('/'), "..") >= 0)
            {
                return k_DotDot;
            }
            if (normalized.EndsWith("/", StringComparison.Ordinal))
            {
                return k_TrailingSlash;
            }
            var regex = LocalOnlyMatcher.CompileGlob(p);
            if (Array.TrueForAll(s_WholeAssetsProbes, regex.IsMatch))
            {
                return k_WholeAssets;
            }
            if (normalized.TrimStart('/').IndexOf('/') < 0 && !normalized.StartsWith("**", StringComparison.Ordinal))
            {
                return k_NoFolder;
            }
            return null;
        }

        private static bool IsProjectPath(string path)
        {
            return string.Equals(path, "Assets", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Says whether P4 Lite uses the list at <paramref name="thisPath"/>, and why. <paramref name="inUsePath"/> is
        /// the list in use (null for none); <paramref name="chosenForProject"/> is true if the project settings choose
        /// it, false if it's the first one found.
        /// </summary>
        internal static string ListStatus(string thisPath, string inUsePath, bool chosenForProject)
        {
            if (string.IsNullOrEmpty(inUsePath))
            {
                return "P4 Lite isn't using any local-only list: the project is set to none. Click Use This List to " +
                       "use this one.";
            }
            if (string.Equals(inUsePath, thisPath, StringComparison.OrdinalIgnoreCase))
            {
                return chosenForProject
                    ? "P4 Lite uses this list: the files in it are never checked out or added. Submit it, and " +
                      $"{P4ProjectSettings.k_Path}, so the whole team shares it."
                    : "P4 Lite uses this list because it's the first one found, but it isn't chosen for the project. " +
                      "Click Use This List so the whole team uses it.";
            }
            return chosenForProject
                ? $"P4 Lite isn't using this list. The project uses {inUsePath} (Preferences → P4 Lite). Move these " +
                  "entries there and delete this one, or click Use This List."
                : $"P4 Lite isn't using this list. It uses {inUsePath}, the first one in the project, because none is " +
                  "chosen. Move these entries there and delete this one, or click Use This List.";
        }
    }
}
