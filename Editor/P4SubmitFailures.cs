using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace P4Lite.Editor
{
    /// <summary>
    /// Parses failed submits into a message for the user. The p4 messages matched here haven't been
    /// checked against a live server.
    /// </summary>
    internal static class P4SubmitFailures
    {
        // "//depot/a.prefab - must resolve #3 before submitting" or "must sync/resolve #4".
        private static readonly Regex s_MustResolve =
            new Regex(@"^(?<file>//[^#\r\n]+?)(?:#[\d,#]+)? - must (?:sync/)?resolve\b", RegexOptions.IgnoreCase);

        // "//depot/a.unity - locked by bob@bob_ws" or "already locked by".
        private static readonly Regex s_LockedBy =
            new Regex(@"^(?<file>//[^#\r\n]+?)(?:#\d+)? - (?:already )?locked by (?<who>\S+)", RegexOptions.IgnoreCase);

        // Out of date messages that don't name a file.
        private static readonly string[] s_OutOfDate =
        {
            "must be resolved",
            "merges still pending",
            "out of date files",
        };

        // "Submit validation failed -- fix problems then use 'p4 submit -c 1234'.",
        // followed by the trigger's own text.
        private const string k_TriggerHeader = "validation failed";

        // Lines p4 adds around the actual reason.
        private static readonly string[] s_BoilerplatePrefixes =
        {
            "Submit validation failed",
            "Submit aborted",
            "Submitting change",
            "Locking ",
        };

        // The connection dropped, so the submit may still have gone through.
        private static readonly string[] s_ConnectionLost =
        {
            "connect to server failed",
            "tcp receive",
            "tcp send",
            "ssl receive",
            "ssl send",
            "partner exited unexpectedly",
            "rpctransport",
            "exceeded maximum configured duration",
            "connection reset",
        };

        /// <summary>
        /// True if the submit timed out or lost its connection. Check with <c>p4
        /// describe</c> before calling it a failure.
        /// </summary>
        internal static bool MaybeLostConnection(P4Result r)
        {
            if (r.TimedOut)
            {
                return true;
            }
            var text = (r.Errors ?? string.Empty) + "\n" + (r.Output ?? string.Empty);
            return s_ConnectionLost.Any(s => text.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>Works out why a submit failed.</summary>
        internal static SubmitFailure Classify(string change, IList<string> depotFiles, P4Result r)
        {
            var details = ((r.Errors ?? string.Empty) + "\n" + (r.Output ?? string.Empty)).Replace("\r", "").Trim();
            var lines = details.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var failure = new SubmitFailure
            {
                Change = change,
                DepotFiles = depotFiles.ToList(),
                Details = details,
            };

            // Check triggers first, because their text can contain anything, including "locked" or "resolve".
            if (details.IndexOf(k_TriggerHeader, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var message = lines.Where(l => !IsBoilerplate(l)).ToList();
                failure.Message = message.Count > 0 ? string.Join("\n", message) : details;
                return failure;
            }

            var mustResolve = lines.Select(l => s_MustResolve.Match(l)).Where(m => m.Success)
                .Select(m => m.Groups["file"].Value).Distinct().ToList();
            if (mustResolve.Count > 0 || s_OutOfDate.Any(s => details.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var files = mustResolve.Count > 0 ? mustResolve : failure.DepotFiles;
                failure.Message = $"Someone submitted a newer version of: {FileList(files, ", ")}. Resolve in P4V, then submit.";
                return failure;
            }

            var locked = lines.Select(l => s_LockedBy.Match(l)).Where(m => m.Success).ToList();
            if (locked.Count > 0)
            {
                failure.Message = string.Join("\n", locked
                    .Take(P4Ops.k_MaxDialogLines)
                    .Select(m => $"{m.Groups["file"].Value} is locked by {m.Groups["who"].Value}.")) +
                    (locked.Count > P4Ops.k_MaxDialogLines ? $"\n… and {locked.Count - P4Ops.k_MaxDialogLines} more" : "");
                return failure;
            }

            var rest = lines.Where(l => !IsBoilerplate(l)).ToList();
            failure.Message = rest.Count > 0 ? string.Join("\n", rest) : (details.Length > 0 ? details : "Perforce gave no reason.");
            return failure;
        }

        /// <summary>Failure for a submit that may not have reached the server.</summary>
        internal static SubmitFailure MaybeNotSubmitted(string change, IList<string> depotFiles, P4Result submit, bool stillPending)
        {
            return new SubmitFailure
            {
                Change = change,
                DepotFiles = depotFiles.ToList(),
                Message = "The submit may not have reached the server. " + (stillPending
                    ? $"Changelist {change} is still pending."
                    : $"P4 Lite couldn't check whether changelist {change} was submitted: look in P4V."),
                Details = ((submit.Errors ?? string.Empty) + "\n" + (submit.Output ?? string.Empty)).Replace("\r", "").Trim(),
            };
        }

        /// <summary>
        /// Reads the status and changelist number from <c>p4 -ztag describe</c>. Both are
        /// null if there's no change record.
        /// </summary>
        internal static void ParseDescribe(string ztagOutput, out string status, out string change)
        {
            status = null;
            change = null;
            var record = P4.ParseZtag(ztagOutput ?? string.Empty).FirstOrDefault(d => d.ContainsKey("status"));
            if (record == null)
            {
                return;
            }
            status = record["status"];
            record.TryGetValue("change", out change);
        }

        /// <summary>Joins up to <see cref="P4Ops.k_MaxDialogLines"/> files, then "and N more".</summary>
        internal static string FileList(IList<string> files, string separator)
        {
            var shown = string.Join(separator, files.Take(P4Ops.k_MaxDialogLines));
            return files.Count > P4Ops.k_MaxDialogLines
                ? shown + $"{separator}… and {files.Count - P4Ops.k_MaxDialogLines} more"
                : shown;
        }

        private static bool IsBoilerplate(string line) =>
            s_BoilerplatePrefixes.Any(p => line.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }
}
