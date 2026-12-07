using System;
using System.Runtime.CompilerServices;

public sealed class BiomePalette : IPackedRgbMap
{
    readonly int count;
    readonly int shift, laneMask, valueMask;
    readonly uint[] colors;
    readonly byte[] indices;

    BiomePalette(int count, int bits, uint[] colors, byte[] indices)
    {
        this.count = count;
        shift = bits == 1 ? 3 : bits == 2 ? 2 : bits == 4 ? 1 : 0;
        laneMask = (1 << shift) - 1;
        valueMask = (1 << bits) - 1;
        this.colors = colors;
        this.indices = indices;
    }

    public int RawBytes { get { return count * 3; } }
    public int PackedBytes { get { return indices.Length + colors.Length * sizeof(uint); } }
    public int Colors { get { return colors.Length; } }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Pixel(int pixel)
    {
        if ((uint)pixel >= (uint)count) throw new IndexOutOfRangeException();
        int lane = (pixel & laneMask) * (8 >> shift);
        return colors[(indices[pixel >> shift] >> lane) & valueMask];
    }

    public byte[] Expand()
    {
        var raw = new byte[RawBytes];
        for (int pixel = 0, index = 0; pixel < count; pixel++)
        {
            uint color = Pixel(pixel);
            raw[index++] = (byte)color;
            raw[index++] = (byte)(color >> 8);
            raw[index++] = (byte)(color >> 16);
        }
        return raw;
    }

    public sealed class Builder
    {
        readonly byte[] lookup = new byte[1 << 24];
        readonly uint[] colors = new uint[255];

        public BiomePalette Pack(byte[] rgb, bool compact)
        {
            if (rgb == null || rgb.Length < 1024 || rgb.Length % 3 != 0) return null;
            int paletteCount = 0;
            try
            {
                for (int i = 0; i < rgb.Length; i += 3)
                {
                    int color = Color(rgb, i);
                    if (lookup[color] != 0) continue;
                    if (paletteCount == colors.Length) return null;
                    colors[paletteCount++] = (uint)color;
                    lookup[color] = (byte)paletteCount;
                }

                var palette = new uint[paletteCount];
                Array.Copy(colors, palette, palette.Length);
                int count = rgb.Length / 3;
                int bits = !compact ? 8 : paletteCount <= 2 ? 1 : paletteCount <= 4 ? 2 : paletteCount <= 16 ? 4 : 8;
                int lanes = 8 / bits;
                var indices = new byte[(count + lanes - 1) / lanes];
                for (int pixel = 0, input = 0; pixel < count; )
                {
                    int output = 0;
                    int end = Math.Min(lanes, count - pixel);
                    for (int n = 0; n < end; n++, input += 3)
                        output |= (lookup[Color(rgb, input)] - 1) << (n * bits);
                    indices[pixel / lanes] = (byte)output;
                    pixel += lanes;
                }
                return new BiomePalette(count, bits, palette, indices);
            }
            finally
            {
                for (int i = 0; i < paletteCount; i++) lookup[colors[i]] = 0;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Color(byte[] rgb, int offset)
        {
            return rgb[offset] | rgb[offset + 1] << 8 | rgb[offset + 2] << 16;
        }
    }
}
