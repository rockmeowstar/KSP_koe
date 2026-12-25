// SPDX-License-Identifier: MIT
// Stock Unity player only. Keep the original PNG decoder and encoder as the authority.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Koe.UnixManaged
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class UnixPngCache : MonoBehaviour
    {
        private const string QueueOwner = "local.kerbaloverengineering.png-pipeline";
        private const string Owner = "KOE.UnixManaged.PNG";
        private const string Reviewed = "0E08ECBF8BE1169512E7AF1C5EC86BEC662D9F3A391104397E4404478616D8B5";
        // Only the audited one-mip stock icons. No flags, mod images, normal maps or part skins.
        private const long Budget = 96L * 1024 * 1024;
        private const int Size = 256 * 256;
        private static string thumbs;
        private static Bank bank;
        private static long ticks, bytes;
        private static int hits, misses, rejected;
        private static bool active;

        private void Awake()
        {
            if (Environment.GetEnvironmentVariable("KOE_UNIX_PNG_CACHE") != "1" ||
                !Application.unityVersion.StartsWith("2019.4.18f1", StringComparison.Ordinal) ||
                (Application.platform != RuntimePlatform.OSXPlayer && Application.platform != RuntimePlatform.LinuxPlayer) ||
                Versioning.version_major != 1 || Versioning.version_minor != 12 || Versioning.Revision != 5 ||
                !SystemInfo.SupportsTextureFormat(TextureFormat.DXT5) || !BitConverter.IsLittleEndian)
                return;
            try
            {
                if (!StartupOptions.Enabled("loading")) return;
                var iterator = typeof(DatabaseLoaderTexture_PNG).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)
                    .Single(t => t.Name.StartsWith("<Load>", StringComparison.Ordinal));
                var method = AccessTools.DeclaredMethod(iterator, "MoveNext");
                var loader = AccessTools.DeclaredMethod(typeof(DatabaseLoaderTexture_PNG), "Load");
                if (!MethodContract.Matches(method, Reviewed) || Conflicts(method) || Conflicts(loader))
                {
                    Debug.Log("[KOE PNG] Unreviewed PNG loader or patch owner. Keeping stock path.");
                    return;
                }
                thumbs = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "Squad", "Parts", "@thumbs"));
                if (!Directory.Exists(thumbs)) return;
                string folder = Path.Combine(KSPUtil.ApplicationRootPath, "KerbalOverEngineering-cache", "png-icons-v3");
                Directory.CreateDirectory(folder);
                string id = Application.unityVersion + "-" + SystemInfo.graphicsDeviceType + "-" +
                    Application.platform + "-" + QualitySettings.activeColorSpace + ".bin";
                bank = new Bank(Path.Combine(folder, id));
                new Harmony(Owner).Patch(method, transpiler: new HarmonyMethod(typeof(UnixPngCache), nameof(Patch)));
                active = true;
                GameEvents.OnGameDatabaseLoaded.Add(Report);
                Debug.Log("[KOE PNG] Using portable Unity compression cache");
            }
            catch (Exception e) { Close(); Debug.LogWarning("[KOE PNG] Stock compression retained: " + e.Message); }
        }

        private static bool Conflicts(MethodBase target)
        {
            if (target == null) return true;
            var foreign = Harmony.GetPatchInfo(target)?.Owners.FirstOrDefault(o => o != Owner && o != QueueOwner);
            if (foreign == null) return false;
            Debug.Log("[KOE PNG] Deferring to " + foreign);
            return true;
        }

        private static void Close()
        {
            active = false;
            if (bank == null) return;
            try { bank.Dispose(); }
            catch (IOException e) { Debug.LogWarning("[KOE PNG] Close: " + e.Message); }
            bank = null;
        }

        private void Report()
        {
            Close();
            GameEvents.OnGameDatabaseLoaded.Remove(Report);
            Debug.Log("[KOE PNG] hits=" + hits + " misses=" + misses + " rejected=" + rejected +
                " bytes=" + bytes + " elapsed-us=" + ticks * 1000000 / Stopwatch.Frequency);
        }

        [HarmonyPriority(Priority.Last)]
        private static IEnumerable<CodeInstruction> Patch(IEnumerable<CodeInstruction> instructions, ILGenerator generator,
            MethodBase __originalMethod)
        {
            var body = instructions.ToList();
            // Harmony may regenerate the coroutine when another loader is installed later.
            if (Conflicts(__originalMethod))
            {
                foreach (var op in body) yield return op;
                yield break;
            }
            var protocol = AccessTools.PropertyGetter(typeof(KSPUtil), "ApplicationFileProtocol");
            var compress = AccessTools.DeclaredMethod(typeof(Texture2D), "Compress", new[] { typeof(bool) });
            var apply = AccessTools.DeclaredMethod(typeof(Texture2D), "Apply", new[] { typeof(bool) });
            int begin = body.FindIndex(i => i.Calls(protocol));
            int upload = body.FindIndex(i => i.Calls(apply));
            var file = AccessTools.DeclaredField(__originalMethod.DeclaringType, "file");
            var request = __originalMethod.DeclaringType.GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)
                .Single(f => f.FieldType == typeof(UnityEngine.Networking.UnityWebRequest));
            if (begin < 1 || body[begin - 1].opcode != OpCodes.Ldarg_0 ||
                upload < begin + 2 || body[upload - 2].opcode != OpCodes.Ldloc_S ||
                ((LocalBuilder)body[upload - 2].operand).LocalIndex != 4 ||
                body.Count(i => i.Calls(compress)) != 1 || body.Count(i => i.Calls(apply)) != 1)
                throw new InvalidProgramException("Unexpected PNG coroutine");
            // Both paths converge before the stock Apply and TextureInfo publication.
            var resume = generator.DefineLabel();
            body[upload - 2].labels.Add(resume);
            foreach (var op in body)
            {
                if (op.Calls(protocol))
                {
                    // The original receiver of the path assignment is already on the stack.
                    yield return new CodeInstruction(OpCodes.Ldfld, file);
                    yield return CodeInstruction.Call(typeof(UnixPngCache), nameof(Find));
                    yield return new CodeInstruction(OpCodes.Stloc_S, (byte)4);
                    yield return new CodeInstruction(OpCodes.Ldloc_S, (byte)4);
                    yield return new CodeInstruction(OpCodes.Brtrue, resume);
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                }
                yield return op;
                if (op.Calls(compress))
                {
                    yield return new CodeInstruction(OpCodes.Ldloc_S, (byte)4);
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Ldfld, file);
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Ldfld, request);
                    yield return CodeInstruction.Call(typeof(UnixPngCache), nameof(Remember));
                }
            }
        }

        private static bool Eligible(FileInfo file)
        {
            if (!active || file == null || !string.Equals(file.DirectoryName, thumbs, StringComparison.Ordinal))
                return false;
            var name = file.Name;
            int i = name.Length - 4;
            if (i < 5 || !name.EndsWith(".png", StringComparison.Ordinal)) return false;
            if (name[i - 1] >= '0' && name[i - 1] <= '9') i--;
            return i >= 5 && string.CompareOrdinal(name, i - 5, "_icon", 0, 5) == 0;
        }

        private static Texture2D Find(FileInfo file)
        {
            if (!Eligible(file)) return null;
            var start = Stopwatch.GetTimestamp();
            try
            {
                var texture = bank.Read(file.FullName);
                if (texture != null) { hits++; bytes += Size; }
                else misses++;
                return texture;
            }
            catch (Exception e) { Disable(e); return null; }
            finally { ticks += Stopwatch.GetTimestamp() - start; }
        }

        private static void Remember(Texture2D texture, FileInfo file, UnityEngine.Networking.UnityWebRequest request)
        {
            if (!Eligible(file) || texture == null || !texture.isReadable || texture.mipmapCount != 1 ||
                texture.format != TextureFormat.DXT5 || texture.width != 256 || texture.height != 256) return;
            var start = Stopwatch.GetTimestamp();
            try
            {
                // Only use the bytes decoded by this request. Do not index a file that
                // might have changed between dispatch and completion.
                var data = request.downloadHandler.data;
                if (data != null && data.Length > 0 && data.Length <= 131072) bank.Write(texture, data);
            }
            catch (Exception e) { Disable(e); }
            finally { ticks += Stopwatch.GetTimestamp() - start; }
        }

        private static void Disable(Exception e)
        {
            Close();
            Debug.LogWarning("[KOE PNG] Returning to original Unity encoder: " + e.Message);
        }
        // A single, fixed-stride bank. At most 1,536 records. Never use a length,
        // offset, format or allocation size from the file.
        private sealed class Bank : IDisposable
        {
            private const int Header = 32;
            private const int Stride = Header + Size;
            private readonly Dictionary<Hash128, long> index = new Dictionary<Hash128, long>();
            private readonly FileStream file;
            private readonly byte[] buffer = new byte[131072];

            internal unsafe Bank(string path)
            {
                if (sizeof(Hash128) != 16) throw new NotSupportedException("Unity content identifier layout");
                file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096);
                try
                {
                    if (file.Length > Budget || file.Length % Stride != 0)
                        throw new InvalidDataException("Invalid thumbnail bank length");
                    while (file.Position < file.Length)
                    {
                        long offset = file.Position;
                        Fill(file, 16);
                        fixed (byte* p = buffer) index.Add(*(Hash128*)p, offset);
                        file.Position = offset + Stride;
                    }
                }
                catch { file.Dispose(); throw; }
            }

            private void Fill(Stream stream, int count)
            {
                int position = 0;
                while (position < count)
                {
                    int n = stream.Read(buffer, position, count - position);
                    if (n == 0) throw new EndOfStreamException();
                    position += n;
                }
            }

            private static unsafe Hash128 Digest(byte* p, int length)
            {
                var result = default(Hash128);
                HashUnsafeUtilities.ComputeHash128(p, (ulong)length, &result);
                return result;
            }

            internal unsafe Texture2D Read(string path)
            {
                if (index.Count == 0) return null;
                int length;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length <= 0 || stream.Length > buffer.Length) return null;
                    length = (int)stream.Length;
                    Fill(stream, length);
                }
                fixed (byte* p = buffer)
                {
                    long offset;
                    var key = Digest(p, length);
                    if (!index.TryGetValue(key, out offset)) return null;
                    file.Position = offset;
                    Fill(file, Stride);
                    if (!key.Equals(*(Hash128*)p) || !Digest(p, Size + 16).Equals(*(Hash128*)(p + Size + 16)))
                    {
                        rejected++;
                        return null;
                    }
                    var target = new Texture2D(256, 256, TextureFormat.DXT5, false);
                    try
                    {
                        if (target.format != TextureFormat.DXT5 || target.GetRawTextureData<byte>().Length != Size)
                            throw new NotSupportedException("Unexpected BC3 storage");
                        target.LoadRawTextureData((IntPtr)(p + 16), Size);
                        return target;
                    }
                    catch { UnityEngine.Object.Destroy(target); throw; }
                }
            }

            internal unsafe void Write(Texture2D texture, byte[] data)
            {
                if (file.Length + Stride > Budget) return;
                var pixels = texture.GetRawTextureData<byte>();
                if (pixels.Length != Size) return;
                Hash128 key;
                fixed (byte* png = data) key = Digest(png, data.Length);
                if (index.ContainsKey(key)) return;
                fixed (byte* p = buffer)
                {
                    *(Hash128*)p = key;
                    UnsafeUtility.MemCpy(p + 16, pixels.GetUnsafeReadOnlyPtr(), Size);
                    *(Hash128*)(p + Size + 16) = Digest(p, Size + 16);
                }
                long position = file.Length;
                file.Position = position;
                file.Write(buffer, 0, Stride);
                index.Add(key, position);
            }

            public void Dispose() { file.Dispose(); }
        }
    }
}
