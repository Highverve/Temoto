using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;
using Avalonia;
using Avalonia.Android;
using Temoto.Client;

namespace Temoto.Droid;

// Held in portrait, but for typing in the settings: the app turns its own content, piece by piece (Temoto.Client/Deck/Turn.cs).
[Activity(
    Label = "Temoto",
    Icon = "@mipmap/icon",
    Theme = "@style/TemotoTheme",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    ScreenOrientation = ScreenOrientation.Portrait,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.UiMode | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard | ConfigChanges.Density)]
public sealed class MainActivity : AvaloniaMainActivity<App>
{
    private static readonly AndroidPlatform Device = new();

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) => base.CustomizeAppBuilder(builder).WithInterFont();

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        if (App.Platform is null)
            Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => CrashLog.Write(e.Exception);
        App.Platform = Device;
        Device.Attach(this);
        base.OnCreate(savedInstanceState);
        ViewCompat.SetOnApplyWindowInsetsListener(Window!.DecorView, new Insets(Device));
        HideBars();
    }

    protected override void OnResume()
    {
        base.OnResume();
        Device.Listen(true);
        App.Resumed();
    }

    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        Device.Update();
    }

    protected override void OnPause()
    {
        Device.Listen(false);
        App.Paused();
        base.OnPause();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus)
            HideBars();
    }

    // The bars' own swipe area would be under the bottom keys.
    private void HideBars()
    {
        WindowCompat.SetDecorFitsSystemWindows(Window!, false);
        var bars = WindowCompat.GetInsetsController(Window!, Window!.DecorView)!;
        bars.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
        bars.Hide(WindowInsetsCompat.Type.SystemBars());
    }

    private sealed class Insets(AndroidPlatform device) : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat OnApplyWindowInsets(View? view, WindowInsetsCompat? insets)
        {
            var cutout = insets!.GetInsets(WindowInsetsCompat.Type.DisplayCutout())!;
            device.SetSafeInsets(cutout.Left, cutout.Top, cutout.Right, cutout.Bottom);
            return ViewCompat.OnApplyWindowInsets(view!, insets)!;
        }
    }
}
