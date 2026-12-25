using System;
using System.Collections.Generic;

namespace Koe.Rendering
{
    internal sealed class RingTileAtlas
    {
        internal const int TileSize = 16;
        internal const int PaddedSize = TileSize + 2;
        private const int TexelBytes = 4;
        private const int RowBytes = PaddedSize * TexelBytes;

        internal struct Mip
        {
            internal readonly int Width, Height, Columns, FirstPage;
            internal Mip(int width, int height, int columns, int firstPage)
            {
                Width = width;
                Height = height;
                Columns = columns;
                FirstPage = firstPage;
            }
        }

        private readonly List<byte[]> tiles = new List<byte[]>();
        private readonly Dictionary<ulong, List<ushort>> buckets = new Dictionary<ulong, List<ushort>>();
        private readonly List<ushort> pages = new List<ushort>();
        private readonly List<Mip> levels = new List<Mip>();
        private readonly bool repeatX, repeatY;
        private readonly byte[] probe = new byte[PaddedSize * RowBytes];
        private readonly int[] edgeOffsets = new int[PaddedSize];

        internal RingTileAtlas(bool repeatX, bool repeatY)
        {
            this.repeatX = repeatX;
            this.repeatY = repeatY;
        }

        internal bool RepeatX { get { return repeatX; } }
        internal bool RepeatY { get { return repeatY; } }
        internal int TileCount { get { return tiles.Count; } }
        internal int PageCount { get { return pages.Count; } }
        internal IReadOnlyList<Mip> Levels { get { return levels; } }

        internal void AddMip(int width, int height, byte[] pixels)
        {
            if (width <= 0 || height <= 0 || pixels == null || (long)width * height * TexelBytes != pixels.Length)
                throw new ArgumentException("Expected a complete RGBA8 mip level.");
            if (levels.Count > 0)
            {
                var previous = levels[levels.Count - 1];
                if (previous.Width == 1 && previous.Height == 1 ||
                    width != Math.Max(1, previous.Width / 2) || height != Math.Max(1, previous.Height / 2))
                    throw new ArgumentException("Unexpected mip dimensions.");
            }
            int columns = (width + TileSize - 1) / TileSize;
            levels.Add(new Mip(width, height, columns, pages.Count));
            for (int y = 0; y < height; y += TileSize)
            for (int x = 0; x < width; x += TileSize)
                pages.Add(FindTile(x, y, width, height, pixels));
        }

        private ushort FindTile(int x, int y, int width, int height, byte[] pixels)
        {
            bool contiguous = x > 0 && x + TileSize < width;
            if (!contiguous)
                for (int col = 0; col < PaddedSize; col++)
                    edgeOffsets[col] = Address(x + col - 1, width, repeatX) * TexelBytes;
            for (int row = 0; row < PaddedSize; row++)
            {
                int sourceRow = Address(y + row - 1, height, repeatY) * width * TexelBytes;
                int target = row * RowBytes;
                if (contiguous)
                    Buffer.BlockCopy(pixels, sourceRow + (x - 1) * TexelBytes, probe, target, RowBytes);
                else
                    for (int col = 0; col < PaddedSize; col++)
                        Buffer.BlockCopy(pixels, sourceRow + edgeOffsets[col], probe, target + col * TexelBytes, TexelBytes);
            }
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < probe.Length; i += sizeof(ulong))
                hash = unchecked((hash ^ BitConverter.ToUInt64(probe, i)) * 1099511628211UL);
            List<ushort> candidates;
            if (buckets.TryGetValue(hash, out candidates))
            {
                foreach (ushort candidate in candidates)
                    if (Identical(tiles[candidate], probe)) return candidate;
            }
            else
            {
                candidates = new List<ushort>(1);
                buckets.Add(hash, candidates);
            }
            if (tiles.Count > ushort.MaxValue) throw new InvalidOperationException("The ring atlas exceeds UInt16 page indices.");
            ushort index = (ushort)tiles.Count;
            tiles.Add((byte[])probe.Clone());
            candidates.Add(index);
            return index;
        }

        internal byte[] PackTiles(int maxWidth, int maxHeight, out int width, out int height)
        {
            int columns = Math.Min(tiles.Count, maxWidth / PaddedSize);
            if (columns <= 0) throw new InvalidOperationException("No tiles fit the atlas.");
            int rows = (tiles.Count + columns - 1) / columns;
            width = columns * PaddedSize;
            height = rows * PaddedSize;
            if (height > maxHeight) throw new InvalidOperationException("The atlas exceeds the maximum texture height.");
            var output = new byte[checked(width * height * TexelBytes)];
            int stride = width * TexelBytes;
            for (int i = 0; i < tiles.Count; i++)
            {
                int start = i / columns * PaddedSize * stride + i % columns * RowBytes;
                for (int y = 0; y < PaddedSize; y++)
                    Buffer.BlockCopy(tiles[i], y * RowBytes, output, start + y * stride, RowBytes);
            }
            return output;
        }

        internal ushort[] PackPages(int width, int maxHeight, out int height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            height = (pages.Count + width - 1) / width;
            if (height > maxHeight) throw new InvalidOperationException("The page table exceeds the maximum texture height.");
            var output = new ushort[checked(width * height)];
            pages.CopyTo(output);
            return output;
        }

        private static int Address(int index, int size, bool repeat)
        {
            if (!repeat) return Math.Max(0, Math.Min(index, size - 1));
            int remainder = index % size;
            return remainder < 0 ? remainder + size : remainder;
        }

        private static bool Identical(byte[] first, byte[] second)
        {
            for (int i = 0; i < first.Length; i += sizeof(ulong))
                if (BitConverter.ToUInt64(first, i) != BitConverter.ToUInt64(second, i)) return false;
            return true;
        }
    }
}
