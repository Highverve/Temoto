using System.Runtime.InteropServices;
using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>Input through Windows' SendInput. Windows drops it silently for windows run as administrator unless this app is too.</summary>
public sealed partial class WindowsInput : IInputInjector
{
    private const ushort VkShift = 0xA0;
    private const int VkCapital = 0x14;

    private const uint ExtendedKey = 0x1, KeyUp = 0x2, Unicode = 0x4;
    private const uint MouseMove = 0x1, MouseWheel = 0x800, MouseHWheel = 0x1000;

    public void Key(PcKey key, bool down) => Send(VirtualKey((ushort)key, down));

    /// <summary>Input that does nothing.</summary>
    internal static void Nudge() => Send(Mouse(MouseMove, 0, 0, 0));

    public void Move(int dx, int dy) => Send(Mouse(MouseMove, dx, dy, 0));

    public void Wheel(int dx, int dy)
    {
        if (dy != 0)
            Send(Mouse(MouseWheel, 0, 0, dy));
        if (dx != 0)
            Send(Mouse(MouseHWheel, 0, 0, dx));
    }

    public void Button(MouseButton button, bool down)
    {
        // The left button as Windows means it is the primary one: it swaps them itself for a left-handed mouse.
        uint flag = button switch
        {
            MouseButton.Left => 0x2,
            MouseButton.Right => 0x8,
            _ => 0x20,
        };
        Send(Mouse(down ? flag : flag << 1, 0, 0, 0));
    }

    public void Text(string text, bool asShortcut)
    {
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), 0));
        var capsLock = (GetKeyState(VkCapital) & 1) != 0;
        foreach (var c in text)
        {
            if (KeyFor(c, layout, capsLock, asShortcut) is not { } key)
            {
                Send(UnicodeKey(c, true), UnicodeKey(c, false));
                continue;
            }
            // Real key presses where the layout has the character: shortcuts, games and remote desktops need them.
            if (key.Shift)
                Send(VirtualKey(VkShift, true), VirtualKey(key.Vk, true), VirtualKey(key.Vk, false), VirtualKey(VkShift, false));
            else
                Send(VirtualKey(key.Vk, true), VirtualKey(key.Vk, false));
        }
    }

    /// <summary>The key that types <paramref name="c"/> on the active layout; null if it's better sent as the character itself.</summary>
    internal static (ushort Vk, bool Shift)? KeyFor(char c, nint layout, bool capsLock, bool asShortcut)
    {
        var scan = VkKeyScanEx(c, layout);
        if (scan == -1)
            return null;
        var vk = (ushort)(scan & 0xFF);
        var modifiers = (scan >> 8) & 0xFF;
        var shift = (modifiers & 1) != 0;
        if (asShortcut)
            return (vk, shift);
        // AltGr characters, and letters while the PC's caps lock would flip them.
        if ((modifiers & ~1) != 0 || capsLock)
            return null;
        return IsPlain(c, vk, shift, layout) ? (vk, shift) : null;
    }

    // A dead key (´ or ^ on some layouts) waits for the next letter instead of typing.
    private static unsafe bool IsPlain(char c, ushort vk, bool shift, nint layout)
    {
        const uint dontChangeState = 4;
        var state = stackalloc byte[256];
        new Span<byte>(state, 256).Clear();
        if (shift)
            state[0x10] = 0x80;
        var typed = stackalloc char[8];
        return ToUnicodeEx(vk, MapVirtualKeyEx(vk, 0, layout), state, typed, 8, dontChangeState, layout) == 1 && typed[0] == c;
    }

    private static bool IsExtended(ushort vk) => vk is >= 0x21 and <= 0x28 or 0x2C or 0x2D or 0x2E or 0x5B or >= 0xAD and <= 0xB3;

    private static Input VirtualKey(ushort vk, bool down) => new()
    {
        Type = 1,
        Union = new() { Keyboard = new() { Vk = vk, Scan = (ushort)MapVirtualKeyEx(vk, 0, 0), Flags = (IsExtended(vk) ? ExtendedKey : 0) | (down ? 0 : KeyUp) } },
    };

    private static Input UnicodeKey(char c, bool down) => new()
    {
        Type = 1,
        Union = new() { Keyboard = new() { Scan = c, Flags = Unicode | (down ? 0 : KeyUp) } },
    };

    private static Input Mouse(uint flags, int dx, int dy, int data) => new()
    {
        Union = new() { Mouse = new() { Dx = dx, Dy = dy, Data = data, Flags = flags } },
    };

    private static void Send(params ReadOnlySpan<Input> inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx, Dy, Data;
        public uint Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk, Scan;
        public uint Flags, Time;
        public nint Extra;
    }

    [LibraryImport("user32.dll")] private static partial uint SendInput(uint count, ReadOnlySpan<Input> inputs, int size);
    [LibraryImport("user32.dll")] private static partial short GetKeyState(int vk);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, nint processId);
    [LibraryImport("user32.dll")] private static partial nint GetKeyboardLayout(uint thread);
    [LibraryImport("user32.dll", EntryPoint = "VkKeyScanExW", StringMarshalling = StringMarshalling.Utf16)] private static partial short VkKeyScanEx(char c, nint layout);
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyExW")] private static partial uint MapVirtualKeyEx(uint code, uint type, nint layout);
    [LibraryImport("user32.dll")] private static unsafe partial int ToUnicodeEx(uint vk, uint scan, byte* state, char* buffer, int size, uint flags, nint layout);
}
