// Compile alongside RuntimeFiles.cs with the offline Unity shim.
// Pass the extracted stock 1.12.5 runtime directory. No DLLs are executed.
using System;
using System.IO;
using System.Linq;
using Koe.Distribution;

internal static class ProtonRouting
{
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    static void Main(string[] args)
    {
        string root = Path.Combine(Path.GetTempPath(), "koe-wine-" + Guid.NewGuid().ToString("N"));
        string mod = Path.Combine(root, "GameData", "KerbalOverEngineering");
        string stock = Path.Combine(mod, "PluginData", "Runtimes", "1.12.5");
        Directory.CreateDirectory(stock);
        try
        {
            var paths = File.ReadAllLines(Path.Combine(args[0], "files.tsv"))
                .Select(line => line.Split('\t')[1]).ToArray();
            Check(paths.Count(path => WineD3D11Policy.Group(path) != null) == 7, "Stock manifest drift");
            foreach (var file in Directory.GetFiles(args[0], "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(stock, file.Substring(args[0].Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(file, dest);
            }
            Environment.SetEnvironmentVariable("STEAM_COMPAT_DATA_PATH", null);
            Environment.SetEnvironmentVariable("WINEPREFIX", null);
            Environment.SetEnvironmentVariable("KOE_PROTON_TEST", "cache");
            var windows = RuntimeFiles.Open(mod, root, "1.12.5", RuntimeHost.Windows);
            Check(!WineD3D11Policy.Detected(), "Run this test on native Windows");
            string initial = Directory.GetParent(Path.GetDirectoryName(windows.Plugins.First())).FullName;
            var baseline = paths.Where(p => p.StartsWith("Plugins/") && p.EndsWith(".dll") &&
                RuntimePlatformPolicy.AllowsPlugin(RuntimeHost.Windows, p)).ToArray();
            Check(windows.Plugins.Count == baseline.Length, "Windows plugin regression");
            File.WriteAllText(Path.Combine(initial, "PluginData/options.cfg"), "rendering = false\n");
            Environment.SetEnvironmentVariable("STEAM_COMPAT_DATA_PATH", root);
            foreach (string probe in new[] { null, "shadow", "cache", "vertex", "tiles", "all", "cache,shadow", null })
            {
                Environment.SetEnvironmentVariable("KOE_PROTON_TEST", probe);
                var run = RuntimeFiles.Open(mod, root, "1.12.5", RuntimeHost.Windows);
                string target = Directory.GetParent(Path.GetDirectoryName(run.Plugins.First())).FullName;
                Check(target != initial, "Stale Windows payload directory");
                Check(File.ReadAllText(Path.Combine(target, "PluginData/options.cfg")).Contains("rendering = false"),
                    "Lost settings");
                foreach (string path in paths)
                {
                    string group = WineD3D11Policy.Group(path);
                    bool expected = group == null || group == probe;
                    string file = Path.Combine(target, path);
                    Check(File.Exists(file) == expected, "Staged: " + path);
                    if (baseline.Contains(path))
                        Check(run.Plugins.Contains(file) == expected, "Registered: " + path);
                }
                Console.WriteLine("PASS " + (probe ?? "safe") + " plugins=" + run.Plugins.Count);
            }
            Environment.SetEnvironmentVariable("STEAM_COMPAT_DATA_PATH", null);
            Environment.SetEnvironmentVariable("WINEPREFIX", root);
            Check(WineD3D11Policy.Detected(), "Wine prefix");
            Environment.SetEnvironmentVariable("WINEPREFIX", null);
            var restored = RuntimeFiles.Open(mod, root, "1.12.5", RuntimeHost.Windows);
            Check(restored.Plugins.SequenceEqual(windows.Plugins), "Windows restore");
            Console.WriteLine("PASS native Windows restore " + restored.Plugins.Count);
        }
        finally { Directory.Delete(root, true); }
    }
}
