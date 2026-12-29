using System.Collections.ObjectModel;
using System.Net.Sockets;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Temoto.Client.Deck;
using Temoto.Client.Net;
using Temoto.Client.Settings;
using Temoto.Client.Theme;
using Temoto.Protocol;

namespace Temoto.Client;

/// <summary>A PC in the list: paired with, seen on the network, or both.</summary>
public sealed record PcRow(string Fingerprint, string Name, string Host, int Port, string Detail, bool IsKnown, bool IsConnected);

public sealed record ThemeOption(string Name, IBrush Background, IBrush Accent);

/// <summary>An accent to pick; a null <paramref name="Value"/> is the theme's own.</summary>
public sealed record AccentOption(string? Value, IBrush Brush, string Label);

public enum SettingsPage { Home, Pc, Look, Profiles, Layout, Shortcuts, Keyboard, Mouse, About, Shortcut, ShortcutIcon }

/// <summary>A page's row on the settings' first page.</summary>
public sealed record PageRow(SettingsPage Page, string Title, string Detail, Geometry Icon);

public sealed partial class MainViewModel : ObservableObject
{
    private static readonly TimeSpan SearchEvery = TimeSpan.FromSeconds(2);

    private readonly PcLink _link;
    private readonly Dictionary<string, FoundPc> _found = [];
    private CancellationTokenSource? _search;
    private bool _closeOnceConnected;

    private readonly Func<IReadOnlyList<string>>? _recentStops;

    public MainViewModel(ClientSettings settings, PcLink link, Func<IReadOnlyList<string>>? recentStops = null)
    {
        (Settings, _link, _recentStops) = (settings, link, recentStops);
        link.StatusChanged += OnStatusChanged;
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ClientSettings.KnownPcs))
                RefreshPcs();
            else if (e.PropertyName == nameof(ClientSettings.Backdrop))
                OnPropertyChanged(nameof(SelectedBackdrop));
            else if (e.PropertyName is nameof(ClientSettings.Theme) or nameof(ClientSettings.Accent))
                OnPropertyChanged(e.PropertyName == nameof(ClientSettings.Theme) ? nameof(SelectedTheme) : nameof(SelectedAccent));
        };
        RefreshPcs();
        InitializeProfiles();
        InitializeShortcuts();
        if (settings.KnownPcs.Count == 0)
            ShowSettings(atPc: true);
    }

    public ClientSettings Settings { get; }
    public ObservableCollection<PcRow> Pcs { get; } = [];

    public IReadOnlyList<PageRow> Pages { get; } =
    [
        new(SettingsPage.Pc, "PC", "Connect, pair or forget", Deck.Icons.Shape(Icon.Computer)),
        new(SettingsPage.Look, "Look", "Light or dark, theme, accent and background", Deck.Icons.Shape(Icon.Palette)),
        new(SettingsPage.Profiles, "Profiles", "Layouts to switch between", Deck.Icons.Shape(Icon.Profiles)),
        new(SettingsPage.Layout, "Layout", "What's in it, sizes and orientation", Deck.Icons.Shape(Icon.Layout)),
        new(SettingsPage.Shortcuts, "Shortcuts", "Buttons for keys to press or text to type", Deck.Icons.Shape(Icon.Bolt)),
        new(SettingsPage.Keyboard, "Keyboard", "Letters, vibration and Backspace", Deck.Icons.Shape(Icon.Keyboard)),
        new(SettingsPage.Mouse, "Mouse", "Speed, scrolling and tapping", Deck.Icons.Shape(Icon.Mouse)),
        new(SettingsPage.About, "About", "Version and what went wrong", Deck.Icons.Shape(Icon.Info)),
    ];

    public IReadOnlyList<OrientationMode> Orientations { get; } = Enum.GetValues<OrientationMode>();
    public IReadOnlyList<ThemeMode> ThemeModes { get; } = Enum.GetValues<ThemeMode>();
    public IReadOnlyList<ThemeOption> Themes { get; } =
        [.. Palette.Presets.Select(p => new ThemeOption(p.Name, new SolidColorBrush(Palette.Create(p, true, null).Key), new SolidColorBrush(p.Accent)))];
    public IReadOnlyList<AccentOption> Accents { get; } =
        [new(null, Brushes.Transparent, "Auto"), .. Palette.Accents.Select(c => new AccentOption($"#{c.R:X2}{c.G:X2}{c.B:X2}", new SolidColorBrush(c), ""))];
    public IReadOnlyList<BackdropKind> Backdrops { get; } = Enum.GetValues<BackdropKind>();

    public ThemeOption? SelectedTheme
    {
        get => Themes.FirstOrDefault(t => t.Name == Settings.Theme) ?? Themes[0];
        set => Settings.Theme = value?.Name ?? Settings.Theme;
    }

    public BackdropKind SelectedBackdrop
    {
        get => Settings.Backdrop ?? BackdropKind.None;
        set => Settings.Backdrop = value;
    }

    public AccentOption? SelectedAccent
    {
        get => Accents.FirstOrDefault(a => a.Value == Settings.Accent) ?? Accents[0];
        set
        {
            if (value is not null)
                Settings.Accent = value.Value;
        }
    }

    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageTitle), nameof(IsHome))]
    public partial SettingsPage Page { get; set; }

    public bool IsHome => Page == SettingsPage.Home;
    public string PageTitle => _entry is { } entry ? entry.Title : Page == SettingsPage.Shortcut ? ShortcutName : Page == SettingsPage.ShortcutIcon ? "Choose an icon" : Pages.FirstOrDefault(p => p.Page == Page)?.Title ?? "Settings";
    public string Version { get; } = $"Temoto {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3)}";

    /// <summary>The last crash, or null.</summary>
    [ObservableProperty]
    public partial string? Crash { get; private set; }

    [ObservableProperty]
    public partial string RecentStops { get; private set; } = "";

    /// <summary>The settings are about to cover the deck.</summary>
    public event Action? SettingsRequested;

    public void ShowSettings(bool atPc)
    {
        SettingsRequested?.Invoke();
        Page = atPc ? SettingsPage.Pc : SettingsPage.Home;
        IsSettingsOpen = true;
    }

    /// <summary>To the page this one was opened from, and from the first one out of the settings.</summary>
    [RelayCommand]
    public void GoBack()
    {
        if (IsTyping)
            CancelEntry();
        else if (IsHome)
            CloseSettings();
        else
            Page = Page switch { SettingsPage.ShortcutIcon => SettingsPage.Shortcut, SettingsPage.Shortcut => SettingsPage.Shortcuts, _ => SettingsPage.Home };
    }

    [RelayCommand]
    private void OpenPage(SettingsPage page) => Page = page;

    partial void OnPageChanged(SettingsPage value)
    {
        Ask(null);
        Open(null);
        IsDeletingShortcut = false;
        RefreshShortcuts();
        if (value == SettingsPage.Layout)
            EditedSide = IsLandscape ? 1 : 0;
        if (value != SettingsPage.About)
            return;
        Crash = CrashLog.Read();
        var stops = _recentStops?.Invoke() ?? [];
        RecentStops = stops.Count == 0 ? "Nothing recorded." : string.Join("\n", stops);
    }

    /// <summary>A text for the phone's clipboard.</summary>
    public event Action<string>? CopyRequested;

    /// <summary>All that's on the page, to send to someone.</summary>
    [RelayCommand]
    private void CopyStops() => CopyRequested?.Invoke($"{Version}\n{Crash}\n{RecentStops}");

    [RelayCommand]
    private void ClearCrash()
    {
        CrashLog.Clear();
        Crash = null;
    }

    public LinkStatus Status => _link.Status;
    public bool IsConnected => Status.State == LinkState.Connected;
    public bool IsPairing => Status.State is LinkState.ConfirmCode or LinkState.WaitingForPc;
    public bool CanConfirmCode => Status.State == LinkState.ConfirmCode;
    public string PairingText => CanConfirmCode ? $"Does {Status.PcName} show this same code?" : $"Now choose Codes match on {Status.PcName}.";

    /// <summary>How the connected PC's version can show its screen.</summary>
    public Viewing Viewing => Status.Viewing;

    /// <summary>The connected PC's version doesn't say where its mouse is, so the view can't follow it.</summary>
    public bool IsPcTooOldToFollow => IsConnected && Viewing < Viewing.Pointed;

    public string StatusText => Status.State switch
    {
        LinkState.Connected => Status.PcName,
        LinkState.Connecting => Status.PcName == "" ? "Connecting…" : $"Connecting to {Status.PcName}…",
        LinkState.Retrying => $"Looking for {Status.PcName}…",
        LinkState.ConfirmCode or LinkState.WaitingForPc => $"Pairing with {Status.PcName}",
        _ => "Tap to choose a PC",
    };

    partial void OnIsSettingsOpenChanged(bool value)
    {
        _closeOnceConnected = false;
        _search?.Cancel();
        _search = null;
        Ask(null);
        Open(null);
        if (!value)
            return;
        _search = new CancellationTokenSource();
        _ = SearchAsync(_search.Token);
    }

    private async Task SearchAsync(CancellationToken cancel)
    {
        try
        {
            while (true)
            {
                try
                {
                    await foreach (var pc in PcFinder.FindAsync(cancel))
                    {
                        _found[pc.Fingerprint] = pc;
                        RefreshPcs();
                    }
                }
                catch (SocketException)
                {
                    // No network yet.
                }
                await Task.Delay(SearchEvery, cancel);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void RefreshPcs()
    {
        var known = Settings.KnownPcs;
        var rows = known
            .Select(p => new PcRow(p.Fingerprint, p.Name, p.Host, p.Port,
                IsConnected && p.Fingerprint == Settings.LastPc ? "Connected" : _found.ContainsKey(p.Fingerprint) ? "Paired, on this network" : "Paired", true, IsConnected && p.Fingerprint == Settings.LastPc))
            .Concat(_found.Values.Where(f => known.All(k => k.Fingerprint != f.Fingerprint)).Select(f => new PcRow(f.Fingerprint, f.Name, f.Host, f.Port, $"New, {f.Host}", false, false)))
            .ToList();
        // Only when it changed, or a tap in progress would lose its button.
        if (rows.SequenceEqual(Pcs))
            return;
        Pcs.Clear();
        rows.ForEach(Pcs.Add);
    }

    private void OnStatusChanged()
    {
        var wasConnected = Pcs.Any(p => p.IsConnected);
        RefreshPcs();
        foreach (var name in new[] { nameof(Status), nameof(IsConnected), nameof(IsPairing), nameof(CanConfirmCode), nameof(PairingText), nameof(StatusText), nameof(IsPcTooOldToFollow) })
            OnPropertyChanged(name);
        // Only for a connection asked for here: one coming back by itself mustn't close the page under the finger.
        if (IsConnected && !wasConnected && _closeOnceConnected)
            IsSettingsOpen = false;
    }

    [RelayCommand]
    private void CloseSettings() => IsSettingsOpen = false;

    [RelayCommand]
    private void Connect(PcRow pc)
    {
        _closeOnceConnected = true;
        if (pc.IsConnected)
            CloseSettings();
        else if (pc.IsKnown)
            _link.Connect(Settings.KnownPcs.First(p => p.Fingerprint == pc.Fingerprint));
        else
            _link.Pair(pc.Host, pc.Port, pc.Fingerprint);
    }

    [RelayCommand]
    private void Forget(PcRow pc) => _link.Forget(Settings.KnownPcs.First(p => p.Fingerprint == pc.Fingerprint));

    [RelayCommand]
    private void ConfirmCode() => _link.ConfirmCode();

    [RelayCommand]
    private void CancelPairing() => _link.Pause();
}
