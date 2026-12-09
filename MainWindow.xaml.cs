using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace AppDesk;

public enum LibrarySort { MostUsed, RecentlyUsed, Alphabetical }
public enum LibraryStatus { All, Running, Closed }

public partial class MainWindow : Window
{
    private static readonly CompareInfo Turkish = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
    private static readonly CompareInfo Invariant = CultureInfo.InvariantCulture.CompareInfo;
    private static readonly StringComparer NameOrder = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true);
    private static readonly TimeSpan ActiveScanInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IdleScanInterval = TimeSpan.FromSeconds(8);
    private const double MinimumGridColumnWidth = 159;
    private const double GridScrollGutter = 22;
    private IReadOnlyList<InstalledApp> apps = Array.Empty<InstalledApp>();
    private IReadOnlyList<InstalledApp>? activitySource;
    private IReadOnlyList<InstalledApp> visibleApps = Array.Empty<InstalledApp>();
    private readonly DispatcherTimer activityTimer = new() { Interval = ActiveScanInterval };
    private readonly DispatcherTimer searchTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer scanProgressTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(120)
    };
    private readonly AppUsageStore usageStore = AppUsageStore.ForCurrentUser();
    private readonly AppCatalogCache catalogCache;
    private IReadOnlyDictionary<string, AppUsage> usage = new Dictionary<string, AppUsage>(StringComparer.OrdinalIgnoreCase);
    private Task pendingUsage = Task.CompletedTask;
    private Task pendingCacheWrite = Task.CompletedTask;
    private Task<bool>? catalogRefresh;
    private LibrarySort sort = LibrarySort.MostUsed;
    private LibraryStatus statusFilter = LibraryStatus.All;
    private AppCategory? selectedCategory;
    private bool showSystemApps;
    private bool sidebarOpen = true;
    private bool sidebarAnimating;
    private int sidebarTransition;
    private readonly Brush runningHalo;
    private bool runningPulse;
    private bool usageLoaded;
    private bool deferredClose;
    private int gridColumns = 5;
    private bool loadingCache = true;
    private bool hasCatalog;
    private bool refreshing;
    private CatalogScanProgress? currentScan;
    private CatalogScanProgress? scanProgress;
    private bool uninstallInProgress;
    private bool closed;

    public MainWindow() : this(AppCatalogCache.ForCurrentUser()) { }

    internal MainWindow(AppCatalogCache catalogCache)
    {
        this.catalogCache = catalogCache;
        InitializeComponent();
        // The dynamic color keeps the shared brush mutable even after its first render.
        runningHalo = (Brush)Resources["RunningHalo"];
        SystemParameters.StaticPropertyChanged += MotionSettingChanged;
        activityTimer.Tick += async (_, _) => await UpdateActivityAsync();
        scanProgressTimer.Tick += (_, _) => UpdateScanCount();
        searchTimer.Tick += (_, _) =>
        {
            searchTimer.Stop();
            ApplyFilter();
            ScrollLibraryToTop();
        };
    }

    private async void Window_Loaded(object _, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        var cache = catalogCache.LoadAsync();
        await Task.WhenAll(cache, LoadUsageAsync());
        if (closed) return;

        if (await cache is { } saved)
        {
            apps = saved;
            hasCatalog = true;
            SyncFavoriteFlags();
            ApplyFilter();
            SetStatus("Açmak için tıkla, işlemler için sağ tıkla.");
            RefreshButton.IsEnabled = true;
        }
        loadingCache = false;
        await RefreshAppsAsync(background: hasCatalog);
        if (!closed)
        {
            activityTimer.Interval = IsActive ? ActiveScanInterval : IdleScanInterval;
            activityTimer.Start();
        }
    }

    private async void Window_Activated(object? sender, EventArgs e)
    {
        activityTimer.Interval = ActiveScanInterval;
        UpdateRunningPulse();
        UpdateScanPresentation();
        await UpdateActivityAsync();
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        activityTimer.Interval = IdleScanInterval;
        UpdateRunningPulse();
        UpdateScanPresentation();
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (pendingUsage.IsCompleted && pendingCacheWrite.IsCompleted) return;
        e.Cancel = true;
        if (deferredClose) return;
        deferredClose = true;
        while (!pendingUsage.IsCompleted || !pendingCacheWrite.IsCompleted)
            await Task.WhenAll(pendingUsage, pendingCacheWrite);
        Close();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        closed = true;
        SystemParameters.StaticPropertyChanged -= MotionSettingChanged;
        activityTimer.Stop();
        UpdateRunningPulse();
        EndScanPresentation();
        searchTimer.Stop();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAppsAsync();

    private Task<bool> RefreshAppsAsync(bool background = false)
    {
        if (closed || loadingCache) return Task.FromResult(false);
        if (!refreshing) return catalogRefresh = ScanCatalogAsync(background);
        if (!background && scanProgress is null && currentScan is { } progress) ShowScanProgress(progress);
        return catalogRefresh!;
    }

    private async Task<bool> ScanCatalogAsync(bool background)
    {
        try
        {
            refreshing = true;
            currentScan = new CatalogScanProgress();
            if (!background) ShowScanProgress(currentScan);
            var scan = AppCatalog.ScanAsync(currentScan, apps);
            if (!usageLoaded && !background) await LoadUsageAsync();
            var result = await scan;
            if (closed) return false;

            var showResult = scanProgress is not null;
            currentScan = null;
            EndScanPresentation();
            apps = result.StoreScanSucceeded ? result.Apps : KeepPreviousStoreApps(result.Apps);
            hasCatalog = true;
            SyncFavoriteFlags();
            ApplyFilter(animate: showResult);
            pendingCacheWrite = catalogCache.SaveAsync(apps);
            await Task.WhenAll(UpdateActivityAsync(force: true), pendingCacheWrite);
            if (!closed && showResult)
                SetStatus(!result.StoreScanSucceeded ? "Microsoft Store kayıtları okunamadı. Yenile ile tekrar dene."
                    : !usageLoaded ? "Kullanım geçmişi okunamadı. Yenile ile tekrar dene."
                    : "Açmak için tıkla, işlemler için sağ tıkla.");
            return result.StoreScanSucceeded;
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            if (!closed && (!background || scanProgress is not null))
                SetStatus("Uygulamalar okunamadı. Yenile ile tekrar dene.");
            return false;
        }
        finally
        {
            refreshing = false;
            currentScan = null;
            EndScanPresentation();
            if (!closed)
            {
                RefreshButton.IsEnabled = !uninstallInProgress;
                ApplyFilter();
            }
        }
    }

    private async Task LoadUsageAsync()
    {
        try
        {
            var saved = await usageStore.LoadAsync();
            if (usageLoaded) return;
            usage = saved;
            usageLoaded = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
        }
    }

    private IReadOnlyList<InstalledApp> KeepPreviousStoreApps(IReadOnlyList<InstalledApp> scanned)
    {
        var updatedIds = scanned.Where(app => app.IsStoreApp).Select(app => app.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return scanned.Concat(apps.Where(app => app.IsStoreApp && !updatedIds.Contains(app.Id))).ToArray();
    }

    private void ShowScanProgress(CatalogScanProgress progress)
    {
        RefreshButton.IsEnabled = false;
        scanProgress = progress;
        SetStatus("Uygulamalar taranıyor…");
        UpdateScanPresentation();
        ApplyFilter();
    }

    private void EndScanPresentation()
    {
        if (scanProgress is null) return;
        scanProgress = null;
        UpdateScanPresentation();
    }

    private void UpdateScanPresentation()
    {
        if (InitialScanPanel is null) return;
        var scanning = !closed && scanProgress is not null;
        var firstScan = scanning && !hasCatalog;
        var refresh = scanning && !firstScan;
        InitialScanPanel.Visibility = firstScan ? Visibility.Visible : Visibility.Collapsed;
        RefreshScanPanel.Visibility = refresh ? Visibility.Visible : Visibility.Collapsed;
        var visible = scanning && WindowState != WindowState.Minimized;
        var animate = visible && IsActive && InterfaceMotion.Enabled;
        InitialScanSignal.SetPlaying(firstScan && animate);
        RefreshScanSignal.SetPlaying(refresh && animate);
        if (visible)
        {
            UpdateScanCount();
            if (!scanProgressTimer.IsEnabled) scanProgressTimer.Start();
        }
        else
            scanProgressTimer.Stop();
    }

    private void UpdateScanCount()
    {
        if (scanProgress is not { } progress) return;
        var (desktop, store) = progress.Read();
        var counts = $"Masaüstü {desktop}  ·  Microsoft Store {store}";
        var total = $"{desktop + store} kayıt";
        if (InitialScanCount.Text != counts) InitialScanCount.Text = counts;
        if (RefreshScanCount.Text != total) RefreshScanCount.Text = total;
    }

    private async Task UpdateActivityAsync(bool force = false)
    {
        var current = apps;
        if (closed || current.Count == 0 || ReferenceEquals(activitySource, current)
            || (!force && (refreshing || WindowState == WindowState.Minimized)))
            return;

        try
        {
            activitySource = current;
            var states = await Task.Run(() => AppProcesses.Scan(current));
            if (closed || !ReferenceEquals(current, apps)) return;
            var changed = false;
            foreach (var app in current)
            {
                var state = states.GetValueOrDefault(app.Id) ?? AppActivity.None;
                changed |= state.HasWindow != app.Activity.HasWindow || state.IsRunning != app.Activity.IsRunning;
                app.Activity = state;
            }
            if (changed && (OpenFilter.IsChecked == true || statusFilter != LibraryStatus.All)) ApplyFilter();
            else if (changed) UpdateRunningPulse();
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
        }
        finally
        {
            if (ReferenceEquals(activitySource, current)) activitySource = null;
        }
    }

    private bool MatchesFilter(InstalledApp app, string query)
    {
        if ((!showSystemApps && app.IsInSystemGroup)
            || (SystemGroupFilter?.IsChecked == true && !app.IsInSystemGroup)
            || (selectedCategory is { } category && app.Category != category)
            || (FavoritesFilter?.IsChecked == true && !app.IsFavorite)
            || (RecentFilter?.IsChecked == true && UsageFor(app).LaunchCount == 0)
            || (DesktopFilter?.IsChecked == true && app.IsStoreApp)
            || (StoreFilter?.IsChecked == true && !app.IsStoreApp)
            || ((OpenFilter?.IsChecked == true || statusFilter == LibraryStatus.Running) && !app.IsRunning)
            || (statusFilter == LibraryStatus.Closed && app.IsRunning))
            return false;

        return query.Length == 0 || Contains(app.Name, query) || Contains(app.Publisher, query);
    }

    private static bool Contains(string value, string query)
    {
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return Turkish.IndexOf(value, query, options) >= 0 || Invariant.IndexOf(value, query, options) >= 0;
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox search || SearchClearButton is null) return;
        var hasText = search.Text.Length > 0;
        SearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        SearchClearButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        SearchShortcut.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        searchTimer.Stop();
        searchTimer.Start();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        searchTimer.Stop();
        selectedCategory = sender is RadioButton { CommandParameter: AppCategory category } ? category : null;
        if (sender is RadioButton { Name: nameof(RecentFilter) })
        {
            sort = LibrarySort.RecentlyUsed;
            UpdateFilterControls();
        }
        else if (ReferenceEquals(sender, OpenFilter) && statusFilter == LibraryStatus.Closed)
        {
            statusFilter = LibraryStatus.All;
            UpdateFilterControls();
        }
        if (LibraryHeading is not null && sender is RadioButton { Content: string title })
        {
            LibraryHeading.Text = title;
            InterfaceMotion.FadeIn(LibraryHeading);
        }
        ApplyFilter(animate: true);
        ScrollLibraryToTop();
    }

    private void SortFilter_Click(object sender, RoutedEventArgs e)
    {
        if (SortFilterButton.ContextMenu is not { } menu) return;
        UpdateFilterControls();
        menu.PlacementTarget = SortFilterButton;
        menu.Placement = PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = PlaceToolbarMenu;
        menu.IsOpen = true;
    }

    private static CustomPopupPlacement[] PlaceToolbarMenu(Size popup, Size target, Point offset) =>
    [
        new(new Point(target.Width - popup.Width, target.Height + 3), PopupPrimaryAxis.Horizontal),
        new(new Point(target.Width - popup.Width, -popup.Height - 3), PopupPrimaryAxis.Horizontal)
    ];

    private void SortOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: LibrarySort order }) return;
        sort = order;
        ApplyToolbarFilter();
    }

    private void StatusOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: LibraryStatus nextStatus }) return;
        statusFilter = nextStatus;
        if (nextStatus == LibraryStatus.Closed && OpenFilter.IsChecked == true)
            AllFilter.IsChecked = true;
        ApplyToolbarFilter();
    }

    private void SystemAppsOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem option) return;
        showSystemApps = option.IsChecked;
        if (!showSystemApps && SystemGroupFilter.IsChecked == true)
            AllFilter.IsChecked = true;
        ApplyToolbarFilter();
    }

    private void ApplyToolbarFilter()
    {
        searchTimer.Stop();
        UpdateFilterControls();
        ApplyFilter(animate: true);
        ScrollLibraryToTop();
    }

    private void UpdateFilterControls()
    {
        MostUsedOption.IsChecked = sort == LibrarySort.MostUsed;
        RecentOption.IsChecked = sort == LibrarySort.RecentlyUsed;
        AlphabeticalOption.IsChecked = sort == LibrarySort.Alphabetical;
        AllStatusOption.IsChecked = statusFilter == LibraryStatus.All;
        RunningOption.IsChecked = statusFilter == LibraryStatus.Running;
        ClosedOption.IsChecked = statusFilter == LibraryStatus.Closed;
        SystemAppsOption.IsChecked = showSystemApps;
        SystemGroupFilter.Visibility = showSystemApps ? Visibility.Visible : Visibility.Collapsed;
        FilterIndicator.Visibility = sort != LibrarySort.MostUsed || statusFilter != LibraryStatus.All || showSystemApps
            ? Visibility.Visible : Visibility.Collapsed;
        var order = sort switch
        {
            LibrarySort.RecentlyUsed => "Son kullanılanlar",
            LibrarySort.Alphabetical => "Alfabetik",
            _ => "En çok kullanılanlar"
        };
        var state = statusFilter switch
        {
            LibraryStatus.Running => "Çalışanlar",
            LibraryStatus.Closed => "Kapalı olanlar",
            _ => "Tüm durumlar"
        };
        var system = showSystemApps ? "Sistem ve başlatıcısız uygulamalar gösteriliyor" : "Sistem ve başlatıcısız uygulamalar gizli";
        SortFilterButton.ToolTip = $"Filtre ve sıralama · {order} · {state} · {system}";
        AutomationProperties.SetHelpText(SortFilterButton, $"{order}, {state}, {system}");
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && sidebarAnimating)
            FinishSidebarTransition();
        UpdateRunningPulse();
        UpdateScanPresentation();
    }

    private void MotionSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (!InterfaceMotion.Enabled && sidebarAnimating)
                    FinishSidebarTransition();
                UpdateRunningPulse();
                UpdateScanPresentation();
            });
    }

    private void UpdateRunningPulse()
    {
        // All visible dots share one opacity animation clock.
        var active = !closed && IsActive && WindowState != WindowState.Minimized
            && InterfaceMotion.Enabled && visibleApps.Any(app => app.IsRunningInBackground);
        if (runningPulse == active) return;
        runningPulse = active;
        InterfaceMotion.Pulse(runningHalo, active);
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || SidebarViewport is null) return;
        var width = e.NewSize.Width < 850 ? 177 : 224;
        if (SidebarViewport.Width == width) return;
        SidebarViewport.Width = width;
        FinishSidebarTransition();
    }

    private void SidebarToggle_Click(object sender, RoutedEventArgs e) => ToggleSidebar();

    private void ToggleSidebar()
    {
        sidebarOpen = !sidebarOpen;
        var moveFocus = !sidebarOpen && SidebarPanel.IsKeyboardFocusWithin;
        var label = sidebarOpen ? "Sol paneli kapat" : "Sol paneli aç";
        SidebarToggle.ToolTip = $"{label} (Ctrl+B)";
        AutomationProperties.SetName(SidebarToggle, label);
        if (moveFocus) SidebarToggle.Focus();
        SidebarPanel.IsHitTestVisible = sidebarOpen;
        KeyboardNavigation.SetTabNavigation(SidebarPanel, sidebarOpen ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);

        var from = SidebarPosition.X;
        var to = sidebarOpen ? 0 : -SidebarViewport.Width;
        var distance = Math.Abs(to - from);
        if (!InterfaceMotion.Enabled || WindowState == WindowState.Minimized || distance < 1)
        {
            FinishSidebarTransition();
            return;
        }

        sidebarAnimating = true;
        // Reserve the dock while the slide is visible so the library lays out once per toggle.
        SidebarViewport.Visibility = Visibility.Visible;
        var transition = ++sidebarTransition;
        var fullDuration = sidebarOpen ? 220 : 165;
        var duration = Math.Clamp(fullDuration * distance / SidebarViewport.Width, 60, fullDuration);
        SidebarPosition.X = to;
        var motion = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(duration))
        {
            EasingFunction = new CubicEase { EasingMode = sidebarOpen ? EasingMode.EaseOut : EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop,
        };
        motion.Completed += (_, _) =>
        {
            if (transition == sidebarTransition) FinishSidebarTransition();
        };
        SidebarPosition.BeginAnimation(TranslateTransform.XProperty, motion, HandoffBehavior.SnapshotAndReplace);
    }

    private void FinishSidebarTransition()
    {
        sidebarTransition++;
        sidebarAnimating = false;
        SidebarPosition.X = sidebarOpen ? 0 : -SidebarViewport.Width;
        SidebarPosition.BeginAnimation(TranslateTransform.XProperty, null);
        SidebarViewport.Visibility = sidebarOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyFilter(bool animate = false)
    {
        if (SearchBox is null || EmptyState is null || AppCount is null) return;
        var query = SearchBox.Text.Trim();
        var filtered = apps.Where(app => MatchesFilter(app, query));
        var ordered = sort switch
        {
            LibrarySort.RecentlyUsed => filtered.OrderByDescending(app => UsageFor(app).LastLaunchUtc)
                .ThenBy(app => app.Name, NameOrder),
            LibrarySort.Alphabetical => filtered.OrderBy(app => app.Name, NameOrder),
            _ => filtered.OrderByDescending(app => UsageFor(app).LaunchCount)
                .ThenByDescending(app => UsageFor(app).LastLaunchUtc).ThenBy(app => app.Name, NameOrder)
        };
        var matches = ordered.ToArray();
        if (!visibleApps.SequenceEqual(matches))
        {
            visibleApps = matches;
            RebuildRows(animate);
        }
        UpdateRunningPulse();
        var count = matches.Length;
        var firstScan = scanProgress is not null && !hasCatalog;
        AppCount.Text = firstScan ? "Uygulamalar taranıyor…" : $"{count} uygulama";
        EmptyState.Visibility = count == 0 && !firstScan ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Text = query.Length > 0 ? "Aramana uyan uygulama bulunamadı."
            : FavoritesFilter?.IsChecked == true && !apps.Any(app => app.IsFavorite)
                ? "Bir uygulamaya sağ tıklayıp “Favorilere ekle”yi seç."
            : RecentFilter?.IsChecked == true && !apps.Any(app => UsageFor(app).LaunchCount > 0)
                ? "AppDesk’ten açtığın uygulamalar burada görünür."
            : OpenFilter?.IsChecked == true ? "Çalışan uygulama bulunamadı."
            : "Bu görünümde uygulama bulunamadı.";
    }

    private AppUsage UsageFor(InstalledApp app) => usage.GetValueOrDefault(app.Id, AppUsage.Empty);

    private void SyncFavoriteFlags()
    {
        foreach (var app in apps) app.IsFavorite = UsageFor(app).IsFavorite;
    }

    private void LibraryViewport_Measuring(object? sender, Size available)
    {
        if (AppGrid is null || closed || !double.IsFinite(available.Width)) return;
        var columns = Math.Max(1, (int)((available.Width - GridScrollGutter) / MinimumGridColumnWidth));
        if (columns == gridColumns) return;

        gridColumns = columns;
        RebuildRows(animate: false);
    }

    private void RebuildRows(bool animate) =>
        AppGrid.ItemsSource = visibleApps.Chunk(gridColumns)
            .Select((row, index) => new LibraryRow(row, gridColumns, animate && index < 3 ? index * 34 : null))
            .ToArray();

    private void ScrollLibraryToTop()
    {
        if (AppGrid?.Template?.FindName("LibraryScrollHost", AppGrid) is ScrollViewer scroller)
            scroller.ScrollToTop();
    }

    private void LibraryRow_Loaded(object sender, RoutedEventArgs e) =>
        AnimateRow((FrameworkElement)sender);

    private void LibraryRow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var row = (FrameworkElement)sender;
        InterfaceMotion.ResetReveal(row);
        if (row.IsLoaded) AnimateRow(row);
    }

    private static void AnimateRow(FrameworkElement element)
    {
        if (element.DataContext is LibraryRow { EntranceDelay: int delay, HasAnimated: false } row)
        {
            row.HasAnimated = true;
            InterfaceMotion.Reveal(element, delay: delay);
        }
    }

    private sealed record LibraryRow(IReadOnlyList<InstalledApp> Apps, int Columns, int? EntranceDelay)
    {
        public bool HasAnimated { get; set; }
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FrameworkElement { ContextMenu: { } menu } tile })
        {
            menu.PlacementTarget = tile;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void AppMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        // A scrolling row can be reused while the popup is open. Keep the original target.
        menu.DataContext = menu.PlacementTarget is FrameworkElement tile ? tile.DataContext : null;
        InterfaceMotion.Reveal(menu, 135, distance: 4);
    }

    private void AppMenu_Closed(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        // WPF can close the menu before raising MenuItem.Click in the same input turn.
        _ = menu.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!menu.IsOpen) menu.ClearValue(DataContextProperty);
        });
        menu.ClearValue(ContextMenu.PlacementProperty);
        menu.ClearValue(ContextMenu.PlacementTargetProperty);
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: InstalledApp app }) return;
        pendingUsage = LaunchAndRecordAsync(app, pendingUsage);
    }

    private async Task LaunchAndRecordAsync(InstalledApp app, Task previous)
    {
        try
        {
            var target = app;
            if (app.IsCatalogPreview && app.CanLaunch)
            {
                SetStatus($"{app.Name} açılıyor…");
                if (FindLiveApp(app.Id) is null) await RefreshAppsAsync(background: true);
                target = FindLiveApp(app.Id) ?? app;
            }
            if (target.IsCatalogPreview || !await AppActions.LaunchAsync(target))
            {
                SetStatus($"{app.Name} için kullanılabilir bir başlatıcı bulunamadı.");
                return;
            }
            SetStatus($"{app.Name} için açma isteği gönderildi.");
            await PersistLaunchAsync(previous, app.Id, DateTimeOffset.UtcNow);
            await UpdateActivityAsync();
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            SetStatus($"{app.Name} açılamadı. Uygulamanın kurulu olduğunu kontrol et.");
        }
    }

    private InstalledApp? FindLiveApp(string id) =>
        apps.FirstOrDefault(app => !app.IsCatalogPreview && StringComparer.OrdinalIgnoreCase.Equals(app.Id, id));

    private async Task PersistLaunchAsync(Task previous, string id, DateTimeOffset timestamp)
    {
        await previous;
        try
        {
            usage = await usageStore.RecordLaunchAsync(id, timestamp);
            usageLoaded = true;
            if (closed) return;
            SyncFavoriteFlags();
            ApplyFilter();
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            if (!closed) SetStatus("Açma isteği gönderildi. Kullanım kaydı kaydedilemedi.");
        }
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: InstalledApp app })
            pendingUsage = PersistFavoriteAsync(pendingUsage, app);
    }

    private async Task PersistFavoriteAsync(Task previous, InstalledApp app)
    {
        await previous;
        try
        {
            usage = await usageStore.ToggleFavoriteAsync(app.Id);
            usageLoaded = true;
            if (closed) return;
            SyncFavoriteFlags();
            ApplyFilter();
            SetStatus(UsageFor(app).IsFavorite ? $"{app.Name} favorilere eklendi." : $"{app.Name} favorilerden çıkarıldı.");
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            if (!closed) SetStatus("Favoriler kaydedilemedi. Tekrar dene.");
        }
    }

    private async Task<AppActivity> GetFreshActivityAsync(InstalledApp app)
    {
        var current = apps;
        var states = await Task.Run(() => AppProcesses.Scan(current));
        return states.GetValueOrDefault(app.Id) ?? AppActivity.None;
    }

    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: InstalledApp app }) return;
        try
        {
            var activity = await GetFreshActivityAsync(app);
            var sent = AppProcesses.RequestClose(activity);
            SetStatus(sent > 0 ? $"{app.Name} için kapatma isteği gönderildi."
                : $"{app.Name} için kapatılabilecek açık pencere bulunamadı.");
            await UpdateActivityAsync();
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            SetStatus($"{app.Name} kapatılamadı.");
        }
    }

    private async void ForceClose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: InstalledApp app }) return;
        try
        {
            var activity = await GetFreshActivityAsync(app);
            if (!activity.CanTerminate)
            {
                SetStatus($"{app.Name} için doğrulanmış çalışan işlem bulunamadı.");
                return;
            }
            if (!Confirm("Zorla kapat",
                $"“{app.Name}” zorla kapatılsın mı? Kaydedilmemiş değişiklikler kaybolabilir.", "Zorla kapat")) return;
            var result = await Task.Run(() => AppProcesses.ForceClose(activity));
            SetStatus(result.Failed > 0 ? $"{app.Name} için bazı işlemler kapatılamadı."
                : result.Closed > 0 ? $"{app.Name} zorla kapatıldı." : $"{app.Name} zaten kapanmış.");
            await UpdateActivityAsync();
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            SetStatus($"{app.Name} zorla kapatılamadı.");
        }
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: InstalledApp app }
            || !app.CanUninstall || uninstallInProgress || refreshing) return;

        if (!app.CanUninstallDirectly)
        {
            OfferSettings(app, "Bu uygulamanın doğrudan kaldırma kaydı bulunamadı.");
            return;
        }

        var packageNote = app.PackageAppCount > 1 ? "\n\nPaket içindeki diğer uygulamalar da kaldırılır." : "";
        if (!Confirm("Uygulamayı kaldır",
            $"“{app.Name}” için kaldırma işlemi başlatılsın mı?{packageNote}", "Kaldır")) return;
        try
        {
            uninstallInProgress = true;
            RefreshButton.IsEnabled = false;
            SetStatus($"{app.Name} için kaldırma işlemi sürüyor…");
            var completed = await AppActions.RunUninstallerAsync(app);
            if (closed) return;

            var scanSucceeded = await RefreshAppsAsync();
            var remainsInstalled = apps.Any(item => StringComparer.OrdinalIgnoreCase.Equals(item.Id, app.Id));
            if (!remainsInstalled && (app.StoreEntry is null || scanSucceeded))
                SetStatus($"{app.Name} kurulu uygulamalar listesinden kaldırıldı.");
            else if (completed)
                SetStatus($"{app.Name} için kaldırma henüz doğrulanmadı. İşlem bitince listeyi yenile.");
            else
                SetStatus($"{app.Name} için kaldırma tamamlanmadı veya iptal edildi.");
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223)
        {
            SetStatus($"{app.Name} için kaldırma iptal edildi.");
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            if (!closed) OfferSettings(app, "Kaldırma işlemi tamamlanamadı.");
        }
        finally
        {
            uninstallInProgress = false;
            RefreshButton.IsEnabled = !refreshing;
        }
    }

    private void OfferSettings(InstalledApp app, string reason)
    {
        if (!Confirm("Windows Ayarları’nda aç",
            $"{reason}\n\n“{app.Name}” uygulamasını bulmak için Windows Ayarları açılsın mı?",
            "Ayarları aç", destructive: false)) return;
        try
        {
            AppActions.OpenInstalledApps();
            SetStatus("Windows uygulama ayarları açıldı. İşlemden sonra listeyi yenile.");
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            SetStatus("Windows uygulama ayarları açılamadı.");
        }
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat) ToggleSidebar();
        }
        else if (e.Key == Key.F5 && !uninstallInProgress)
        {
            e.Handled = true;
            await RefreshAppsAsync();
        }
        else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocusWithin && SearchBox.Text.Length > 0)
        {
            e.Handled = true;
            SearchBox.Clear();
        }
    }

    private void SetStatus(string value)
    {
        if (StatusText.Text == value) return;
        StatusText.Text = value;
        InterfaceMotion.FadeIn(StatusText);
    }

    private bool Confirm(string title, string body, string action, bool destructive = true)
    {
        DialogShade.Visibility = Visibility.Visible;
        InterfaceMotion.FadeIn(DialogShade, 180);
        try
        {
            return new ConfirmationWindow(this, title, body, action, destructive).ShowDialog() == true;
        }
        finally
        {
            DialogShade.Visibility = Visibility.Collapsed;
        }
    }
}
