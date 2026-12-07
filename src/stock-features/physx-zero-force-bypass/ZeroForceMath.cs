using UnityEngine;

internal static class ZeroForceMath
{
    internal static unsafe bool Zero(Vector3 value)
    {
        float* components = &value.x;
        int* bits = (int*)components;
        return ((bits[0] | bits[1] | bits[2]) & int.MaxValue) == 0;
    }
}
