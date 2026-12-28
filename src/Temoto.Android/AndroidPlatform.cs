using Android.App;
using Android.Content.PM;
using Android.Hardware;
using Android.OS;
using Android.Views;
using Avalonia;
using Temoto.Client;

namespace Temoto.Droid;

/// <summary>The phone: which way it's held, its cutout, its buzz.</summary>
internal sealed class AndroidPlatform : IPlatform
{
    /// <summary>How far past halfway it must be tilted to turn, so it doesn't flutter at the diagonal.</summary>
    private const int Hysteresis = 12;

    private Activity? _activity;
    private TiltListener? _tilt;
    private int _tiltQuarter;

    public string DeviceName { get; private set; } = Build.Model ?? "Phone";
    public string DataFolder { get; } = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
    public int UprightAngle { get; private set; }
    public event Action? UprightAngleChanged;
    public Thickness SafeInsets { get; private set; }
    public event Action? SafeInsetsChanged;

    public void Attach(Activity activity)
    {
        _activity = activity;
        _tilt?.Disable();
        _tilt = new TiltListener(activity, Tilted);
        // The name the person gave it, as in Settings > About phone.
        if (Android.Provider.Settings.Global.GetString(activity.ContentResolver, "device_name") is { Length: > 0 } name)
            DeviceName = name;
    }

    public void Listen(bool on)
    {
        if (on)
            _tilt?.Enable();
        else
            _tilt?.Disable();
    }

    public void SetSafeInsets(int left, int top, int right, int bottom)
    {
        var density = _activity?.Resources?.DisplayMetrics?.Density ?? 1;
        var insets = new Thickness(left / density, top / density, right / density, bottom / density);
        if (insets == SafeInsets)
            return;
        SafeInsets = insets;
        SafeInsetsChanged?.Invoke();
    }

    public IReadOnlyList<string> RecentStops()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30) || _activity?.GetSystemService(Android.Content.Context.ActivityService) is not ActivityManager manager)
            return [];
        var stops = new List<string>();
        var traced = 0;
        foreach (var stop in manager.GetHistoricalProcessExitReasons(null, 0, 6))
        {
            var detail = string.IsNullOrEmpty(stop.Description) ? "" : $" ({stop.Description})";
            stops.Add($"{DateTimeOffset.FromUnixTimeMilliseconds(stop.Timestamp).LocalDateTime:g}: {Reason((int)stop.Reason)}{detail}{((int)stop.Reason == 5 && traced++ < 2 ? "\n" + Trace(stop) : "")}");
        }
        return stops;
    }

    /// <summary>Where a crash in native code happened. Android keeps that for a while.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private static string Trace(ApplicationExitInfo stop)
    {
        try
        {
            using var trace = stop.TraceInputStream;
            if (trace is null)
                return "Android kept no details of this one.";
            using var data = new MemoryStream();
            trace.CopyTo(data);
            return Tombstone.Describe(data.ToArray()) ?? "Its details can't be read.";
        }
        catch (Exception e) when (e is System.IO.IOException or Java.IO.IOException)
        {
            return "Its details can't be read.";
        }
    }

    // ApplicationExitInfo.REASON_*
    private static string Reason(int reason) => reason switch
    {
        1 => "Closed by itself",
        2 => "Ended by the system",
        3 => "Low memory",
        4 => "Crash",
        5 => "Crash in native code",
        6 => "Stopped responding",
        8 => "Failed to start",
        9 => "Used too much",
        10 or 11 => "Closed by you or an installer",
        12 => "Something it needs ended",
        15 or 16 => "Updated",
        _ => $"Other, {reason}",
    };

    public void Haptic() => _activity?.Window?.DecorView.PerformHapticFeedback(FeedbackConstants.KeyboardTap);

    public void KeepScreenOn(bool on)
    {
        if (on)
            _activity?.Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        else
            _activity?.Window?.ClearFlags(WindowManagerFlags.KeepScreenOn);
    }

    /// <param name="degrees">Clockwise from its natural way up; -1 lying flat, when it stays as it was.</param>
    private void Tilted(int degrees)
    {
        if (degrees < 0)
            return;
        var away = Math.Abs((degrees - _tiltQuarter + 540) % 360 - 180);
        if (away > 45 + Hysteresis)
        {
            var quarter = (degrees + 45) / 90 % 4 * 90;
            if (quarter != 180) // upside down: leave it, as Android does on phones
                _tiltQuarter = quarter;
        }
        Update();
    }

    public int WindowAngle => _activity?.WindowManager?.DefaultDisplay?.Rotation switch
    {
        SurfaceOrientation.Rotation90 => 90,
        SurfaceOrientation.Rotation180 => 180,
        SurfaceOrientation.Rotation270 => 270,
        _ => 0,
    };

    public void TurnWindow(int? angle)
    {
        if (_activity is null)
            return;
        var wanted = angle is not { } by ? ScreenOrientation.Portrait : ((WindowAngle + by) % 360) switch
        {
            90 => ScreenOrientation.Landscape,
            180 => ScreenOrientation.ReversePortrait,
            270 => ScreenOrientation.ReverseLandscape,
            _ => ScreenOrientation.Portrait,
        };
        if (_activity.RequestedOrientation != wanted)
            _activity.RequestedOrientation = wanted;
    }

    /// <summary>Works out the angle again, as after the window turned.</summary>
    public void Update()
    {
        // Large screens may ignore the portrait lock (Android 16 on), so allow for what the window did itself.
        var upright = (720 - _tiltQuarter - WindowAngle) % 360;
        if (upright == UprightAngle)
            return;
        UprightAngle = upright;
        UprightAngleChanged?.Invoke();
    }

    private sealed class TiltListener(Activity activity, Action<int> tilted) : OrientationEventListener(activity, SensorDelay.Ui)
    {
        public override void OnOrientationChanged(int orientation) => tilted(orientation);
    }
}
