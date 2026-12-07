using System;
using System.Runtime.CompilerServices;

internal sealed class PackedMapStorage
{
    readonly PackedGreyMap grey;
    readonly BiomePalette rgb;

    internal PackedMapStorage(PackedGreyMap grey, BiomePalette rgb)
    {
        this.grey = grey;
        this.rgb = rgb;
    }

    internal int Length { get { return grey == null ? rgb.RawBytes : grey.Length; } }
    internal long PackedBytes { get { return grey == null ? rgb.PackedBytes : grey.PackedBytes; } }

    internal byte[] Expand()
    {
        return grey == null ? rgb.Expand() : grey.Expand();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal byte Read(int index)
    {
        if (grey != null) return grey.Read(index);
        if ((uint)index >= (uint)rgb.RawBytes) throw new IndexOutOfRangeException();
        int pixel = index / 3;
        return (byte)(rgb.Pixel(pixel) >> ((index - pixel * 3) << 3));
    }
}
