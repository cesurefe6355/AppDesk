using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AppDesk;

public partial class ScanSignal : UserControl
{
    private bool playing;

    public ScanSignal() => InitializeComponent();

    internal void SetPlaying(bool active)
    {
        if (playing == active) return;
        playing = active;
        Beam.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        BeamPosition.BeginAnimation(TranslateTransform.XProperty,
            active ? new DoubleAnimation(-30, 152, TimeSpan.FromMilliseconds(1350))
            {
                RepeatBehavior = RepeatBehavior.Forever
            } : null);
    }
}
