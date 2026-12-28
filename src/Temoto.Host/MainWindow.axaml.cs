using Avalonia.Controls;

namespace Temoto.Host;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Activated += (_, _) => (DataContext as MainViewModel)?.Refresh(); // the addresses may have changed
    }

    // Closing leaves it running in the tray; Exit is in the tray icon's menu.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
