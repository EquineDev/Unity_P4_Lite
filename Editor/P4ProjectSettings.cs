using System;
using System.IO;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// Settings shared by the whole team, in <c>ProjectSettings/P4LiteSettings.json</c>: submit it like the rest of
    /// ProjectSettings. Today that's only the local-only list. Read when <see cref="P4LocalOnly"/> rebuilds, never per
    /// repaint. Main thread only.
    /// </summary>
    internal static class P4ProjectSettings
    {
        /// <summary>Project-relative path of the file.</summary>
        internal const string k_Path = "ProjectSettings/P4LiteSettings.json";

        // The file's contents. JsonUtility needs a serializable class.
        [Serializable]
        private class Data
        {
            /// <summary>True once a list (or none) has been chosen for the project.</summary>
            [SerializeField] internal bool LocalOnlyListSet;

            /// <summary>The chosen list's GUID, or empty for none.</summary>
            [SerializeField] internal string LocalOnlyListGuid = string.Empty;
        }

        /// <summary>
        /// Reads the local-only list choice from the file's text. <paramref name="isSet"/> is false if the project
        /// hasn't chosen one (then the first list found is used). If it's true, an empty <paramref name="guid"/>
        /// means "no list". Bad or empty text counts as not set.
        /// </summary>
        internal static void Parse(string json, out bool isSet, out string guid)
        {
            isSet = false;
            guid = string.Empty;
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }
            try
            {
                var data = JsonUtility.FromJson<Data>(json);
                if (data != null)
                {
                    isSet = data.LocalOnlyListSet;
                    guid = data.LocalOnlyListGuid ?? string.Empty;
                }
            }
            catch (ArgumentException)
            {
                // Not valid JSON: treat as not set.
            }
        }

        /// <summary>The file's text for a local-only list choice.</summary>
        internal static string Format(bool isSet, string guid)
        {
            return JsonUtility.ToJson(new Data { LocalOnlyListSet = isSet, LocalOnlyListGuid = guid ?? string.Empty },
                prettyPrint: true) + "\n";
        }

        /// <summary>Reads the file. Missing or unreadable counts as not set.</summary>
        internal static void ReadLocalOnlyList(out bool isSet, out string guid)
        {
            string json = null;
            try
            {
                var local = P4.ToLocal(k_Path);
                if (File.Exists(local))
                {
                    json = File.ReadAllText(local);
                }
            }
            catch (IOException e)
            {
                Debug.LogWarning($"[P4] Couldn't read {k_Path}: {e.Message}");
            }
            catch (UnauthorizedAccessException e)
            {
                Debug.LogWarning($"[P4] Couldn't read {k_Path}: {e.Message}");
            }
            Parse(json, out isSet, out guid);
        }

        /// <summary>
        /// Saves the project's local-only list (an empty <paramref name="guid"/> means none). If the file is in
        /// Perforce and not checked out, it's made writable, written, and checked out in the background, like a save
        /// when Perforce is slow; no p4 runs on the main thread. Returns false if it couldn't be written.
        /// </summary>
        internal static bool WriteLocalOnlyList(string guid)
        {
            var local = P4.ToLocal(k_Path);
            bool existed = File.Exists(local);
            bool wasReadOnly = existed && P4Ops.IsReadOnly(k_Path);
            if (wasReadOnly && !P4Ops.MakeWritable(k_Path))
            {
                return false; // locked by someone else; MakeWritable has said so
            }

            try
            {
                File.WriteAllText(local, Format(true, guid));
            }
            catch (IOException e)
            {
                Debug.LogWarning($"[P4] Couldn't save {k_Path}: {e.Message}");
                return false;
            }
            catch (UnauthorizedAccessException e)
            {
                Debug.LogWarning($"[P4] Couldn't save {k_Path}: {e.Message}");
                return false;
            }

            if (P4Settings.Active)
            {
                if (wasReadOnly)
                {
                    P4Ops.CheckOut(new[] { k_Path }, includeMeta: false, checkLatest: false,
                        failHint: $"{k_Path} was changed without a checkout; reconcile it in P4V.");
                }
                else if (!existed && P4Settings.AutoAdd)
                {
                    P4Ops.Add(new[] { k_Path });
                }
            }
            else if (wasReadOnly)
            {
                Debug.LogWarning($"[P4] Made {k_Path} writable to save the local-only list. Check it out or reconcile " +
                                 "it in P4V before you submit.");
            }
            return true;
        }
    }
}
