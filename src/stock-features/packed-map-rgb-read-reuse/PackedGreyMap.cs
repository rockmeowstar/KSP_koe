using System;
using System.Runtime.CompilerServices;

public sealed class PackedGreyMap
{
    const int Shift = 4;
    const int Side = 1 << Shift;
    const int Mask = Side - 1;
    readonly int widthShift, widthMask, columns;
    readonly ulong[] tiles;
    readonly byte[] deltas;

    PackedGreyMap(int widthShift, int length, ulong[] tiles, byte[] deltas)
    {
        this.widthShift = widthShift;
        widthMask = (1 << widthShift) - 1;
        columns = 1 << (widthShift - Shift);
        Length = length;
        this.tiles = tiles;
        this.deltas = deltas;
    }

    public int Length { get; private set; }
    public long PackedBytes { get { return (long)tiles.Length * sizeof(ulong) + deltas.Length; } }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Read(int index)
    {
        if ((uint)index >= (uint)Length) throw new IndexOutOfRangeException();
        int x = index & widthMask;
        int y = index >> widthShift;
        ulong tile = tiles[(y >> Shift) * columns + (x >> Shift)];
        int basis = (byte)tile;
        int bits = (int)((tile >> 8) & 15);
        if (bits == 0) return (byte)basis;
        int bit = (((y & Mask) << Shift) + (x & Mask)) * bits;
        int offset = (int)(tile >> 12) + (bit >> 3);
        int word = deltas[offset] | deltas[offset + 1] << 8;
        return (byte)(basis + ((word >> (bit & 7)) & ((1 << bits) - 1)));
    }

    public byte[] Expand()
    {
        var raw = new byte[Length];
        for (int i = 0; i < raw.Length; i++)
            raw[i] = Read(i);
        return raw;
    }

    public static PackedGreyMap Pack(byte[] raw, int width, int height)
    {
        if (raw == null || width < Side || height < Side || (width & (width - 1)) != 0 ||
            (height & Mask) != 0 || (long)width * height != raw.Length) return null;
        var directory = new ulong[(width >> Shift) * (height >> Shift)];
        if ((long)directory.Length * sizeof(ulong) >= raw.Length) return null;
        int widthShift = 0;
        for (int axis = width; axis > 1; axis >>= 1) widthShift++;
        int tile = 0, payload = 0;
        for (int y = 0; y < height; y += Side)
            for (int x = 0; x < width; x += Side)
            {
                int min = 255, max = 0;
                for (int row = y; row < y + Side; row++)
                {
                    int start = row * width + x;
                    for (int index = start; index < start + Side; index++)
                    {
                        byte sample = raw[index];
                        if (sample < min) min = sample;
                        if (sample > max) max = sample;
                    }
                }
                int range = max - min;
                int bits = 0;
                while ((1 << bits) <= range) bits++;
                directory[tile++] = (ulong)payload << 12 | (uint)(bits << 8 | min);
                payload = checked(payload + ((Side * Side * bits) >> 3));
            }
        if (payload + 1L + (long)directory.Length * sizeof(ulong) >= raw.Length) return null;

        var packed = new byte[payload + 1];
        tile = 0;
        for (int y = 0; y < height; y += Side)
            for (int x = 0; x < width; x += Side)
            {
                ulong header = directory[tile++];
                int bits = (int)((header >> 8) & 15);
                if (bits == 0) continue;
                int min = (byte)header, offset = (int)(header >> 12), bit = 0;
                for (int row = y; row < y + Side; row++)
                {
                    int start = row * width + x;
                    for (int index = start; index < start + Side; index++, bit += bits)
                    {
                        int value = (raw[index] - min) << (bit & 7);
                        int at = offset + (bit >> 3);
                        packed[at] |= (byte)value;
                        packed[at + 1] |= (byte)(value >> 8);
                    }
                }
            }
        return new PackedGreyMap(widthShift, raw.Length, directory, packed);
    }
}
