// ============================================================================
//  ScreenSplitter service - file locations and folder permissions
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Security.AccessControl;
using System.Security.Principal;
using ScreenSplitter.Core;
using ScreenSplitter.Core.Layouts;

namespace ScreenSplitter.Service;

internal static class ServicePaths
{
    public static string DataDirectory => LayoutStore.DataDirectory;
    public static string ActiveLayoutFile => Path.Combine(DataDirectory, "active-layout.json");
    public static string SnapshotFile => Path.Combine(DataDirectory, "display-snapshot.bin");
    public static string PlanFile => Path.Combine(DataDirectory, "plan.txt");

    public static string InstallDirectory => AppContext.BaseDirectory;
    public static string CompositorExe => Path.Combine(InstallDirectory, "ScreenSplitterCompositor.exe");

    /// <summary>
    /// Creates the data folders. Users may create/modify layouts; everything
    /// else (settings, plan, snapshot) is writable by SYSTEM/Administrators only.
    /// </summary>
    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LayoutStore.LayoutDirectory);
        Directory.CreateDirectory(Path.Combine(DataDirectory, "Logs"));

        if (!SessionProcess.RunningAsSystemService) return;
        try
        {
            var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            var dir = new DirectoryInfo(LayoutStore.LayoutDirectory);
            var acl = dir.GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            dir.SetAccessControl(acl);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PrivilegeNotHeldException)
        {
            Log.Warn("Could not set permissions on the layout folder: " + ex.Message);
        }
    }
}
