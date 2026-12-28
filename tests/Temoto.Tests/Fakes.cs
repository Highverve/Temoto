using Avalonia;
using Temoto.Client;
using Temoto.Host;
using Temoto.Protocol;

namespace Temoto.Tests;

internal sealed class FakeInjector : IInputInjector
{
    private readonly List<string> _log = [];
    public string[] Log { get { lock (_log) return [.. _log]; } }
    public void Key(PcKey key, bool down) => Add($"{key} {(down ? "down" : "up")}");
    public void Text(string text, bool asShortcut) => Add(asShortcut ? $"shortcut {text}" : $"text {text}");
    public void Move(int dx, int dy) => Add($"move {dx},{dy}");
    public void Button(MouseButton button, bool down) => Add($"{button} {(down ? "down" : "up")}");
    public void Wheel(int dx, int dy) => Add($"wheel {dx},{dy}");
    private void Add(string line) { lock (_log) _log.Add(line); }
}

internal sealed class FakePlatform : IPlatform
{
    public string DeviceName => "Test phone";
    public string DataFolder => "";
    public int UprightAngle { get; private set; }
    public event Action? UprightAngleChanged;
    public Thickness SafeInsets { get; init; }
    public event Action? SafeInsetsChanged { add { } remove { } }
    public void Haptic() { }
    public void KeepScreenOn(bool on) { }
    public void Hold(int upright) { UprightAngle = upright; UprightAngleChanged?.Invoke(); }
}

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("temoto").FullName;
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
