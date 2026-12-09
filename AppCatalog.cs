using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace AppDesk;

public sealed record CatalogResult(IReadOnlyList<InstalledApp> Apps, bool StoreScanSucceeded);

internal sealed class CatalogScanProgress
{
    private int desktop;
    private int store;

    public void FoundDesktop() => Interlocked.Increment(ref desktop);
    public void FoundStore() => Interlocked.Increment(ref store);
    public (int Desktop, int Store) Read() => (Volatile.Read(ref desktop), Volatile.Read(ref store));
}

public static partial class AppCatalog
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string AppPathsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly RegistryHive[] Hives = [RegistryHive.LocalMachine, RegistryHive.CurrentUser];
    private static readonly RegistryView[] Views = [RegistryView.Registry64, RegistryView.Registry32];
    private static readonly string InstallerCache =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Package Cache");

    public static Task<CatalogResult> ScanAsync() => ScanAsync(null, Array.Empty<InstalledApp>());

    internal static async Task<CatalogResult> ScanAsync(CatalogScanProgress? progress, IReadOnlyList<InstalledApp> previous)
    {
        var desktopScan = RunOnSta(() => ReadDesktop(progress));
        var storeScan = Task.Run(() => ReadStoreAsync(progress, previous));
        await Task.WhenAll(desktopScan, storeScan).ConfigureAwait(false);

        var store = await storeScan;
        var apps = (await desktopScan).Concat(store.Apps)
            .OrderBy(app => app.Name, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true))
            .ThenBy(app => app.Kind, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new(apps, store.StoreScanSucceeded);
    }

    private static IReadOnlyList<InstalledApp> ReadDesktop(CatalogScanProgress? progress)
    {
        var launchers = ReadShortcuts().Concat(ReadAppPaths()).ToArray();
        var windowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var installed = new List<InstalledApp>();
        var seen = new HashSet<string>(PathComparer);
        foreach (var hive in Hives)
        foreach (var view in Views)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = root.OpenSubKey(UninstallKey);
            if (uninstall is null) continue;

            foreach (var keyName in uninstall.GetSubKeyNames())
            {
                using var key = uninstall.OpenSubKey(keyName);
                if (key is null || ReadText(key, "ParentKeyName") is not null) continue;

                var name = ReadText(key, "DisplayName");
                if (name is null) continue;
                var version = ReadText(key, "DisplayVersion") ?? "";
                var publisher = ReadText(key, "Publisher") ?? "";
                var location = ReadText(key, "InstallLocation");
                var displayIcon = ReadText(key, "DisplayIcon");
                var uninstallCommand = ReadText(key, "UninstallString");
                var identity = $"{hive}|{keyName}|{name}|{version}|{location}|{uninstallCommand}";
                if (!seen.Add(identity)) continue;

                var iconFile = ParseIcon(displayIcon);
                var uninstaller = ParseUninstaller(uninstallCommand, keyName, key.GetValue("WindowsInstaller") is 1);
                var launch = MatchLauncher(name, version, location, iconFile.Path, launchers, uninstaller?.FileName);
                var systemComponent = key.GetValue("SystemComponent") is int hidden && hidden != 0;
                if (systemComponent && launch is null) continue;
                var systemApp = systemComponent || (launch is not null
                    && IsInside(launch.Target, windowsFolder));
                var steamLauncher = GetSteamLauncher(uninstaller, keyName);
                progress?.FoundDesktop();
                installed.Add(new()
                {
                    Id = $"desktop:{hive}:{view}:{keyName}",
                    Name = name,
                    Version = version,
                    Publisher = publisher,
                    IsSystemApp = systemApp,
                    IsUninstallProtected = systemApp,
                    Category = AppClassification.Classify(name, registeredGame: steamLauncher is not null),
                    LaunchPath = steamLauncher?.FileName ?? launch?.Path,
                    LaunchArguments = steamLauncher?.Arguments ?? "",
                    ExecutablePath = launch?.Target,
                    Uninstaller = uninstaller,
                    Icon = ReadIcon(iconFile.Path, iconFile.Index)
                        ?? ReadIcon(launch?.IconPath, launch?.IconIndex ?? 0)
                        ?? ReadIcon(launch?.Target, 0)
                });
            }
        }
        return installed;
    }

    private static async Task<CatalogResult> ReadStoreAsync(CatalogScanProgress? progress, IReadOnlyList<InstalledApp> previous)
    {
        var installed = new List<InstalledApp>();
        var previousLogos = previous.Where(app => app.PackageFullName is not null && app.Icon is not null)
            .ToLookup(app => app.Id, StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var package in new PackageManager().FindPackagesForUser(""))
            {
                try
                {
                    if (package.IsFramework || package.IsResourcePackage || package.IsBundle) continue;
                    var entries = await package.GetAppListEntriesAsync();
                    var packageId = package.Id;
                    var systemSignature = package.SignatureKind == PackageSignatureKind.System;
                    var systemApp = AppClassification.IsSystemPackage(packageId.Name, packageId.PublisherId, systemSignature);
                    foreach (var entry in entries)
                    {
                        var display = entry.DisplayInfo;
                        if (string.IsNullOrWhiteSpace(display.DisplayName)) continue;
                        var version = packageId.Version;
                        var id = entry.AppUserModelId;
                        var packageName = packageId.FullName;
                        var existingLogo = previousLogos[id].FirstOrDefault(app => app.PackageFullName == packageName)?.Icon;
                        progress?.FoundStore();
                        installed.Add(new()
                        {
                            Id = id,
                            Name = display.DisplayName,
                            Publisher = package.PublisherDisplayName,
                            Version = $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}",
                            StoreEntry = entry,
                            PackageFullName = packageName,
                            IsSystemApp = systemApp,
                            Category = AppClassification.Classify(display.DisplayName, packageId.Name),
                            IsUninstallProtected = systemSignature || package.Status.DeploymentInProgress,
                            PackageAppCount = entries.Count,
                            Icon = existingLogo ?? await ReadLogoAsync(display)
                        });
                    }
                }
                catch (Exception error) when (error is COMException or UnauthorizedAccessException or FileNotFoundException)
                {
                    Debug.WriteLine(error);
                }
            }
            return new(installed, true);
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
            return new(installed, false);
        }
    }

    private static async Task<ImageSource?> ReadLogoAsync(Windows.ApplicationModel.AppDisplayInfo display)
    {
        try
        {
            using var logo = await display.GetLogo(new Windows.Foundation.Size(96, 96)).OpenReadAsync();
            using var stream = logo.AsStreamForRead();
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            return TrimLogo(image);
        }
        catch (Exception error) when (error is COMException or IOException or NotSupportedException
            or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static BitmapSource? TrimLogo(BitmapSource image)
    {
        if (image.PixelWidth > 512 || image.PixelHeight > 512)
        {
            image.Freeze();
            return image;
        }

        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        var minX = bgra.PixelWidth;
        var minY = bgra.PixelHeight;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < bgra.PixelHeight; y++)
        for (var x = 0; x < bgra.PixelWidth; x++)
        {
            if (pixels[y * stride + x * 4 + 3] < 24) continue;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }
        if (maxX < minX || maxY < minY) return null;

        var rect = new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
        BitmapSource result = rect.Width == image.PixelWidth && rect.Height == image.PixelHeight
            ? image : new CroppedBitmap(image, rect);
        result.Freeze();
        return result;
    }

    private sealed record Launcher(string Name, string Path, string Target, string? IconPath = null, int IconIndex = 0)
    {
        public string NormalizedName { get; } = Normalize(Name);
        public string NameWithoutVersion { get; } = Normalize(VersionSuffix().Replace(Name, ""));
    }

    private static IReadOnlyList<Launcher> ReadShortcuts()
    {
        var shortcuts = new List<Launcher>();
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return shortcuts;

        object? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            if (shell is null) return shortcuts;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
            {
                var path = Environment.GetFolderPath(folder);
                if (!Directory.Exists(path)) continue;
                foreach (var file in Directory.EnumerateFiles(path, "*.lnk", options))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (IsMaintenanceName(name)) continue;
                    object? link = null;
                    try
                    {
                        link = ((dynamic)shell).CreateShortcut(file);
                        string? target = ResolveFile(((dynamic)link).TargetPath as string);
                        if (target is null || !IsExe(target) || IsMaintenanceName(Path.GetFileNameWithoutExtension(target)))
                            continue;

                        var icon = ParseIcon(((dynamic)link).IconLocation as string);
                        shortcuts.Add(new(name, file, target, icon.Path, icon.Index));
                    }
                    catch (COMException error)
                    {
                        Debug.WriteLine(error);
                    }
                    finally
                    {
                        if (link is not null) Marshal.FinalReleaseComObject(link);
                    }
                }
            }
        }
        catch (Exception error) when (error is COMException or IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
        }
        finally
        {
            if (shell is not null) Marshal.FinalReleaseComObject(shell);
        }
        return shortcuts;
    }

    private static IReadOnlyList<Launcher> ReadAppPaths()
    {
        var apps = new List<Launcher>();
        var seen = new HashSet<string>(PathComparer);
        foreach (var hive in Hives)
        foreach (var view in Views)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var paths = root.OpenSubKey(AppPathsKey);
            if (paths is null) continue;
            foreach (var name in paths.GetSubKeyNames())
            {
                using var key = paths.OpenSubKey(name);
                var target = ResolveFile(key?.GetValue("") as string);
                if (target is null || !IsExe(target) || !seen.Add(target)) continue;
                var product = ReadProductName(target);
                apps.Add(new(product ?? Path.GetFileNameWithoutExtension(name), target, target));
            }
        }
        return apps;
    }

    private static Launcher? MatchLauncher(string name, string version, string? location, string? iconPath,
        IReadOnlyList<Launcher> launchers, string? uninstallFile)
    {
        var productName = version.Length > 0 && name.EndsWith($" {version}", StringComparison.OrdinalIgnoreCase)
            ? name[..^(version.Length + 1)] : name;
        var normalizedName = Normalize(productName);
        var installFolder = DirectoryPrefix(location);
        Launcher? best = null;
        var bestScore = 0;
        var ambiguous = false;
        foreach (var item in launchers)
        {
            var matchedIcon = PathComparer.Equals(iconPath, item.Target);
            var matchedName = item.NormalizedName == normalizedName;
            var versionedName = item.NameWithoutVersion == normalizedName;
            if (!matchedIcon && !matchedName && !versionedName) continue;

            var matchedLocation = installFolder is not null && item.Target.StartsWith(installFolder, StringComparison.OrdinalIgnoreCase);
            var matchesVersionedName = matchedLocation && versionedName;
            if (!matchedIcon && !matchedName && !matchesVersionedName) continue;
            var score = (matchedIcon ? 80 : 0) + (matchedName ? 50 : 0) + (matchedLocation ? 30 : 0)
                + (matchesVersionedName ? 10 : 0);
            if (score > bestScore)
            {
                best = item;
                bestScore = score;
                ambiguous = false;
            }
            else if (score == bestScore && !PathComparer.Equals(best?.Target, item.Target))
                ambiguous = true;
        }
        if (best is not null) return ambiguous ? null : best;

        if (iconPath is null || !IsExe(iconPath) || PathComparer.Equals(iconPath, uninstallFile)
            || IsInside(iconPath, InstallerCache) || IsMaintenanceName(Path.GetFileNameWithoutExtension(iconPath)))
            return null;
        var iconProduct = ReadProductName(iconPath) ?? Path.GetFileNameWithoutExtension(iconPath);
        return Normalize(iconProduct) == normalizedName
            ? new(name, iconPath, iconPath) : null;
    }

    private static bool IsMaintenanceName(string name)
    {
        var normalized = Normalize(name);
        return normalized.StartsWith("UNINSTALL", StringComparison.Ordinal)
            || normalized.StartsWith("UNINS0", StringComparison.Ordinal)
            || normalized.StartsWith("REMOVE", StringComparison.Ordinal)
            || normalized.StartsWith("KALDIR", StringComparison.Ordinal)
            || normalized is "SETUP" or "UPDATE" or "UPDATER";
    }

    private static bool IsInside(string file, string? folder) =>
        DirectoryPrefix(folder) is { } prefix && file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    private static string? DirectoryPrefix(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var directory = Environment.ExpandEnvironmentVariables(folder).Trim().Trim('"').TrimEnd('\\', '/');
        return directory.Length > 0 ? directory + Path.DirectorySeparatorChar : null;
    }

    private static string Normalize(string text) =>
        string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private static string? ReadProductName(string file)
    {
        try { return FileVersionInfo.GetVersionInfo(file).ProductName; }
        catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception)
        { return null; }
    }

    private static string? ReadText(RegistryKey key, string name) =>
        key.GetValue(name) is string value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static bool IsExe(string path) => path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    private static string? ResolveFile(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var file = Environment.ExpandEnvironmentVariables(value).Trim().Trim('"');
        return Path.IsPathFullyQualified(file) && File.Exists(file) ? Path.GetFullPath(file) : null;
    }

    private static (string? Path, int Index) ParseIcon(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return (null, 0);
        var lastComma = value.LastIndexOf(',');
        if (lastComma > 0 && int.TryParse(value[(lastComma + 1)..], out var index))
            return (ResolveFile(value[..lastComma]), index);
        return (ResolveFile(value), 0);
    }

    private static RegisteredCommand? ParseUninstaller(string? command, string keyName, bool isMsi)
    {
        var msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
        if (isMsi && Guid.TryParse(keyName, out var product)) return new(msiexec, $"/x {product:B}");
        if (string.IsNullOrWhiteSpace(command)) return null;

        var expanded = Environment.ExpandEnvironmentVariables(command).Trim();
        var match = UninstallPattern().Match(expanded);
        if (!match.Success) return null;
        var executable = match.Groups["exe"].Value;
        var arguments = match.Groups["args"].Value.Trim();
        if (PathComparer.Equals(Path.GetFileName(executable), "msiexec.exe")
            || PathComparer.Equals(executable, "msiexec"))
        {
            var productCode = ProductCodePattern().Match(arguments);
            return productCode.Success ? new(msiexec, $"/x {productCode.Value}") : null;
        }
        var resolved = ResolveFile(executable);
        return resolved is not null && IsExe(resolved) ? new(resolved, arguments) : null;
    }

    private static RegisteredCommand? GetSteamLauncher(RegisteredCommand? uninstaller, string keyName)
    {
        const string prefix = "Steam App ";
        if (uninstaller is null || !PathComparer.Equals(Path.GetFileName(uninstaller.FileName), "steam.exe")
            || !keyName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var id = keyName[prefix.Length..];
        return uint.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            && PathComparer.Equals(uninstaller.Arguments.Trim('"'), $"steam://uninstall/{id}")
            ? new(uninstaller.FileName, $"steam://rungameid/{id}") : null;
    }

    [GeneratedRegex(@"\s+v?\d+(?:\.\d+)*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionSuffix();

    [GeneratedRegex(@"^(?:""(?<exe>[^""]+)""|(?<exe>.+?\.exe)(?=\s|$)|(?<exe>msiexec)(?=\s|$))(?<args>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UninstallPattern();

    [GeneratedRegex(@"\{[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\}")]
    private static partial Regex ProductCodePattern();

    private static ImageSource? ReadIcon(string? file, int index)
    {
        if (file is null) return null;
        _ = SHDefExtractIcon(file, index, 0, out var icon, IntPtr.Zero, 64);
        if (icon == IntPtr.Zero) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { DestroyIcon(icon); }
    }

    private static Task<T> RunOnSta<T>(Func<T> callback)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { completion.SetResult(callback()); }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true, Name = "Windows uygulama kayıtları" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHDefExtractIconW")]
    private static extern int SHDefExtractIcon(string file, int index, uint flags,
        out IntPtr largeIcon, IntPtr smallIcon, uint size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}
