namespace AppDesk;

public enum AppCategory { Games, Browsers, Communication, Media, Development, Tools, Other }

internal static class AppClassification
{
    private static readonly HashSet<string> WindowsPackages = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.549981C3F5F10", "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.MSPaint",
        "Microsoft.Microsoft3DViewer", "Microsoft.MicrosoftStickyNotes", "Microsoft.Paint",
        "Microsoft.ScreenSketch", "Microsoft.Windows.Photos", "Microsoft.WindowsAlarms",
        "Microsoft.WindowsCalculator", "Microsoft.WindowsCamera", "Microsoft.WindowsFeedbackHub",
        "Microsoft.WindowsMaps", "Microsoft.WindowsNotepad", "Microsoft.WindowsSoundRecorder",
        "Microsoft.WindowsStore", "Microsoft.XboxApp", "Microsoft.XboxGamingOverlay", "Microsoft.YourPhone",
        "Microsoft.ZuneMusic", "Microsoft.ZuneVideo", "windows.immersivecontrolpanel"
    };

    private static readonly (AppCategory Category, string[] Names)[] Categories =
    [
        (AppCategory.Development, ["Visual Studio", "VS Code", "GitHub", "Git", "JetBrains", "IntelliJ", "PyCharm",
            "Android Studio", "Eclipse", "JDK", "OpenJDK", "Node.js", "Python", "Docker", "Postman",
            "Inno Setup", "Unreal Engine", "Unity", ".NET SDK", "Visual C++"]),
        (AppCategory.Games, ["Epic Games", "Steam", "GOG Galaxy", "Battle.net", "Ubisoft Connect", "EA app",
            "Riot Client", "Valorant", "Counter-Strike", "Rocket League", "Fortnite", "Minecraft", "Roblox",
            "Xbox", "Game Bar", "Gaming Services", "LDPlayer", "BlueStacks"]),
        (AppCategory.Browsers, ["Google Chrome", "Chromium", "Microsoft Edge", "Firefox", "Opera", "Brave",
            "Vivaldi", "Tor Browser", "Waterfox", "Zen Browser"]),
        (AppCategory.Communication, ["Discord", "WhatsApp", "Telegram", "Microsoft Teams", "Zoom", "Slack",
            "Signal", "Skype", "ChatGPT", "Outlook", "Thunderbird", "Microsoft.YourPhone"]),
        (AppCategory.Media, ["Blender", "CapCut", "VLC", "Spotify", "OBS Studio", "DaVinci Resolve", "Adobe",
            "Audacity", "Paint", "Krita", "GIMP", "Microsoft.Windows.Photos", "Microsoft.Zune",
            "Medya Oynatıcı", "Filmler ve TV", "Fotoğraflar", "Media Player"]),
        (AppCategory.Tools, ["7-Zip", "WinRAR", "CrystalDiskInfo", "CrystalDiskMark", "PowerToys", "AppDesk", "Everything",
            "Notepad", "Hesap Makinesi", "Calculator", "Microsoft.WindowsCalculator", "Microsoft.WindowsNotepad",
            "Alıntı ve Taslak", "ScreenSketch", "AnyDesk", "TeamViewer",
            "Chrome Remote Desktop", "Settings", "Ayarlar", "NVIDIA", "Intel", "AMD Software", "Microsoft.WindowsTerminal"])
    ];

    public static bool IsSystemPackage(string packageName, string publisherId, bool systemSignature) =>
        systemSignature || (publisherId is "8wekyb3d8bbwe" or "cw5n1h2txyewy" && WindowsPackages.Contains(packageName));

    public static AppCategory Classify(string name, string? packageName = null, bool registeredGame = false)
    {
        if (registeredGame) return AppCategory.Games;
        foreach (var (category, names) in Categories)
        {
            if (names.Any(known => IsNameMatch(name, known)
                || (packageName is not null && packageName.StartsWith(known, StringComparison.OrdinalIgnoreCase))))
                return category;
        }
        return AppCategory.Other;
    }

    private static bool IsNameMatch(string name, string known)
    {
        var index = name.IndexOf(known, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return false;
        var end = index + known.Length;
        return (index == 0 || !char.IsLetterOrDigit(name[index - 1]))
            && (end == name.Length || !char.IsLetterOrDigit(name[end]));
    }
}
