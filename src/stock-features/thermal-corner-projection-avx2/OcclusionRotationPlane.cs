using UnityEngine;

internal struct OcclusionRotationPlane
{
    double xx, xy, xz, zx, zy, zz;

    internal static OcclusionRotationPlane FromQuaternion(Quaternion rotation)
    {
        float x = rotation.x, y = rotation.y, z = rotation.z, w = rotation.w;
        float twiceX = 2f * x, twiceY = 2f * y, twiceZ = 2f * z;
        float x2 = x * twiceX, y2 = y * twiceY, z2 = z * twiceZ;
        float productXY = x * twiceY, productXZ = x * twiceZ, productYZ = y * twiceZ;
        float wx = w * twiceX, wy = w * twiceY, wz = w * twiceZ;
        // Unity Mono rounds the original float temporaries before forming a row.
        return new OcclusionRotationPlane {
            xx = 1.0 - ((double)y2 + z2), xy = (double)productXY - wz, xz = (double)productXZ + wy,
            zx = (double)productXZ - wy, zy = (double)productYZ + wx, zz = 1.0 - ((double)x2 + y2)
        };
    }

    internal static Vector3 Apply(ref OcclusionRotationPlane plane, Vector3 point)
    {
        double x = point.x, y = point.y, z = point.z;
        return new Vector3((float)(plane.xx * x + plane.xy * y + plane.xz * z),
            0f, (float)(plane.zx * x + plane.zy * y + plane.zz * z));
    }
}
