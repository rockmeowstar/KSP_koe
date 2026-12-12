using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Koe.Distribution
{
    sealed class RuntimeFiles
    {
        const string Index = "files.tsv";
        const string Options = "PluginData/options.cfg";
        public readonly List<string> Plugins = new List<string>();

        sealed class Entry
        {
            public string Relative;
            public string Digest;
        }

        public static RuntimeFiles Open(string mod, string game, string lane)
        {
            string source = Path.Combine(mod, "PluginData", "Runtimes", lane);
            string index = Path.Combine(source, Index);
            string digest = Checksum(index);
            string laneRoot = Path.Combine(Path.GetFullPath(game), "KOE-cache", lane == "1.12.5" ? "stock" : "retooled");
            string target = Path.Combine(laneRoot, digest.Substring(0, 16));
            string active = Path.Combine(laneRoot, "active.txt");
            var entries = ReadIndex(index, target);
            if (!File.Exists(Path.Combine(target, Index)))
                Install(source, mod, laneRoot, target, active, index, entries);
            if (Checksum(Path.Combine(target, Index)) != digest)
                throw new InvalidDataException("The installed runtime index differs from the package.");

            var files = new RuntimeFiles();
            ShareStockAssets(mod, target, lane == "1.12.5" ? entries : null);
            foreach (var entry in entries)
            {
                if (!entry.Relative.StartsWith("Plugins/", StringComparison.Ordinal) ||
                    !entry.Relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                string path = Inside(target, entry.Relative);
                if (Checksum(path) != entry.Digest)
                    throw new InvalidDataException("Invalid cached plugin: " + entry.Relative);
                files.Plugins.Add(path);
            }
            File.WriteAllText(active, digest);
            return files;
        }

        static void ShareStockAssets(string mod, string target, List<Entry> entries)
        {
            string marker = Path.Combine(mod, "PluginData", "stock-runtime-assets.tsv");
            if (entries == null)
            {
                if (!File.Exists(marker)) return;
                foreach (var previous in ReadIndex(marker, mod))
                {
                    if (!IsStockAsset(previous.Relative)) continue;
                    string path = Inside(mod, previous.Relative);
                    if (File.Exists(path) && Checksum(path) == previous.Digest) File.Delete(path);
                }
                File.Delete(marker);
                return;
            }

            var tracked = File.Exists(marker) ? ReadIndex(marker, mod) : new List<Entry>();
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in tracked) existing.Add(path.Relative);
            var written = new List<string>();
            foreach (var entry in entries)
            {
                if (!IsStockAsset(entry.Relative)) continue;
                string path = Inside(mod, entry.Relative);
                if (File.Exists(path)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(Inside(target, entry.Relative), path);
                if (existing.Add(entry.Relative)) written.Add(entry.Digest + "\t" + entry.Relative);
            }
            if (written.Count != 0) File.AppendAllLines(marker, written);
        }

        static bool IsStockAsset(string path)
        {
            return (path.StartsWith("PluginData/Parallax/", StringComparison.Ordinal) &&
                    path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) ||
                string.Equals(path, "PluginData/RingTiles/KOE.SharedTextureTiles.dll.bin", StringComparison.Ordinal);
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

        static void Install(string source, string mod, string laneRoot, string target, string active,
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
                try { Directory.Move(staging, target); }
                catch (IOException)
                {
                    if (!File.Exists(Path.Combine(target, Index))) throw;
                }
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }

        static void CarryOptions(string mod, string laneRoot, string staging, string active)
        {
            string source = Path.Combine(mod, Options);
            if (File.Exists(active))
            {
                string previous = File.ReadAllText(active).Trim();
                if (IsDigest(previous))
                {
                    string previousOptions = Path.Combine(laneRoot, previous.Substring(0, 16), Options);
                    if (File.Exists(previousOptions)) source = previousOptions;
                }
            }
            if (!File.Exists(source)) return;
            string target = Path.Combine(staging, Options);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(source, target, true);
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
