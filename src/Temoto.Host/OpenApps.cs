using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>The taskbar's apps, from Windows' own list of windows.</summary>
public sealed unsafe partial class OpenApps : IOpenApps
{
    private const int IconSide = 96, LongestTitle = 80;
    private const int ExStyle = -20;
    private const long ToolWindow = 0x80, AppWindow = 0x40000, NoActivate = 0x8000000;
    private const uint Cloaked = 14, RootOwner = 3, OwnerOf = 4, GetIconMessage = 0x7F;

    /// <param name="Path">For <see cref="SHCreateItemFromParsingName"/>: where its name and icon come from.</param>
    private sealed record App(ushort Id, string Path, string Name);

    private readonly Dictionary<string, App> _apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<nint, (uint Process, App App, long Order)> _windows = [];
    private long _count;
    private uint _active;

    public Message.Apps List()
    {
        List<nint> found = [];
        var handle = GCHandle.Alloc(found);
        try
        {
            EnumWindows(&Add, GCHandle.ToIntPtr(handle)); // from the front to the back
        }
        finally
        {
            handle.Free();
        }
        var open = found.Where(IsOnTaskbar).ToList();
        foreach (var gone in _windows.Keys.Except(open).ToList())
            _windows.Remove(gone);
        // Those there from the start, in the order they were started, as on the taskbar.
        var fresh = open.Select(w => (Window: w, Process: ProcessOf(w))).Where(w => !_windows.TryGetValue(w.Window, out var known) || known.Process != w.Process)
            .Select(w => (w.Window, w.Process, Started: StartOf(w.Process))).OrderBy(w => w.Started).ToList();
        foreach (var (window, process, _) in fresh)
            _windows[window] = (process, AppOf(window, process), _count++);

        var front = GetForegroundWindow();
        var active = (uint)GetAncestor(front, RootOwner); // of a dialog, the window it belongs to
        if (_windows.ContainsKey((nint)active) || _windows.ContainsKey(front))
            _active = _windows.ContainsKey((nint)active) ? active : (uint)front;
        else if (front != 0)
            _active = 0;

        var most = open.Count > Message.Apps.MostWindows ? Message.Apps.MostWindows / Message.Apps.Most : Message.App.MostWindows;
        var apps = open.GroupBy(w => _windows[w].App).OrderBy(a => a.Min(w => _windows[w].Order)).Take(Message.Apps.Most).Select(a => new Message.App(
            a.Key.Id, a.Key.Name, (uint)a.First(), // the one used last
            [.. a.OrderBy(w => _windows[w].Order).Take(most).Select(w => new Message.AppWindow((uint)w, Title(w)))])).ToList();
        return new Message.Apps(_active, apps);
    }

    public void Show(uint id)
    {
        var window = (nint)id;
        if (!_windows.ContainsKey(window) || !IsWindow(window))
            return;
        var front = GetForegroundWindow();
        if (!IsIconic(window) && (front == window || GetAncestor(front, RootOwner) == window))
        {
            ShowWindowAsync(window, 6); // minimized, and the next one to the front
            return;
        }
        if (IsIconic(window))
            ShowWindowAsync(window, 9); // as big as it was
        // Windows lets only the program that had the last input choose who is in front. Moving the mouse by nothing makes that this one.
        WindowsInput.Nudge();
        SetForegroundWindow(GetLastActivePopup(window) is var popup && IsWindowVisible(popup) ? popup : window);
    }

    public byte[] Icon(ushort id)
    {
        if (_apps.Values.FirstOrDefault(a => a.Id == id) is not { } app)
            return [];
        try
        {
            if (FromShell(app.Path) is { } image)
                return image;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or IOException or UnauthorizedAccessException)
        {
            // Its window may have one.
        }
        var window = _windows.FirstOrDefault(w => w.Value.App == app).Key;
        nint icon = 0;
        foreach (var kind in new nint[] { 1, 2, 0 })
        {
            if (icon == 0 && window != 0)
                SendMessageTimeout(window, GetIconMessage, kind, 0, 2, 100, out icon);
        }
        return icon != 0 && ScreenView.Shape(icon) is { } shape ? shape.Image : [];
    }

    [UnmanagedCallersOnly]
    private static int Add(nint window, nint list)
    {
        ((List<nint>)GCHandle.FromIntPtr(list).Target!).Add(window);
        return 1;
    }

    private static bool IsOnTaskbar(nint window)
    {
        if (!IsWindowVisible(window))
            return false;
        var style = GetWindowLongPtr(window, ExStyle);
        if ((style & AppWindow) == 0 && ((style & (ToolWindow | NoActivate)) != 0 || GetWindow(window, OwnerOf) != 0))
            return false;
        // Hidden though visible: a store app that's asleep, or on another desktop.
        return (DwmGetWindowAttribute(window, Cloaked, out var cloaked, 4) != 0 || cloaked == 0) && GetWindowTextLength(window) > 0;
    }

    private static string Title(nint window)
    {
        var text = stackalloc char[LongestTitle + 1];
        return Message.App.Clean(new string(text, 0, GetWindowText(window, text, LongestTitle + 1)));
    }

    private static uint ProcessOf(nint window)
    {
        GetWindowThreadProcessId(window, out var process);
        return process;
    }

    private static long StartOf(uint process)
    {
        var handle = OpenProcess(0x1000, false, process);
        if (handle == 0)
            return 0;
        var isKnown = GetProcessTimes(handle, out var started, out _, out _, out _);
        CloseHandle(handle);
        return isKnown ? started : 0;
    }

    private static string? PathOf(uint process)
    {
        var handle = OpenProcess(0x1000, false, process);
        if (handle == 0)
            return null;
        const int size = 1024;
        var text = stackalloc char[size];
        var length = size;
        var isKnown = QueryFullProcessImageName(handle, 0, text, ref length);
        CloseHandle(handle);
        return isKnown ? new string(text, 0, length) : null;
    }

    /// <summary>Windows go together as on the taskbar: by the app they say they're of, or else by their program.</summary>
    private App AppOf(nint window, uint process)
    {
        var program = PathOf(process);
        var said = SaidApp(window) ?? (Path.GetFileName(program) is { } file && file.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) ? "Microsoft.Windows.Explorer" : null);
        var key = said ?? program ?? $"process {process}";
        if (_apps.TryGetValue(key, out var known))
            return known;
        var shell = said is null ? null : @"shell:AppsFolder\" + said;
        var name = shell is null ? null : ShellName(shell);
        if (name is null) // not one Windows has a shortcut for
            (shell, name) = (program ?? "", program is null ? null : ProgramName(program));
        return _apps[key] = new App((ushort)_apps.Count, shell!, Message.App.Clean(name ?? Title(window)));
    }

    private static string? ProgramName(string path)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(path).FileDescription is { } name && name.Trim().Length > 0 ? name : Path.GetFileNameWithoutExtension(path);
        }
        catch (IOException)
        {
            return Path.GetFileNameWithoutExtension(path);
        }
    }

    // ---- The shell ----

    private static string? SaidApp(nint window)
    {
        if (SHGetPropertyStoreForWindow(window, typeof(IPropertyStore).GUID, out var item) != 0)
            return null;
        var store = (IPropertyStore)item;
        try
        {
            var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            if (store.GetValue(key, out var value) != 0)
                return null;
            var text = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null;
            PropVariantClear(ref value);
            return string.IsNullOrEmpty(text) ? null : text;
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static string? ShellName(string path)
    {
        if (SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out var item) != 0)
            return null;
        try
        {
            return ((IShellItem)item).GetDisplayName(0, out var name) == 0 ? name : null;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static byte[]? FromShell(string path)
    {
        if (path.Length == 0 || SHCreateItemFromParsingName(path, 0, typeof(IShellItemImageFactory).GUID, out var item) != 0)
            return null;
        nint bitmap;
        try
        {
            const int iconOnly = 4;
            if (((IShellItemImageFactory)item).GetImage(new SKSizeI(IconSide, IconSide), iconOnly, out bitmap) != 0)
                return null;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
        var context = GetDC(0);
        try
        {
            using var image = new SKBitmap(new SKImageInfo(IconSide, IconSide, SKColorType.Bgra8888, SKAlphaType.Premul));
            image.Erase(SKColors.Transparent);
            var header = new BitmapHeader { Size = 40, Width = IconSide, Height = -IconSide, Planes = 1, BitCount = 32 };
            if (GetDIBits(context, bitmap, 0, IconSide, (void*)image.GetPixels(), ref header, 0) == 0)
                return null;
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.Size <= Message.MaxImage ? data.ToArray() : null;
        }
        finally
        {
            ReleaseDC(0, context);
            DeleteObject(bitmap);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type, A, B, C;
        public nint Pointer, More;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public ushort Planes, BitCount;
        public int Compression, ImageSize, X, Y, Used, Important, Spare; // the last, room for the color GetDIBits may write
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SKSizeI size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint window, in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object store);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object item);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> each, nint value);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindow(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindowAsync(nint window, int how);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial nint GetLastActivePopup(nint window);
    [LibraryImport("user32.dll")] private static partial nint GetAncestor(nint window, uint which);
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint window, uint which);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] private static partial int GetWindowTextLength(nint window);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")] private static partial int GetWindowText(nint window, char* text, int size);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] private static partial nint SendMessageTimeout(nint window, uint message, nint a, nint b, uint how, uint ms, out nint result);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint context);
    [LibraryImport("gdi32.dll")] private static partial int GetDIBits(nint context, nint bitmap, uint from, uint lines, void* pixels, ref BitmapHeader header, uint usage);
    [LibraryImport("gdi32.dll")] private static partial int DeleteObject(nint item);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint window, uint which, out int value, int size);
    [LibraryImport("kernel32.dll")] private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);
    [LibraryImport("kernel32.dll")] private static partial int CloseHandle(nint handle);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetProcessTimes(nint process, out long created, out long ended, out long kernel, out long user);
    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool QueryFullProcessImageName(nint process, uint flags, char* path, ref int size);
}
