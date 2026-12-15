using System.Collections.Generic;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>
    /// Colours and descriptions of the badges, shared by the Project window and the Preferences legend.
    /// </summary>
    internal static class P4Colors
    {
        // Color can't be const.

        /// <summary>Checked out by you.</summary>
        internal static Color Edit { get; } = new Color(0.25f, 0.55f, 1f);

        /// <summary>Marked for add.</summary>
        internal static Color Add { get; } = new Color(0.3f, 0.8f, 0.3f);

        /// <summary>Moved or renamed.</summary>
        internal static Color Move { get; } = new Color(1f, 0.65f, 0.2f);

        /// <summary>Marked for delete.</summary>
        internal static Color Delete { get; } = new Color(0.9f, 0.3f, 0.3f);

        /// <summary>Locked by someone else.</summary>
        internal static Color LockedByOther { get; } = new Color(0.65f, 0.35f, 0.95f);

        /// <summary>Any other action.</summary>
        internal static Color Other { get; } = new Color(0.7f, 0.7f, 0.7f);

        /// <summary>In the local-only list.</summary>
        internal static Color LocalOnly { get; } = new Color(0.42f, 0.42f, 0.42f);

        /// <summary>Border around badges and legend swatches.</summary>
        internal static Color BadgeBorder { get; } = new Color(0f, 0f, 0f, 0.6f);

        /// <summary>Every badge state, in legend order.</summary>
        internal static IReadOnlyList<P4BadgeKind> All { get; } = new[]
        {
            P4BadgeKind.Edit,
            P4BadgeKind.Add,
            P4BadgeKind.Move,
            P4BadgeKind.Delete,
            P4BadgeKind.LockedByOther,
            P4BadgeKind.Other,
            P4BadgeKind.LocalOnly,
        };

        /// <summary>Colour for a badge state.</summary>
        internal static Color For(P4BadgeKind kind)
        {
            switch (kind)
            {
                case P4BadgeKind.Edit:
                    return Edit;
                case P4BadgeKind.Add:
                    return Add;
                case P4BadgeKind.Move:
                    return Move;
                case P4BadgeKind.Delete:
                    return Delete;
                case P4BadgeKind.LockedByOther:
                    return LockedByOther;
                case P4BadgeKind.LocalOnly:
                    return LocalOnly;
                default:
                    return Other;
            }
        }

        /// <summary>Legend text for a badge state.</summary>
        internal static string Label(P4BadgeKind kind)
        {
            switch (kind)
            {
                case P4BadgeKind.Edit:
                    return "Checked out by you (edit)";
                case P4BadgeKind.Add:
                    return "Marked for add";
                case P4BadgeKind.Move:
                    return "Moved/renamed (pending submit)";
                case P4BadgeKind.Delete:
                    return "Marked for delete";
                case P4BadgeKind.LockedByOther:
                    return "Exclusively locked by someone else";
                case P4BadgeKind.LocalOnly:
                    return "Local-only: saved without checking out, never added";
                default:
                    return "Other pending action (integrate, branch…)";
            }
        }

        /// <summary>
        /// Tooltip for a badge. <paramref name="detail"/> is the lock holder for <see
        /// cref="P4BadgeKind.LockedByOther"/> and the p4 action for <see cref="P4BadgeKind.Other"/>.
        /// </summary>
        internal static string Tooltip(P4BadgeKind kind, string detail)
        {
            if (string.IsNullOrEmpty(detail))
            {
                return Label(kind);
            }
            switch (kind)
            {
                case P4BadgeKind.LockedByOther:
                    return $"Exclusively locked by {detail}";
                case P4BadgeKind.Other:
                    return $"Other pending action ({detail})";
                default:
                    return Label(kind);
            }
        }

        /// <summary>Gets the badge state for a p4 action.</summary>
        internal static P4BadgeKind KindForAction(string action)
        {
            switch (action)
            {
                case "edit":
                    return P4BadgeKind.Edit;
                case "add":
                    return P4BadgeKind.Add;
                case "move/add":
                    return P4BadgeKind.Move;
                case "delete":
                case "move/delete":
                    return P4BadgeKind.Delete;
                default:
                    return P4BadgeKind.Other;
            }
        }
    }
}
