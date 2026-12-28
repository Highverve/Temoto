namespace Temoto.Client.Deck;

/// <summary>The curves things move by.</summary>
internal static class Ease
{
    /// <summary>From 0 past the full size, then back to 1.</summary>
    public static double OutBack(double t) => t >= 1 ? 1 : 1 + 2.9 * Math.Pow(t - 1, 3) + 1.9 * Math.Pow(t - 1, 2);
    public static double InBack(double t) => 2.9 * t * t * t - 1.9 * t * t;

    /// <summary>The share of the way left to go in this time, always slowing: two thirds of it in <paramref name="tau"/>.</summary>
    public static double Toward(double ms, double tau) => 1 - Math.Exp(-ms / tau);
}
