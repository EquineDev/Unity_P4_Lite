using System;

namespace P4Lite.Editor
{
    /// <summary>
    /// All time limits. Some are defaults for the settings under Preferences > P4 Lite > Advanced.
    /// </summary>
    internal static class P4Timeouts
    {
        // Background

        /// <summary>Default limit for a background command.</summary>
        internal const int k_DefaultCommandMs = 60 * 1000;

        /// <summary>Limit for sync and submit.</summary>
        internal const int k_LongCommandMs = 30 * 60 * 1000;

        /// <summary>Limit for each command in the connection check.</summary>
        internal const int k_ConnectionCheckMs = 10 * 1000;

        /// <summary>Passed to p4 as <c>net.maxwait</c>: how long it waits on a stalled connection.</summary>
        internal const int k_NetMaxWaitSeconds = 10;

        /// <summary>Default for <see cref="P4Settings.PeriodicRefreshSeconds"/>.</summary>
        internal const int k_DefaultPeriodicRefreshSeconds = 120;

        /// <summary>Shortest allowed periodic refresh interval.</summary>
        internal const int k_MinPeriodicRefreshSeconds = 30;

        /// <summary>Default for <see cref="P4Settings.FocusRefreshSeconds"/>.</summary>
        internal const int k_DefaultFocusRefreshSeconds = 30;

        /// <summary>Shortest allowed focus refresh interval.</summary>
        internal const int k_MinFocusRefreshSeconds = 5;

        /// <summary>How often a failed connection is retried on focus.</summary>
        internal const double k_ReconnectRetrySeconds = 60;

        /// <summary>How often the login is rechecked on focus while logged out.</summary>
        internal const int k_LoginRetrySeconds = 10;

        /// <summary>
        /// With <see cref="P4Settings.AlwaysCheckServer"/>, how long Check Out's background checks may take before the
        /// check out is refused. Matches <see cref="k_NetMaxWaitSeconds"/>.
        /// </summary>
        internal const int k_LiveCheckOutMs = 10 * 1000;

        // Main thread

        /// <summary>Hard limit. Nothing may wait for Perforce on the main thread longer than this.</summary>
        internal const int k_MaxMainThreadWaitMs = 3000;

        /// <summary>Shortest time limit a user can set.</summary>
        internal const int k_MinUserBudgetMs = 500;

        /// <summary>
        /// Longest a hook waits for the startup connection check. Counts towards the hook's own budget.
        /// </summary>
        internal const int k_ConnectionWaitMs = 1000;

        /// <summary>
        /// Default for <see cref="P4Settings.SaveBudgetMs"/>. Covers the connection wait and <c>p4 edit</c>.
        /// </summary>
        internal const int k_SaveBudgetMs = 2500;

        /// <summary><c>p4 edit</c> always gets at least this long.</summary>
        internal const int k_SaveMinEditMs = 500;

        /// <summary>Default for <see cref="P4Settings.UndoCheckoutMs"/>. Only runs after a dialog.</summary>
        internal const int k_UndoCheckoutMs = 2000;

        /// <summary>
        /// Default for <see cref="P4Settings.MoveDeleteBudgetMs"/>. Covers the connection wait and all lock
        /// checks for one move or delete.
        /// </summary>
        internal const int k_MoveDeleteBudgetMs = 2500;

        /// <summary>With less time than this left, skip the live lock check and use the cache.</summary>
        internal const int k_LockCheckMinMs = 300;

        /// <summary>
        /// Keeps a user's time limit between <see cref="k_MinUserBudgetMs"/> and <see cref="k_MaxMainThreadWaitMs"/>.
        /// </summary>
        internal static int ClampUserBudget(int ms) => Math.Min(Math.Max(ms, k_MinUserBudgetMs), k_MaxMainThreadWaitMs);
    }
}
