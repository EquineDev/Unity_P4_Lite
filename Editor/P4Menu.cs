using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace P4Lite.Editor
{
    /// <summary>The <c>Assets/P4</c> and <c>Tools/P4 Lite</c> menus.</summary>
    internal static class P4Menu
    {
        private const string k_AssetsMenu = "Assets/P4/"; // also the Project window's right-click menu
        private const string k_ToolsMenu = "Tools/P4 Lite/";

        private static List<string> Selected() => Selection.assetGUIDs
            .Select(g => AssetDatabase.GUIDToAssetPath(g))
            .Where(p => !string.IsNullOrEmpty(p))
            .Distinct().ToList();

        // With Always Check the Server, items stay enabled while disconnected: the action's own check decides.
        private static bool HasSelection() => Selection.assetGUIDs.Length > 0 && P4Settings.ActionsAllowed;

        // Assets/P4

        [MenuItem(k_AssetsMenu + "Check Out", false, 1000)]
        private static void CheckOut() => P4LocalOnly.CheckOut(Selected());

        [MenuItem(k_AssetsMenu + "Check Out", true)]
        private static bool ValidateCheckOut() => HasSelection();

        [MenuItem(k_AssetsMenu + "Get Latest", false, 1001)]
        private static void GetLatestSelected() => P4Ops.GetLatest(Selected());

        [MenuItem(k_AssetsMenu + "Get Latest", true)]
        private static bool ValidateGetLatestSelected() => HasSelection();

        [MenuItem(k_AssetsMenu + "Force Get Latest…", false, 1002)]
        private static void ForceGetLatestSelected()
        {
            var sel = Selected();
            if (sel.Count == 0)
            {
                return;
            }
            if (EditorUtility.DisplayDialog("P4 Force Get Latest",
                    $"Overwrite your local copies of {sel.Count} selected item(s) with the server's version? " +
                    "Folders include everything inside them.\n\n" +
                    "Local changes to files that aren't checked out will be lost.\n\n" +
                    "Checked-out files are skipped. If you want the server's version of those, revert them first.",
                    "Force Get Latest", "Cancel"))
            {
                P4Ops.ForceGetLatest(sel);
            }
        }

        [MenuItem(k_AssetsMenu + "Force Get Latest…", true)]
        private static bool ValidateForceGetLatestSelected() => HasSelection();

        [MenuItem(k_AssetsMenu + "Mark for Add", false, 1003)]
        private static void Add() => P4LocalOnly.Add(Selected());

        [MenuItem(k_AssetsMenu + "Mark for Add", true)]
        private static bool ValidateAdd() => HasSelection();

        [MenuItem(k_AssetsMenu + "Revert…", false, 1020)]
        private static void Revert()
        {
            var sel = Selected();
            if (EditorUtility.DisplayDialog("P4 Revert",
                    $"Revert {sel.Count} item(s)? Local changes will be lost.", "Revert", "Cancel"))
            {
                P4Ops.Revert(sel, unchangedOnly: false);
            }
        }

        [MenuItem(k_AssetsMenu + "Revert…", true)]
        private static bool ValidateRevert() => HasSelection();

        [MenuItem(k_AssetsMenu + "Revert Unchanged", false, 1021)]
        private static void RevertUnchanged() => P4Ops.Revert(Selected(), unchangedOnly: true);

        [MenuItem(k_AssetsMenu + "Revert Unchanged", true)]
        private static bool ValidateRevertUnchanged() => HasSelection();

        [MenuItem(k_AssetsMenu + "Check In…", false, 1040)]
        private static void CheckIn() => P4SubmitWindow.Open(Selected());

        [MenuItem(k_AssetsMenu + "Check In…", true)]
        private static bool ValidateCheckIn() => HasSelection();

        // Tools/P4 Lite

        [MenuItem(k_ToolsMenu + "Check In…", false, 0)]
        private static void CheckInAll() => P4SubmitWindow.Open(null);

        [MenuItem(k_ToolsMenu + "Get Latest", false, 1)]
        private static void GetLatest() => P4Ops.GetLatest();

        [MenuItem(k_ToolsMenu + "Revert Unchanged Files", false, 2)]
        private static void RevertUnchangedAll() => P4Ops.RevertUnchangedInProject();

        [MenuItem(k_ToolsMenu + "Check In…", true)]
        [MenuItem(k_ToolsMenu + "Get Latest", true)]
        [MenuItem(k_ToolsMenu + "Revert Unchanged Files", true)]
        private static bool ValidateActive() => P4Settings.ActionsAllowed;

        [MenuItem(k_ToolsMenu + "Refresh Status", false, 20)]
        private static void Refresh() => P4.Reconnect();

        [MenuItem(k_ToolsMenu + "Settings…", false, 40)]
        private static void Settings() => SettingsService.OpenUserPreferences(P4SettingsProvider.k_PreferencesPath);
    }
}
