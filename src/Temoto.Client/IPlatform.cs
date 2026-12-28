using Avalonia;

namespace Temoto.Client;

/// <summary>What the device underneath provides.</summary>
public interface IPlatform
{
    string DeviceName { get; }
    string DataFolder { get; }

    /// <summary>How far clockwise content must be turned in the window to be upright for the person: 0, 90, 180 or 270.</summary>
    int UprightAngle { get; }
    event Action? UprightAngleChanged;

    /// <summary>The window's edges to stay clear of (a camera cutout), in DIP.</summary>
    Thickness SafeInsets { get; }
    event Action? SafeInsetsChanged;

    /// <summary>How the window itself is turned.</summary>
    int WindowAngle => 0;

    /// <summary>Turns the window itself so that what's now shown at this angle in it is upright at 0, as Android's keyboard always is; null puts it back.</summary>
    void TurnWindow(int? angle) { }

    /// <summary>When and why the app was last stopped, as far as the device tells, newest first.</summary>
    IReadOnlyList<string> RecentStops() => [];

    void Haptic();
    void KeepScreenOn(bool on);
}
