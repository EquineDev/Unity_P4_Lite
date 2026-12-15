namespace P4Lite.Editor
{
    /// <summary>Result of <c>p4 login -s</c>.</summary>
    internal enum LoginCheck
    {
        /// <summary>Valid ticket, or no password needed.</summary>
        LoggedIn,

        /// <summary>No ticket, or an expired one.</summary>
        LoggedOut,

        /// <summary>No clear answer. Treat it as not connected.</summary>
        Unknown,
    }
}
