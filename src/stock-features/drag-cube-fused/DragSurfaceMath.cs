using System.Runtime.CompilerServices;
using UnityEngine;

internal static class DragSurfaceMath
{
    internal enum Curve { Tail, Surface, Tip, Multiplier }

    internal interface ISource
    {
        float Evaluate(Curve curve);
    }

    internal struct Cache
    {
        int valid;
        float tail, surface, tip, multiplier;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal float Evaluate<T>(T source, float dot) where T : struct, ISource
        {
            if (dot <= 0.5f)
            {
                if ((valid & 1) == 0) ReadTail(source);
                return Interpolate(tail, surface, dot * 2f, multiplier);
            }

            if ((valid & 2) == 0) ReadTip(source);
            return Interpolate(surface, tip, (dot - 0.5f) * 2f, multiplier);
        }

        void ReadTail<T>(T source) where T : struct, ISource
        {
            tail = source.Evaluate(Curve.Tail);
            if (valid == 0)
            {
                surface = source.Evaluate(Curve.Surface);
                multiplier = source.Evaluate(Curve.Multiplier);
            }
            valid |= 1;
        }

        void ReadTip<T>(T source) where T : struct, ISource
        {
            if (valid == 0) surface = source.Evaluate(Curve.Surface);
            tip = source.Evaluate(Curve.Tip);
            if (valid == 0) multiplier = source.Evaluate(Curve.Multiplier);
            valid |= 2;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float Interpolate(float a, float b, float t, float multiplier)
    {
        return Mathf.Lerp(a, b, t) * multiplier;
    }
}
