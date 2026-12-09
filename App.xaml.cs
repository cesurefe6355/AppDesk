using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace AppDesk;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ApplySystemColors();
        SystemParameters.StaticPropertyChanged += SystemSettingChanged;
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= SystemSettingChanged;
        base.OnExit(e);
    }

    private void SystemSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            Dispatcher.Invoke(ApplySystemColors);
    }

    private void ApplySystemColors()
    {
        var overrides = new Dictionary<string, object>
        {
            ["Backdrop"] = SystemColors.WindowBrush,
            ["WindowBase"] = SystemColors.WindowBrush,
            ["AmbientViolet"] = Brushes.Transparent,
            ["AmbientBlue"] = Brushes.Transparent,
            ["ChromeSurface"] = SystemColors.WindowBrush,
            ["Panel"] = SystemColors.WindowBrush,
            ["Surface"] = SystemColors.WindowBrush,
            ["Raised"] = SystemColors.WindowBrush,
            ["HoverSurface"] = SystemColors.ControlBrush,
            ["SelectedSurface"] = SystemColors.ControlBrush,
            ["Ink"] = SystemColors.WindowTextBrush,
            ["Muted"] = SystemColors.WindowTextBrush,
            ["IconInk"] = SystemColors.WindowTextBrush,
            ["Line"] = SystemColors.WindowTextBrush,
            ["CardLine"] = SystemColors.WindowTextBrush,
            ["CardSurface"] = SystemColors.WindowBrush,
            ["Accent"] = SystemColors.WindowTextBrush,
            ["OnAccent"] = SystemColors.WindowBrush,
            ["Focus"] = SystemColors.HighlightBrush,
            ["Active"] = SystemColors.WindowTextBrush,
            ["ActiveSurface"] = SystemColors.WindowBrush,
            ["RunningDot"] = SystemColors.WindowTextBrush,
            ["RunningHaloColor"] = Colors.Transparent,
            ["BrandSurface"] = SystemColors.WindowTextBrush,
            ["Danger"] = SystemColors.ControlTextBrush,
            ["DangerSurface"] = SystemColors.ControlBrush,
            ["ScrollThumb"] = SystemColors.HighlightBrush,
            ["DialogShade"] = Brushes.Transparent
        };
        foreach (var (key, brush) in overrides)
        {
            if (SystemParameters.HighContrast) Resources[key] = brush;
            else Resources.Remove(key);
        }
    }
}
