using UnityEngine;

internal static unsafe class SharedParticleShiftKernel
{
    internal static void Shift(ParticleSystem.Particle* first, int count, Vector3d velocity, Vector3d offset)
    {
        double vx = velocity.x, vy = velocity.y, vz = velocity.z;
        double x = offset.x, y = offset.y, z = offset.z;
        var item = first + count;
        while (item != first)
        {
            double random = Random.value;
            double delta = Time.deltaTime;
            float* xyz = (float*)--item;
            xyz[0] = (float)(((double)xyz[0] - (vx * random) * delta) + x);
            xyz[1] = (float)(((double)xyz[1] - (vy * random) * delta) + y);
            xyz[2] = (float)(((double)xyz[2] - (vz * random) * delta) + z);
        }
    }
}
