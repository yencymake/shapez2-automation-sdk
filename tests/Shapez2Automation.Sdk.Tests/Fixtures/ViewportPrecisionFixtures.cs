namespace Shapez2Automation.Sdk.Tests;

internal static class ViewportPrecisionFixtures
{
    internal static void Verify()
    {
        const double farY = -440009.5;
        const double observedRoundTripY = -440009.59375;
        Require(ViewportPositionPrecision.Matches(observedRoundTripY, farY), "observed native float round-trip error should fit the derived tolerance");
        Require(ViewportPositionPrecision.Tolerance(farY) == 0.125, "far-coordinate tolerance must account for four native float ULPs");
        Require(!ViewportPositionPrecision.Matches(farY - 1, farY), "one native tile of viewport displacement must still fail");

        const double near = 0.125;
        Require(ViewportPositionPrecision.Tolerance(near) == 0.01, "near-origin tolerance floor changed");
        Require(ViewportPositionPrecision.Matches(near + 0.005, near), "near-origin floor should preserve prior sub-centimeter tolerance");
        Require(!ViewportPositionPrecision.Matches(near + 0.02, near), "near-origin floor accepted an excessive displacement");

        foreach (double invalid in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            Require(!ViewportPositionPrecision.Supported(invalid), $"non-finite requested coordinate was supported: {invalid}");
            Require(!ViewportPositionPrecision.Matches(0, invalid), $"non-finite requested coordinate matched: {invalid}");
        }
        Require(!ViewportPositionPrecision.Matches(double.NaN, near), "non-finite observed coordinate matched");
        Require(!ViewportPositionPrecision.Supported(2_097_152), "coordinate precision coarser than half a native tile was accepted");
        Require(!ViewportPositionPrecision.Matches(2_097_152, 2_097_152), "unsupported coarse coordinate matched itself");
        Console.WriteLine("PASS viewport precision: far float replay, one-tile rejection, near floor, and fail-closed invalid/coarse coordinates");
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
