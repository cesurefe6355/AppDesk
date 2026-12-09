using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AppDesk;

public static class AppProcesses
{
    private const uint QueryProcess = 0x1000;
    private const uint TerminateAccess = 0x0001;
    private const uint CloseMessage = 0x0010;
    private const uint GetOwner = 4;
    private const int CloakedAttribute = 14;
    private static readonly StringComparer IdentityComparer = StringComparer.OrdinalIgnoreCase;

    public static IReadOnlyDictionary<string, AppActivity> Scan(IReadOnlyList<InstalledApp> apps)
    {
        var openWindows = new Dictionary<string, List<AppWindow>>(IdentityComparer);
        var running = new Dictionary<string, List<RunningProcess>>(IdentityComparer);
        var processApps = new Dictionary<int, string>();
        var storeIds = apps.Where(app => app.StoreEntry is not null).Select(app => app.Id).ToHashSet(IdentityComparer);
        var desktopIds = apps.Where(app => app.ExecutablePath is not null)
            .GroupBy(app => app.ExecutablePath!, IdentityComparer).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.First().Id, IdentityComparer);

        using var current = Process.GetCurrentProcess();
        var session = current.SessionId;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var pid = process.Id;
                    if (pid <= 0 || pid == Environment.ProcessId || process.SessionId != session) continue;
                    using var handle = OpenProcess(QueryProcess, false, pid);
                    var identity = ReadIdentity(handle, pid);
                    if (identity is null) continue;
                    var appId = identity.AppUserModelId is { } aumid
                        ? (storeIds.Contains(aumid) ? aumid : null)
                        : identity.Path is { } path ? desktopIds.GetValueOrDefault(path) : null;
                    if (appId is null) continue;
                    processApps.Add(pid, appId);
                    Add(running, appId, identity);
                }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception)
                {
                    Debug.WriteLine(error);
                }
            }
        }

        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || GetWindow(window, GetOwner) != IntPtr.Zero
                || (DwmGetWindowAttribute(window, CloakedAttribute, out var cloaked, sizeof(int)) == 0 && cloaked != 0))
                return true;

            var owner = (int)GetWindowProcessId(window);
            var appId = processApps.GetValueOrDefault(owner);
            if (appId is null)
            {
                // Windows 10 can host a packaged app window in ApplicationFrameHost.
                var className = new StringBuilder(64);
                GetClassName(window, className, className.Capacity);
                if (className.ToString() != "ApplicationFrameWindow") return true;
                var childApps = new HashSet<string>(IdentityComparer);
                EnumChildWindows(window, (child, _) =>
                {
                    var childApp = processApps.GetValueOrDefault((int)GetWindowProcessId(child));
                    if (childApp is not null && storeIds.Contains(childApp)) childApps.Add(childApp);
                    return true;
                }, IntPtr.Zero);
                appId = childApps.Count == 1 ? childApps.First() : null;
            }
            if (appId is not null) Add(openWindows, appId, new AppWindow(window, owner));
            return true;
        }, IntPtr.Zero);

        return running.ToDictionary(pair => pair.Key,
            pair => new AppActivity(openWindows.GetValueOrDefault(pair.Key) ?? [], pair.Value), IdentityComparer);
    }

    public static int RequestClose(AppActivity activity)
    {
        var sent = 0;
        foreach (var window in activity.Windows)
        {
            if (GetWindowProcessId(window.Handle) == window.OwnerId
                && IsWindowEnabled(window.Handle)
                && PostMessage(window.Handle, CloseMessage, IntPtr.Zero, IntPtr.Zero))
                sent++;
        }
        return sent;
    }

    public static (int Closed, int Failed) ForceClose(AppActivity activity)
    {
        var closed = 0;
        var failed = 0;
        foreach (var process in activity.Processes)
        {
            using var handle = OpenProcess(QueryProcess | TerminateAccess, false, process.Id);
            if (handle.IsInvalid)
            {
                // Windows returns ERROR_INVALID_PARAMETER when the process has already exited.
                if (Marshal.GetLastWin32Error() != 87) failed++;
                continue;
            }

            var identity = ReadIdentity(handle, process.Id);
            if (identity != process) continue;
            if (TerminateProcess(handle, 1)) closed++;
            else failed++;
        }
        return (closed, failed);
    }

    private static RunningProcess? ReadIdentity(SafeProcessHandle handle, int pid)
    {
        if (handle.IsInvalid || !GetProcessTimes(handle, out var created, out _, out _, out _))
            return null;

        var image = new StringBuilder(512);
        var size = image.Capacity;
        var hasPath = QueryFullProcessImageName(handle, 0, image, ref size);
        if (!hasPath && Marshal.GetLastWin32Error() == 122)
        {
            image = new StringBuilder(32768);
            size = image.Capacity;
            hasPath = QueryFullProcessImageName(handle, 0, image, ref size);
        }
        var path = hasPath ? image.ToString() : null;
        var appId = new StringBuilder(512);
        uint appSize = (uint)appId.Capacity;
        var aumid = GetApplicationUserModelId(handle, ref appSize, appId) == 0 ? appId.ToString() : null;
        return path is not null || aumid is not null ? new(pid, created, path, aumid) : null;
    }

    private static uint GetWindowProcessId(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var processId);
        return processId;
    }

    private static void Add<T>(Dictionary<string, List<T>> items, string key, T item)
    {
        if (!items.TryGetValue(key, out var list)) items.Add(key, list = []);
        list.Add(item);
    }

    private delegate bool EnumWindowCallback(IntPtr window, IntPtr data);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit,
        out long kernel, out long user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder path, ref int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetApplicationUserModelId(SafeProcessHandle process, ref uint length, StringBuilder id);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr window, EnumWindowCallback callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
