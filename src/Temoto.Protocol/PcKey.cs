namespace Temoto.Protocol;

/// <summary>Keys sent as keys rather than text. The values are Windows virtual key codes.</summary>
public enum PcKey : byte
{
    Backspace = 0x08,
    Tab = 0x09,
    Enter = 0x0D,
    Escape = 0x1B,
    Space = 0x20,
    PageUp = 0x21,
    PageDown = 0x22,
    End = 0x23,
    Home = 0x24,
    Left = 0x25,
    Up = 0x26,
    Right = 0x27,
    Down = 0x28,
    PrintScreen = 0x2C,
    Insert = 0x2D,
    Delete = 0x2E,
    Win = 0x5B,
    F1 = 0x70, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    Shift = 0xA0,
    Ctrl = 0xA2,
    Alt = 0xA4,
    Mute = 0xAD,
    VolumeDown = 0xAE,
    VolumeUp = 0xAF,
    /// <summary>These two came with <see cref="Message.Welcome.HasSound"/>; an earlier PC hangs up on them.</summary>
    NextTrack = 0xB0,
    PreviousTrack = 0xB1,
    PlayPause = 0xB3,
}

public enum MouseButton : byte { Left, Right, Middle }
