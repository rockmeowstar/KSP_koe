using System;
using System.Runtime.CompilerServices;
using UnityEngine;

internal static class FarForceAtoms
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Accumulate(ref Vector3 force, ref Vector3 torque, Vector3 incoming, Vector3 moment,
                                    Vector3 location, Vector3 center)
    {
        Vector3 distance = new Vector3(location.x - center.x, location.y - center.y, location.z - center.z);
        force.x += incoming.x;
        force.y += incoming.y;
        force.z += incoming.z;
        Vector3 cross = Vector3.Cross(distance, incoming);
        torque.x += cross.x;
        torque.y += cross.y;
        torque.z += cross.z;
        torque.x += moment.x;
        torque.y += moment.y;
        torque.z += moment.z;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ScalePressure(ref Vector3 force, ref Vector3 torque, Vector3 direction, float drag, float lift)
    {
        float along = Vector3.Dot(direction, force);
        Vector3 projected = new Vector3(direction.x * along, direction.y * along, direction.z * along);
        Vector3 normal = new Vector3(force.x - projected.x, force.y - projected.y, force.z - projected.z);
        projected.x *= drag;
        projected.y *= drag;
        projected.z *= drag;
        normal.x *= lift;
        normal.y *= lift;
        normal.z *= lift;
        force.x = projected.x + normal.x;
        force.y = projected.y + normal.y;
        force.z = projected.z + normal.z;
        torque.x *= drag;
        torque.y *= drag;
        torque.z *= drag;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector3 Normalize(Vector3 v)
    {
        float magnitude = (float)Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
        if (!(magnitude > 1e-5f))
            return Vector3.zero;
        return new Vector3(v.x / magnitude, v.y / magnitude, v.z / magnitude);
    }
}

