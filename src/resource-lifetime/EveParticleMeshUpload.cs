using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using Soe.Menu;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class EveParticleMeshUpload : MonoBehaviour
    {
        private const int MinimumParticles = 65536;
        private const int ChunkParticles = 4096;
        private const string MeshContract = "07530B0F31AADE4EA923E434C5143D02D531F1A18B152EB810D8DC932D68DBA6";
        private static readonly bool VerifyMesh = Environment.GetEnvironmentVariable("KOE_VERIFY_EVE_PARTICLE_MESH") == "1";
        private static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 2),
        };
        private static MethodInfo original;
        private static bool verifying, verified;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Vertex
        {
            internal Vector3 Position;
            internal Vector3 Normal;
            internal Vector2 Corner;
            internal Vector2 Noise;
        }

        private void Awake()
        {
            if (StartupOptions.Enabled("eve-target-lifetime"))
            {
                var type = AppDomain.CurrentDomain.GetAssemblies().Where(assembly => assembly.GetName().Name == "Atmosphere")
                    .Select(assembly => assembly.GetType("Atmosphere.ParticleField", false))
                    .FirstOrDefault(item => item != null);
                if (type != null) Install(type);
            }
            Destroy(this);
        }

        private static void Install(Type type)
        {
            var create = AccessTools.DeclaredMethod(type, "createMesh", new[] { typeof(int) });
            if (create == null || create.IsStatic || create.ReturnType != typeof(Mesh) ||
                !MethodContract.Matches(create, MeshContract) || UnsafeUtility.SizeOf<Vertex>() != 40)
                return;
            var prior = Harmony.GetPatchInfo(create);
            if (prior != null && (prior.Prefixes.Count > 0 || prior.Transpilers.Count > 0))
                return;
            var harmony = new Harmony("koe.eve.particle-mesh-upload");
            try
            {
                original = create;
                harmony.Patch(create, prefix: new HarmonyMethod(typeof(EveParticleMeshUpload), "BuildMesh"));
                Debug.Log("[KOE EVE Particles] Chunked mesh upload installed.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogWarning("[KOE EVE Particles] Chunked upload unavailable: " + error.Message);
            }
        }

        private static bool BuildMesh(object __instance, int __0, ref Mesh __result)
        {
            if (verifying || __0 < MinimumParticles || __0 > int.MaxValue / 6 ||
                !SystemInfo.supports32bitsIndexBuffer)
                return true;
            if (VerifyMesh && !verified)
            {
                Verify(__instance);
                verified = true;
            }
            __result = Create(__0);
            if (VerifyMesh) Debug.Log("[KOE EVE Particles] Uploaded " + __0 + " particles in chunks.");
            return false;
        }

        private static unsafe Mesh Create(int count)
        {
            int vertices = count * 4;
            int indices = count * 6;
            var mesh = new Mesh();
            try
            {
                mesh.SetVertexBufferParams(vertices, Layout);
                mesh.SetIndexBufferParams(indices, IndexFormat.UInt32);
                using (var vertexChunk = new NativeArray<Vertex>(ChunkParticles * 4, Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory))
                using (var indexChunk = new NativeArray<int>(ChunkParticles * 6, Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory))
                {
                    var vertexData = (Vertex*)NativeArrayUnsafeUtility.GetUnsafePtr(vertexChunk);
                    var indexData = (int*)NativeArrayUnsafeUtility.GetUnsafePtr(indexChunk);
                    const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
                    for (int start = 0; start < count; start += ChunkParticles)
                    {
                        int items = Math.Min(ChunkParticles, count - start);
                        for (int i = 0; i < items; i++)
                        {
                            var position = 0.5f * new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f));
                            var normal = new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f));
                            var noise = new Vector2(Random.Range(0f, 1f), Random.Range(0f, 1f));
                            FillQuad(vertexData + i * 4, indexData + i * 6, (start + i) * 4, position, normal, noise);
                        }
                        mesh.SetVertexBufferData(vertexChunk, 0, start * 4, items * 4, 0, flags);
                        mesh.SetIndexBufferData(indexChunk, 0, start * 6, items * 6, flags);
                    }
                }
                mesh.subMeshCount = 1;
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices, MeshTopology.Triangles));
                mesh.RecalculateBounds();
                return mesh;
            }
            catch
            {
                Destroy(mesh);
                throw;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe void FillQuad(Vertex* vertices, int* indices, int start, Vector3 position, Vector3 normal, Vector2 noise)
        {
            var vertex = new Vertex { Position = position, Normal = normal, Noise = noise };
            vertex.Corner = new Vector2(-1f, -1f);
            vertices[0] = vertex;
            vertex.Corner = new Vector2(1f, -1f);
            vertices[1] = vertex;
            vertex.Corner = new Vector2(1f, 1f);
            vertices[2] = vertex;
            vertex.Corner = new Vector2(-1f, 1f);
            vertices[3] = vertex;
            indices[0] = start;
            indices[1] = start + 1;
            indices[2] = start + 2;
            indices[3] = start + 3;
            indices[4] = start;
            indices[5] = start + 2;
        }

        private static void Verify(object owner)
        {
            verifying = true;
            var originalRandom = Random.state;
            Mesh expected = null, actual = null;
            try
            {
                const int sample = 16385;
                Random.InitState(13643);
                expected = (Mesh)original.Invoke(owner, new object[] { sample });
                var randomAfterOriginal = Random.state;
                Random.InitState(13643);
                actual = Create(sample);
                if (!Random.state.Equals(randomAfterOriginal) ||
                    expected.indexFormat != actual.indexFormat || expected.subMeshCount != actual.subMeshCount ||
                    !expected.bounds.Equals(actual.bounds) ||
                    !EqualBytes(expected.vertices, actual.vertices, 12) || !EqualBytes(expected.normals, actual.normals, 12) ||
                    !EqualBytes(expected.uv, actual.uv, 8) || !EqualBytes(expected.uv2, actual.uv2, 8) ||
                    !EqualBytes(expected.triangles, actual.triangles, 4))
                    throw new InvalidOperationException("EVE particle mesh differs from the reference.");
                var referenceSubmesh = expected.GetSubMesh(0);
                var actualSubmesh = actual.GetSubMesh(0);
                if (referenceSubmesh.firstVertex != actualSubmesh.firstVertex ||
                    referenceSubmesh.vertexCount != actualSubmesh.vertexCount ||
                    referenceSubmesh.topology != actualSubmesh.topology ||
                    !referenceSubmesh.bounds.Equals(actualSubmesh.bounds))
                    throw new InvalidOperationException("EVE particle submesh differs from the reference.");
                Debug.Log("[KOE EVE Particles] Verified vertex bytes, index bytes, bounds and random state.");
            }
            finally
            {
                if (actual != null) Destroy(actual);
                if (expected != null) Destroy(expected);
                Random.state = originalRandom;
                verifying = false;
            }
        }

        private static unsafe bool EqualBytes(Array expected, Array actual, int stride)
        {
            if (expected.Length != actual.Length) return false;
            var first = GCHandle.Alloc(expected, GCHandleType.Pinned);
            try
            {
                var second = GCHandle.Alloc(actual, GCHandleType.Pinned);
                try
                {
                    return UnsafeUtility.MemCmp(first.AddrOfPinnedObject().ToPointer(),
                        second.AddrOfPinnedObject().ToPointer(), expected.LongLength * stride) == 0;
                }
                finally { second.Free(); }
            }
            finally { first.Free(); }
        }
    }
}
