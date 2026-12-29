using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Temoto.Client.Net;
using Temoto.Client.Settings;
using Temoto.Protocol;

namespace Temoto.Client;

public sealed class App : Application
{
    private static PcLink? _link;
    private static SettingsStore? _store;
    private static MainView? _view;

    /// <summary>Set by the head before Avalonia starts.</summary>
    public static IPlatform? Platform { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (Platform is { } platform)
        {
            CrashLog.Install(platform.DataFolder);
            _store = new SettingsStore(platform.DataFolder);
            var certificate = Identity.LoadOrCreate(Path.Combine(platform.DataFolder, "identity.pfx"), "Temoto phone");
            _link = new PcLink(certificate, _store.Current, platform.DeviceName, action => Dispatcher.UIThread.Post(action));
            var view = _view = new MainView(new MainViewModel(_store.Current, _link, platform.RecentStops), platform, _link.Send);
            _link.Viewed += view.ShowView;
            _link.Pointed += view.ShowPointer;
            _link.AppsChanged += view.ShowApps;
            _link.ClipsChanged += view.ShowClips;
            _link.SoundChanged += view.ShowSound;
            switch (ApplicationLifetime)
            {
                case IClassicDesktopStyleApplicationLifetime desktop:
                    desktop.MainWindow = new Window { Title = "Temoto (phone)", Width = 411, Height = 860, Content = view };
                    desktop.Exit += (_, _) => _store.Dispose();
                    break;
                case ISingleViewApplicationLifetime single:
                    single.MainView = view;
                    break;
            }
            _link.Resume();
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The app came to the front.</summary>
    public static void Resumed()
    {
        _link?.Resume();
        _view?.SetAway(false);
    }

    /// <summary>The app left the screen: hang up, and keep the settings in case Android ends it.</summary>
    public static void Paused()
    {
        _link?.Pause();
        _view?.SetAway(true);
        _store?.Save();
    }
}
