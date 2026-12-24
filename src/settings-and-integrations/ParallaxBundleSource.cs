using System;
using System.IO;
using System.Security.Cryptography;

// Reads the original UnityFS blocks and applies only reviewed Texture2D metadata edits.
internal sealed class ParallaxBundleSource
{
    sealed class Block
    {
        internal long Disk, Raw;
        internal int Length, Packed;
        internal bool Compressed;
        internal int[] Edits;
        internal byte[] Checksum;
    }

    internal sealed class BlockBuffers
    {
        internal byte[] Packed = new byte[0];
        internal byte[] Decoded = new byte[0];

        internal static void Ensure(ref byte[] buffer, int required)
        {
            if (buffer.Length < required)
                buffer = new byte[Math.Max(required, buffer.Length * 2)];
        }
    }

    readonly Block[] blocks;
    readonly long size, prefixLength, revisedSize;
    readonly byte[] prefixHash, revisedPrefix;
    readonly string recipe;
    internal readonly string Path;

    internal ParallaxBundleSource(string path, string recipe)
    {
        Path = path;
        this.recipe = recipe;
        using (var reader = new BinaryReader(File.OpenRead(recipe)))
        {
            size = reader.ReadInt64();
            prefixLength = reader.ReadInt64();
            prefixHash = reader.ReadBytes(32);
            revisedPrefix = reader.ReadBytes(Count(reader, 2 * 1024 * 1024));
            blocks = new Block[Count(reader, 100000)];
            long raw = 0, disk = prefixLength;
            for (int i = 0; i < blocks.Length; i++)
            {
                var block = new Block { Disk = disk, Raw = raw, Length = Count(reader, 1024 * 1024),
                    Packed = Count(reader, 1024 * 1024), Compressed = reader.ReadUInt16() == 3 };
                if (block.Length == 0 || block.Packed == 0 || !block.Compressed && block.Length != block.Packed)
                    throw new InvalidDataException("Invalid Parallax bundle block size: " + recipe);
                blocks[i] = block;
                raw += block.Length;
                disk += block.Packed;
            }
            int edits = Count(reader, blocks.Length);
            for (int i = 0; i < edits; i++)
            {
                var block = blocks[reader.ReadInt32()];
                block.Edits = new int[Count(reader, block.Length)];
                block.Checksum = reader.ReadBytes(32);
                for (int j = 0; j < block.Edits.Length; j++)
                    block.Edits[j] = reader.ReadInt32();
            }
            if (disk != size || reader.BaseStream.Position != reader.BaseStream.Length ||
                prefixLength < 1 || prefixLength > 2 * 1024 * 1024)
                throw new InvalidDataException("Invalid bundle index: " + recipe);
            revisedSize = revisedPrefix.Length;
            foreach (var block in blocks)
                revisedSize += block.Edits == null ? block.Packed : block.Length;
        }
    }

    static int Count(BinaryReader reader, int limit)
    {
        int count = reader.ReadInt32();
        if (count < 1 || count > limit) throw new InvalidDataException("Invalid bundle index count");
        return count;
    }

    internal void Verify(bool verifyEdits)
    {
        using (var input = File.OpenRead(Path))
        using (var sha = SHA256.Create())
        {
            var prefix = new byte[(int)prefixLength];
            ReadAt(input, 0, prefix, prefix.Length);
            if (input.Length != size || !Matches(sha.ComputeHash(prefix), prefixHash))
                throw new InvalidDataException("Parallax bundle layout differs: " + Path);
            if (!verifyEdits) return;
            var buffers = new BlockBuffers();
            foreach (var block in blocks)
            {
                if (block.Edits == null) continue;
                BlockBuffers.Ensure(ref buffers.Packed, block.Packed);
                ReadAt(input, block.Disk, buffers.Packed, block.Packed);
                if (!Matches(sha.ComputeHash(buffers.Packed, 0, block.Packed), block.Checksum))
                    throw new InvalidDataException("Parallax bundle metadata differs: " + Path);
            }
        }
    }

    internal string PrepareFile(string cache)
    {
        string fingerprint;
        using (var index = File.OpenRead(recipe))
        using (var sha = SHA256.Create())
            fingerprint = BitConverter.ToString(sha.ComputeHash(index)).Replace("-", "");
        string name = System.IO.Path.GetFileNameWithoutExtension(Path);
        var cached = System.IO.Path.Combine(cache, name + ".unity3d");
        var stamp = cached + ".source";
        string version = fingerprint + ":" + File.GetLastWriteTimeUtc(Path).Ticks;
        if (File.Exists(stamp) && File.ReadAllText(stamp) == version && File.Exists(cached) &&
            new FileInfo(cached).Length == revisedSize)
            return cached;
        var temporary = cached + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var original = File.OpenRead(Path))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 1024 * 1024, FileOptions.SequentialScan))
            {
                output.Write(revisedPrefix, 0, revisedPrefix.Length);
                var buffer = new byte[1024 * 1024];
                var buffers = new BlockBuffers();
                for (int i = 0; i < blocks.Length;)
                {
                    var block = blocks[i++];
                    if (block.Edits != null)
                    {
                        var decoded = Decode(original, block, buffers);
                        foreach (int edit in block.Edits) decoded[edit] = 0;
                        output.Write(decoded, 0, block.Length);
                        continue;
                    }
                    long length = block.Packed;
                    while (i < blocks.Length && blocks[i].Edits == null) length += blocks[i++].Packed;
                    original.Position = block.Disk;
                    while (length > 0)
                    {
                        int count = (int)Math.Min(length, buffer.Length);
                        ReadExactly(original, buffer, 0, count);
                        output.Write(buffer, 0, count);
                        length -= count;
                    }
                }
            }
            if (File.Exists(cached)) File.Replace(temporary, cached, null);
            else File.Move(temporary, cached);
            File.WriteAllText(stamp, version);
            return cached;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal void CopyRange(Stream input, long rawOffset, byte[] destination, BlockBuffers buffers)
    {
        int at = Find(rawOffset);
        int received = 0;
        while (received < destination.Length && at < blocks.Length)
        {
            var block = blocks[at++];
            int start = (int)(rawOffset - block.Raw);
            int count = Math.Min(block.Length - start, destination.Length - received);
            if (block.Compressed)
                Buffer.BlockCopy(Decode(input, block, buffers), start, destination, received, count);
            else
            {
                input.Position = block.Disk + start;
                ReadExactly(input, destination, received, count);
            }
            received += count;
            rawOffset += count;
        }
        if (received != destination.Length) throw new EndOfStreamException(Path);
    }

    int Find(long position)
    {
        int low = 0, high = blocks.Length;
        while (low + 1 < high)
        {
            int mid = (low + high) >> 1;
            if (position < blocks[mid].Raw) high = mid;
            else low = mid;
        }
        return low;
    }

    static byte[] Decode(Stream input, Block block, BlockBuffers buffers)
    {
        BlockBuffers.Ensure(ref buffers.Packed, block.Packed);
        var packed = buffers.Packed;
        ReadAt(input, block.Disk, packed, block.Packed);
        if (!block.Compressed) return packed;
        BlockBuffers.Ensure(ref buffers.Decoded, block.Length);
        var output = buffers.Decoded;
        int source = 0, target = 0;
        while (source < block.Packed)
        {
            int token = packed[source++];
            int literals = Extend(packed, ref source, token >> 4, block.Packed);
            if (literals > block.Packed - source || literals > block.Length - target)
                throw new InvalidDataException("Invalid LZ4 literals");
            Buffer.BlockCopy(packed, source, output, target, literals);
            source += literals;
            target += literals;
            if (source == block.Packed) break;
            if (block.Packed - source < 2)
                throw new InvalidDataException("Truncated LZ4 match distance");
            int distance = packed[source] | (packed[source + 1] << 8);
            source += 2;
            int length = Extend(packed, ref source, token & 15, block.Packed) + 4;
            int match = target - distance;
            if (distance == 0 || match < 0 || length > block.Length - target)
                throw new InvalidDataException("Invalid LZ4 match");
            if (length <= distance) Buffer.BlockCopy(output, match, output, target, length);
            else
            {
                Buffer.BlockCopy(output, match, output, target, distance);
                for (int written = distance; written < length; written *= 2)
                    Buffer.BlockCopy(output, target, output, target + written, Math.Min(written, length - written));
            }
            target += length;
        }
        if (target != block.Length) throw new InvalidDataException("Invalid LZ4 block length");
        return output;
    }

    static int Extend(byte[] packed, ref int at, int length, int limit)
    {
        if (length != 15) return length;
        int next;
        do
        {
            if (at == limit) throw new InvalidDataException("Truncated LZ4 length");
            next = packed[at++];
            length += next;
        }
        while (next == 255);
        return length;
    }

    internal static void ReadAt(Stream input, long offset, byte[] buffer, int count)
    {
        input.Position = offset;
        ReadExactly(input, buffer, 0, count);
    }

    static void ReadExactly(Stream input, byte[] buffer, int start, int count)
    {
        int end = start + count;
        while (start != end)
        {
            int received = input.Read(buffer, start, end - start);
            if (received == 0) throw new EndOfStreamException();
            start += received;
        }
    }

    static bool Matches(byte[] left, byte[] right)
    {
        if (left.Length != right.Length) return false;
        for (int i = 0; i < left.Length; i++)
            if (left[i] != right[i]) return false;
        return true;
    }
}
