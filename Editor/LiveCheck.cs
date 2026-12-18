using System.Collections.Generic;
using System.Linq;

namespace P4Lite.Editor
{
    /// <summary>
    /// Text and decisions for <see cref="P4Settings.AlwaysCheckServer"/>: when an action's live check gets no answer,
    /// the action is refused instead of using cached answers. Pure, so it's unit-tested.
    /// </summary>
    internal static class LiveCheck
    {
        /// <summary>The Preferences label.</summary>
        internal const string k_Label = "Always check the server (don't use cached answers)";

        /// <summary>The Preferences text under the checkbox.</summary>
        internal const string k_Help =
            "Safer on a slow server you can't trust, but actions may be refused when the server is slow to answer.";

        /// <summary>The title of the refusal dialog.</summary>
        internal const string k_Title = "P4: no answer from the server";

        /// <summary>The first sentence of every refusal.</summary>
        internal const string k_NoAnswer = "Couldn't confirm with the Perforce server in time.";

        /// <summary>The last sentence of every refusal.</summary>
        internal const string k_TryAgain = "Try again.";

        /// <summary>
        /// True if a p4 call answered: it ran, wasn't cut off, and any errors are only the harmless ones (such as a
        /// file that isn't in the depot). A timeout, a failed start, a lost login or a connection error is no answer.
        /// </summary>
        internal static bool Answered(P4Result r)
        {
            if (r == null || r.TimedOut || r.LoginError)
            {
                return false;
            }
            if (r.ExitCode == P4Result.k_ExitCouldNotStart || r.ExitCode == P4Result.k_ExitCancelled ||
                r.ExitCode == P4Result.k_ExitLoggedOut)
            {
                return false;
            }
            return r.ExitCode == 0 || P4.Problems(r).Count == 0;
        }

        /// <summary>The start of p4's error when it can't reach the server.</summary>
        internal const string k_ConnectFailed = "Connect to server failed";

        /// <summary>
        /// True if a failed p4 call means the server wasn't reached (timeout, p4 missing, logged out, or a connection
        /// error), rather than the server refusing.
        /// </summary>
        internal static bool ConnectionFailed(P4Result r)
        {
            if (r == null || r.TimedOut || r.LoginError)
            {
                return true;
            }
            if (r.ExitCode == P4Result.k_ExitCouldNotStart || r.ExitCode == P4Result.k_ExitCancelled ||
                r.ExitCode == P4Result.k_ExitLoggedOut)
            {
                return true;
            }
            return (r.Errors ?? string.Empty).IndexOf(k_ConnectFailed, System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// The refusal message: <see cref="k_NoAnswer"/>, what didn't happen (<paramref name="outcome"/>), <see
        /// cref="k_TryAgain"/>, then the files and, if logged out, why.
        /// </summary>
        internal static string Message(string outcome, IReadOnlyList<string> files, string loggedOutReason = null)
        {
            var text = $"{k_NoAnswer} {outcome} {k_TryAgain}";
            if (files != null && files.Count > 0)
            {
                text += "\n\n" + string.Join("\n", files.Take(P4Ops.k_MaxDialogLines)) +
                        (files.Count > P4Ops.k_MaxDialogLines ? $"\n… and {files.Count - P4Ops.k_MaxDialogLines} more" : "");
            }
            if (!string.IsNullOrEmpty(loggedOutReason))
            {
                text += "\n\n" + loggedOutReason;
            }
            return text;
        }

        /// <summary>What a refused save tells the user.</summary>
        internal const string k_NotSaved = "Not saved, your changes are still in the editor.";

        /// <summary>What a refused check out tells the user.</summary>
        internal const string k_NotCheckedOut = "Not checked out.";

        /// <summary>What a refused move or rename tells the user.</summary>
        internal const string k_NotMoved = "Not moved.";

        /// <summary>What a refused delete tells the user.</summary>
        internal const string k_NotDeleted = "Not deleted.";

        /// <summary>The outcome text for a refused move ("move") or delete ("delete").</summary>
        internal static string MoveDeleteOutcome(string verb) => verb == "delete" ? k_NotDeleted : k_NotMoved;

        /// <summary>One Console line for a refused file.</summary>
        internal static string Line(string outcome, string assetPath) => $"[P4] {k_NoAnswer} {assetPath}: {outcome}";

        /// <summary>What uses the cache when the server is slow, for the notes below.</summary>
        internal const string k_CacheFallback =
            "If the server is slow to answer, saving, moving and deleting decide from this information.";

        /// <summary>
        /// The note under the checkbox in Preferences while the option is off, when actions can fall back to the cache.
        /// </summary>
        internal static string PreferencesNote(int refreshSeconds) =>
            $"Badges and the Inspector line come from the background refresh, so they can be up to " +
            $"{Duration(refreshSeconds)} out of date. {k_CacheFallback}";

        /// <summary>The shorter note added to badge tooltips while the option is off.</summary>
        internal static string TooltipNote(int refreshSeconds) =>
            $"This can be up to {Duration(refreshSeconds)} out of date. {k_CacheFallback}";

        /// <summary>"2 minutes", "1 minute" or "45 seconds". Whole minutes are said in minutes.</summary>
        internal static string Duration(int seconds)
        {
            if (seconds >= 60 && seconds % 60 == 0)
            {
                int minutes = seconds / 60;
                return minutes == 1 ? "1 minute" : $"{minutes} minutes";
            }
            return seconds == 1 ? "1 second" : $"{seconds} seconds";
        }

        /// <summary>
        /// Message for files whose check out failed with an error (not a lock and not a timeout). Nothing is saved
        /// without a checkout.
        /// </summary>
        internal static string NotCheckedOutMessage(IReadOnlyList<string> files)
        {
            return "These files couldn't be checked out, so they weren't saved. Your changes are still in the editor. " +
                   "See the Console for details.\n\n" + string.Join("\n", files.Take(P4Ops.k_MaxDialogLines)) +
                   (files.Count > P4Ops.k_MaxDialogLines ? $"\n… and {files.Count - P4Ops.k_MaxDialogLines} more" : "");
        }
    }
}
