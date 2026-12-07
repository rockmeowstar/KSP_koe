using System;
using System.IO;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace Soe.Menu
{
    internal sealed class CloudCompressedBacking : IDisposable
    {
        private readonly FileStream file;
        private readonly int bytes;

        private CloudCompressedBacking(FileStream file, int bytes)
        {
            this.file = file;
            this.bytes = bytes;
        }

        internal int Bytes { get { return bytes; } }

        internal static CloudCompressedBacking TryOpen(string path, Texture2D texture)
        {
            uint expectedFormat;
            switch (texture.format)
            {
                case TextureFormat.DXT5: expectedFormat = 0x35545844u; break;
                case TextureFormat.BC4: expectedFormat = 0x55344342u; break;
                case TextureFormat.BC5: expectedFormat = 0x55354342u; break;
                default: return null;
            }
            if (texture.streamingMipmaps)
                return null;
            var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            bool keep = false;
            try
            {
                int size = checked((int)source.Length - 128);
                using (var reader = new BinaryReader(source, System.Text.Encoding.UTF8, true))
                {
                    byte[] header = reader.ReadBytes(128);
                    if (header.Length != 128 || BitConverter.ToUInt32(header, 0) != 0x20534444 ||
                        BitConverter.ToUInt32(header, 4) != 124 || BitConverter.ToInt32(header, 12) != texture.height ||
                        BitConverter.ToInt32(header, 16) != texture.width ||
                        Math.Max(1, BitConverter.ToInt32(header, 28)) != texture.mipmapCount ||
                        BitConverter.ToUInt32(header, 84) != expectedFormat)
                        return null;
                }
                var backing = new CloudCompressedBacking(source, size);
                if (!backing.PayloadMatches(texture)) return null;
                keep = true;
                return backing;
            }
            finally { if (!keep) source.Dispose(); }
        }

        private unsafe bool PayloadMatches(Texture2D texture)
        {
            var pixels = texture.GetRawTextureData<byte>();
            if (!pixels.IsCreated || pixels.Length != bytes) return false;
            using (var view = new CloudDdsMappedStream(file))
            {
                int count;
                view.Position = 128;
                var pointer = view.Take(bytes, out count);
                return count == bytes && Compare((IntPtr)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(pixels),
                    pointer, new UIntPtr((uint)count)) == 0;
            }
        }

        internal Texture2D Restore(Texture2D texture)
        {
            TextureCreationFlags flags = texture.mipmapCount > 1 ? TextureCreationFlags.MipChain : TextureCreationFlags.None;
            var restored = new Texture2D(texture.width, texture.height, texture.graphicsFormat, texture.mipmapCount, flags);
            try
            {
                restored.name = texture.name;
                restored.hideFlags = texture.hideFlags;
                restored.anisoLevel = texture.anisoLevel;
                restored.filterMode = texture.filterMode;
                restored.wrapModeU = texture.wrapModeU;
                restored.wrapModeV = texture.wrapModeV;
                restored.wrapModeW = texture.wrapModeW;
                restored.mipMapBias = texture.mipMapBias;
                using (var view = new CloudDdsMappedStream(file))
                {
                    int count;
                    view.Position = 128;
                    var pointer = view.Take(bytes, out count);
                    if (count != bytes) throw new InvalidDataException("Cloud DDS payload changed while resident.");
                    restored.LoadRawTextureData(pointer, count);
                    restored.Apply(false, false);
                }
                if (!restored.isReadable || restored.graphicsFormat != texture.graphicsFormat ||
                    restored.mipmapCount != texture.mipmapCount || restored.width != texture.width || restored.height != texture.height)
                    throw new InvalidOperationException("Unity changed the restored cloud texture's shape.");
                return restored;
            }
            catch
            {
                Object.Destroy(restored);
                throw;
            }
        }

        public void Dispose() { file.Dispose(); }

        [DllImport("msvcrt.dll", EntryPoint = "memcmp", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Compare(IntPtr first, IntPtr second, UIntPtr count);
    }
}
