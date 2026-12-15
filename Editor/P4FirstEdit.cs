using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// Checks out a Timeline or prefab in the background the first time it's changed, so you hear about a lock before
    /// you save. Needs "Check out on save".
    /// </summary>
    internal static class P4FirstEdit
    {
        // Files already handled. Kept in SessionState so a script reload doesn't ask again.
        private const string k_SeenKey = "P4Lite.FirstEdit.Seen";

        private static HashSet<string> s_Seen;
        private static readonly List<string> s_Pending = new List<string>();

        [InitializeOnLoadMethod]
        private static void Init()
        {
            if (Application.isBatchMode)
            {
                return;
            }
            ObjectChangeEvents.changesPublished += OnChanges;

            // Prefab Mode edits change objects in the stage's scene, not the asset, so they need this event.
            PrefabStage.prefabStageDirtied += stage => Queue(stage.assetPath);
        }

        /// <summary>Marks a file as handled this session, e.g. because a save has already tried to check it out.</summary>
        internal static void MarkHandled(string assetPath)
        {
            Remember(assetPath);
        }

        // Called for every change in the editor, so only look at the extension here and
        // leave the rest for the next tick.
        private static void OnChanges(ref ObjectChangeEventStream stream)
        {
            for (int i = 0; i < stream.length; i++)
            {
                GUID guid;
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        stream.GetChangeAssetObjectPropertiesEvent(i, out var change);
                        guid = change.guid;
                        break;
                    case ObjectChangeKind.CreateAssetObject:
                        stream.GetCreateAssetObjectEvent(i, out var create);
                        guid = create.guid;
                        break;
                    case ObjectChangeKind.DestroyAssetObject:
                        stream.GetDestroyAssetObjectEvent(i, out var destroy);
                        guid = destroy.guid;
                        break;
                    default:
                        continue;
                }
                Queue(AssetDatabase.GUIDToAssetPath(guid));
            }
        }

        // Only the extension is checked here; the rest waits for the next tick.
        private static void Queue(string path)
        {
            if (!FirstEditCheckOut.IsWatched(path) || s_Pending.Contains(path))
            {
                return;
            }
            if (s_Pending.Count == 0)
            {
                EditorApplication.delayCall += Flush;
            }
            s_Pending.Add(path);
        }

        private static void Flush()
        {
            var paths = new List<string>(s_Pending);
            s_Pending.Clear();
            if (!P4Settings.Enabled || !P4Settings.CheckoutOnSave)
            {
                return;
            }

            var seen = Seen;
            foreach (var path in paths)
            {
                var step = FirstEditCheckOut.Decide(path, seen.Contains(path), P4LocalOnly.IsLocalOnly(path),
                    P4.IsConnected, P4Ops.IsReadOnly);
                if (step == FirstEditStep.Later)
                {
                    continue; // try again on the next change
                }
                Remember(path);
                if (step == FirstEditStep.CheckOut)
                {
                    P4Ops.CheckOutOnFirstEdit(path);
                }
            }
        }

        private static HashSet<string> Seen
        {
            get
            {
                if (s_Seen == null)
                {
                    s_Seen = FirstEditCheckOut.ParseSeen(SessionState.GetString(k_SeenKey, string.Empty));
                }
                return s_Seen;
            }
        }

        private static void Remember(string path)
        {
            if (Seen.Add(path))
            {
                SessionState.SetString(k_SeenKey, FirstEditCheckOut.FormatSeen(s_Seen));
            }
        }
    }
}
