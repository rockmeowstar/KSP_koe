using System;
using System.Runtime.CompilerServices;

namespace Koe.Retooled
{
    internal sealed class ShockTangentCache
    {
        private struct Sample
        {
            internal long Bits;
            internal double Tangent;
        }

        [ThreadStatic] private static ShockTangentCache current;
        private readonly Sample[] slots = new Sample[128];
        private Sample last;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static double Tan(double angle)
        {
            var cache = current ?? (current = new ShockTangentCache());
            return cache.Get(angle);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private double Get(double angle)
        {
            long bits = BitConverter.DoubleToInt64Bits(angle);
            if (bits == last.Bits)
                return last.Tangent;

            // Empty slots have the correct tangent for positive zero. Negative zero has its own key.
            ulong raw = unchecked((ulong)bits);
            uint hash = unchecked((uint)(raw ^ (raw >> 32)) * 2654435761u);
            uint index = hash >> 25;
            Sample sample = slots[index];
            if (sample.Bits != bits)
            {
                sample = new Sample { Bits = bits, Tangent = Math.Tan(angle) };
                slots[index] = sample;
            }
            last = sample;
            return sample.Tangent;
        }
    }
}
