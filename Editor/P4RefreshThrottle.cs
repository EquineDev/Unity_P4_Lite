namespace P4Lite.Editor
{
    /// <summary>
    /// Decides when status refreshes on its own: on focus and at a regular interval. A focus that comes too soon
    /// leaves one refresh pending. Times are <c>EditorApplication.timeSinceStartup</c>. Main thread only.
    /// </summary>
    internal sealed class P4RefreshThrottle
    {
        // When any refresh last started.
        private double m_LastRefresh;

        // When the periodic timer last fired, even if it couldn't refresh.
        private double m_LastPeriodicCheck;

        private bool m_FocusPending;

        /// <summary>True if a focus refresh is waiting for the interval to pass.</summary>
        internal bool FocusPending => m_FocusPending;

        /// <summary>
        /// Returns true if the caller should refresh now. If the last refresh was under <paramref
        /// name="focusSeconds"/> ago, leaves one pending for <see cref="Tick"/>.
        /// </summary>
        internal bool OnFocusGained(double now, int focusSeconds)
        {
            if (now - m_LastRefresh >= focusSeconds)
            {
                return true;
            }
            m_FocusPending = true;
            return false;
        }

        /// <summary>Drops the pending refresh.</summary>
        internal void OnFocusLost()
        {
            m_FocusPending = false;
        }

        /// <summary>
        /// Call on every editor update. Returns true when a pending or periodic refresh is due, but the caller still
        /// has to check that Unity is focused and connected.
        /// </summary>
        internal bool Tick(double now, int focusSeconds, int periodicSeconds)
        {
            bool focusDue = m_FocusPending && now - m_LastRefresh >= focusSeconds;
            bool periodicDue = now - m_LastPeriodicCheck >= periodicSeconds;
            if (!focusDue && !periodicDue)
            {
                return false;
            }
            m_LastPeriodicCheck = now;
            m_FocusPending = false;
            return true;
        }

        /// <summary>
        /// Call whenever a refresh starts, for any reason. Clears the pending refresh and restarts both intervals.
        /// </summary>
        internal void OnRefreshed(double now)
        {
            m_LastRefresh = now;
            m_LastPeriodicCheck = now;
            m_FocusPending = false;
        }
    }
}
