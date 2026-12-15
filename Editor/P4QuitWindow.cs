using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// Shown when Unity wants to quit while Perforce operations are running. It starts as a modal window with two
    /// choices. While waiting it's a normal window, because the queue needs <see
    /// cref="EditorApplication.update"/>. Closing it keeps Unity open.
    /// </summary>
    internal sealed class P4QuitWindow : EditorWindow
    {
        /// <summary>Finishes the operations, then quits.</summary>
        internal const string k_WaitButton = "Wait and Quit";

        /// <summary>Cancels the operations and quits.</summary>
        internal const string k_QuitAnywayButton = "Quit Anyway – I'll Reconcile in P4V";

        private const float k_Width = 520;
        private const float k_Height = 340;
        private const float k_FileIndent = 18;

        private bool m_Waiting;              // false while showing the choice
        private int m_Total;                 // operations pending when the wait started
        private bool m_ClosedByCode;         // not closed by the user
        private Vector2 m_Scroll;

        /// <summary>Shows the choice, or focuses the window if it's already open.</summary>
        internal static void OpenChoice()
        {
            var open = Resources.FindObjectsOfTypeAll<P4QuitWindow>();
            if (open.Length > 0)
            {
                open[0].Focus();
                return;
            }
            if (P4Queue.PendingOperationCount() == 0)
            {
                // Everything finished in the meantime.
                P4QuitGuard.QuitWhenIdle();
                return;
            }
            var window = Create(waiting: false);
            window.ShowModalUtility();
        }

        /// <summary>Closes the quit windows without cancelling the quit.</summary>
        internal static void CloseAll()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<P4QuitWindow>())
            {
                window.m_ClosedByCode = true;
                window.Close();
            }
        }

        private static P4QuitWindow Create(bool waiting)
        {
            var window = CreateInstance<P4QuitWindow>();
            window.m_Waiting = waiting;
            window.m_Total = P4Queue.PendingOperationCount();
            window.titleContent = new GUIContent(waiting ? "P4 Lite: Waiting to Quit" : "P4 Lite: Quit");
            window.minSize = new Vector2(k_Width, k_Height);
            var main = EditorGUIUtility.GetMainWindowPosition();
            window.position = new Rect(main.center.x - k_Width / 2, main.center.y - k_Height / 2, k_Width, k_Height);
            return window;
        }

        private void OnEnable() => EditorApplication.update += RepaintWhileWaiting;

        private void OnDisable() => EditorApplication.update -= RepaintWhileWaiting;

        private void OnDestroy()
        {
            if (m_Waiting && !m_ClosedByCode)
            {
                P4QuitGuard.CancelQuit();
            }
            // In the choice window the quit has already been cancelled.
        }

        private void RepaintWhileWaiting()
        {
            if (m_Waiting)
            {
                Repaint();
            }
        }

        private void OnGUI()
        {
            var jobs = P4Queue.PendingOperations();
            m_Total = Mathf.Max(m_Total, jobs.Count);

            EditorGUILayout.LabelField($"Finishing {jobs.Count} Perforce operation{(jobs.Count == 1 ? "" : "s")}…",
                EditorStyles.boldLabel);

            if (m_Waiting)
            {
                var done = m_Total - jobs.Count;
                var bar = EditorGUILayout.GetControlRect(GUILayout.Height(18));
                EditorGUI.ProgressBar(bar, m_Total == 0 ? 1f : (float)done / m_Total, $"{done} of {m_Total} done");
                EditorGUILayout.LabelField("Unity quits when they're done. Close this window to keep Unity open instead.",
                    EditorStyles.wordWrappedMiniLabel);
            }
            else
            {
                EditorGUILayout.LabelField("Unity is waiting to quit until these finish, so Perforce records them.",
                    EditorStyles.wordWrappedMiniLabel);
            }

            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            foreach (var job in jobs)
            {
                EditorGUILayout.LabelField($"{job.Title} ({(job.Started ? "running" : "queued")})", EditorStyles.label);
                foreach (var file in job.Files.Take(P4Ops.k_MaxDialogLines))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(k_FileIndent);
                        GUILayout.Label(Path.IsPathRooted(file) ? P4.Unescape(file) : file, EditorStyles.miniLabel);
                    }
                }
                if (job.Files.Count > P4Ops.k_MaxDialogLines)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(k_FileIndent);
                        GUILayout.Label($"… and {job.Files.Count - P4Ops.k_MaxDialogLines} more", EditorStyles.miniLabel);
                    }
                }
            }
            EditorGUILayout.EndScrollView();

            if (m_Waiting)
            {
                return;
            }

            EditorGUILayout.LabelField(
                "Quitting anyway stops these operations, so Perforce may not record some of them. The affected files are " +
                "copied to the clipboard and listed in the Console (and Editor.log), so you can reconcile them in P4V.",
                EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent(k_WaitButton, "Keep Unity open until the operations finish, then quit."),
                        GUILayout.Height(26)))
                {
                    m_ClosedByCode = true;
                    Close();
                    EditorApplication.delayCall += () =>
                    {
                        if (P4QuitGuard.QuitWhenIdle() && P4Queue.PendingOperationCount() > 0)
                        {
                            Create(waiting: true).ShowUtility();
                        }
                    };
                }
                if (GUILayout.Button(new GUIContent(k_QuitAnywayButton,
                        "Stop the operations now and quit. The affected files go to the clipboard and the Console."),
                        GUILayout.Height(26)))
                {
                    m_ClosedByCode = true;
                    Close();
                    EditorApplication.delayCall += P4QuitGuard.QuitWithoutWaiting;
                }
            }
        }
    }
}
