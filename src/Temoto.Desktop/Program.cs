using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Temoto.Client;

App.Platform = new DesktopPlatform();
AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);

internal sealed class DesktopPlatform : IPlatform
{
    public DesktopPlatform() => InputElement.KeyDownEvent.AddClassHandler<Window>((_, e) =>
    {
        if (e.Key != Key.F8)
            return;
        UprightAngle = UprightAngle switch { 0 => 90, 90 => 270, _ => 0 };
        UprightAngleChanged?.Invoke();
    });

    public string DeviceName => $"{Environment.MachineName} (test window)";
    public string DataFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temoto", "test-client");
    public int UprightAngle { get; private set; }
    public event Action? UprightAngleChanged;
    public Thickness SafeInsets => default;
    public event Action? SafeInsetsChanged { add { } remove { } }
    public void Haptic() { }
    public void KeepScreenOn(bool on) { }
}
