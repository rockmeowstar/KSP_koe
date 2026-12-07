using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class ScattererMappedAtlasUpload : MonoBehaviour
    {
        private static readonly bool VerifyPayload = Environment.GetEnvironmentVariable("KOE_VERIFY_SCATTERER_MAPPED_ATLAS") == "1";
        private static readonly MethodInfo ReadAllBytes = AccessTools.Method(typeof(File), "ReadAllBytes", new[] { typeof(string) });
        private static readonly MethodInfo LoadBytes = AccessTools.Method(typeof(Texture2D), "LoadRawTextureData", new[] { typeof(byte[]) });

        private void Awake()
        {
            if (StartupOptions.Enabled("loading") && SystemInfo.operatingSystemFamily == OperatingSystemFamily.Windows)
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(item =>
                    string.Equals(item.GetName().Name, "Scatterer", StringComparison.OrdinalIgnoreCase));
                var type = assembly == null ? null : assembly.GetType("Scatterer.SkyNode", false);
                var load = type == null ? null : AccessTools.DeclaredMethod(type, "LoadPrecomputedAtmo", new[] { typeof(string) });
                if (load != null && load.ReturnType == typeof(void))
                {
                    var harmony = new Harmony("koe.scatterer.mapped-atlas");
                    try
                    {
                        harmony.Patch(load, transpiler: new HarmonyMethod(typeof(ScattererMappedAtlasUpload), "RewriteUpload"));
                        Debug.Log("[KOE Scatterer Atlas] Mapped texture upload installed.");
                    }
                    catch (Exception error)
                    {
                        harmony.UnpatchAll(harmony.Id);
                        Debug.LogWarning("[KOE Scatterer Atlas] Mapped upload unavailable: " + error.Message);
                    }
                }
            }
            Destroy(this);
        }

        private static IEnumerable<CodeInstruction> RewriteUpload(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int read = Enumerable.Range(0, code.Count - 1).Single(index =>
                code[index].Calls(ReadAllBytes) && code[index + 1].Calls(LoadBytes));
            if (code[read + 1].labels.Count != 0 || code[read + 1].blocks.Count != 0)
                throw new InvalidOperationException("Scatterer's texture upload has an independent entry point.");
            code[read].opcode = OpCodes.Nop;
            code[read].operand = null;
            code[read + 1].opcode = OpCodes.Call;
            code[read + 1].operand = AccessTools.Method(typeof(ScattererMappedAtlasUpload), "LoadAtlas");
            return code;
        }

        private static unsafe void LoadAtlas(Texture2D texture, string path)
        {
            int bytes;
            using (var map = OpenAtlas(texture, path, out bytes))
            {
                if (map != null)
                {
                    int available;
                    IntPtr pointer = map.Take(bytes, out available);
                    if (available == bytes)
                    {
                        texture.LoadRawTextureData(pointer, bytes);
                        if (VerifyPayload)
                        {
                            var actual = texture.GetRawTextureData<byte>();
                            if (!actual.IsCreated || actual.Length != bytes ||
                                UnsafeUtility.MemCmp(NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(actual),
                                    pointer.ToPointer(), bytes) != 0)
                                throw new InvalidDataException("Scatterer atlas bytes differ from file: " + path);
                            Debug.Log("[KOE Scatterer Atlas] Verified " + bytes + " bytes for " + Path.GetFileName(path));
                        }
                        return;
                    }
                }
            }
            texture.LoadRawTextureData(File.ReadAllBytes(path));
        }

        private static CloudDdsMappedStream OpenAtlas(Texture2D texture, string path, out int bytes)
        {
            bytes = 0;
            if (texture == null || texture.format != TextureFormat.RGBAHalf || texture.mipmapCount != 1)
                return null;
            long expected = (long)texture.width * texture.height * 8;
            if (expected <= 0 || expected > int.MaxValue) return null;
            try
            {
                var file = new CloudDdsMappedStream(path);
                if (file.Length == expected)
                {
                    bytes = (int)expected;
                    return file;
                }
                file.Dispose();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (NotSupportedException) { }
            return null;
        }
    }
}
