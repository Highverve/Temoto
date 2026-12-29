using System.Net;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Temoto.Protocol;

namespace Temoto.Host;

public sealed class App : Application
{
    private MainWindow? _window;
    private HostServer? _server;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = new HostSettings(Program.DataFolder);
            var certificate = Identity.LoadOrCreate(Path.Combine(Program.DataFolder, "identity.pfx"), "Temoto PC");
            _server = new HostServer(certificate, settings, new WindowsInput(), Dns.GetHostName(), () => new ScreenView(), () => new OpenApps(), () => new ClipboardHistory(), () => new Sound()) { AskToPair = AskAsync };
            string? problem = null;
            try
            {
                _server.Start();
            }
            catch (SocketException)
            {
                problem = $"Port {Discovery.TcpPort} or {Discovery.UdpPort} is in use by another program, so phones can't connect.";
            }
            _window = new MainWindow { DataContext = new MainViewModel(settings, _server, problem) };
            if (!Program.StartHidden)
                _window.Show();
            Program.ShowRequested += () => Dispatcher.UIThread.Post(Open);
            desktop.Exit += (_, _) => _server.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static Task<bool> AskAsync(string phone, string digits, CancellationToken cancel) =>
        Dispatcher.UIThread.InvokeAsync(() => new PairWindow(phone, digits).AskAsync(cancel));

    private void Open()
    {
        _window?.Show();
        _window?.Activate();
    }

    private void OnOpen(object? sender, EventArgs e) => Open();

    private void OnExit(object? sender, EventArgs e) => (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
}
