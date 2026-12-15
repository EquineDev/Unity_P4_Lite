using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace P4Lite.Editor
{
    /// <summary>
    /// Detects login errors and blocks p4 while the user is logged out. Thread-safe unless noted. The connection state
    /// itself is in <see cref="P4"/>.
    /// </summary>
    internal static class P4Login
    {
        /// <summary>Shown once each time the login is lost.</summary>
        internal const string k_Message = "Please log in with P4V to update your ticket";

        /// <summary>Shown in Preferences while logged out.</summary>
        internal const string k_MismatchHint =
            "P4V must connect with exactly this server address and user, or its login won't apply here.";

        /// <summary>Title of the logged out dialog.</summary>
        internal const string k_DialogTitle = "P4: logged out";

        /// <summary>Shown when P4PORT isn't set.</summary>
        internal const string k_DefaultPortText = "not set (p4 uses perforce:1666)";

        // Set on the thread that sees the error, read by every P4Context.Run.
        private static volatile bool s_Required;

        /// <summary>
        /// True from the first login error until a check finds a valid login. <see cref="P4Context.Run"/> won't start
        /// p4 while this is set, except for the connection check and Open in P4V.
        /// </summary>
        internal static bool Required => s_Required;

        /// <summary>True if the user has been told since the login was lost. Main thread.</summary>
        internal static bool MessageShown { get; private set; }

        /// <summary>Blocks p4 from now on. Thread-safe.</summary>
        internal static void MarkLost() => s_Required = true;

        /// <summary>Unblocks p4 and resets the message. Main thread.</summary>
        internal static void MarkFound()
        {
            s_Required = false;
            MessageShown = false;
        }

        /// <summary>
        /// Returns true the first time it's called after the login is lost, and the caller then shows <see
        /// cref="k_Message"/>. Main thread.
        /// </summary>
        internal static bool TakeMessage()
        {
            if (MessageShown)
            {
                return false;
            }
            MessageShown = true;
            return true;
        }

        /// <summary>
        /// True if the command failed because the user isn't logged in. Only checks the start of stderr
        /// lines, so a file name can't match.
        /// </summary>
        internal static bool IsLoginError(P4Result r) => r.ExitCode > 0 && HasLoginMessage(r.Errors);

        /// <summary>Reads the result of <c>p4 login -s</c>.</summary>
        internal static LoginCheck ReadStatus(P4Result r)
        {
            if (r.ExitCode < 0)
            {
                return LoginCheck.Unknown; // timed out, cancelled or not started
            }
            if (HasLoginMessage(r.Errors) || HasLoginMessage(r.Output))
            {
                return LoginCheck.LoggedOut;
            }
            bool notNeeded = (r.Errors + "\n" + r.Output)
                .IndexOf(P4Messages.k_LoginNotNeeded, StringComparison.OrdinalIgnoreCase) >= 0;
            return r.ExitCode == 0 || notNeeded ? LoginCheck.LoggedIn : LoginCheck.Unknown;
        }

        private static bool HasLoginMessage(string text) =>
            (text ?? string.Empty).Split('\n').Select(l => l.Trim()).Any(l =>
                P4Messages.LoginErrors.Any(p => Regex.IsMatch(l, p, RegexOptions.IgnoreCase)));

        /// <summary>Result for a command that wasn't run because the user is logged out.</summary>
        internal static P4Result BlockedResult(string command) => new P4Result
        {
            ExitCode = P4Result.k_ExitLoggedOut,
            Errors = $"p4 {command} wasn't run: you're logged out of Perforce.",
            LoginError = true,
        };

        /// <summary>Connection summary while logged out. <paramref name="user"/> is null if unknown.</summary>
        internal static string Summary(string port, string user)
        {
            var who = user == null ? string.Empty : port == null ? $" ({user})" : $" ({user} @ {port})";
            return $"Logged out of Perforce{who}. {k_Message}.";
        }

        /// <summary>Console message for a job Perforce didn't record, with its files.</summary>
        internal static string NotDoneMessage(string title, IReadOnlyList<string> files)
        {
            var message = $"[P4] {title} didn't finish because you're logged out of Perforce. After logging in, do it " +
                          "again, or if the files have already changed on disk, run Reconcile Offline Work on them in P4V";
            if (files.Count == 0)
            {
                return message + ".";
            }
            return message + ":\n" + string.Join("\n", files.Take(P4Ops.k_MaxConsoleLines)) +
                   (files.Count > P4Ops.k_MaxConsoleLines ? $"\n… and {files.Count - P4Ops.k_MaxConsoleLines} more" : "");
        }
    }
}
