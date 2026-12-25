// SPDX-License-Identifier: MIT
// Isolated player only. Use the same probe on both sides of the comparison.
using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Unity.Collections.LowLevel.Unsafe;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class UnixPngAudit : MonoBehaviour
{
    private readonly Stopwatch clock = Stopwatch.StartNew();

    private void Awake()
    {
        GameEvents.OnGameDatabaseLoaded.Add(Report);
    }

    private unsafe void Report()
    {
        GameEvents.OnGameDatabaseLoaded.Remove(Report);
        var process = Process.GetCurrentProcess();
        var root = Environment.GetEnvironmentVariable("KOE_OFFLINE_STAND_LOG");
        File.WriteAllText(Path.Combine(root, "database.tsv"), clock.ElapsedMilliseconds +
            "\t" + process.WorkingSet64 + "\t" + process.TotalProcessorTime.TotalMilliseconds +
            "\t" + UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() + "\t" + Texture.currentTextureMemory);
        using (var writer = new StreamWriter(Path.Combine(root, "png.tsv")))
        {
            foreach (var item in GameDatabase.Instance.databaseTexture)
            {
                if (item == null || item.file == null || item.texture == null ||
                    !item.file.fullPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                var t = item.texture;
                var digest = default(Hash128);
                if (t.isReadable)
                {
                    var data = t.GetRawTextureData<byte>();
                    HashUnsafeUtilities.ComputeHash128(data.GetUnsafeReadOnlyPtr(), (ulong)data.Length, &digest);
                }
                writer.WriteLine(item.name + "\t" + t.width + "x" + t.height + "\t" + t.mipmapCount + "\t" +
                    t.graphicsFormat + "\t" + t.isReadable + "\t" + t.filterMode + "\t" + t.wrapModeU + "\t" +
                    t.wrapModeV + "\t" + t.anisoLevel + "\t" + t.mipMapBias + "\t" + t.name + "\t" +
                    t.hideFlags + "\t" + t.wrapModeW + "\t" + item.isNormalMap + "\t" + item.isReadable +
                    "\t" + digest);
            }
        }
    }
}
