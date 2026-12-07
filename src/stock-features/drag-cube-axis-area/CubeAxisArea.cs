using UnityEngine;

internal static class CubeAxisArea
{
    internal static bool Valid(Vector3 direction, float[] area)
    {
        return area != null && area.Length >= 6 &&
            direction.x >= -float.MaxValue && direction.x <= float.MaxValue &&
            direction.y >= -float.MaxValue && direction.y <= float.MaxValue &&
            direction.z >= -float.MaxValue && direction.z <= float.MaxValue;
    }

    internal static float Evaluate(Vector3 direction, float[] area)
    {
        float sum = 0f;
        float x = direction.x, y = direction.y, z = direction.z;
        if (x > 0f) sum += area[0] * x;
        else if (x < 0f) sum += area[1] * -x;
        if (y > 0f) sum += area[2] * y;
        else if (y < 0f) sum += area[3] * -y;
        if (z > 0f) sum += area[4] * z;
        else if (z < 0f) sum += area[5] * -z;
        return sum;
    }
}
