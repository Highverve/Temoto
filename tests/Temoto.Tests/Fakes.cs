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

internal sealed class FakeScreen : IScreenView
{
    public static int Open;
    private int _count;
    public FakeScreen() => Interlocked.Increment(ref Open);
    public Message.View Next(int width, int height, bool withPointer) => new((ushort)width, (ushort)height, [(byte)++_count], (-5, 7));
    private int _moved;
    public IReadOnlyList<Message> Pointer() => _moved++ == 0 ? [new Message.PointerShape(1, 2, [3]), new Message.Pointer(0, 0)] : [new Message.Pointer(_moved, 0)];
    public void Dispose() => Interlocked.Decrement(ref Open);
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
