using System;

internal static class ScatterResidencyPolicy
{
    internal static bool Finite(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    // Gap is measured beyond the maximum scatter distance from the outermost
    // possible placement radius. Unknown inputs select the eager path.
    internal static bool CanBeginDormant(double gap)
    {
        return Finite(gap) && gap > 5000;
    }

    internal static bool Prefetch(double gap, double closingMetersPerSecond)
    {
        return !Finite(gap) || gap <= 2000 + Math.Min(12000, 4 * closingMetersPerSecond);
    }

    internal static bool ReleaseAfter(double secondsFar)
    {
        return secondsFar >= 3;
    }
}
