using System.Runtime.CompilerServices;

internal static class FuelPullMath
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static double Pull(double demand, double contents, int mode, out double remaining)
    {
        remaining = contents;
        if (mode == 0 || mode == 2) return 0.0;
        double requested = 0.0 - demand;
        if (requested >= contents)
        {
            remaining = 0.0;
            return contents;
        }
        remaining = contents - requested;
        return requested;
    }
}
