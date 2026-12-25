// SPDX-License-Identifier: MIT
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Koe.Rendering
{
    // Only for an explicitly owned, order-independent depth pass. The caller
    // partitions by pipeline state (shader, alpha test, bias, target and submesh)
    // and supplies already shared meshes. Never merge Unity's arbitrary draws.
    internal sealed class UnityShadowInstances
    {
        private readonly Mesh[] meshes;
        private readonly int[] slot;
        private readonly int[] counts;
        private readonly Matrix4x4[] matrices;
        private int groups;

        internal int GroupCount { get { return groups; } }

        internal UnityShadowInstances(Mesh[] draws)
        {
            if (draws == null || draws.Length < 1 || draws.Length > UnityShadowBank.Capacity)
                throw new ArgumentOutOfRangeException(nameof(draws));
            meshes = new Mesh[draws.Length];
            slot = new int[draws.Length];
            counts = new int[draws.Length];
            matrices = new Matrix4x4[UnityShadowBank.Capacity];
            for (int n = 0; n < draws.Length; ++n)
            {
                var geometry = draws[n];
                if (!geometry || geometry.subMeshCount != 1 || geometry.GetTopology(0) != MeshTopology.Triangles)
                    throw new ArgumentException("Only reviewed single-submesh geometry is accepted");
                int group = 0;
                while (group < groups && meshes[group] != geometry) group++;
                if (group == groups) meshes[groups++] = geometry;
                slot[n] = group;
                counts[group]++;
            }
        }

        // Returning false emits no commands. Never replay a partially written
        // stream on top of itself. Use an isolated buffer if recording can fail.
        internal bool TrySubmit(CommandBuffer commands, Material shader, int pass, Matrix4x4[] objectToWorld)
        {
            if (commands == null || !shader || !shader.enableInstancing || !SystemInfo.supportsInstancing ||
                pass < 0 || pass >= shader.passCount || !shader.shader.isSupported || objectToWorld == null ||
                objectToWorld.Length != slot.Length || groups == slot.Length) return false;
            for (int i = 0; i < groups; ++i) if (!meshes[i]) return false;
            // Unity takes a snapshot of the transform range. The original mesh objects
            // stay owned by the renderer. No merged geometry or packet index upload.
            for (int i = 0; i < groups; ++i)
            {
                int written = 0;
                for (int n = 0; n < slot.Length; ++n)
                    if (slot[n] == i) matrices[written++] = objectToWorld[n];
                commands.DrawMeshInstanced(meshes[i], 0, shader, pass, matrices, counts[i], null);
            }
            return true;
        }
    }
}
