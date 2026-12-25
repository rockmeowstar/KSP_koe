// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Koe.Rendering
{
    // Caller owns the command buffer and the shader pass, including the projection
    // and bias rules. Never infer eligibility from material names or mesh sizes.
    internal sealed class UnityShadowBank : IDisposable
    {
        internal const int Capacity = 24;
        private const int Stride = 28;
        private const string Native = "KoeShadowQueue";
        private static readonly int Matrices = Shader.PropertyToID("ClipFromObject");
        private static readonly VertexAttributeDescriptor[] Layout = {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.UInt32, 1)
        };

        [StructLayout(LayoutKind.Sequential)]
        private struct Snapshot
        {
            public IntPtr Vertices, VertexBytes, Stride, Position, Normal, Indices, IndexCount, IndexStride;
            public long Bias;
            public IntPtr Constants, ConstantBytes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Packet
        {
            public IntPtr Vertices, VertexBytes, Indices, IndexCount, Constants, ConstantBytes, Objects;
        }

        [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr ShadowQueueCreate(IntPtr constantSize, IntPtr maxObjects, IntPtr vertexBytes, IntPtr indexBytes);
        [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ShadowQueuePush(IntPtr queue, ulong state, ref Snapshot draw);
        [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ShadowQueueView(IntPtr queue, out Packet packet);
        [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
        private static extern void ShadowQueueClear(IntPtr queue);
        [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
        private static extern void ShadowQueueFree(IntPtr queue);

        private IntPtr queue;
        private readonly int maxVertices, maxIndices;
        private readonly Matrix4x4[] transforms = new Matrix4x4[Capacity];
        private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        private int objects;
        private Mesh sealedMesh;

        internal UnityShadowBank(int vertexLimit, int indexLimit)
        {
            if (IntPtr.Size != 8 || !BitConverter.IsLittleEndian || vertexLimit < 3 || indexLimit < 3 ||
                !SystemInfo.SupportsVertexAttributeFormat(VertexAttributeFormat.UInt32, 1) ||
                !SystemInfo.supports32bitsIndexBuffer)
                throw new NotSupportedException("Unsupported shadow packet layout");
            maxVertices = vertexLimit;
            maxIndices = indexLimit;
            queue = ShadowQueueCreate((IntPtr)64, (IntPtr)Capacity, (IntPtr)checked(vertexLimit * Stride),
                (IntPtr)checked(indexLimit * 4));
            if (queue == IntPtr.Zero) throw new InvalidOperationException("Cannot create shadow packet");
        }

        // Returns false to flush and retry on a new state or when the bank is full.
        // The native queue copies all data before returning.
        internal unsafe bool Push(ulong state, Vector3[] positionNormal, ushort[] indices, Matrix4x4 clip)
        {
            if (queue == IntPtr.Zero) throw new ObjectDisposedException(nameof(UnityShadowBank));
            if (!ReferenceEquals(sealedMesh, null)) throw new InvalidOperationException("A sealed packet is immutable");
            if (positionNormal == null || positionNormal.Length % 2 != 0 || indices == null ||
                positionNormal.Length / 2 > maxVertices || indices.Length > maxIndices)
                throw new ArgumentException("Unexpected source geometry");
            fixed (Vector3* vertices = positionNormal)
            fixed (ushort* faces = indices)
            {
                var snapshot = new Snapshot {
                    Vertices = (IntPtr)vertices, VertexBytes = (IntPtr)checked(positionNormal.Length * 12),
                    Stride = (IntPtr)24, Normal = (IntPtr)12, Indices = (IntPtr)faces,
                    IndexCount = (IntPtr)indices.Length, IndexStride = (IntPtr)2,
                    Constants = (IntPtr)(&clip), ConstantBytes = (IntPtr)64
                };
                int status = ShadowQueuePush(queue, state, ref snapshot);
                if (status < 0) throw new ArgumentException("Rejected shadow geometry");
                if (status == 0) return false;
                objects++;
                return true;
            }
        }

        // The resulting mesh must remain live and immutable until execution.
        // Never clear it or overwrite it for a second packet queued in the same frame.
        internal unsafe Mesh Seal(out int vertexBytes, out int indexBytes)
        {
            if (queue == IntPtr.Zero) throw new ObjectDisposedException(nameof(UnityShadowBank));
            if (!ReferenceEquals(sealedMesh, null)) throw new InvalidOperationException("Packet already uploaded");
            Packet packet;
            if (objects == 0 || ShadowQueueView(queue, out packet) != 0 || packet.Objects.ToInt64() != objects ||
                packet.ConstantBytes.ToInt64() != objects * 64 || packet.Vertices == IntPtr.Zero ||
                packet.Indices == IntPtr.Zero || packet.Constants == IntPtr.Zero)
                throw new InvalidOperationException("Invalid shadow bank");
            vertexBytes = checked((int)packet.VertexBytes.ToInt64());
            int count = checked((int)packet.IndexCount.ToInt64());
            indexBytes = checked(count * 4);
            if (vertexBytes < Stride || vertexBytes % Stride != 0 || vertexBytes / Stride > maxVertices ||
                count < 3 || count > maxIndices || count % 3 != 0)
                throw new InvalidOperationException("Invalid shadow packet length");
            var data = new byte[vertexBytes];
            var triangles = new int[count];
            Marshal.Copy(packet.Vertices, data, 0, vertexBytes);
            Marshal.Copy(packet.Indices, triangles, 0, count);
            var matrices = (Matrix4x4*)packet.Constants;
            for (int i = 0; i < objects; i++) transforms[i] = matrices[i];

            var mesh = new Mesh { name = "KOE shadow packet" };
            try
            {
                mesh.SetVertexBufferParams(vertexBytes / Stride, Layout);
                mesh.SetVertexBufferData(data, 0, 0, vertexBytes);
                mesh.SetIndexBufferParams(count, IndexFormat.UInt32);
                mesh.SetIndexBufferData(triangles, 0, 0, count);
                mesh.subMeshCount = 1;
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, count, MeshTopology.Triangles));
                mesh.UploadMeshData(true);
                sealedMesh = mesh;
                return mesh;
            }
            catch { UnityEngine.Object.Destroy(mesh); throw; }
        }

        internal void Submit(CommandBuffer commands, Material material, int pass, Matrix4x4[] current = null)
        {
            if (queue == IntPtr.Zero || objects == 0 || !sealedMesh || !material || pass < 0 || pass >= material.passCount)
                throw new InvalidOperationException("Unusable shadow pass");
            if (current != null)
            {
                if (current.Length != objects) throw new ArgumentException("One matrix per original draw", nameof(current));
                Array.Copy(current, transforms, objects);
            }
            properties.SetMatrixArray(Matrices, transforms);
            commands.DrawMesh(sealedMesh, Matrix4x4.identity, material, 0, pass, properties);
        }

        internal void Clear()
        {
            if (queue == IntPtr.Zero) throw new ObjectDisposedException(nameof(UnityShadowBank));
            ShadowQueueClear(queue);
            sealedMesh = null;
            objects = 0;
        }

        public void Dispose()
        {
            if (queue == IntPtr.Zero) return;
            ShadowQueueFree(queue);
            queue = IntPtr.Zero;
            sealedMesh = null;
        }
    }
}
