using System.IO;
using System.Text.Json;

namespace AppDesk;

internal sealed record AppUsage(long LaunchCount, DateTimeOffset LastLaunchUtc, bool IsFavorite = false)
{
    public static AppUsage Empty { get; } = new(0, DateTimeOffset.MinValue);
}

internal sealed class AppUsageStore(string directory)
{
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private readonly string usagePath = Path.Combine(directory, "usage.json");

    public static AppUsageStore ForCurrentUser() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppDesk"));

    public Task<IReadOnlyDictionary<string, AppUsage>> LoadAsync() =>
        Task.Run<IReadOnlyDictionary<string, AppUsage>>(Read);

    public Task<IReadOnlyDictionary<string, AppUsage>> RecordLaunchAsync(string id, DateTimeOffset time) =>
        UpdateAsync(id, current => current with
        {
            LaunchCount = current.LaunchCount == long.MaxValue ? long.MaxValue : current.LaunchCount + 1,
            LastLaunchUtc = time > current.LastLaunchUtc ? time : current.LastLaunchUtc
        });

    public Task<IReadOnlyDictionary<string, AppUsage>> ToggleFavoriteAsync(string id) =>
        UpdateAsync(id, current => current with { IsFavorite = !current.IsFavorite });

    private Task<IReadOnlyDictionary<string, AppUsage>> UpdateAsync(string id, Func<AppUsage, AppUsage> update) =>
        Task.Run<IReadOnlyDictionary<string, AppUsage>>(async () =>
        {
            Directory.CreateDirectory(directory);
            using var gate = await AcquireWriteLockAsync();
            var entries = Read();
            var previous = entries.GetValueOrDefault(id, AppUsage.Empty);
            var current = update(previous);
            if (current.LaunchCount > 0 || current.IsFavorite) entries[id] = current;
            else entries.Remove(id);
            Write(entries);
            return entries;
        });

    private Dictionary<string, AppUsage> Read()
    {
        var entries = new Dictionary<string, AppUsage>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var file = new FileStream(usagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var stored = JsonSerializer.Deserialize<Dictionary<string, AppUsage?>>(file);
            if (stored is null) return entries;
            foreach (var (id, usage) in stored)
            {
                if (!string.IsNullOrWhiteSpace(id) && usage is { LaunchCount: > 0 } or { IsFavorite: true })
                    entries[id] = usage;
            }
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (JsonException) { }
        return entries;
    }

    private void Write(Dictionary<string, AppUsage> entries)
    {
        var temp = Path.Combine(directory, $"usage-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, entries);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, usagePath, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private async Task<FileStream> AcquireWriteLockAsync()
    {
        var path = Path.Combine(directory, "usage.lock");
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            }
            catch (IOException error) when (attempt < 50 && (error.HResult & 0xFFFF) is SharingViolation or LockViolation)
            {
                await Task.Delay(40).ConfigureAwait(false);
            }
        }
    }
}
