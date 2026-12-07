using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// The D3D11 DLL owns content matching. The managed side can narrow its two
// catalogs by digest; it never vetoes installation because of a mod name.
public static class KoeStockTextureCatalogAdmission
{
    const string Prefix = "[KOE Texture Admission] ";
    const string EmptyCatalogShape = "16385\t1\t1\t71\t";
    static readonly List<string> generated = new List<string>();
    static string folder;
    static HashSet<string> excluded;

    public static string CatalogPath(string directory, string name)
    {
        var source = Path.Combine(directory, name);
        var policy = Path.Combine(directory, "texture-cache-blacklist.txt");
        if (excluded == null)
        {
            excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(policy))
            {
                try
                {
                    int legacy;
                    excluded = Parse(File.ReadLines(policy), out legacy);
                    string lineage = Path.Combine(directory, "stock-mip-lineage.tsv");
                    if (excluded.Count != 0 && File.Exists(lineage))
                        AddMipRelatives(excluded, File.ReadLines(lineage));
                    if (legacy != 0)
                        Debug.LogWarning(Prefix + "Ignored " + legacy + " entries without an exact sha256: identity.");
                }
                catch (Exception error)
                {
                    if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                    Debug.LogWarning(Prefix + "Unable to read exclusions: " + error.Message);
                }
            }
        }
        if (excluded.Count == 0)
            return source;

        int rejected;
        var filtered = Filter(File.ReadLines(source), excluded, out rejected);
        if (rejected == 0)
            return source;
        if (folder == null)
        {
            folder = Path.Combine(Path.GetFullPath(KSPUtil.ApplicationRootPath), "KerbalOverEngineering-cache");
            Directory.CreateDirectory(folder);
        }
        var output = Path.Combine(folder, "texture-admission-" + Guid.NewGuid().ToString("N") + ".tsv");
        generated.Add(output);
        File.WriteAllLines(output, filtered);
        Debug.Log(Prefix + name + ": rejected " + rejected + " exact identities");
        return output;
    }

    public static void Cleanup()
    {
        // Native preparation reads both catalogs synchronously during Awake.
        foreach (var path in generated)
        {
            try { File.Delete(path); }
            catch (IOException error) { Debug.LogWarning(Prefix + error.Message); }
            catch (UnauthorizedAccessException error) { Debug.LogWarning(Prefix + error.Message); }
        }
        generated.Clear();
    }

    internal static HashSet<string> Parse(IEnumerable<string> lines, out int legacy)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        legacy = 0;
        foreach (string raw in lines)
        {
            string row = raw.Trim();
            if (row.Length == 0 || row.StartsWith("#", StringComparison.Ordinal))
                continue;
            string digest = row.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ?
                row.Substring(7).Trim() : "";
            if (IsDigest(digest))
                result.Add(digest);
            else
                legacy++;
        }
        return result;
    }

    internal static List<string> Filter(IEnumerable<string> lines, HashSet<string> excludes, out int rejected)
    {
        var filtered = new List<string>();
        rejected = 0;
        foreach (string line in lines)
        {
            int tab = line.LastIndexOf('\t');
            if (tab >= 0 && excludes.Contains(line.Substring(tab + 1)))
                rejected++;
            else
                filtered.Add(line);
        }
        // NativeTextureCatalog requires at least one row. D3D11 rejects widths
        // above 16384, so this shape cannot match a valid texture allocation.
        if (filtered.Count == 0)
            filtered.Add(EmptyCatalogShape + new string('0', 64));
        return filtered;
    }

    internal static void AddMipRelatives(HashSet<string> excludes, IEnumerable<string> lines)
    {
        var edges = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines)
        {
            var digests = line.Split('\t');
            if (digests.Length != 2 || !IsDigest(digests[0]) || !IsDigest(digests[1]))
                throw new InvalidDataException("Expected two exact SHA-256 identities in stock-mip-lineage.tsv");
            Join(edges, digests[0], digests[1]);
            Join(edges, digests[1], digests[0]);
        }
        var pending = new Queue<string>(excludes);
        while (pending.Count != 0)
        {
            List<string> neighbors;
            if (!edges.TryGetValue(pending.Dequeue(), out neighbors))
                continue;
            foreach (var neighbor in neighbors)
                if (excludes.Add(neighbor))
                    pending.Enqueue(neighbor);
        }
    }

    static void Join(Dictionary<string, List<string>> edges, string from, string to)
    {
        List<string> list;
        if (!edges.TryGetValue(from, out list))
        {
            list = new List<string>();
            edges.Add(from, list);
        }
        list.Add(to);
    }

    static bool IsDigest(string digest)
    {
        if (digest.Length != 64)
            return false;
        foreach (char character in digest)
            if (!((character >= '0' && character <= '9') ||
                (character >= 'a' && character <= 'f') || (character >= 'A' && character <= 'F')))
                return false;
        return true;
    }
}
