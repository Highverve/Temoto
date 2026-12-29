using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Temoto.Client.Deck;
using Temoto.Client.Settings;
using Temoto.Client.Theme;
using Temoto.Protocol;

namespace Temoto.Client;

/// <summary>The whole app: the deck, and the settings over it, both turned to face the person.</summary>
public sealed class MainView : UserControl
{
    public static readonly StyledProperty<Thickness> PageInsetsProperty = AvaloniaProperty.Register<MainView, Thickness>(nameof(PageInsets));

    private readonly MainViewModel _model;
    private readonly IPlatform _platform;
    private readonly Backdrop _backdrop;
    private readonly DeckControl _deck;
    private bool _isAway;
    private readonly TurnHost _page;
    private readonly SettingsView _settings = new();
    private int _windowAngle;

    public MainView(MainViewModel model, IPlatform platform, Action<Message> send)
    {
        (_model, _platform) = (model, platform);
        DataContext = model;
        _backdrop = new Backdrop(CurrentPalette());
        _deck = new DeckControl(model.Settings, platform, send, CurrentPalette());
        _page = new TurnHost { Child = _settings, IsVisible = model.IsSettingsOpen, ClipToBounds = true };
        Content = new Panel { Children = { _backdrop, _deck, _page } };

        _deck.SettingsRequested += model.ShowSettings;
        _deck.ProfilesRequested += model.ShowProfiles;
        _deck.ShortcutRequested += model.ShowShortcut;
        model.ArrangeRequested += _deck.Edit;
        model.SettingsRequested += _deck.EndEdit;
        _deck.SetStatus(model.StatusText, model.IsConnected, model.Viewing, model.Status.HasApps, model.Status.HasClips, model.Status.HasSound);
        _deck.CopyRequested += Copy;
        model.CopyRequested += Copy;
        model.PropertyChanged += OnModelChanged;
        model.Settings.PropertyChanged += OnSettingChanged;
        platform.UprightAngleChanged += Orient;
        platform.SafeInsetsChanged += Orient;
        ActualThemeVariantChanged += (_, _) => ApplyPalette();
        ApplyPalette();
        platform.KeepScreenOn(model.Settings.KeepScreenOn);
        RunBackdrop();
        _deck.IsCovered = model.IsSettingsOpen;
    }

    /// <summary>A picture of the PC's screen, from any thread.</summary>
    public void ShowView(Message.View view) => _deck.ShowView(view);

    /// <summary>News of the PC's pointer, from any thread.</summary>
    public void ShowPointer(Message news) => _deck.ShowPointer(news);

    /// <summary>The PC's open apps, or an icon, from any thread.</summary>
    public void ShowApps(Message news) => _deck.ShowApps(news);

    /// <summary>What was copied on the PC, from any thread.</summary>
    public void ShowClips(Message news) => _deck.ShowClips(news);

    /// <summary>The PC's volume, from any thread.</summary>
    public void ShowSound(Message.Sound news) => _deck.ShowSound(news);

    private async void Copy(string text)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(text);
        }
        catch (Exception)
        {
            // Android refused it: nothing's copied, and the app is no worse for it.
        }
    }

    /// <summary>The app left the screen, or came back.</summary>
    public void SetAway(bool isAway)
    {
        _isAway = isAway;
        RunBackdrop();
    }

    private void RunBackdrop() => _backdrop.IsRunning = _model.Settings.AnimateBackdrop && !_isAway && !_model.IsSettingsOpen;

    /// <summary>The camera's cutout as the turned settings page sees it.</summary>
    public Thickness PageInsets
    {
        get => GetValue(PageInsetsProperty);
        private set => SetValue(PageInsetsProperty, value);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (TopLevel.GetTopLevel(this) is { } top)
            top.BackRequested += OnBack;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is { } top)
            top.BackRequested -= OnBack;
        base.OnUnloaded(e);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Orient();
    }

    private void OnBack(object? sender, RoutedEventArgs e)
    {
        if (!_model.IsSettingsOpen && !_deck.IsEditing && !_deck.HasClipsOpen)
            return;
        if (!_model.IsSettingsOpen)
        {
            if (_deck.IsEditing)
                _deck.EndEdit();
            else
                _deck.ToggleClips();
            e.Handled = true;
            return;
        }
        _model.GoBack();
        e.Handled = true;
    }

    private void Orient()
    {
        if (Bounds.Width <= 0)
            return;
        var angle = Turn.Choose(_platform.UprightAngle, _deck.Angle, _model.Settings.Orientation, Bounds.Size);
        var canvas = Turn.Canvas(Bounds.Size, angle);
        _model.IsLandscape = canvas.Width > canvas.Height;
        if (_windowAngle != _platform.WindowAngle)
        {
            _windowAngle = _platform.WindowAngle;
            _deck.Face(angle, animate: false);
            _page.Snap(angle);
        }
        _deck.Angle = angle;
        _backdrop.Angle = angle;
        _page.Angle = angle;
        if (!_model.IsTyping)
            _platform.TurnWindow(null);
        else if (angle != 0)
            _platform.TurnWindow(angle);
        else
            Dispatcher.UIThread.Post(_settings.FocusEntry, DispatcherPriority.Background); // once it's laid out
        PageInsets = Turn.Insets(_platform.SafeInsets, angle);
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsSettingsOpen))
        {
            _deck.CancelTouches();
            _page.IsVisible = _deck.IsCovered = _model.IsSettingsOpen;
            RunBackdrop();
        }
        else if (e.PropertyName == nameof(MainViewModel.StatusText))
        {
            _deck.SetStatus(_model.StatusText, _model.IsConnected, _model.Viewing, _model.Status.HasApps, _model.Status.HasClips, _model.Status.HasSound);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsTyping))
        {
            Orient();
            if (_model.IsTyping)
                DispatcherTimer.RunOnce(_settings.FocusEntry, TimeSpan.FromMilliseconds(900)); // even if the window won't turn
            else
                TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus(); // which puts the keyboard away
        }
    }

    private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ClientSettings.Orientation):
                Orient();
                break;
            case nameof(ClientSettings.KeepScreenOn):
                _platform.KeepScreenOn(_model.Settings.KeepScreenOn);
                break;
            case nameof(ClientSettings.AnimateBackdrop):
                RunBackdrop();
                break;
            case nameof(ClientSettings.ThemeMode) or nameof(ClientSettings.Theme) or nameof(ClientSettings.Accent) or nameof(ClientSettings.Backdrop) or nameof(ClientSettings.Transparency):
                ApplyPalette();
                break;
        }
    }

    private Palette CurrentPalette()
    {
        var settings = _model.Settings;
        var isDark = settings.ThemeMode switch
        {
            ThemeMode.Light => false,
            ThemeMode.Dark => true,
            _ => ActualThemeVariant == ThemeVariant.Dark,
        };
        return Palette.Create(Palette.Preset(settings.Theme), isDark, Color.TryParse(settings.Accent, out var accent) ? accent : null, settings.Backdrop ?? BackdropKind.None, settings.Transparency);
    }

    private void ApplyPalette()
    {
        var palette = CurrentPalette();
        _deck.SetPalette(palette);
        _backdrop.SetPalette(palette);
        if (Application.Current is not { } app)
            return;
        app.RequestedThemeVariant = _model.Settings.ThemeMode switch
        {
            ThemeMode.Light => ThemeVariant.Light,
            ThemeMode.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        void Put(string key, Color color) => app.Resources[key] = new SolidColorBrush(color);
        Put("DeckBackground", palette.Background);
        Put("DeckPad", palette.Pad);
        Put("DeckKey", palette.Key);
        Put("DeckMuted", palette.Muted);
        Put("DeckAccent", palette.Accent);
        Put("DeckOnAccent", palette.OnAccent);
        // Fluent's own controls take their accent, and its shades, from these.
        app.Resources["SystemAccentColor"] = palette.Accent;
        for (var i = 1; i <= 3; i++)
        {
            app.Resources[$"SystemAccentColorDark{i}"] = Palette.Mix(palette.Accent, Colors.Black, i * 0.12);
            app.Resources[$"SystemAccentColorLight{i}"] = Palette.Mix(palette.Accent, Colors.White, i * 0.12);
        }
        Put("AccentButtonForeground", palette.OnAccent);
        Put("AccentButtonForegroundPointerOver", palette.OnAccent);
        Put("AccentButtonForegroundPressed", palette.OnAccent);
    }
}
