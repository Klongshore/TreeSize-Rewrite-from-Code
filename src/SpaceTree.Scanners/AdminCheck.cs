using System.Security.Principal;

namespace SpaceTree.Scanners;

/// <summary>Whether this process can run a Fast Scan; the choice itself is made by Core's ScanCoordinator.</summary>
public static class AdminCheck
{
    /// <summary>True when this process runs elevated as an administrator.</summary>
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
