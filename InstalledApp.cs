using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Windows.ApplicationModel.Core;

namespace AppDesk;

public sealed class InstalledApp : INotifyPropertyChanged
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public string? LaunchPath { get; init; }
    public string LaunchArguments { get; init; } = "";
    public string? ExecutablePath { get; init; }
    public AppListEntry? StoreEntry { get; init; }
    public string? PackageFullName { get; init; }
    public bool IsUninstallProtected { get; init; }
    public bool IsSystemApp { get; init; }
    public AppCategory Category { get; init; } = AppCategory.Other;
    public int PackageAppCount { get; init; }
    public RegisteredCommand? Uninstaller { get; init; }
    public ImageSource? Icon { get; init; }
    internal bool? CachedCanLaunch { get; init; }
    internal bool IsCatalogPreview => CachedCanLaunch.HasValue;

    public bool CanLaunch => CachedCanLaunch ?? (StoreEntry is not null || LaunchPath is not null);
    public bool IsInSystemGroup => IsSystemApp || !CanLaunch;
    public bool CanUninstall => !IsUninstallProtected && !IsCatalogPreview;
    public bool CanUninstallDirectly => PackageFullName is not null || Uninstaller is not null;
    public bool IsStoreApp => StoreEntry is not null || PackageFullName is not null;
    public string Kind => IsStoreApp ? "Microsoft Store" : "Masaüstü";
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpper(new System.Globalization.CultureInfo("tr-TR"));
    public string OpenLabel => CanLaunch ? $"{Name} uygulamasını aç" : $"{Name} · başlatıcı bulunamadı";
    public string MenuLabel => $"{Name} işlemleri";
    public string Details => string.Join(" · ", new[] { Name, Kind, Publisher, Version, StatusText,
        IsSystemApp ? "Sistem uygulaması" : "", CanLaunch ? "" : "Başlatıcı bulunamadı", IsFavorite ? "Favori" : "" }
        .Where(part => !string.IsNullOrWhiteSpace(part)));
    public string FavoriteAction => IsFavorite ? "Favorilerden çıkar" : "Favorilere ekle";

    private bool isFavorite;
    public bool IsFavorite
    {
        get => isFavorite;
        internal set
        {
            if (isFavorite == value) return;
            isFavorite = value;
            Notify();
            Notify(nameof(FavoriteAction));
            Notify(nameof(Details));
        }
    }

    private AppActivity activity = AppActivity.None;
    public AppActivity Activity
    {
        get => activity;
        set
        {
            if (activity.HasWindow == value.HasWindow && activity.CanTerminate == value.CanTerminate
                && activity.IsRunning == value.IsRunning)
            {
                activity = value;
                return;
            }

            activity = value;
            Notify();
            Notify(nameof(IsRunning));
            Notify(nameof(IsRunningInBackground));
            Notify(nameof(StatusText));
            Notify(nameof(Details));
        }
    }

    public bool IsRunning => Activity.IsRunning;
    public bool IsRunningInBackground => Activity.IsRunning && !Activity.HasWindow;
    public string StatusText => Activity.HasWindow ? "Açık" : Activity.IsRunning ? "Arka planda" : "";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

public sealed record RegisteredCommand(string FileName, string Arguments);
public sealed record RunningProcess(int Id, long CreatedAt, string? Path, string? AppUserModelId);
public sealed record AppWindow(IntPtr Handle, int OwnerId);

public sealed record AppActivity(IReadOnlyList<AppWindow> Windows, IReadOnlyList<RunningProcess> Processes)
{
    public static AppActivity None { get; } = new([], []);
    public bool HasWindow => Windows.Count > 0;
    public bool IsRunning => HasWindow || Processes.Count > 0;
    public bool CanTerminate => Processes.Count > 0;
}
