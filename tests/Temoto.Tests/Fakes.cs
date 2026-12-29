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

internal sealed class FakeApps : IOpenApps
{
    public static readonly List<uint> Shown = [];
    public static volatile Message.Apps Now = new(1, [new(0, "Notes", 1, [new(1, "a.txt"), new(2, "b.txt")]), new(1, "Web", 3, [new(3, "News")])]);
    public Message.Apps List() => Now;
    public byte[] Icon(ushort app) => [(byte)app, 9];
    public void Show(uint window) { lock (Shown) Shown.Add(window); Now = Now with { Active = window }; }
}

internal sealed class FakeClips : IClipboardHistory
{
    public static readonly string Long = string.Concat(Enumerable.Repeat("long 漢😀 ", 5000));
    public static readonly List<ushort> Used = [];
    public static volatile Message.Clips Now = new(ClipsState.Ready, [Message.Clip.Of(1, "short"), new(2, true, "", false), Message.Clip.Of(3, Long), Message.Clip.Of(4, new string('x', Message.ClipText.Longest + 1))]);
    public Task<Message.Clips> ListAsync() => Task.FromResult(Now);
    public Task<byte[]> PictureAsync(ushort clip) => Task.FromResult<byte[]>([(byte)clip, 9]);
    public Task<string?> TextAsync(ushort clip) => Task.FromResult(clip switch { 1 => "short", 3 => Long, 4 => new string('x', Message.ClipText.Longest + 1), _ => null });
    public Task<bool> UseAsync(ushort clip) { lock (Used) Used.Add(clip); return Task.FromResult(clip < 5); }
}

internal sealed class FakeSound : ISound
{
    public static volatile Message.Sound Now = new(40, false, Microphone.On);
    public Message.Sound Read() => Now;
    public void SetVolume(int percent) => Now = Now with { Percent = (byte)percent };
    public void SetMuted(bool isMicrophone, bool muted) => Now = isMicrophone ? Now with { Microphone = muted ? Microphone.Muted : Microphone.On } : Now with { Muted = muted };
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
    public int WindowAngle { get; private set; }
    /// <summary>Set to have a window that turns: told how it's turned now.</summary>
    public Action<int>? WindowTurned { get; set; }
    private int _tilt;
    public void TurnWindow(int? angle)
    {
        var to = angle is { } by ? (WindowAngle + by) % 360 : 0;
        if (WindowTurned is null || to == WindowAngle)
            return;
        if (WindowAngle == 0)
            _tilt = UprightAngle;
        WindowAngle = to;
        WindowTurned(to);
        UprightAngle = (_tilt - to + 360) % 360;
        UprightAngleChanged?.Invoke();
    }
    public void Hold(int upright) { UprightAngle = upright; UprightAngleChanged?.Invoke(); }
}

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("temoto").FullName;
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
