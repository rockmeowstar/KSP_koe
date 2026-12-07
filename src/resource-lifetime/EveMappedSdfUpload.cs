using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Soe.Menu;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class EveMappedSdfUpload : MonoBehaviour
    {
        private const int HeaderSize = 40;
        private const string LoadContract = "7180795E5EC650BEFD8820F7C8AA9D9A8B92208C51667CEA63EE00FFB6D26FCA";
        private const string StripContract = "FBB2AFDE3E78BA0B3E16A7B5567268954A63F6B98E54392A6F334F59C06E8FA3";
        private const string DecodeContract = "03DF2BC2B754929335313DA6DC49F91C82AC56F29144E73774B7D3139F640BEC";
        private static readonly bool VerifyPayload = Environment.GetEnvironmentVariable("KOE_VERIFY_EVE_MAPPED_SDF") == "1";

        private void Awake()
        {
            if (StartupOptions.Enabled("eve-mapped-dds") && SystemInfo.operatingSystemFamily == OperatingSystemFamily.Windows)
            {
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .Where(assembly => assembly.GetName().Name == "Atmosphere")
                    .Select(assembly => assembly.GetType("Atmosphere.SDFTool", false))
                    .FirstOrDefault(item => item != null);
                if (type != null) Install(type);
            }
            Destroy(this);
        }

        private static void Install(Type type)
        {
            const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var load = type.GetMethod("LoadSDFFromGameDataFile", flags, null, new[] { typeof(string) }, null);
            var strip = type.GetMethod("GetArrayWithoutHeader", flags);
            var decode = type.GetMethod("BytesToStruct", flags);
            var header = type.GetNestedType("SDFHeader", BindingFlags.Public | BindingFlags.NonPublic);
            try
            {
                if (load == null || load.ReturnType != typeof(Texture) ||
                    !MethodContract.Matches(load, LoadContract) || !MethodContract.Matches(strip, StripContract) ||
                    !MethodContract.Matches(decode, DecodeContract) || header == null || Marshal.SizeOf(header) != HeaderSize ||
                    Marshal.OffsetOf(header, "Width").ToInt32() != 0 ||
                    Marshal.OffsetOf(header, "Height").ToInt32() != 4 ||
                    Marshal.OffsetOf(header, "VolumeDepth").ToInt32() != 8 ||
                    Marshal.OffsetOf(header, "CubeMap").ToInt32() != 12 ||
                    Marshal.OffsetOf(header, "Format").ToInt32() != 16 ||
                    Marshal.OffsetOf(header, "Version").ToInt32() != 20)
                    return;
                var prior = Harmony.GetPatchInfo(load);
                if (prior != null && (prior.Prefixes.Count > 0 || prior.Transpilers.Count > 0))
                    return;
                new Harmony("koe.eve.mapped-sdf").Patch(load,
                    prefix: new HarmonyMethod(typeof(EveMappedSdfUpload), "LoadTexture"));
                Debug.Log("[KOE EVE SDF] Mapped texture upload installed.");
            }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE EVE SDF] Mapped upload unavailable: " + error.Message);
            }
        }

        private static unsafe bool LoadTexture(string __0, ref Texture __result)
        {
            if (string.IsNullOrEmpty(__0)) return true;
            string path = Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"), __0);
            using (var map = OpenFile(path))
            {
                if (map == null) return true;
                int width, height, bytes;
                IntPtr pointer;
                if (!TryGetPixels(map, out width, out height, out bytes, out pointer))
                    return true;
                var texture = new Texture2D(width, height, TextureFormat.R16, false, false);
                try
                {
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Bilinear;
                    texture.LoadRawTextureData(pointer, bytes);
                    texture.Apply();
                    if (VerifyPayload)
                    {
                        var pixels = texture.GetRawTextureData<byte>();
                        if (!pixels.IsCreated || pixels.Length != bytes ||
                            UnsafeUtility.MemCmp(NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(pixels),
                                pointer.ToPointer(), bytes) != 0)
                            throw new InvalidDataException("EVE SDF pixels differ from file: " + path);
                        Debug.Log("[KOE EVE SDF] Verified " + bytes + " bytes for " + Path.GetFileName(path));
                    }
                    __result = texture;
                    return false;
                }
                catch
                {
                    Destroy(texture);
                    throw;
                }
            }
        }

        private static CloudDdsMappedStream OpenFile(string path)
        {
            try { return new CloudDdsMappedStream(path); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (NotSupportedException) { return null; }
        }

        internal static bool TryGetPixels(CloudDdsMappedStream map, out int width, out int height,
            out int bytes, out IntPtr data)
        {
            width = height = bytes = 0;
            data = IntPtr.Zero;
            if (map.Length < HeaderSize) return false;
            int available;
            IntPtr header = map.Take(HeaderSize, out available);
            if (available != HeaderSize || Marshal.ReadInt32(header, 8) != 0 ||
                Marshal.ReadInt32(header, 12) != 0 || Marshal.ReadInt32(header, 16) != (int)TextureFormat.R16 ||
                Marshal.ReadInt32(header, 20) != 1)
                return false;
            width = Marshal.ReadInt32(header);
            height = Marshal.ReadInt32(header, 4);
            long expected = (long)width * height * 2;
            if (width <= 0 || height <= 0 || expected > int.MaxValue || map.Length - HeaderSize != expected)
                return false;
            data = map.Take((int)expected, out bytes);
            return bytes == expected;
        }
    }
}
