using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>Runs p4 jobs in order on a background thread and returns results on the main thread.</summary>
    [InitializeOnLoad]
    internal static class P4Queue
    {
        private static readonly ConcurrentQueue<Action> s_MainThread = new ConcurrentQueue<Action>();
        private static readonly object s_Gate = new object();
        private static Task s_Tail = Task.CompletedTask;
        private static int s_Pending;

        // Includes jobs whose onDone hasn't run yet. Guarded by s_Gate.
        private static readonly List<P4Job> s_Jobs = new List<P4Job>();

        /// <summary>Number of queued and running jobs.</summary>
        internal static int Pending => Volatile.Read(ref s_Pending);

        /// <summary>Queued and running jobs that change something in Perforce, oldest first. Thread-safe.</summary>
        internal static List<P4Job> PendingOperations()
        {
            lock (s_Gate)
            {
                return s_Jobs.Where(j => j.ChangesState).ToList();
            }
        }

        /// <summary>Number of jobs in <see cref="PendingOperations"/>. Thread-safe, no allocation.</summary>
        internal static int PendingOperationCount()
        {
            lock (s_Gate)
            {
                int count = 0;
                foreach (var job in s_Jobs)
                {
                    if (job.ChangesState)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        /// <summary>
        /// Cancels every job and kills the running p4, without waiting. Cancelled jobs run <c>onCancelled</c> instead
        /// of <c>onDone</c>. Returns the ones that would have changed something. Main thread only.
        /// </summary>
        internal static List<P4Job> CancelAll()
        {
            lock (s_Gate)
            {
                foreach (var job in s_Jobs)
                {
                    job.Context.Cancel();
                }
                return s_Jobs.Where(j => j.ChangesState).ToList();
            }
        }

        static P4Queue()
        {
            EditorApplication.update += Drain;
            // Read-only jobs don't hold up a reload, so kill their p4.
            AssemblyReloadEvents.beforeAssemblyReload += P4Context.KillProcessesForReload;
        }

        /// <summary>Runs an action on the main thread. Thread-safe.</summary>
        internal static void OnMain(Action action) => s_MainThread.Enqueue(action);

        private static void Drain()
        {
            while (s_MainThread.TryDequeue(out var a))
            {
                try
                {
                    a();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        /// <summary>
        /// Queues a job. <paramref name="work"/> runs in the background and <paramref name="onDone"/> on
        /// the main thread. Jobs still run while logged out so their cleanup happens, but p4 doesn't
        /// start. Call from the main thread.
        /// </summary>
        /// <param name="files">
        /// Asset or depot paths the job acts on, listed if the user quits before it finishes.
        /// </param>
        /// <param name="onCancelled">
        /// Runs on the main thread instead of <paramref name="onDone"/> if the job is cancelled. Use it for
        /// cleanup that always has to happen.
        /// </param>
        /// <param name="holdReloads">
        /// Makes script reloads wait for the job. Only pass false for read-only jobs: a reload kills their p4 and
        /// <paramref name="onDone"/> never runs.
        /// </param>
        internal static void Enqueue(string title, Action<P4Context> work, Action onDone = null, bool showProgress = false,
            bool holdReloads = true, IEnumerable<string> files = null, Action onCancelled = null)
        {
            var ctx = P4Context.Snapshot();
            ctx.KillOnReload = !holdReloads;
            var job = new P4Job
            {
                Title = title,
                Files = files?.Where(f => !string.IsNullOrEmpty(f)).Distinct().ToList() ?? new List<string>(),
                ChangesState = holdReloads,
                Context = ctx,
            };

            // A reload halfway through would drop the job.
            if (holdReloads)
            {
                EditorApplication.LockReloadAssemblies();
            }
            Interlocked.Increment(ref s_Pending);
            int progressId = showProgress ? Progress.Start("P4: " + title, null, Progress.Options.Indefinite) : -1;

            lock (s_Gate)
            {
                s_Jobs.Add(job);
                s_Tail = s_Tail.ContinueWith(_ =>
                {
                    try
                    {
                        if (!ctx.Cancelled)
                        {
                            job.Started = true;
                            work(ctx);
                        }
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                    }
                    finally
                    {
                        OnMain(() =>
                        {
                            Interlocked.Decrement(ref s_Pending);
                            if (progressId >= 0)
                            {
                                Progress.Finish(progressId);
                            }
                            if (holdReloads)
                            {
                                EditorApplication.UnlockReloadAssemblies();
                            }
                            lock (s_Gate)
                            {
                                s_Jobs.Remove(job);
                            }
                            if (job.ChangesState && ctx.LoginFailed && !ctx.Cancelled)
                            {
                                Debug.LogWarning(P4Login.NotDoneMessage(job.Title, job.Files));
                            }
                            if (ctx.Cancelled)
                            {
                                onCancelled?.Invoke();
                            }
                            else
                            {
                                onDone?.Invoke();
                            }
                        });
                    }
                }, TaskScheduler.Default);
            }
        }
    }
}
