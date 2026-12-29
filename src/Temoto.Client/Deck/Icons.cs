using Avalonia.Media;

namespace Temoto.Client.Deck;

public enum Icon { None, Clipboard, Left, Up, Down, Right, Shift, ShiftFilled, Backspace, Enter, Settings, Swap, Eye, Minus, Plus, Mouse, MouseLeft, MouseMiddle, MouseRight, Trash, Check, Chevron, Computer, Palette, Layout, Keyboard, Info, Close, Highlighter, Profiles, Grip, More, Apps, Pad, Wheel, Numbers, Bolt, Speaker, SpeakerOff, Microphone, MicrophoneOff }

/// <summary>Icons on a 24 by 24 grid (Google's Material Icons, Apache 2.0; shift and the mouse are drawn here).</summary>
public static class Icons
{
    private static readonly Dictionary<Icon, Geometry> Shapes = new()
    {
        [Icon.Left] = Geometry.Parse("M20 11H7.83l5.59-5.59L12 4l-8 8 8 8 1.41-1.41L7.83 13H20v-2z"),
        [Icon.Up] = Geometry.Parse("M4 12l1.41 1.41L11 7.83V20h2V7.83l5.58 5.59L20 12l-8-8-8 8z"),
        [Icon.Down] = Geometry.Parse("M20 12l-1.41-1.41L13 16.17V4h-2v12.17l-5.58-5.59L4 12l8 8 8-8z"),
        [Icon.Right] = Geometry.Parse("M12 4l-1.41 1.41L16.17 11H4v2h12.17l-5.58 5.59L12 20l8-8z"),
        [Icon.Shift] = Geometry.Parse("F0 M12 3L3 13H8V20H16V13H21Z M12 5.7L16.6 11.2H14.2V18.2H9.8V11.2H7.4Z"),
        [Icon.ShiftFilled] = Geometry.Parse("M12 3L3 13H8V20H16V13H21Z"),
        [Icon.Profiles] = Geometry.Parse("M7 19h10V4H7v15z M2 17h4V6H2v11z M18 6v11h4V6h-4z"),
        [Icon.Apps] = Geometry.Parse("M4 8h4V4H4v4zm6 12h4v-4h-4v4zm-6 0h4v-4H4v4zm0-6h4v-4H4v4zm6 0h4v-4h-4v4zm6-10v4h4V4h-4zm-6 4h4V4h-4v4zm6 6h4v-4h-4v4zm0 6h4v-4h-4v4z"),
        [Icon.Clipboard] = Geometry.Parse("F0 M19 2h-4.18C14.4.84 13.3 0 12 0c-1.3 0-2.4.84-2.82 2H5c-1.1 0-2 .9-2 2v16c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V4c0-1.1-.9-2-2-2z M12 2c.55 0 1 .45 1 1s-.45 1-1 1-1-.45-1-1 .45-1 1-1z M19 20H5V4h2v3h10V4h2v16z"),
        [Icon.Pad] = Geometry.Parse("F0 M3 4H21V20H3Z M5 6V18H19V6Z M11.2 8.5H12.8V11.2H15.5V12.8H12.8V15.5H11.2V12.8H8.5V11.2H11.2Z"),
        [Icon.Wheel] = Geometry.Parse("F0 M12 2C9.8 2 8 3.8 8 6V18C8 20.2 9.8 22 12 22C14.2 22 16 20.2 16 18V6C16 3.8 14.2 2 12 2Z M12 3.6C13.4 3.6 14.4 4.7 14.4 6V18C14.4 19.3 13.4 20.4 12 20.4C10.6 20.4 9.6 19.3 9.6 18V6C9.6 4.7 10.6 3.6 12 3.6Z M11 9H13V15H11Z"),
        [Icon.Numbers] = Geometry.Parse("F1 M12 19c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zM6 1c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm0 6c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm0 6c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm12-8c1.1 0 2-.9 2-2s-.9-2-2-2-2 .9-2 2 .9 2 2 2zm-6 8c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm6 0c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm0-6c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm-6 0c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm0-6c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2z"),
        [Icon.Bolt] = Geometry.Parse("F1 M11 21h-1l1-7H7.5c-.58 0-.57-.32-.38-.66.19-.34.05-.08.07-.12C8.48 10.94 10.42 7.54 13 3h1l-1 7h3.5c.49 0 .56.33.47.51l-.07.15C12.96 17.55 11 21 11 21z"),
        [Icon.Speaker] = Geometry.Parse("F1 M3 9v6h4l5 5V4L7 9H3zm13.5 3A4.5 4.5 0 0 0 14 7.97v8.05c1.48-.73 2.5-2.25 2.5-4.02zM14 3.23v2.06c2.89.86 5 3.54 5 6.71s-2.11 5.85-5 6.71v2.06c4.01-.91 7-4.49 7-8.77s-2.99-7.86-7-8.77z"),
        [Icon.SpeakerOff] = Geometry.Parse("F1 M16.5 12A4.5 4.5 0 0 0 14 7.97v2.21l2.45 2.45c.03-.2.05-.41.05-.63zm2.5 0c0 .94-.2 1.82-.54 2.64l1.51 1.51A8.796 8.796 0 0 0 21 12c0-4.28-2.99-7.86-7-8.77v2.06c2.89.86 5 3.54 5 6.71zM4.27 3 3 4.27 7.73 9H3v6h4l5 5v-6.73l4.25 4.25c-.67.52-1.42.93-2.25 1.18v2.06a8.99 8.99 0 0 0 3.69-1.81L19.73 21 21 19.73l-9-9L4.27 3zM12 4 9.91 6.09 12 8.18V4z"),
        [Icon.Microphone] = Geometry.Parse("F1 M12 14c1.66 0 2.99-1.34 2.99-3L15 5c0-1.66-1.34-3-3-3S9 3.34 9 5v6c0 1.66 1.34 3 3 3zm5.3-3c0 3-2.54 5.1-5.3 5.1S6.7 14 6.7 11H5c0 3.41 2.72 6.23 6 6.72V21h2v-3.28c3.28-.48 6-3.3 6-6.72h-1.7z"),
        [Icon.MicrophoneOff] = Geometry.Parse("F1 M19 11h-1.7c0 .74-.16 1.43-.43 2.05l1.23 1.23c.56-.98.9-2.09.9-3.28zm-4.02.17c0-.06.02-.11.02-.17V5c0-1.66-1.34-3-3-3S9 3.34 9 5v.18l5.98 5.99zM4.27 3 3 4.27l6.01 6.01V11c0 1.66 1.33 3 2.99 3 .22 0 .44-.03.65-.08l1.66 1.66c-.71.33-1.5.52-2.31.52-2.76 0-5.3-2.1-5.3-5.1H5c0 3.41 2.72 6.23 6 6.72V21h2v-3.28c.91-.13 1.77-.45 2.54-.9L19.73 21 21 19.73 4.27 3z"),
        [Icon.Grip] = Geometry.Parse("M4 7h16v2H4z M4 11h16v2H4z M4 15h16v2H4z"),
        [Icon.More] = Geometry.Parse("M12 8c1.1 0 2-.9 2-2s-.9-2-2-2-2 .9-2 2 .9 2 2 2zm0 2c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2zm0 6c-1.1 0-2 .9-2 2s.9 2 2 2 2-.9 2-2-.9-2-2-2z"),
        [Icon.Close] = Geometry.Parse("M19 6.41L17.59 5 12 10.59 6.41 5 5 6.41 10.59 12 5 17.59 6.41 19 12 13.41 17.59 19 19 17.59 13.41 12z"),
        [Icon.Highlighter] = Geometry.Parse("M2 4H9V6H6.6V18H9V20H2V18H4.4V6H2Z M10 8H22V16H10Z"),
        [Icon.Backspace] = Geometry.Parse("F0 M22 3H7c-.69 0-1.23.35-1.59.88L0 12l5.41 8.11c.36.53.9.89 1.59.89h15c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2zm0 16H7.07L2.4 12l4.66-7H22v14zm-11.59-2L14 13.41 17.59 17 19 15.59 15.41 12 19 8.41 17.59 7 14 10.59 10.41 7 9 8.41 12.59 12 9 15.59z"),
        [Icon.Enter] = Geometry.Parse("M19 7v4H5.83l3.58-3.59L8 6l-6 6 6 6 1.41-1.41L5.83 13H21V7z"),
        [Icon.Swap] = Geometry.Parse("M6.99 11L3 15l3.99 4v-3H14v-2H6.99v-3zM21 9l-3.99-4v3H10v2h7.01v3L21 9z"),
        // The mouse, and the part of it to fill in for each button.
        [Icon.Mouse] = Geometry.Parse("F0 M12 2C8.1 2 5 5.1 5 9V15C5 18.9 8.1 22 12 22C15.9 22 19 18.9 19 15V9C19 5.1 15.9 2 12 2Z M12 3.5C15 3.5 17.5 6 17.5 9V15C17.5 18 15 20.5 12 20.5C9 20.5 6.5 18 6.5 15V9C6.5 6 9 3.5 12 3.5Z"),
        [Icon.MouseLeft] = Geometry.Parse("M11.4 4.5C9.2 4.8 7.5 6.7 7.5 9V11.2H11.4Z"),
        [Icon.MouseMiddle] = Geometry.Parse("M10.4 7.1C10.4 6.2 11.1 5.5 12 5.5C12.9 5.5 13.6 6.2 13.6 7.1V10C13.6 10.9 12.9 11.6 12 11.6C11.1 11.6 10.4 10.9 10.4 10Z"),
        [Icon.MouseRight] = Geometry.Parse("M12.6 4.5C14.8 4.8 16.5 6.7 16.5 9V11.2H12.6Z"),
        [Icon.Eye] = Geometry.Parse("F0 M12 4.5C7 4.5 2.73 7.61 1 12c1.73 4.39 6 7.5 11 7.5s9.27-3.11 11-7.5c-1.73-4.39-6-7.5-11-7.5z M12 17c-2.76 0-5-2.24-5-5s2.24-5 5-5 5 2.24 5 5-2.24 5-5 5z M12 9c-1.66 0-3 1.34-3 3s1.34 3 3 3 3-1.34 3-3-1.34-3-3-3z"),
        [Icon.Minus] = Geometry.Parse("M5 11H19V13H5Z"),
        [Icon.Plus] = Geometry.Parse("M19 13h-6v6h-2v-6H5v-2h6V5h2v6h6v2z"),
        [Icon.Trash] = Geometry.Parse("M6 19c0 1.1.9 2 2 2h8c1.1 0 2-.9 2-2V7H6v12z M19 4h-3.5l-1-1h-5l-1 1H5v2h14V4z"),
        [Icon.Check] = Geometry.Parse("M9 16.17L4.83 12l-1.42 1.41L9 19 21 7l-1.41-1.41z"),
        [Icon.Chevron] = Geometry.Parse("M10 6L8.59 7.41 13.17 12l-4.58 4.59L10 18l6-6z"),
        [Icon.Computer] = Geometry.Parse("F0 M20 18c1.1 0 1.99-.9 1.99-2L22 6c0-1.1-.9-2-2-2H4c-1.1 0-2 .9-2 2v10c0 1.1.9 2 2 2H0v2h24v-2h-4z M4 6h16v10H4V6z"),
        [Icon.Palette] = Geometry.Parse("F0 M12 3c-4.97 0-9 4.03-9 9s4.03 9 9 9c.83 0 1.5-.67 1.5-1.5 0-.39-.15-.74-.39-1.01-.23-.26-.38-.61-.38-.99 0-.83.67-1.5 1.5-1.5H16c2.76 0 5-2.24 5-5 0-4.42-4.03-8-9-8zm-5.5 9c-.83 0-1.5-.67-1.5-1.5S5.67 9 6.5 9 8 9.67 8 10.5 7.33 12 6.5 12zm3-4C8.67 8 8 7.33 8 6.5S8.67 5 9.5 5s1.5.67 1.5 1.5S10.33 8 9.5 8zm5 0c-.83 0-1.5-.67-1.5-1.5S13.67 5 14.5 5s1.5.67 1.5 1.5S15.33 8 14.5 8zm3 4c-.83 0-1.5-.67-1.5-1.5S16.67 9 17.5 9s1.5.67 1.5 1.5-.67 1.5-1.5 1.5z"),
        [Icon.Layout] = Geometry.Parse("M3 13h8V3H3v10z M3 21h8v-6H3v6z M13 21h8V11h-8v10z M13 3v6h8V3h-8z"),
        [Icon.Keyboard] = Geometry.Parse("F0 M20 5H4c-1.1 0-1.99.9-1.99 2L2 17c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V7c0-1.1-.9-2-2-2z M11 8h2v2h-2z M11 11h2v2h-2z M8 8h2v2H8z M8 11h2v2H8z M5 8h2v2H5z M5 11h2v2H5z M8 15h8v2H8z M14 8h2v2h-2z M14 11h2v2h-2z M17 8h2v2h-2z M17 11h2v2h-2z"),
        [Icon.Info] = Geometry.Parse("F0 M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2z M13 17h-2v-6h2v6z M13 9h-2V7h2v2z"),
        [Icon.Settings] = Geometry.Parse("F0 M19.14,12.94c0.04-0.3,0.06-0.61,0.06-0.94c0-0.32-0.02-0.64-0.07-0.94l2.03-1.58c0.18-0.14,0.23-0.41,0.12-0.61 l-1.92-3.32c-0.12-0.22-0.37-0.29-0.59-0.22l-2.39,0.96c-0.5-0.38-1.03-0.7-1.62-0.94L14.4,2.81c-0.04-0.24-0.24-0.41-0.48-0.41 h-3.84c-0.24,0-0.43,0.17-0.47,0.41L9.25,5.35C8.66,5.59,8.12,5.92,7.63,6.29L5.24,5.33c-0.22-0.08-0.47,0-0.59,0.22L2.74,8.87 C2.62,9.08,2.66,9.34,2.86,9.48l2.03,1.58C4.84,11.36,4.8,11.69,4.8,12s0.02,0.64,0.07,0.94l-2.03,1.58 c-0.18,0.14-0.23,0.41-0.12,0.61l1.92,3.32c0.12,0.22,0.37,0.29,0.59,0.22l2.39-0.96c0.5,0.38,1.03,0.7,1.62,0.94l0.36,2.54 c0.05,0.24,0.24,0.41,0.48,0.41h3.84c0.24,0,0.44-0.17,0.47-0.41l0.36-2.54c0.59-0.24,1.13-0.56,1.62-0.94l2.39,0.96 c0.22,0.08,0.47,0,0.59-0.22l1.92-3.32c0.12-0.22,0.07-0.47-0.12-0.61L19.14,12.94z M12,15.6c-1.98,0-3.6-1.62-3.6-3.6 s1.62-3.6,3.6-3.6s3.6,1.62,3.6,3.6S13.98,15.6,12,15.6z"),
    };

    public static Geometry Shape(Icon icon) => Shapes[icon];
}
