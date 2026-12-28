using Avalonia;

namespace Temoto.Host;

internal static class Program
{
    /// <summary>Where the data lives; <c>--data folder</c> uses another, for test runs.</summary>
    public static string DataFolder { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temoto");
    public static bool StartHidden { get; private set; }

    private static EventWaitHandle? _show;

    /// <summary>Raised, from any thread, when the app is started a second time.</summary>
    public static event Action? ShowRequested;

    [STAThread]
    public static void Main(string[] args)
    {
        if (Array.IndexOf(args, "--data") is >= 0 and var at && at + 1 < args.Length)
            DataFolder = Path.GetFullPath(args[at + 1]);
        StartHidden = args.Contains("--hidden");

        using var only = new Mutex(false, @"Local\Temoto.Host");
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Temoto.Host.Show");
        // A restart as administrator waits for the copy it replaces.
        if (!Wait(only, args.Contains("--restarted") ? 10_000 : 0))
        {
            _show.Set();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => ShowRequested?.Invoke(), null, Timeout.Infinite, executeOnlyOnce: false);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
        only.ReleaseMutex();
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();

    private static bool Wait(Mutex mutex, int milliseconds)
    {
        try
        {
            return mutex.WaitOne(milliseconds);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }
}
