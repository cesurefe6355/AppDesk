using System.Diagnostics;
using System.IO;
using Windows.Management.Deployment;

namespace AppDesk;

public static class AppActions
{
    public static async Task<bool> LaunchAsync(InstalledApp app)
    {
        if (app.StoreEntry is { } entry) return await entry.LaunchAsync();
        if (app.LaunchPath is null || !File.Exists(app.LaunchPath)) return false;
        using var process = Process.Start(new ProcessStartInfo(app.LaunchPath, app.LaunchArguments)
        {
            WorkingDirectory = Path.GetDirectoryName(app.ExecutablePath ?? app.LaunchPath) ?? "",
            UseShellExecute = true
        });
        return true;
    }

    public static void OpenInstalledApps()
    {
        using var process = Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
    }

    public static async Task<bool> RunUninstallerAsync(InstalledApp app)
    {
        if (app.IsUninstallProtected) return false;
        if (app.PackageFullName is { } package)
        {
            var result = await new PackageManager().RemovePackageAsync(package);
            if (result.ExtendedErrorCode is { } error && error.HResult != 0)
                throw error;
            return true;
        }

        if (app.Uninstaller is not { } uninstaller || !File.Exists(uninstaller.FileName)) return false;
        using var process = Process.Start(new ProcessStartInfo(uninstaller.FileName, uninstaller.Arguments)
        {
            WorkingDirectory = Path.GetDirectoryName(uninstaller.FileName) ?? "",
            UseShellExecute = true
        });
        if (process is null) return true;
        await process.WaitForExitAsync();
        return process.ExitCode is 0 or 1641 or 3010;
    }
}
