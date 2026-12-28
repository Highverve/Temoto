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

    /// <summary>When and why the app was last stopped, as far as the device tells, newest first.</summary>
    IReadOnlyList<string> RecentStops() => [];

    void Haptic();
    void KeepScreenOn(bool on);
}
