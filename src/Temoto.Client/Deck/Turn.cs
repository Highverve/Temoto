using Avalonia;
using Temoto.Client.Settings;

namespace Temoto.Client.Deck;

/// <summary>
/// The window never turns (Android would only cross-fade a picture of it); its content does. Upright content
/// lives on a canvas that's the window's size, or that size on its side, turned about the middle.
/// </summary>
public static class Turn
{
    public static bool IsSideways(int angle) => angle % 180 != 0;

    public static Size Canvas(Size window, int angle) => IsSideways(angle) ? new Size(window.Height, window.Width) : window;

    /// <summary>Canvas to window.</summary>
    public static Matrix ToWindow(Size window, int angle)
    {
        var canvas = Canvas(window, angle);
        return Matrix.CreateTranslation(-canvas.Width / 2, -canvas.Height / 2)
            * Matrix.CreateRotation(Matrix.ToRadians(angle))
            * Matrix.CreateTranslation(window.Width / 2, window.Height / 2);
    }

    /// <summary>The window's insets as the canvas sees them.</summary>
    public static Thickness Insets(Thickness window, int angle)
    {
        double[] sides = [window.Top, window.Right, window.Bottom, window.Left];
        double Side(int i) => sides[(i + angle / 90) % 4];
        return new Thickness(Side(3), Side(0), Side(1), Side(2));
    }

    /// <summary>The angle to show: upright where the setting allows, or else the way it already was, or the first that fits.</summary>
    public static int Choose(int upright, int current, OrientationMode mode, Size window)
    {
        bool Fits(int angle)
        {
            var canvas = Canvas(window, angle);
            return mode switch
            {
                OrientationMode.Portrait => canvas.Height >= canvas.Width,
                OrientationMode.Landscape => canvas.Width >= canvas.Height,
                _ => true,
            };
        }
        return Fits(upright) ? upright : Fits(current) ? current : Fits(90) ? 90 : 0;
    }

    /// <summary>From one angle to another the short way around.</summary>
    public static double Shortest(double from, double to) => (to - from) % 360 is var by && by > 180 ? by - 360 : by < -180 ? by + 360 : by;
}
