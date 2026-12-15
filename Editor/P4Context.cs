using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Debug = UnityEngine.Debug;

namespace P4Lite.Editor
{
    /// <summary>Connection settings read on the main thread, so p4 can run on any thread.</summary>
    internal sealed class P4Context
    {
        /// <summary>The p4 executable, as a name on PATH or a full path.</summary>
        internal string Exe;

        /// <summary>P4PORT override. If empty, p4 uses its own settings.</summary>
        internal string Port;

        /// <summary>P4USER override. If empty, p4 uses its own settings.</summary>
        internal string User;

        /// <summary>P4CLIENT override. If empty, p4 uses its own settings.</summary>
        internal string Client;

        /// <summary>Log every command and its output to the Console.</summary>
        internal bool Verbose;

        /// <summary>
        /// Kill this context's p4 when a script reload starts. Set by <see
        /// cref="P4Queue.Enqueue"/> for read-only jobs.
        /// </summary>
        internal bool KillOnReload;

        /// <summary>Called when a command fails with a login error, on the thread that ran it.</summary>
        internal Action LoginLost;

        private volatile bool m_LoginFailed;

        /// <summary>True if a command failed or was blocked because the user isn't logged in.</summary>
        internal bool LoginFailed => m_LoginFailed;

        /// <summary>Replaces <see cref="Snapshot"/> in tests.</summary>
        internal static Func<P4Context> SnapshotForTests { get; set; }

        // The running p4 process, if any. Guarded by m_ProcessLock.
        private readonly object m_ProcessLock = new object();
        private Process m_Running;
        private volatile bool m_Cancelled;

        /// <summary>True after <see cref="Cancel"/>. No more p4 commands will run.</summary>
        internal bool Cancelled => m_Cancelled;

        /// <summary>
        /// Kills the running p4 process and stops later commands from starting. Doesn't wait. Thread-safe.
        /// </summary>
        internal void Cancel()
        {
            lock (m_ProcessLock)
            {
                m_Cancelled = true;
                KillQuietly(m_Running);
            }
        }

        private static void KillQuietly(Process process)
        {
            if (process == null)
            {
                return;
            }
            try
            {
                process.Kill();
            }
            catch
            {
                // already gone
            }
        }

        // Processes to kill on a script reload. Guarded by s_KillableLock.
        private sealed class RunningProcess
        {
            internal Process Process;
            internal volatile bool Killed;
        }

        private static readonly object s_KillableLock = new object();
        private static readonly HashSet<RunningProcess> s_Killable = new HashSet<RunningProcess>();

        /// <summary>
        /// Kills every p4 process started with <see cref="KillOnReload"/>, without waiting for them to exit. Called
        /// before a script reload and before Unity quits.
        /// </summary>
        internal static void KillProcessesForReload()
        {
            lock (s_KillableLock)
            {
                foreach (var running in s_Killable)
                {
                    running.Killed = true;
                    try
                    {
                        running.Process.Kill();
                    }
                    catch
                    {
                        // already gone
                    }
                }
            }
        }

        /// <summary>Reads the current settings. Main thread only.</summary>
        internal static P4Context Snapshot() => SnapshotForTests != null ? SnapshotForTests() : new P4Context
        {
            Exe = P4Settings.Executable,
            Port = P4Settings.Port,
            User = P4Settings.User,
            Client = P4Settings.Client,
            Verbose = P4Settings.Verbose,
            LoginLost = P4.OnLoginLost,
        };

        /// <summary>Runs a p4 command and waits for it. Every p4 command goes through here. Thread-safe.</summary>
        /// <param name="command">The command and its options, e.g. "revert -a".</param>
        /// <param name="fileArgs">File specs, passed in an arg file. If the list is empty, nothing runs.</param>
        /// <param name="stdin">Text to send to stdin, e.g. for "change -i".</param>
        /// <param name="ztag">Adds -ztag. Read the output with <see cref="P4.ParseZtag"/>.</param>
        /// <param name="timeoutMs">p4 is killed after this long.</param>
        /// <param name="needsLogin">
        /// False only for the connection check and "p4 set", which still run while logged out.
        /// </param>
        internal P4Result Run(string command, IEnumerable<string> fileArgs = null, string stdin = null,
            bool ztag = false, int timeoutMs = P4Timeouts.k_DefaultCommandMs, bool needsLogin = true)
        {
            if (m_Cancelled)
            {
                return CancelledResult(command);
            }
            if (needsLogin && P4Login.Required)
            {
                m_LoginFailed = true;
                return P4Login.BlockedResult(command);
            }
            var args = new StringBuilder();
            if (!string.IsNullOrEmpty(Port))
            {
                args.Append("-p ").Append(P4.Quote(Port)).Append(' ');
            }
            if (!string.IsNullOrEmpty(User))
            {
                args.Append("-u ").Append(P4.Quote(User)).Append(' ');
            }
            if (!string.IsNullOrEmpty(Client))
            {
                args.Append("-c ").Append(P4.Quote(Client)).Append(' ');
            }
            args.Append("-zprog=P4Lite -zversion=1.1 -v net.maxwait=").Append(P4Timeouts.k_NetMaxWaitSeconds).Append(' ');
            if (ztag)
            {
                args.Append("-ztag ");
            }

            string argFile = null;
            if (fileArgs != null)
            {
                var list = fileArgs.Where(f => !string.IsNullOrEmpty(f)).Distinct().ToList();
                // Many p4 commands act on every file when given none, so never run with an empty list.
                if (list.Count == 0)
                {
                    return new P4Result();
                }
                argFile = Path.GetTempFileName();
                File.WriteAllLines(argFile, list, new UTF8Encoding(false));
                args.Append("-x ").Append(P4.Quote(argFile)).Append(' ');
            }
            args.Append(command);

            var result = new P4Result();
            var psi = new ProcessStartInfo(Exe, args.ToString())
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true, // closed below, so a password prompt fails instead of hanging
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = P4.ProjectRoot, // so P4CONFIG files are found
            };

            RunningProcess running = null;
            try
            {
                using (var proc = Process.Start(psi))
                {
                    lock (m_ProcessLock)
                    {
                        m_Running = proc;
                        if (m_Cancelled)
                        {
                            KillQuietly(proc); // cancelled while starting
                        }
                    }

                    if (KillOnReload)
                    {
                        running = new RunningProcess { Process = proc };
                        lock (s_KillableLock)
                        {
                            s_Killable.Add(running);
                        }
                    }

                    if (stdin != null)
                    {
                        var bytes = new UTF8Encoding(false).GetBytes(stdin);
                        proc.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    }
                    proc.StandardInput.Close();

                    var outTask = proc.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try
                        {
                            proc.Kill();
                        }
                        catch
                        {
                            // already gone
                        }
                        result.ExitCode = P4Result.k_ExitTimedOut;
                        result.Errors = $"p4 {command} timed out after {timeoutMs / 1000.0:0.#}s.";
                    }
                    else
                    {
                        proc.WaitForExit();
                        result.Output = outTask.Result;
                        result.Errors = errTask.Result;
                        result.ExitCode = proc.ExitCode;
                    }

                    if (running != null && running.Killed)
                    {
                        result.ExitCode = P4Result.k_ExitCancelled;
                        result.Errors = $"p4 {command} was stopped because a script reload started.";
                    }
                    if (m_Cancelled)
                    {
                        result = CancelledResult(command);
                    }
                }
            }
            catch (Win32Exception e)
            {
                result.ExitCode = P4Result.k_ExitCouldNotStart;
                result.Errors = $"Could not start '{Exe}': {e.Message}. " +
                                "Is the Perforce command-line client (p4) installed and on PATH?";
            }
            finally
            {
                lock (m_ProcessLock)
                {
                    m_Running = null;
                }
                if (running != null)
                {
                    lock (s_KillableLock)
                    {
                        s_Killable.Remove(running);
                    }
                }
                if (argFile != null)
                {
                    try
                    {
                        File.Delete(argFile);
                    }
                    catch
                    {
                        // ignore
                    }
                }
            }

            result.LoginError = P4Login.IsLoginError(result);
            if (result.LoginError && needsLogin)
            {
                m_LoginFailed = true;
                LoginLost?.Invoke();
            }

            if (Verbose)
            {
                Debug.Log($"[P4] p4 {command} (exit {result.ExitCode})\n{result.Output}\n{result.Errors}".TrimEnd());
            }
            return result;
        }

        private static P4Result CancelledResult(string command) => new P4Result
        {
            ExitCode = P4Result.k_ExitCancelled,
            Output = string.Empty,
            Errors = $"p4 {command} was stopped: Unity is quitting.",
        };
    }
}
