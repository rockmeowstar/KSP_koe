using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Koe.Distribution;
using Soe.Menu;
using UnityEngine;
using UnityEngine.Rendering;

internal static class UnixCompatibilitySmoke
{
    private static int checks;
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
        checks++;
    }

    public static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            string managed = args[0];
            AppDomain.CurrentDomain.AssemblyResolve += (sender, request) => {
                string path = Path.Combine(managed, new AssemblyName(request.Name).Name + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };
        }
        return Run();
    }

    private static int Run()
    {
        var native = new[] {
            "SOE.KoeCandidate.Rendering.InstancedPointLights.dll",
            "SOE.KoeCandidate.Rendering.ShaderConstantUpdates.dll",
            "SOE.KoeCandidate.Rendering.ShadowDrawBatching.dll",
            "SOE.KoeCandidate.Stock.NativeTextureEncoder.dll",
            "StockTextureCacheBootstrap.dll",
            "KOE.ScattererNativeMotionMode.dll",
            "KOE.Retooled.PointLights.dll",
            "KOE.Retooled.Shadow.dll"
        };
        foreach (var pair in new[] {
            Tuple.Create(RuntimePlatform.WindowsPlayer, RuntimeHost.Windows),
            Tuple.Create(RuntimePlatform.OSXPlayer, RuntimeHost.MacOS),
            Tuple.Create(RuntimePlatform.LinuxPlayer, RuntimeHost.Linux)
        })
        {
            var host = RuntimePlatformPolicy.Detect(pair.Item1);
            Check(host == pair.Item2, "Host classification");
            foreach (var dll in native)
                Check(RuntimePlatformPolicy.AllowsPlugin(host, "Plugins/" + dll) ==
                    (host == RuntimeHost.Windows), "Native routing " + dll);
            Check(RuntimePlatformPolicy.AllowsPlugin(host, "Plugins/KOE.UnixManagedLifetime.dll") ==
                (host != RuntimeHost.Windows), "Unix companion");
            foreach (var dll in new[] { "0_SoeSettings.dll", "SOE.FlightLifetime.dll", "KOE.Retooled.Cloud.dll",
                "KOE.EveMappedSdfUpload.dll", "KOE.ScattererMappedAtlasUpload.dll" })
                Check(RuntimePlatformPolicy.AllowsPlugin(host, "Plugins/" + dll), "Managed routing " + dll);
        }
        Check(RuntimePlatformPolicy.Detect(RuntimePlatform.OSXEditor) == RuntimeHost.Other, "Nonplayer host");
        Check(DesktopGraphics.SupportsTextureUploads(RuntimePlatform.OSXPlayer, GraphicsDeviceType.Metal), "Metal uploads");
        Check(DesktopGraphics.SupportsTextureUploads(RuntimePlatform.OSXPlayer, GraphicsDeviceType.OpenGLCore), "macOS OpenGL uploads");
        Check(DesktopGraphics.SupportsTextureUploads(RuntimePlatform.LinuxPlayer, GraphicsDeviceType.OpenGLCore), "Linux OpenGL uploads");
        Check(DesktopGraphics.SupportsTextureUploads(RuntimePlatform.LinuxPlayer, GraphicsDeviceType.Vulkan), "Vulkan uploads");
        Check(!DesktopGraphics.SupportsTextureUploads(RuntimePlatform.OSXPlayer, GraphicsDeviceType.Direct3D11), "Metal host cannot load D3D11");
        Check(!DesktopGraphics.SupportsTextureUploads(RuntimePlatform.LinuxPlayer, GraphicsDeviceType.Null), "No GPU uploads in headless mode");
        CheckPayloadComparison();
        CheckStaging();
        CheckParallaxReadOnlyProfile();
        string file = Path.GetTempFileName();
        try
        {
            var bytes = new byte[1024 * 1024 + 37];
            new System.Random(1125).NextBytes(bytes);
            File.WriteAllBytes(file, bytes);
            foreach (bool portable in new[] { false, true })
            {
                if (!portable && Environment.OSVersion.Platform != PlatformID.Win32NT) continue;
                CloudDdsMappedStream mapping;
                using (var source = File.OpenRead(file)) mapping = new CloudDdsMappedStream(source, portable);
                using (mapping)
                {
                    Check(mapping.Length == bytes.Length, "View length");
                    var output = new byte[bytes.Length - 11];
                    mapping.Position = 11;
                    int available;
                    IntPtr pointer = mapping.Take(bytes.Length, out available);
                    Check(available == output.Length, "Clamped pointer range");
                    Marshal.Copy(pointer, output, 0, available);
                    Check(output.SequenceEqual(bytes.Skip(11)), "Mapped payload byte equality");
                    Check(mapping.Position == mapping.Length, "Position after Take");
                }
                using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                Check(true, "Mapping released");
            }
            File.WriteAllBytes(file, new byte[0]);
            Check(CloudDdsMappedStream.TryOpen(file) == null, "Empty mapping fallback");
        }
        finally { File.Delete(file); }
        Console.WriteLine("Passed " + checks + " routing and mapping checks.");
        return 0;
    }

    private static void CheckParallaxReadOnlyProfile()
    {
        string directory = Path.Combine(Path.GetTempPath(), "koe-parallax-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string bundle = Path.Combine(directory, "texture.bundle");
        string profile = Path.Combine(directory, "bundle-0.bin");
        var prefix = new byte[] { 10, 20, 30, 40 };
        var pixels = new byte[] { 50, 60, 70, 80 };
        try
        {
            File.WriteAllBytes(bundle, prefix.Concat(pixels).ToArray());
            using (var writer = new BinaryWriter(File.Create(profile)))
            {
                writer.Write((long)(prefix.Length + pixels.Length));
                writer.Write((long)prefix.Length);
                writer.Write(StockScaledTextureSource.ComputeHash(prefix));
                writer.Write(prefix.Length);
                writer.Write(prefix);
                writer.Write(1);
                writer.Write(pixels.Length);
                writer.Write(pixels.Length);
                writer.Write((ushort)0);
                writer.Write(1);
                writer.Write(0);
                writer.Write(1);
                writer.Write(StockScaledTextureSource.ComputeHash(pixels));
                writer.Write(0);
            }
            var source = new ParallaxBundleSource(bundle, profile);
            source.Verify(true);
            var altered = (byte[])pixels.Clone();
            altered[0]++;
            File.WriteAllBytes(bundle, prefix.Concat(altered).ToArray());
            source.Verify(false);
            Check(RejectsBundle(source, true), "Rewritten archive verifies the edited block");
            var result = new byte[pixels.Length];
            using (var input = File.OpenRead(bundle)) source.CopyRange(input, 0, result, new ParallaxBundleSource.BlockBuffers());
            Check(result.SequenceEqual(altered) && !StockScaledTextureSource.ComputeHash(result)
                .SequenceEqual(StockScaledTextureSource.ComputeHash(pixels)), "Exact mip digest rejects different pixels");
            prefix[0]++;
            File.WriteAllBytes(bundle, prefix.Concat(pixels).ToArray());
            Check(RejectsBundle(source, false), "Read-only profile still verifies archive layout");
        }
        finally
        {
            File.Delete(bundle);
            File.Delete(profile);
            Directory.Delete(directory);
        }
    }

    private static bool RejectsBundle(ParallaxBundleSource bundle, bool verifyEdits)
    {
        try { bundle.Verify(verifyEdits); }
        catch (InvalidDataException) { return true; }
        return false;
    }

    private static unsafe void CheckPayloadComparison()
    {
        var first = new byte[331];
        var second = new byte[first.Length];
        new Random(119856).NextBytes(first);
        Array.Copy(first, second, first.Length);
        fixed (byte* a = first)
        fixed (byte* b = second)
        {
            for (int offset = 0; offset < 8; ++offset)
                for (int count = 0; count <= 257; ++count)
                {
                    Check(CloudPayloadBytes.Equal(a + offset, b + offset, count, false), "Identical bytes");
                    if (count == 0) continue;
                    int last = offset + count - 1;
                    second[last] ^= 0x80;
                    Check(!CloudPayloadBytes.Equal(a + offset, b + offset, count, false), "Different last byte");
                    second[last] ^= 0x80;
                }
        }
    }

    private static void CheckStaging()
    {
        string root = Path.Combine(Path.GetTempPath(), "koe-unix-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string application = Path.Combine(root, "KSP.app", "Contents");
            string data = Path.Combine(application, "Resources", "Data");
            Directory.CreateDirectory(data);
            Check(StockScaledTextureSource.DataRoot(application, true) == data, "macOS data directory");
            Check(StockScaledTextureSource.DataRoot(data, true) == data, "Resolved macOS data directory");
            Check(StockScaledTextureSource.DataRoot(application, false) == application, "Linux data directory");

            const string laneName = "Retooled-1.13-Stable";
            const string ordinary = "Plugins/KOE.Retooled.Cloud.dll";
            const string excluded = "Plugins/KOE.Retooled.PointLights.dll";
            const string native = "PluginData/Payloads/KoeRetooledD3D11.koedata";
            string mod = Path.Combine(root, "GameData", "KerbalOverEngineering");
            string lane = Path.Combine(mod, "PluginData", "Runtimes", laneName);
            byte[] contents = { 15, 32, 79, 51, 8 };
            string digest;
            using (var sha = SHA256.Create())
                digest = BitConverter.ToString(sha.ComputeHash(contents)).Replace("-", "").ToLowerInvariant();
            foreach (string relative in new[] { ordinary, excluded, native })
            {
                string path = Path.Combine(lane, relative + ".koefile");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, contents);
            }
            File.WriteAllLines(Path.Combine(lane, "files.tsv"),
                new[] { ordinary, excluded, native }.Select(relative => digest + "\t" + relative));
            string stockOptions = Path.Combine(mod, "PluginData", "options.cfg");
            File.WriteAllText(stockOptions, "potato-mode = Off\nrendering = False\n");

            var linux = RuntimeFiles.Open(mod, root, laneName, RuntimeHost.Linux);
            Check(linux.Plugins.Count == 1, "Only the portable plugin loaded");
            string cached = Directory.GetParent(Path.GetDirectoryName(linux.Plugins.Single())).FullName;
            Check(!File.Exists(Path.Combine(cached, excluded)), "D3D11 plugin was not staged");
            Check(!File.Exists(Path.Combine(cached, native)), "D3D11 binary was not staged");
            Check(File.ReadAllText(Path.Combine(cached, "PluginData", "options.cfg")).Contains("rendering = False"),
                "Existing options kept during Unix staging");
            File.WriteAllText(linux.Plugins.Single(), "damaged");
            var mac = RuntimeFiles.Open(mod, root, laneName, RuntimeHost.MacOS);
            Check(File.ReadAllBytes(mac.Plugins.Single()).SequenceEqual(contents), "Warm Unix repair");
            var windows = RuntimeFiles.Open(mod, root, laneName, RuntimeHost.Windows);
            Check(windows.Plugins.Count == 2 && File.Exists(Path.Combine(cached, native)), "Windows restages native files");
        }
        finally { Directory.Delete(root, true); }
    }
}

