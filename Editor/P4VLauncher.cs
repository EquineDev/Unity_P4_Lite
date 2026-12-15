using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;

namespace P4Lite.Editor
{
    /// <summary>
    /// Opens a pending changelist in P4V using P4 Lite's connection. P4V 2021.1 and later, or an older one with p4vc,
    /// opens the submit dialog. Anything else opens the pending tab, which hasn't been tested.
    /// </summary>
    internal static class P4VLauncher
    {
        // P4V 2021.1 merged p4vc into p4v.exe.
        private const int k_FirstP4VWithBuiltInP4vc = 2021;

        /// <summary>How to start P4V.</summary>
        internal enum Mode
        {
            /// <summary><c>p4v -p4vc submit -c N</c></summary>
            BuiltInP4vc,

            /// <summary><c>p4vc submit -c N</c></summary>
            SeparateP4vc,

            /// <summary><c>p4v -t pending</c></summary>
            PendingTab,
        }

        /// <summary>
        /// Opens a changelist in P4V and returns immediately. Shows a dialog if P4V
        /// can't be started. Main thread only.
        /// </summary>
        internal static void Open(string change)
        {
            var myClient = P4.MyClient;
            P4Queue.Enqueue("Open in P4V", ctx =>
            {
                // Our own settings override these.
                var set = ctx.Run("set -q", needsLogin: false); // has to work while logged out
                var vars = ParseSet(set.Output);
                var port = !string.IsNullOrEmpty(ctx.Port) ? ctx.Port : Get(vars, "P4PORT");
                var user = !string.IsNullOrEmpty(ctx.User) ? ctx.User : Get(vars, "P4USER");
                var client = !string.IsNullOrEmpty(ctx.Client) ? ctx.Client : myClient ?? Get(vars, "P4CLIENT");

                string error;
                var exe = FindP4V(ctx.Exe, out var mode);
                if (exe == null)
                {
                    error = "P4V wasn't found on this machine.";
                }
                else
                {
                    error = Start(exe, BuildArguments(mode, port, user, client, change));
                    if (error == null && ctx.Verbose)
                    {
                        UnityEngine.Debug.Log($"[P4] Opened changelist {change} in P4V ({mode}).");
                    }
                }
                if (error != null)
                {
                    P4Queue.OnMain(() => EditorUtility.DisplayDialog("P4: Open in P4V",
                        $"{error}\n\nOpen P4V yourself and find pending changelist {change} " +
                        "(View > Pending Changelists) to resolve and submit it.", "OK"));
                }
            }, holdReloads: false); // read-only
        }

        /// <summary>Builds P4V's command line, leaving out empty values.</summary>
        internal static string BuildArguments(Mode mode, string port, string user, string client, string change)
        {
            var args = new StringBuilder();
            if (mode == Mode.BuiltInP4vc)
            {
                args.Append("-p4vc ");
            }
            Add(args, "-p", port);
            Add(args, "-u", user);
            Add(args, "-c", client);
            if (mode == Mode.PendingTab)
            {
                args.Append("-t pending");
            }
            else
            {
                args.Append("submit -c ").Append(change);
            }
            return args.ToString().TrimEnd();
        }

        /// <summary>Parses <c>p4 set -q</c> output.</summary>
        internal static Dictionary<string, string> ParseSet(string output)
        {
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in (output ?? string.Empty).Split('\n'))
            {
                var line = raw.Trim();
                var eq = line.IndexOf('=');
                if (eq > 0)
                {
                    vars[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            return vars;
        }

        // Looks next to p4, on PATH and in the usual install folders. Returns null if P4V isn't found.
        private static string FindP4V(string p4Exe, out Mode mode)
        {
            mode = Mode.BuiltInP4vc;
            bool windows = Environment.OSVersion.Platform == PlatformID.Win32NT; // Application.platform is main-thread
            var dirs = new List<string>();
            if (!string.IsNullOrEmpty(p4Exe) && Path.IsPathRooted(p4Exe))
            {
                dirs.Add(Path.GetDirectoryName(p4Exe));
            }
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                .Split(Path.PathSeparator).Where(d => d.Length > 0));
            if (windows)
            {
                dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Perforce"));
            }
            else
            {
                dirs.Add("/Applications/p4v.app/Contents/MacOS");
                dirs.Add("/usr/local/bin");
            }

            var p4vName = windows ? "p4v.exe" : "p4v";
            foreach (var dir in dirs)
            {
                string p4v;
                try
                {
                    p4v = Path.Combine(dir.Trim('"'), p4vName);
                }
                catch (ArgumentException)
                {
                    continue; // malformed PATH entry
                }
                if (!File.Exists(p4v))
                {
                    continue;
                }
                var separateP4vc = Path.Combine(Path.GetDirectoryName(p4v), windows ? "p4vc.exe" : "p4vc");
                if (File.Exists(separateP4vc) && !HasBuiltInP4vc(p4v, windows))
                {
                    mode = Mode.SeparateP4vc;
                    return separateP4vc;
                }
                mode = HasBuiltInP4vc(p4v, windows) ? Mode.BuiltInP4vc : Mode.PendingTab;
                return p4v;
            }
            return null;
        }

        // The version can only be read on Windows, so assume a recent P4V elsewhere.
        private static bool HasBuiltInP4vc(string p4v, bool windows)
        {
            if (!windows)
            {
                return true;
            }
            try
            {
                return FileVersionInfo.GetVersionInfo(p4v).FileMajorPart >= k_FirstP4VWithBuiltInP4vc;
            }
            catch (Exception)
            {
                return true;
            }
        }

        // Returns null, or the error if P4V couldn't start.
        private static string Start(string exe, string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, arguments)
                {
                    UseShellExecute = false,
                    WorkingDirectory = P4.ProjectRoot,
                };
                using (Process.Start(psi))
                {
                }
                return null;
            }
            catch (Exception e)
            {
                return $"P4V couldn't be started ({exe}): {e.Message}";
            }
        }

        private static void Add(StringBuilder args, string flag, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                args.Append(flag).Append(' ').Append(P4.Quote(value)).Append(' ');
            }
        }

        private static string Get(Dictionary<string, string> vars, string name) =>
            vars.TryGetValue(name, out var value) ? value : null;
    }
}
