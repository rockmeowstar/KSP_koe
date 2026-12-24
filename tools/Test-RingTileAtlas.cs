using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using Koe.Rendering;

internal static class RingTileAtlasSmoke
{
    private const int TableWidth = 512;

    public static int Main(string[] arguments)
    {
        bool exportGpuFixture = arguments.Length > 0 && arguments[0] == "--gpu-fixture";
        for (int i = exportGpuFixture ? 1 : 0; i < arguments.Length; i++) Verify(arguments[i], exportGpuFixture);
        return 0;
    }

    private static void Verify(string path, bool exportGpuFixture)
    {
        var atlas = new RingTileAtlas(true, false);
        long bytes = 0;
        var encoding = new Stopwatch();
        using (var reader = Open(path))
        {
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                int width = reader.ReadInt32(), height = reader.ReadInt32();
                var data = reader.ReadBytes(checked(width * height * 4));
                encoding.Start();
                atlas.AddMip(width, height, data);
                encoding.Stop();
                bytes += data.Length;
            }
        }

        int atlasWidth, atlasHeight, tableHeight;
        var tiles = atlas.PackTiles(1024, 1024, out atlasWidth, out atlasHeight);
        var pages = atlas.PackPages(TableWidth, 1024, out tableHeight);
        if (exportGpuFixture)
        {
            using (var writer = new BinaryWriter(File.Create(path + ".atlas")))
            {
                writer.Write(atlasWidth);
                writer.Write(atlasHeight);
                writer.Write(TableWidth);
                writer.Write(tableHeight);
                writer.Write(atlas.Levels.Count);
                foreach (var mip in atlas.Levels)
                {
                    writer.Write(mip.Width);
                    writer.Write(mip.Height);
                    writer.Write(mip.FirstPage);
                }
                writer.Write(tiles);
                foreach (ushort index in pages) writer.Write(index);
            }
        }
        long compared = 0;
        using (var reader = Open(path))
        {
            if (reader.ReadInt32() != atlas.Levels.Count) throw new InvalidDataException("Mip count changed.");
            foreach (var mip in atlas.Levels)
            {
                if (reader.ReadInt32() != mip.Width || reader.ReadInt32() != mip.Height)
                    throw new InvalidDataException("Mip headers changed.");
                byte[] original = reader.ReadBytes(checked(mip.Width * mip.Height * 4));
                compared += VerifyPages(mip, original, tiles, atlasWidth, pages);
            }
        }
        long resident = tiles.LongLength + pages.LongLength * sizeof(ushort);
        Console.WriteLine("{0}: {1} RGBA texels checked, {2} mips, {3} unique tiles, {4} indexed pages, " +
            "baseline {5:F3} MiB, atlas {6:F3} MiB ({7:F2}% smaller), encoded in {8:F1} ms", Path.GetFileNameWithoutExtension(path),
            compared, atlas.Levels.Count, atlas.TileCount, atlas.PageCount, bytes / 1048576.0, resident / 1048576.0,
            100.0 * (bytes - resident) / bytes, encoding.Elapsed.TotalMilliseconds);
    }

    private static BinaryReader Open(string path)
    {
        return new BinaryReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
    }

    private static long VerifyPages(RingTileAtlas.Mip mip, byte[] original, byte[] tiles, int atlasWidth, ushort[] pages)
    {
        const int size = RingTileAtlas.TileSize;
        const int padded = RingTileAtlas.PaddedSize;
        int columns = atlasWidth / padded;
        long compared = 0;
        for (int y = 0; y < mip.Height; y += size)
        for (int x = 0; x < mip.Width; x += size)
        {
            int index = mip.FirstPage + y / size * mip.Columns + x / size;
            int atlasX = pages[index] % columns * padded;
            int atlasY = pages[index] / columns * padded;
            for (int row = 0; row < padded; row++)
            for (int col = 0; col < padded; col++)
            {
                int sourceX = (x + col - 1 + mip.Width) % mip.Width;
                int sourceY = Math.Max(0, Math.Min(y + row - 1, mip.Height - 1));
                int expected = (sourceY * mip.Width + sourceX) * 4;
                int actual = ((atlasY + row) * atlasWidth + atlasX + col) * 4;
                for (int i = 0; i < 4; i++)
                    if (tiles[actual + i] != original[expected + i])
                        throw new InvalidDataException("Atlas changed a source texel or border.");
                compared++;
            }
        }
        return compared;
    }
}
