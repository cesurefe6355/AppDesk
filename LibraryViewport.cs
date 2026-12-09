using System.Windows;
using System.Windows.Controls;

namespace AppDesk;

public sealed class LibraryViewport : Grid
{
    public event EventHandler<Size>? Measuring;

    protected override Size MeasureOverride(Size constraint)
    {
        // Set the column count before measuring children at the new width.
        Measuring?.Invoke(this, constraint);
        return base.MeasureOverride(constraint);
    }
}
