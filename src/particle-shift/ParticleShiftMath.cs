using System;
using System.Runtime.CompilerServices;

internal static class ParticleShiftMath
{
#if VERIFY_PARTICLE_SHIFT
    const int CheckLimit = 4096;
    static readonly bool Verify = Environment.GetEnvironmentVariable("SOE_VERIFY_PARTICLE_SHIFT") == "1";
    static int checkedScaled, checkedUnscaled;
    static bool faulted;
#endif

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static UnityEngine.Vector3 Resolve(Vector3d position, Vector3d velocity, bool withBody, Vector3d offset)
    {
        if (!withBody)
        {
            var shifted = new UnityEngine.Vector3((float)(position.x + offset.x),
                (float)(position.y + offset.y), (float)(position.z + offset.z));
#if VERIFY_PARTICLE_SHIFT
        return Verify && (faulted || checkedUnscaled < CheckLimit)
                ? Compare(shifted, position + offset, ref checkedUnscaled, "unscaled")
                : shifted;
#else
            return shifted;
#endif
        }
        double r = UnityEngine.Random.value, t = UnityEngine.Time.deltaTime;
        var result = new UnityEngine.Vector3((float)(position.x - (velocity.x * r) * t + offset.x),
            (float)(position.y - (velocity.y * r) * t + offset.y),
            (float)(position.z - (velocity.z * r) * t + offset.z));
#if VERIFY_PARTICLE_SHIFT
        return Verify && (faulted || checkedScaled < CheckLimit)
            ? Compare(result, (position - velocity * r * t) + offset, ref checkedScaled, "scaled")
            : result;
#else
        return result;
#endif
    }

#if VERIFY_PARTICLE_SHIFT
    static unsafe int Bits(float value) { return *(int*)&value; }

    static UnityEngine.Vector3 Compare(UnityEngine.Vector3 result, UnityEngine.Vector3 stock,
        ref int count, string branch)
    {
        if (faulted) return stock;
        if (Bits(result.x) != Bits(stock.x) || Bits(result.y) != Bits(stock.y) || Bits(result.z) != Bits(stock.z))
        {
            faulted = true;
            UnityEngine.Debug.LogError("[SOE ParticleShift] Coordinate mismatch in " + branch + "; stock restored");
            return stock;
        }
        if (++count == CheckLimit)
            UnityEngine.Debug.Log("[SOE ParticleShift] Confirmed exact XYZ for " + count + " " + branch + " particles");
        return result;
    }
#endif
}
