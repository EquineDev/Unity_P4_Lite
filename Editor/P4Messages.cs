using System.Collections.Generic;

namespace P4Lite.Editor
{
    /// <summary>Perforce messages we match as text. Not yet checked against a live server.</summary>
    internal static class P4Messages
    {
        /// <summary>
        /// From <c>p4 edit</c> when other workspaces have the file open too:
        /// "//depot/Main.unity - also opened by bob@bob-pc".
        /// </summary>
        internal const string k_AlsoOpenedBy = " - also opened by ";

        /// <summary>
        /// From <c>p4 edit</c> when another workspace has the file locked: "//depot/Main.unity - can't edit exclusive
        /// file already opened". It doesn't say who.
        /// </summary>
        internal const string k_ExclusiveAlreadyOpened = "exclusive file already opened";

        /// <summary>From <c>p4 login -s</c> when the user has no password, which counts as logged in.</summary>
        internal const string k_LoginNotNeeded = "not necessary, no password set";

        /// <summary>
        /// Login errors, matched at the start of a stderr line. Taken from the message list in p4.exe 2021.1.
        /// </summary>
        internal static IReadOnlyList<string> LoginErrors { get; } = new[]
        {
            @"^Your session (has expired|was logged out)",            // "…, please login again."
            @"^Perforce password \(.*P4PASSWD.*\) invalid or unset",  // no ticket for this P4PORT and P4USER
            @"^User .+ session has expired",
            @"^'.+' is not currently logged in to ",
            @"^Your password has expired",
            @"^User .+ password has expired",
            @"^Password invalid",
            @"^Multi factor authentication required",
        };
    }
}
