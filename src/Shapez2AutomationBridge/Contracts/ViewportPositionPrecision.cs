using System;

namespace Shapez2AutomationBridge;

// Camera dirty-apply/cache paths round-trip world positions through native float transforms.
// Preserve the old 0.01-world-unit floor; account for four single-precision round-off units.
internal static class ViewportPositionPrecision
{
    private const double MinimumWorldTolerance = 0.01;
    private const int NativeFloatRoundTripUnits = 4;
    private const double MaximumWorldTolerance = 0.5; // Half a native tile; reject coordinates too coarse to locate a tile.

    internal static double Tolerance(double requested)
    {
        float native = (float)Math.Abs(requested);
        if (float.IsNaN(native) || float.IsInfinity(native)) return double.PositiveInfinity;
        int exponent = (BitConverter.SingleToInt32Bits(native) >> 23) & 255;
        double spacing = exponent == 0 ? Math.Pow(2, -149) : Math.Pow(2, exponent - 127 - 23);
        return Math.Max(MinimumWorldTolerance, NativeFloatRoundTripUnits * spacing);
    }
    internal static bool Supported(double requested) => Tolerance(requested) <= MaximumWorldTolerance;
    internal static bool Matches(double observed, double requested) => Supported(requested) && Math.Abs(observed - requested) <= Tolerance(requested);
}
