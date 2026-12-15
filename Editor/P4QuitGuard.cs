using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// Stops Unity quitting while Perforce operations are running and lets the user wait or cancel them. <see
    /// cref="EditorApplication.Exit"/> skips Unity's own save prompt, so <see cref="PrepareToQuit"/> shows it first.
    /// </summary>
    [InitializeOnLoad]
    internal static class P4QuitGuard
    {
        /// <summary>Console warning that lists the files to reconcile.</summary>
        internal const string k_ReconcileWarning = "Quit with unfinished Perforce operations. Reconcile these files in P4V:";

        // True while waiting for the queue to empty.
        private static bool s_QuitWhenIdle;

        static P4QuitGuard()
        {
            EditorApplication.wantsToQuit += OnWantsToQuit;
            EditorApplication.update += QuitIfIdle;
        }

        private static bool OnWantsToQuit()
        {
            if (Application.isBatchMode || P4Queue.PendingOperationCount() == 0)
            {
                return true;
            }
            // Don't open a window inside the quit callback.
            EditorApplication.delayCall += P4QuitWindow.OpenChoice;
            return false;
        }

        /// <summary>
        /// Asks to save modified scenes, then saves assets. Returns false if the user cancels.
        /// Saving can queue more checkouts.
        /// </summary>
        internal static bool PrepareToQuit()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.Log("[P4] Quit cancelled.");
                return false;
            }
            AssetDatabase.SaveAssets();
            return true;
        }

        /// <summary>
        /// Saves, then quits once every operation has finished. Returns false if the user cancels the save prompt.
        /// </summary>
        internal static bool QuitWhenIdle()
        {
            if (!PrepareToQuit())
            {
                return false;
            }
            s_QuitWhenIdle = true;
            return true;
        }

        /// <summary>Keeps Unity open. The operations carry on.</summary>
        internal static void CancelQuit()
        {
            if (s_QuitWhenIdle)
            {
                s_QuitWhenIdle = false;
                Debug.Log("[P4] Quit cancelled; the Perforce operations carry on in the background.");
            }
        }

        /// <summary>
        /// Saves, cancels every job and quits. The affected files go to the clipboard and to Editor.log, so they can
        /// still be found after a restart.
        /// </summary>
        internal static void QuitWithoutWaiting()
        {
            if (!PrepareToQuit())
            {
                return;
            }
            var cancelled = P4Queue.CancelAll();
            var paths = ReconcileList(cancelled);
            var list = string.Join("\n", paths);
            EditorGUIUtility.systemCopyBuffer = list;
            Debug.LogWarning(k_ReconcileWarning + "\n" + list);
            s_QuitWhenIdle = true;
        }

        /// <summary>Local or depot paths to reconcile for these jobs, with .meta files and no duplicates.</summary>
        internal static List<string> ReconcileList(IEnumerable<P4Job> jobs)
        {
            var paths = new List<string>();
            foreach (var job in jobs)
            {
                if (job.Files.Count == 0)
                {
                    paths.Add($"(files of '{job.Title}' not known: reconcile the whole project)");
                    continue;
                }
                foreach (var file in job.Files)
                {
                    paths.AddRange(ReconcilePaths(file));
                }
            }
            return paths.Distinct().ToList();
        }

        private static IEnumerable<string> ReconcilePaths(string file)
        {
            if (file.StartsWith("//"))
            {
                yield return file; // depot path
            }
            else if (Path.IsPathRooted(file))
            {
                yield return P4.Unescape(file); // local file spec
            }
            else
            {
                var local = P4.ToLocal(file); // asset path
                yield return local;
                if (P4.NeedsMeta(file))
                {
                    yield return local + ".meta";
                }
            }
        }

        private static void QuitIfIdle()
        {
            if (!s_QuitWhenIdle || P4Queue.PendingOperationCount() > 0)
            {
                return;
            }
            s_QuitWhenIdle = false;
            P4QuitWindow.CloseAll();
            StopReadOnlyWork();
            EditorApplication.Exit(0);
        }

        // Status refreshes and connection checks don't hold up quitting, so kill them here
        // or their p4 would outlive Unity.
        private static void StopReadOnlyWork()
        {
            P4Queue.CancelAll();
            P4Context.KillProcessesForReload();    // the connection check isn't a queued job
        }
    }
}
