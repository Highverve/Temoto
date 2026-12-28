using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using Temoto.Client.Theme;

namespace Temoto.Client.Settings;

public enum OrientationMode { Auto, Portrait, Landscape }
public enum ThemeMode { System, Light, Dark }

/// <summary>A PC this device has paired with, and where it last was.</summary>
public sealed record KnownPc(string Fingerprint, string Name, string Host, int Port);

public sealed partial class ClientSettings : ObservableObject
{
    [ObservableProperty] public partial OrientationMode Orientation { get; set; }
    /// <summary>Where the groups are, each way up (<see cref="Deck.Arrangement"/>); null for the usual.</summary>
    [ObservableProperty] public partial string? PortraitArrangement { get; set; }
    [ObservableProperty] public partial string? LandscapeArrangement { get; set; }
    /// <summary>The keyboard's share of the space, in percent.</summary>
    [ObservableProperty] public partial double PortraitKeyboardShare { get; set; } = 50;
    [ObservableProperty] public partial double LandscapeKeyboardShare { get; set; } = 50;
    [ObservableProperty] public partial bool DragHandles { get; set; } = true;
    [ObservableProperty] public partial bool ShowTyped { get; set; } = true;

    /// <summary>From 0.1, one of each for both ways up; read once, then gone from the file.</summary>
    public bool? IsSwapped { get; set; }
    public double? KeyboardShare { get; set; }

    /// <summary>Brings settings from an earlier version up to date.</summary>
    internal void Upgrade()
    {
        // In 0.2 three themes each had a background of their own.
        Backdrop ??= Theme switch
        {
            "Bokeh" => BackdropKind.Bokeh,
            "Aurora" => BackdropKind.Aurora,
            "Temoto" => BackdropKind.Temoto,
            _ => BackdropKind.None,
        };
        Theme = Theme switch { "Bokeh" => "Orchid", "Aurora" => "Polar", _ => Theme };
        if (IsSwapped == true)
        {
            PortraitArrangement = Deck.Arrangement.Swap(null, isPortrait: true);
            LandscapeArrangement = Deck.Arrangement.Swap(null, isPortrait: false);
        }
        if (KeyboardShare is { } share)
            PortraitKeyboardShare = LandscapeKeyboardShare = share;
        (IsSwapped, KeyboardShare) = (null, null);
    }
    [ObservableProperty] public partial bool KeepScreenOn { get; set; } = true;

    [ObservableProperty] public partial bool NumberRow { get; set; }
    [ObservableProperty] public partial bool KeyPreview { get; set; } = true;
    [ObservableProperty] public partial bool Haptics { get; set; } = true;
    /// <summary>Holding Backspace opens a slider over words, instead of repeating it.</summary>
    [ObservableProperty] public partial bool BackspaceSlider { get; set; } = true;

    [ObservableProperty] public partial double PointerSpeed { get; set; } = 1;
    [ObservableProperty] public partial double Acceleration { get; set; } = 0.5;
    [ObservableProperty] public partial double ScrollSpeed { get; set; } = 1;
    [ObservableProperty] public partial bool SmoothScroll { get; set; } = true;
    [ObservableProperty] public partial bool InvertTwoFingerScroll { get; set; }
    [ObservableProperty] public partial bool TapToClick { get; set; } = true;
    [ObservableProperty] public partial bool TapAndDrag { get; set; } = true;

    /// <summary>The PC's screen around the mouse, shown on the pad.</summary>
    [ObservableProperty] public partial bool ShowView { get; set; }
    /// <summary>How big one of the PC's pixels is on the pad, in DIP.</summary>
    [ObservableProperty] public partial double ViewZoom { get; set; } = 1;
    /// <summary>The view glides after the mouse instead of keeping it in the middle; <see cref="ViewSmoothness"/>, 0 to 1, is how far it may fall behind.</summary>
    [ObservableProperty] public partial bool SmoothView { get; set; } = true;
    [ObservableProperty] public partial double ViewSmoothness { get; set; } = 0.5;

    [ObservableProperty] public partial ThemeMode ThemeMode { get; set; }
    [ObservableProperty] public partial string Theme { get; set; } = "Graphite";
    /// <summary>What moves behind the deck, in the theme's colors; null only in a file from before it was its own setting.</summary>
    [ObservableProperty] public partial BackdropKind? Backdrop { get; set; }
    [ObservableProperty] public partial bool AnimateBackdrop { get; set; } = true;
    /// <summary>How far the deck lets the background through, 0 to 1.</summary>
    [ObservableProperty] public partial double Transparency { get; set; } = 0.55;
    /// <summary>#RRGGBB, or null for the theme's own.</summary>
    [ObservableProperty] public partial string? Accent { get; set; }

    [ObservableProperty] public partial IReadOnlyList<KnownPc> KnownPcs { get; set; } = [];
    /// <summary>The fingerprint of the PC to connect to by itself.</summary>
    [ObservableProperty] public partial string? LastPc { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ClientSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>Loads the settings, and saves them shortly after any change.</summary>
public sealed class SettingsStore : IDisposable
{
    private readonly string _path;
    private readonly Timer _save;

    public SettingsStore(string folder)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "settings.json");
        Current = Load();
        _save = new Timer(_ =>
        {
            try
            {
                Save();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The next change tries again; thrown from a timer, it would end the app.
            }
        });
        Current.PropertyChanged += (_, _) => _save.Change(300, Timeout.Infinite);
    }

    public ClientSettings Current { get; }

    public void Save()
    {
        lock (_save)
        {
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, SettingsJson.Default.ClientSettings));
            File.Move(temp, _path, overwrite: true);
        }
    }

    public void Dispose()
    {
        _save.Dispose();
        Save();
    }

    private ClientSettings Load()
    {
        try
        {
            if (File.Exists(_path) && JsonSerializer.Deserialize(File.ReadAllText(_path), SettingsJson.Default.ClientSettings) is { } saved)
            {
                saved.Upgrade();
                return saved;
            }
        }
        catch (JsonException)
        {
            // Unreadable: the defaults, and pair again.
        }
        return new();
    }
}
