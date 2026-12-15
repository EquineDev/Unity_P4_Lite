using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace P4Lite.Editor
{
    /// <summary>
    /// Checks whether a path is local-only. A .meta file matches if its asset does. Case-insensitive. Immutable, so
    /// it's safe to use from background jobs.
    /// </summary>
    internal sealed class LocalOnlyMatcher
    {
        private const string k_MetaSuffix = ".meta";

        private readonly HashSet<string> m_Files;
        private readonly HashSet<string> m_Folders;
        private readonly string[] m_FolderPrefixes;
        private readonly Regex[] m_Patterns;

        /// <summary>Matches nothing.</summary>
        internal static LocalOnlyMatcher Empty { get; } = new LocalOnlyMatcher(null, null, null);

        /// <summary>
        /// Creates a matcher from project-relative paths. Folders include their contents, and patterns are globs
        /// (see <see cref="CompileGlob"/>).
        /// </summary>
        internal LocalOnlyMatcher(IEnumerable<string> files, IEnumerable<string> folders, IEnumerable<string> patterns)
        {
            m_Files = new HashSet<string>((files ?? Enumerable.Empty<string>()).Select(Normalize),
                StringComparer.OrdinalIgnoreCase);
            m_Folders = new HashSet<string>((folders ?? Enumerable.Empty<string>()).Select(Normalize).Select(f => f.TrimEnd('/')),
                StringComparer.OrdinalIgnoreCase);
            m_FolderPrefixes = m_Folders.Select(f => f + "/").ToArray();
            m_Patterns = (patterns ?? Enumerable.Empty<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(CompileGlob)
                .ToArray();
        }

        /// <summary>True if nothing can match.</summary>
        internal bool IsEmpty => m_Files.Count == 0 && m_Folders.Count == 0 && m_Patterns.Length == 0;

        /// <summary>True if the path is local-only.</summary>
        internal bool IsMatch(string path)
        {
            if (string.IsNullOrEmpty(path) || IsEmpty)
            {
                return false;
            }
            var p = Normalize(path);
            if (p.EndsWith(k_MetaSuffix, StringComparison.OrdinalIgnoreCase))
            {
                p = p.Substring(0, p.Length - k_MetaSuffix.Length);
            }
            if (m_Files.Contains(p) || m_Folders.Contains(p))
            {
                return true;
            }
            foreach (var prefix in m_FolderPrefixes)
            {
                if (p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            foreach (var pattern in m_Patterns)
            {
                if (pattern.IsMatch(p))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Compiles a glob to a regex. <c>*</c> and <c>?</c> stay within a folder, <c>**</c> matches any number of
        /// folders, and a trailing <c>/**</c> also matches the folder itself.
        /// </summary>
        internal static Regex CompileGlob(string glob)
        {
            var g = Normalize(glob.Trim()).TrimStart('/');
            bool wholeFolder = g.EndsWith("/**", StringComparison.Ordinal);
            if (wholeFolder)
            {
                g = g.Substring(0, g.Length - 3);
            }

            var sb = new StringBuilder("^");
            for (int i = 0; i < g.Length; i++)
            {
                char c = g[i];
                if (c == '*' && i + 1 < g.Length && g[i + 1] == '*')
                {
                    i++;
                    if (i + 1 < g.Length && g[i + 1] == '/')
                    {
                        i++;
                        sb.Append("(?:.*/)?"); // zero or more folders
                    }
                    else
                    {
                        sb.Append(".*");
                    }
                }
                else if (c == '*')
                {
                    sb.Append("[^/]*");
                }
                else if (c == '?')
                {
                    sb.Append("[^/]");
                }
                else
                {
                    sb.Append(Regex.Escape(c.ToString()));
                }
            }
            sb.Append(wholeFolder ? "(?:/.*)?$" : "$");
            return new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static string Normalize(string path) => path.Replace('\\', '/');
    }
}
