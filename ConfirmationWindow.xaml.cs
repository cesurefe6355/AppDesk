using System.Windows;

namespace AppDesk;

public partial class ConfirmationWindow : Window
{
    public ConfirmationWindow(Window owner, string title, string body, string action, bool destructive)
    {
        InitializeComponent();
        Owner = owner;
        Title = title;
        Heading.Text = title;
        Details.Text = body;
        ConfirmButton.Content = action;
        if (!destructive) ConfirmButton.Style = (Style)FindResource("PrimaryButton");
        Width = Math.Min(Width, owner.ActualWidth - 28);
    }

    private void Dialog_ContentRendered(object? sender, EventArgs e)
    {
        CancelButton.Focus();
        InterfaceMotion.Reveal(DialogContent, 170);
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
