using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace AppDesk;

internal sealed class AppCatalogCache(string directory)
{
    private const int FormatVersion = 1;
    private readonly string path = Path.Combine(directory, "catalog.json");

    public static AppCatalogCache ForCurrentUser() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppDesk"));

    public Task<IReadOnlyList<InstalledApp>?> LoadAsync() => Task.Run<IReadOnlyList<InstalledApp>?>(() =>
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var catalog = JsonSerializer.Deserialize<Snapshot>(file);
            if (catalog is not { Version: FormatVersion, Apps: { } entries }
                || entries.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Id) || string.IsNullOrWhiteSpace(entry.Name)))
                return null;

            return entries.Select(entry => entry.ToPreview()).ToArray();
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine(error);
            return null;
        }
    });

    public Task SaveAsync(IReadOnlyList<InstalledApp> apps) => Task.Run(() =>
    {
        var temp = Path.Combine(directory, $"catalog-{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(directory);
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var snapshot = new Snapshot(FormatVersion, apps.Select(CachedApp.FromApp).ToArray());
                JsonSerializer.Serialize(file, snapshot);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Debug.WriteLine(error); }
        }
    });

    private static byte[]? EncodeIcon(InstalledApp app)
    {
        if (app.Icon is not BitmapSource { IsFrozen: true } bitmap) return null;
        try
        {
            using var stream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
            return stream.ToArray();
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException)
        {
            Debug.WriteLine(error);
            return null;
        }
    }

    private static BitmapSource? DecodeIcon(byte[]? png)
    {
        if (png is null or { Length: 0 }) return null;
        try
        {
            using var stream = new MemoryStream(png, writable: false);
            var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception error) when (error is IOException or NotSupportedException or FormatException or ArgumentException)
        {
            Debug.WriteLine(error);
            return null;
        }
    }

    private sealed record Snapshot(int Version, CachedApp[] Apps);

    private sealed record CachedApp(string Id, string Name, string Publisher, string Version, string? PackageFullName,
        bool CanLaunch, bool IsUninstallProtected, bool IsSystemApp, AppCategory Category, byte[]? Icon)
    {
        public static CachedApp FromApp(InstalledApp app) => new(app.Id, app.Name, app.Publisher, app.Version,
            app.PackageFullName, app.CanLaunch, app.IsUninstallProtected, app.IsSystemApp, app.Category, EncodeIcon(app));

        public InstalledApp ToPreview() => new()
        {
            Id = Id,
            Name = Name,
            Publisher = Publisher ?? "",
            Version = Version ?? "",
            PackageFullName = PackageFullName,
            CachedCanLaunch = CanLaunch,
            IsUninstallProtected = IsUninstallProtected,
            IsSystemApp = IsSystemApp,
            Category = Category,
            Icon = DecodeIcon(Icon)
        };
    }
}
