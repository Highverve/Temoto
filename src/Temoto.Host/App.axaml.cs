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
            var log = new HostLog(Program.DataFolder);
            log.Write($"Temoto {typeof(App).Assembly.GetName().Version?.ToString(3)} started");
            _server = new HostServer(certificate, settings, new WindowsInput(), Dns.GetHostName(), () => new ScreenView(), () => new OpenApps(), () => new ClipboardHistory(), () => new Sound()) { AskToPair = AskAsync, Log = log.Write };
            string? problem = null;
            try
            {
                _server.Start();
            }
            catch (SocketException)
            {
                problem = $"Port {Discovery.TcpPort} or {Discovery.UdpPort} is in use by another program, so phones can't connect.";
                log.Write(problem);
            }
            _window = new MainWindow { DataContext = new MainViewModel(settings, _server, log.Path, problem) };
            if (!Program.StartHidden)
                _window.Show();
            Program.ShowRequested += () => Dispatcher.UIThread.Post(Open);
            var stop = new CancellationTokenSource();
            _ = Task.Run(() => new NetworkKeeper(log.Write).RunAsync(stop.Token));
            desktop.Exit += (_, _) =>
            {
                stop.Cancel();
                _server.Dispose();
                log.Write("Temoto closed");
            };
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
