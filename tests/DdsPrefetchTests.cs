using System;
using System.IO;
using System.Linq;
using DdsUploadFix;

static class DdsPrefetchTests
{
    const int KiB = 1024;

    static void Check(bool passed, string message)
    {
        if (!passed)
            throw new InvalidOperationException(message);
    }

    static byte[] Fixture(int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    static void CheckReads(string folder)
    {
        var paths = new string[128];
        var contents = new byte[paths.Length][];
        for (int i = 0; i < paths.Length; i++)
        {
            paths[i] = Path.Combine(folder, i + ".dds");
            contents[i] = Fixture((i % 12) * KiB, i);
            File.WriteAllBytes(paths[i], contents[i]);
        }

        const long budget = 8 * KiB;
        foreach (int workers in new[] { 1, 2, 8 })
        {
            using (var prefetch = new FilePrefetch(paths, budget, workers))
            {
                for (int i = 1; i < paths.Length; i += 2)
                    Check(prefetch.Read(paths[i]).SequenceEqual(contents[i]), "Skipped paths preserve file bytes: " + i);
                Check(prefetch.Read(paths[0]).SequenceEqual(contents[0]), "An out-of-order read falls back to the file");
                Check(prefetch.Read(paths[1]).SequenceEqual(contents[1]), "A repeated read falls back to the file");
                Check(prefetch.WaitForWorkers(5000), "Workers finish after the final file is requested");
                Check(prefetch.MaxReservedBytes <= budget, "Speculative reads stay within the given byte budget");
                Check(prefetch.PrefetchedFiles > 0 && prefetch.SynchronousReads > 0, "Both buffered and oversized files are covered");
            }
        }
    }

    static void CheckInvalidation(string folder)
    {
        string changed = Path.Combine(folder, "changed.dds");
        string removed = Path.Combine(folder, "removed.dds");
        string unlisted = Path.Combine(folder, "unlisted.dds");
        File.WriteAllBytes(changed, Fixture(KiB, 1));
        File.WriteAllBytes(removed, Fixture(KiB, 2));
        using (var prefetch = new FilePrefetch(new[] { changed, removed }, 4 * KiB, 2))
        {
            Check(prefetch.WaitForWorkers(5000), "Both speculative reads finish before files are altered");
            Check(prefetch.DiskReads == 2, "The files were read speculatively");
            byte[] replacement = Fixture(KiB, 3);
            File.WriteAllBytes(changed, replacement);
            File.SetLastWriteTimeUtc(changed, DateTime.UtcNow.AddMinutes(-5));
            Check(prefetch.Read(changed).SequenceEqual(replacement), "A same-length replacement returns its current bytes");
            File.Delete(removed);
            try
            {
                prefetch.Read(removed);
                throw new InvalidOperationException("A deleted file must report the regular read error");
            }
            catch (FileNotFoundException)
            {
            }

            File.WriteAllBytes(unlisted, replacement);
            Check(prefetch.Read(unlisted).SequenceEqual(replacement), "An unlisted path is read directly");
            Check(prefetch.DiscardedBytes == 2 * KiB, "Changed and removed files release their cached bytes");
        }
    }

    static void Main()
    {
        string folder = Path.Combine(Path.GetTempPath(), "koe-dds-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            CheckReads(folder);
            CheckInvalidation(folder);
            Console.WriteLine("DDS prefetch byte parity, worker completion, bounded reservations and stale-file fallback passed.");
        }
        finally
        {
            foreach (string path in Directory.GetFiles(folder))
                File.Delete(path);
            Directory.Delete(folder);
        }
    }
}
