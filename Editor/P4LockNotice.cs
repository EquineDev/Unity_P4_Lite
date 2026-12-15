using System.Collections.Generic;
using UnityEditor;

namespace P4Lite.Editor
{
    /// <summary>
    /// Locked prefabs the user has already been told about this session, so a save on every change doesn't bring
    /// the dialog back each time. Kept in SessionState, so a script reload doesn't forget them. Main thread only.
    /// </summary>
    internal static class P4LockNotice
    {
        private const string k_Key = "P4Lite.LockNotice.Told";

        private static HashSet<string> s_Told;

        /// <summary>Prefabs already reported as locked this session.</summary>
        internal static HashSet<string> Told
        {
            get
            {
                if (s_Told == null)
                {
                    s_Told = FirstEditCheckOut.ParseSeen(SessionState.GetString(k_Key, string.Empty));
                }
                return s_Told;
            }
        }

        /// <summary>Remembers the prefabs in <paramref name="assetPaths"/>. Other files are always reported.</summary>
        internal static void MarkTold(IEnumerable<string> assetPaths)
        {
            bool changed = false;
            foreach (var p in assetPaths)
            {
                if (P4SaveBlock.IsPrefab(p) && Told.Add(p))
                {
                    changed = true;
                }
            }
            if (changed)
            {
                SessionState.SetString(k_Key, FirstEditCheckOut.FormatSeen(s_Told));
            }
        }
    }
}
