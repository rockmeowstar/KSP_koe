using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Koe.Distribution
{
    internal enum RuntimeHost { Windows, MacOS, Linux, Other }

    internal static class RuntimePlatformPolicy
    {
        internal static RuntimeHost Detect(UnityEngine.RuntimePlatform platform)
        {
            switch (platform)
            {
                case UnityEngine.RuntimePlatform.WindowsPlayer: return RuntimeHost.Windows;
                case UnityEngine.RuntimePlatform.OSXPlayer: return RuntimeHost.MacOS;
                case UnityEngine.RuntimePlatform.LinuxPlayer: return RuntimeHost.Linux;
                default: return RuntimeHost.Other;
            }
        }

        internal static bool IsUnix(RuntimeHost host)
        {
            return host == RuntimeHost.MacOS || host == RuntimeHost.Linux;
        }

        // These standalone plugins have no managed rendering fallback. Mixed
        // integrations such as Waterfall keep their managed hooks on Unix.
        internal static bool AllowsPlugin(RuntimeHost host, string relative)
        {
            if (relative == "Plugins/KOE.UnixManagedLifetime.dll") return IsUnix(host);
            if (host == RuntimeHost.Windows) return true;
            switch (relative)
            {
                case "Plugins/SOE.KoeCandidate.Rendering.InstancedPointLights.dll":
                case "Plugins/SOE.KoeCandidate.Rendering.ShaderConstantUpdates.dll":
                case "Plugins/SOE.KoeCandidate.Rendering.ShadowDrawBatching.dll":
                case "Plugins/SOE.KoeCandidate.Stock.NativeTextureEncoder.dll":
                case "Plugins/StockTextureCacheBootstrap.dll":
                case "Plugins/KOE.ScattererNativeMotionMode.dll":
                case "Plugins/KOE.Retooled.PointLights.dll":
                case "Plugins/KOE.Retooled.Shadow.dll":
                    return false;
                default: return true;
            }
        }

        internal static bool StagesFile(RuntimeHost host, string relative)
        {
            if (!IsUnix(host)) return true;
            if (!AllowsPlugin(host, relative)) return false;
            switch (relative)
            {
                case "PluginData/SoeTextureCacheD3D11.dll":
                case "PluginData/StockD3D11/SoeTextureCacheD3D11.dll":
                case "PluginData/Payloads/KoeRetooledD3D11.koedata":
                case "PluginData/Payloads/KoeRetooledShadows.koedata":
                case "PluginData/Payloads/SoeVertexBindings.dll":
                case "PluginData/Payloads/WaterfallMaterialBatch.bin":
                case "PluginData/Payloads/WaterfallMaterialBatch.Unity6.koedata":
                case "PluginData/RingTiles/KOE.SharedTextureTiles.dll.bin":
                case "PluginData/VisualBugfixes/SoeVisualBugfixes.bin":
                case "PluginData/VisualBugfixes/SoeVisualBugfixes.koepayload":
                    return false;
                default:
                    return true;
            }
        }
    }

    // Windows KSP under Proton still reports WindowsPlayer and D3D11.
    // Filter both the plugin and its optional payload before runtime staging.
    internal static class WineD3D11Policy
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string name);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true, CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        internal static bool Detected()
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEAM_COMPAT_DATA_PATH")) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINEPREFIX"))) return true;
            try
            {
                var module = GetModuleHandleW("ntdll.dll");
                return module != IntPtr.Zero && GetProcAddress(module, "wine_get_version") != IntPtr.Zero;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }

        // Only one backend can be isolated per diagnostic run. Unknown values
        // (including "all") leave all four disabled.
        internal static string DiagnosticGroup()
        {
            switch (Environment.GetEnvironmentVariable("KOE_PROTON_TEST"))
            {
                case "shadow": return "shadow";
                case "cache": return "cache";
                case "vertex": return "vertex";
                case "tiles": return "tiles";
                default: return "off";
            }
        }

        internal static string CacheKey(string digest, string probe)
        {
            // A Windows or earlier diagnostic cache may still contain loadable
            // optional payloads, even when the current manifest omits them.
            using (var hash = SHA256.Create())
            {
                var bytes = System.Text.Encoding.ASCII.GetBytes(digest + ":wine-d3d11-v1:" + probe);
                return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            }
        }

        internal static string Group(string relative)
        {
            switch (relative)
            {
                case "Plugins/SOE.KoeCandidate.Rendering.ShadowDrawBatching.dll": return "shadow";
                case "Plugins/StockTextureCacheBootstrap.dll":
                case "PluginData/SoeTextureCacheD3D11.dll": return "cache";
                case "PluginData/Payloads/VertexBindingsFeature.dll.bin":
                case "PluginData/Payloads/SoeVertexBindings.dll": return "vertex";
                case "Plugins/KOE.PlanetRingMemory.dll":
                case "PluginData/RingTiles/KOE.SharedTextureTiles.dll.bin": return "tiles";
                default: return null;
            }
        }
    }

    sealed class RuntimeFiles
    {
        const string Index = "files.tsv";
        const string Options = "PluginData/options.cfg";
        const string StockTextureCatalog = "PluginData/stock-render-texture-catalog.tsv";
        const string PotatoTextureCatalog = "PluginData/Potato/stock-render-texture-catalog.tsv";
        static readonly HashSet<string> ExternalModPlugins = new HashSet<string>(StringComparer.Ordinal)
        {
            "KOE.BurstPqsStartupGuard", "KOE.CloudMainMenuResidency", "KOE.EveCloudNormalMapResidency",
            "KOE.EveMappedSdfUpload", "KOE.EveParticleCameraLifetime", "KOE.EveParticleHolderLifetime",
            "KOE.EveParticleMeshUpload", "KOE.FarWorkerLifetime", "KOE.FireflyPartialUnloadLifetime",
            "KOE.KerbalEngineerLifetime", "KOE.KerbalEngineerSettingsLifetime", "KOE.PlanetRingMemory",
            "KOE.ScattererMappedAtlasUpload", "KOE.ScattererNativeMotionMode", "KOE.ScattererEvaPortrait",
            "KOE.ScattererSunflareReloadLifetime", "KOE.ShineFixInteriorLifetime", "SoeFarTextureAdmission",
            "StockOverEngineering.FarVoxelPool", "StockOverEngineering.Firefly",
        };
        public readonly List<string> Plugins = new List<string>();
        public bool PotatoBudget { get; private set; }

        sealed class Entry
        {
            public string Relative;
            public string Digest;
        }

        public static RuntimeFiles Open(string mod, string game, string lane, RuntimeHost host)
        {
            bool stock = lane == "1.12.5";
            string runtimes = Path.Combine(mod, "PluginData", "Runtimes");
            string source = Path.Combine(runtimes, lane);
            string laneRoot = Path.Combine(Path.GetFullPath(game), "KOE-cache", stock ? "stock" : "retooled");
            string active = Path.Combine(laneRoot, "active.txt");
            string epicSource = Path.Combine(runtimes, "1.12.5-Epic");
            string legendarySource = Path.Combine(runtimes, "1.12.5-Legendary");
            bool hasProfileRuntimes = stock && (File.Exists(Path.Combine(epicSource, Index)) ||
                File.Exists(Path.Combine(legendarySource, Index)));
            string optionsSource = FindOptionsSource(mod, laneRoot, active);
            string requested = ReadPotatoMode(optionsSource);
            string profile = "Off";
            string stagedProfile = Environment.GetEnvironmentVariable("KOE_POTATO_PROFILE");
            if (requested != "" && requested != "Off")
            {
                bool packaged = requested == "V512R2048" ||
                    (requested == "V256R1024" && File.Exists(Path.Combine(epicSource, Index))) ||
                    (requested == "V128R1024" && File.Exists(Path.Combine(legendarySource, Index)));
                if (host == RuntimeHost.Windows && stock && packaged && IsStockGameData(game) && IsPreparedPlayer(game, requested))
                    profile = requested;
                else
                {
                    if (host == RuntimeHost.Windows && IsPreparedPlayer(game, stagedProfile))
                        throw new InvalidOperationException("Prepared Potato player failed the runtime compatibility check.");
                    UnityEngine.Debug.LogWarning("[KOE Potato] Unsafe or unsupported startup; resetting " + requested + " to Off.");
                    SetPotatoMode(optionsSource, "Off");
                    SetPotatoMode(Path.Combine(mod, Options), "Off");
                }
            }
            if (host == RuntimeHost.Windows && IsPreparedPlayer(game, stagedProfile) && profile != stagedProfile)
                throw new InvalidOperationException("Prepared Potato player has inconsistent startup settings.");
            if (hasProfileRuntimes)
            {
                if (profile == "V128R1024" && File.Exists(Path.Combine(legendarySource, Index)))
                    source = legendarySource;
                else if (UsesTightPotatoBudget(profile))
                    source = epicSource;
            }

            string index = Path.Combine(source, Index);
            string digest = Checksum(index);
            bool wine = stock && host == RuntimeHost.Windows && WineD3D11Policy.Detected();
            string probe = wine ? WineD3D11Policy.DiagnosticGroup() : null;
            string cacheKey = wine ? WineD3D11Policy.CacheKey(digest, probe) : digest;
            string target = Path.Combine(laneRoot, cacheKey.Substring(0, 16));
            bool switching = !File.Exists(active) || File.ReadAllText(active).Trim() != cacheKey;
            var entries = ReadIndex(index, target);
            entries.RemoveAll(entry => !RuntimePlatformPolicy.StagesFile(host, entry.Relative));
            if (wine)
            {
                var skipped = new List<string>();
                entries.RemoveAll(entry => {
                    string group = WineD3D11Policy.Group(entry.Relative);
                    if (group == null || group == probe) return false;
                    skipped.Add(Path.GetFileName(entry.Relative));
                    return true;
                });
                UnityEngine.Debug.LogWarning("[KOE Runtime] Wine/Proton detected. Skipping D3D11 modules: " +
                    string.Join(", ", skipped.ToArray()));
            }
            bool installed = !Directory.Exists(target) &&
                Install(source, mod, laneRoot, target, active, index, entries);

            string cachedIndex = Path.Combine(target, Index);
            bool repairIndex = !Matches(cachedIndex, digest);
            if ((hasProfileRuntimes && switching) || (repairIndex && !File.Exists(Inside(target, Options))))
                CarryOptions(mod, laneRoot, target, active);
            // Never trust an older cached profile when changing runtime lanes or recovering.
            string potatoMode = profile;
            if (ReadPotatoMode(Inside(target, Options)) != profile)
                SetPotatoMode(Inside(target, Options), profile);
            bool potatoBudget = potatoMode == "V512R2048" || UsesTightPotatoBudget(potatoMode);
            bool epicStock = UsesTightPotatoBudget(potatoMode) && IsStockGameData(game);
            var files = new RuntimeFiles { PotatoBudget = potatoBudget };
            foreach (var entry in entries)
            {
                bool plugin = entry.Relative.StartsWith("Plugins/", StringComparison.Ordinal) &&
                    entry.Relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                bool verify = !string.Equals(entry.Relative, Options, StringComparison.OrdinalIgnoreCase) &&
                    (repairIndex || plugin || (stock && IsStockAsset(entry.Relative)) ||
                     (potatoBudget && entry.Relative == PotatoTextureCatalog));
                string path = Inside(target, entry.Relative);
                if ((!installed || repairIndex) && (verify ? !Matches(path, entry.Digest) : !File.Exists(path)))
                    CopyVerified(Inside(source, entry.Relative + ".koefile"), path, entry.Digest);
                // Potato profiles disable shadow rendering. Avoid starting the shadow batcher's extra D3D11 device.
                if (plugin && RuntimePlatformPolicy.AllowsPlugin(host, entry.Relative) && !(potatoBudget &&
                    entry.Relative == "Plugins/SOE.KoeCandidate.Rendering.ShadowDrawBatching.dll") &&
                    !(epicStock && ExternalModPlugins.Contains(Path.GetFileNameWithoutExtension(entry.Relative))))
                    files.Plugins.Add(path);
                else if (plugin && !RuntimePlatformPolicy.AllowsPlugin(host, entry.Relative) &&
                    entry.Relative != "Plugins/KOE.UnixManagedLifetime.dll")
                    UnityEngine.Debug.Log("[KOE Runtime] " + Path.GetFileNameWithoutExtension(entry.Relative) +
                        " requires the Windows native backend; retaining the game's original path.");
            }
            if (repairIndex) CopyVerified(index, cachedIndex, digest);
            ShareStockAssets(mod, target, stock ? entries : null, potatoBudget);
            if (switching)
                WriteAtomically(active, temporary => File.WriteAllText(temporary, cacheKey));
            return files;
        }

        static bool UsesTightPotatoBudget(string mode)
        {
            return mode == "V256R1024" || mode == "V128R1024";
        }

        static string ReadPotatoMode(string options)
        {
            if (!File.Exists(options)) return "";
            string value = "";
            foreach (string line in File.ReadLines(options))
            {
                int delimiter = line.IndexOf('=');
                if (delimiter > 0 && line.Substring(0, delimiter).Trim() == "potato-mode")
                    value = line.Substring(delimiter + 1).Trim();
            }
            return value;
        }

        static bool IsStockGameData(string game)
        {
            string path = Path.Combine(game, "GameData");
            foreach (string directory in Directory.EnumerateDirectories(path))
            {
                string name = Path.GetFileName(directory);
                if (!name.Equals("Squad", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("KerbalOverEngineering", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("000_Harmony", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            foreach (string file in Directory.EnumerateFiles(path))
            {
                string extension = Path.GetExtension(file);
                if (extension.Equals(".cfg", StringComparison.OrdinalIgnoreCase) ||
                    (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
                     !Path.GetFileName(file).StartsWith("ModuleManager.", StringComparison.OrdinalIgnoreCase))) return false;
            }
            return true;
        }

        static bool IsPreparedPlayer(string game, string profile)
        {
            string original = Environment.GetEnvironmentVariable("KOE_PLAYER_ORIGINAL_ROOT");
            if (string.IsNullOrEmpty(original) || string.IsNullOrEmpty(profile) ||
                Environment.GetEnvironmentVariable("KOE_POTATO_PROFILE") != profile) return false;
            string players = Path.Combine(Path.GetFullPath(original), "KOE-cache", "player");
            var directory = new DirectoryInfo(game);
            return directory.Parent != null &&
                string.Equals(directory.Parent.FullName, players, StringComparison.OrdinalIgnoreCase) &&
                directory.Name.StartsWith(profile + "-", StringComparison.Ordinal);
        }

        static void SetPotatoMode(string path, string profile)
        {
            if (!File.Exists(path)) return;
            var lines = new List<string>();
            foreach (string line in File.ReadLines(path))
            {
                int delimiter = line.IndexOf('=');
                if (delimiter <= 0 || line.Substring(0, delimiter).Trim() != "potato-mode") lines.Add(line);
            }
            lines.Add("potato-mode = " + profile);
            WriteAtomically(path, temporary => File.WriteAllLines(temporary, lines.ToArray()));
        }

        static void ShareStockAssets(string mod, string target, List<Entry> entries, bool potatoBudget)
        {
            string marker = Path.Combine(mod, "PluginData", "stock-runtime-assets.tsv");
            List<Entry> previousEntries;
            try { previousEntries = File.Exists(marker) ? ReadIndex(marker, mod) : new List<Entry>(); }
            catch (InvalidDataException) { previousEntries = new List<Entry>(); }
            if (entries == null)
            {
                foreach (var previous in previousEntries)
                {
                    if (!IsStockAsset(previous.Relative)) continue;
                    string path = Inside(mod, previous.Relative);
                    if (Matches(path, previous.Digest)) File.Delete(path);
                }
                File.Delete(marker);
                return;
            }

            var tracked = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (var previous in previousEntries) tracked.Add(previous.Relative, previous);
            Entry potatoCatalog = potatoBudget ? entries.Find(entry => entry.Relative == PotatoTextureCatalog) : null;
            bool changed = false;
            try
            {
                foreach (var packaged in entries)
                {
                    var entry = packaged;
                    if (!IsStockAsset(entry.Relative)) continue;
                    string source = entry.Relative;
                    if (entry.Relative == StockTextureCatalog && potatoCatalog != null)
                    {
                        source = potatoCatalog.Relative;
                        entry = new Entry { Relative = entry.Relative, Digest = potatoCatalog.Digest };
                    }
                    string path = Inside(mod, entry.Relative);
                    Entry previous;
                    bool owned = tracked.TryGetValue(entry.Relative, out previous) && previous.Digest == entry.Digest;
                    bool preserve = File.Exists(path) && !IsNativeCacheFile(entry.Relative);
                    if (preserve && owned) continue;
                    if (!Matches(path, entry.Digest))
                    {
                        if (preserve) continue;
                        CopyVerified(Inside(target, source), path, entry.Digest);
                    }
                    if (owned) continue;
                    tracked[entry.Relative] = entry;
                    changed = true;
                }
            }
            finally
            {
                if (changed)
                {
                    var rows = new List<string>(tracked.Count);
                    foreach (var entry in tracked.Values) rows.Add(entry.Digest + "\t" + entry.Relative);
                    WriteAtomically(marker, temporary => File.WriteAllLines(temporary, rows));
                }
            }
        }

        static bool IsStockAsset(string path)
        {
            return IsNativeCacheFile(path) || path == "PluginData/RingTiles/KOE.SharedTextureTiles.dll.bin" ||
                path == "PluginData/texture-cache-blacklist.txt" ||
                (path.StartsWith("PluginData/Parallax/", StringComparison.Ordinal) &&
                 path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase));
        }

        static bool IsNativeCacheFile(string path)
        {
            switch (path)
            {
                case "PluginData/SoeTextureCacheD3D11.dll":
                case StockTextureCatalog:
                case "PluginData/stock-worker-texture-catalog.tsv":
                case "PluginData/stock-unobserved-texture-catalog.tsv":
                case "PluginData/stock-mip-lineage.tsv":
                    return true;
                default:
                    return false;
            }
        }

        static bool Matches(string path, string digest)
        {
            return File.Exists(path) && Checksum(path) == digest;
        }

        static void CopyVerified(string source, string target, string digest)
        {
            WriteAtomically(target, temporary =>
            {
                File.Copy(source, temporary);
                if (!Matches(temporary, digest)) throw new InvalidDataException("Invalid runtime resource: " + source);
            });
        }

        static void WriteAtomically(string path, Action<string> write)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                write(temporary);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { File.Delete(temporary); }
        }

        static List<Entry> ReadIndex(string index, string target)
        {
            var entries = new List<Entry>();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(index))
            {
                string[] fields = line.Split('\t');
                if (fields.Length != 2 || !IsDigest(fields[0]) || !paths.Add(fields[1]))
                    throw new InvalidDataException("Invalid runtime index row.");
                Inside(target, fields[1]);
                entries.Add(new Entry { Relative = fields[1], Digest = fields[0] });
            }
            return entries;
        }

        static bool Install(string source, string mod, string laneRoot, string target, string active,
            string index, List<Entry> entries)
        {
            Directory.CreateDirectory(laneRoot);
            string staging = Path.Combine(laneRoot, Guid.NewGuid().ToString("N").Substring(0, 12) + ".tmp");
            Directory.CreateDirectory(staging);
            try
            {
                foreach (var entry in entries)
                {
                    string input = Inside(source, entry.Relative + ".koefile");
                    string output = Inside(staging, entry.Relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    File.Copy(input, output);
                    if (Checksum(output) != entry.Digest)
                        throw new InvalidDataException("Invalid packaged file: " + entry.Relative);
                }
                CarryOptions(mod, laneRoot, staging, active);
                File.Copy(index, Path.Combine(staging, Index));
                try
                {
                    Directory.Move(staging, target);
                    return true;
                }
                catch (IOException)
                {
                    if (!Directory.Exists(target)) throw;
                    return false;
                }
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }

        static string FindOptionsSource(string mod, string laneRoot, string active)
        {
            if (File.Exists(active))
            {
                string previous = File.ReadAllText(active).Trim();
                if (IsDigest(previous))
                {
                    string previousOptions = Path.Combine(laneRoot, previous.Substring(0, 16), Options);
                    if (File.Exists(previousOptions)) return previousOptions;
                }
            }
            return Path.Combine(mod, Options);
        }

        static void CarryOptions(string mod, string laneRoot, string staging, string active)
        {
            string source = FindOptionsSource(mod, laneRoot, active);
            if (!File.Exists(source)) return;
            string target = Path.Combine(staging, Options);
            WriteAtomically(target, temporary => File.Copy(source, temporary));
        }

        static string Inside(string root, string relative)
        {
            if (Path.IsPathRooted(relative) || relative.Contains("\\") || relative.Contains(":"))
                throw new InvalidDataException("Invalid packaged path.");
            foreach (string part in relative.Split('/'))
                if (part.Length == 0 || part == "." || part == "..")
                    throw new InvalidDataException("Invalid packaged path.");
            return Path.Combine(root, relative);
        }

        static bool IsDigest(string value)
        {
            if (value.Length != 64) return false;
            foreach (char digit in value)
                if (!(digit >= '0' && digit <= '9') && !(digit >= 'a' && digit <= 'f')) return false;
            return true;
        }

        static string Checksum(string path)
        {
            using (var hash = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
    }
}
