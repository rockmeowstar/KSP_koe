using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudDdsUpload : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.DdsUpload";
        [ThreadStatic] private static Stream activeReader;
        private static long filesMapped, payloadBytes, pinnedBytes;
        internal static string UnavailableReason { get; private set; }

        internal static MethodInfo FindLoader()
        {
            var utils = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(item =>
                item.GetName().Name == "Utils" &&
                item.Location.Replace('\\', '/').Contains("/EnvironmentalVisualEnhancements/"));
            var input = new[] { typeof(GameDatabase.TextureInfo), typeof(bool), typeof(Vector2), typeof(string), typeof(bool) };
            var converter = utils == null ? null : utils.GetType("Utils.TextureConverter", false);
            return converter == null ? null : AccessTools.DeclaredMethod(converter, "DDSToTexture", input);
        }

        private void Awake()
        {
            bool installed = false;
            try
            {
                var method = FindLoader();
                if (method == null || method.ReturnType != typeof(void) || method.GetMethodBody() == null)
                {
                    UnavailableReason = "Requires a compatible EVE DDS loader.";
                    return;
                }
                if (StartupOptions.Enabled(StartupOptions.EveMappedDds))
                {
                    var harmony = new Harmony(PatchId);
                    try
                    {
                        harmony.Patch(method,
                            prefix: new HarmonyMethod(typeof(CloudDdsUpload), "Enter"),
                            transpiler: new HarmonyMethod(typeof(CloudDdsUpload), "Rewrite"),
                            finalizer: new HarmonyMethod(typeof(CloudDdsUpload), "Leave"));
                    }
                    catch
                    {
                        harmony.UnpatchAll(PatchId);
                        throw;
                    }
                    DontDestroyOnLoad(this);
                    Debug.Log("[SOE EVE DDS] Direct DDS upload enabled.");
                    installed = true;
                }
            }
            catch (Exception error)
            {
                UnavailableReason = error.Message;
                if (StartupOptions.Enabled(StartupOptions.EveMappedDds))
                    Debug.LogWarning("[SOE EVE DDS] " + error.Message);
            }
            finally
            {
                if (!installed) StartupOptions.Disarm(this);
            }
        }

        private void OnApplicationQuit()
        {
            if (!StartupOptions.Enabled(StartupOptions.EveMappedDds) || UnavailableReason != null) return;
            Debug.Log("[SOE EVE DDS] Mapped " + Interlocked.Read(ref filesMapped) +
                " files, uploaded " + Interlocked.Read(ref payloadBytes) + " mapped bytes and " +
                Interlocked.Read(ref pinnedBytes) + " pinned bytes.");
        }

        private static void Enter(out Stream __state)
        {
            __state = activeReader;
            activeReader = null;
        }

        private static void Leave(Stream __state)
        {
            Stream finished = activeReader;
            activeReader = __state;
            if (finished != null) finished.Dispose();
        }

        private static Stream Open(string path)
        {
            try
            {
                // Small bodies amortize neither the mapping nor view setup.
                if (Environment.OSVersion.Platform == PlatformID.Win32NT && new FileInfo(path).Length >= 256 * 1024)
                {
                    activeReader = new CloudDdsMappedStream(path);
                    Interlocked.Increment(ref filesMapped);
                    return activeReader;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (NotSupportedException) { }
            byte[] source = File.ReadAllBytes(path);
            activeReader = new MemoryStream(source, 0, source.Length, false, true);
            return activeReader;
        }

        private static void Upload(Texture2D texture, BinaryReader reader, int count)
        {
            var mapped = reader.BaseStream as CloudDdsMappedStream;
            if (count <= 0 || reader.BaseStream.Position >= reader.BaseStream.Length)
            {
                texture.LoadRawTextureData(reader.ReadBytes(count));
                return;
            }
            if (mapped != null)
            {
                int available;
                IntPtr bytes = mapped.Take(count, out available);
                texture.LoadRawTextureData(bytes, available);
                Interlocked.Add(ref payloadBytes, available);
                return;
            }
            var managed = reader.BaseStream as MemoryStream;
            if (managed == null || count < 256 * 1024)
            {
                texture.LoadRawTextureData(reader.ReadBytes(count));
                return;
            }
            int position = checked((int)managed.Position);
            int length = (int)Math.Min(count, managed.Length - position);
            var pin = GCHandle.Alloc(managed.GetBuffer(), GCHandleType.Pinned);
            try
            {
                managed.Position += length;
                texture.LoadRawTextureData(IntPtr.Add(pin.AddrOfPinnedObject(), position), length);
                Interlocked.Add(ref pinnedBytes, length);
            }
            finally { pin.Free(); }
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source, MethodBase original)
        {
            var code = source.Select(instruction => new CodeInstruction(instruction)).ToList();
            var readFile = AccessTools.Method(typeof(File), "ReadAllBytes", new[] { typeof(string) });
            var memory = AccessTools.Constructor(typeof(MemoryStream), new[] { typeof(byte[]) });
            var binary = AccessTools.Constructor(typeof(BinaryReader), new[] { typeof(Stream) });
            var readBytes = AccessTools.Method(typeof(BinaryReader), "ReadBytes", new[] { typeof(int) });
            var upload = AccessTools.Method(typeof(Texture2D), "LoadRawTextureData", new[] { typeof(byte[]) });
            int index = code.FindIndex(instruction => instruction.Calls(readFile));
            if (index < 0 || index + 4 >= code.Count || code.Count(c => c.Calls(readFile)) != 1 ||
                original.GetMethodBody().LocalVariables[0].LocalType != typeof(byte[]) ||
                code[index + 1].opcode != OpCodes.Stloc_0 || code[index + 2].opcode != OpCodes.Ldloc_0 ||
                code.Count(c => c.opcode == OpCodes.Stloc_0 || c.opcode == OpCodes.Ldloc_0 ||
                    (c.operand is LocalBuilder && ((LocalBuilder)c.operand).LocalIndex == 0)) != 2 ||
                code[index + 3].opcode != OpCodes.Newobj || !Equals(code[index + 3].operand, memory) ||
                code[index + 4].opcode != OpCodes.Newobj || !Equals(code[index + 4].operand, binary))
                throw new NotSupportedException("The EVE DDS file-reader sequence has changed.");
            for (int i = index + 1; i <= index + 3; ++i) Erase(code[i]);
            code[index].operand = AccessTools.Method(typeof(CloudDdsUpload), "Open");
            int replaced = 0;
            for (int i = 0; i < code.Count; ++i)
            {
                if (!code[i].Calls(readBytes)) continue;
                if (i + 1 >= code.Count || !code[i + 1].Calls(upload) ||
                    code[i + 1].labels.Count != 0 || code[i + 1].blocks.Count != 0)
                    throw new NotSupportedException("The EVE DDS payload consumer has changed.");
                Erase(code[i]);
                code[i + 1].opcode = OpCodes.Call;
                code[i + 1].operand = AccessTools.Method(typeof(CloudDdsUpload), "Upload");
                ++replaced;
            }
            if (replaced == 0) throw new NotSupportedException("No EVE DDS payloads found.");
            return code;
        }

        private static void Erase(CodeInstruction instruction)
        {
            if (instruction.labels.Count != 0 || instruction.blocks.Count != 0)
                throw new NotSupportedException("The EVE DDS reader control flow has changed.");
            instruction.opcode = OpCodes.Nop;
            instruction.operand = null;
        }
    }
}
