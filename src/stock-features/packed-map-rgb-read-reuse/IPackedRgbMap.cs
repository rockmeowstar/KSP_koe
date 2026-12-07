public interface IPackedRgbMap
{
    int RawBytes { get; }
    int PackedBytes { get; }
    uint Pixel(int index);
    byte[] Expand();
}
