using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
#if !KOE_STOCK_RESIDENCY
using KSPTextureLoader;
#endif
using UnityEngine;
using UnityEngine.Experimental.Rendering;

internal sealed class StockScaledTextureDefinition
{
    internal readonly string Name, Source, Hash;
    internal readonly int Width, Height, Mips, Length, Format;
    internal readonly long Offset;
    internal readonly string[] Bindings;
    internal readonly bool IsGasGiant;

    StockScaledTextureDefinition(string line)
    {
        string[] fields = line.Split('\t');
        if (fields.Length != 10)
            throw new InvalidDataException("Invalid stock texture index entry");
        Name = fields[0];
        Source = fields[1];
        Offset = long.Parse(fields[2], CultureInfo.InvariantCulture);
        Length = int.Parse(fields[3], CultureInfo.InvariantCulture);
        Hash = fields[4];
        Width = int.Parse(fields[5], CultureInfo.InvariantCulture);
        Height = int.Parse(fields[6], CultureInfo.InvariantCulture);
        Mips = int.Parse(fields[7], CultureInfo.InvariantCulture);
        Format = int.Parse(fields[8], CultureInfo.InvariantCulture);
        Bindings = fields[9].Split('|');
        IsGasGiant = Bindings.All(binding => binding.StartsWith("Jool.", StringComparison.Ordinal));
    }

    internal static StockScaledTextureDefinition[] Load(string path)
    {
        var entries = File.ReadLines(path).Where(line => line.Length != 0)
            .Select(line => new StockScaledTextureDefinition(line)).ToArray();
        if (entries.Length == 0)
            throw new InvalidDataException("Stock texture index is empty");
        return entries;
    }

    internal bool Matches(Texture2D texture)
    {
        return texture != null && texture.name == Name && texture.width == Width && texture.height == Height &&
               texture.mipmapCount == Mips && texture.format == (TextureFormat)Format;
    }

#if !KOE_STOCK_RESIDENCY
    internal TextureLoadTask<Texture2D> RequestGpuOnly(StockTextureSampler sampler, string packedRgba,
                                                       out GraphicsFormat expectedFormat)
    {
        return RequestGpuOnly(Source, Width, Height, Mips, Format, Offset, Length, sampler.GraphicsFormat,
                              packedRgba, out expectedFormat);
    }

    internal static TextureLoadTask<Texture2D> RequestGpuOnly(string source, int width, int height,
        int mips, int formatCode, long offset, int byteLength, GraphicsFormat originalFormat,
        string packedRgba, out GraphicsFormat expectedFormat)
    {
        if (Path.GetFileName(source) != source || !source.EndsWith(".assets.resS", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid stock texture source");
        bool expanded = formatCode == (int)TextureFormat.RGB24 && !string.IsNullOrEmpty(packedRgba);
        var format = expanded ? TextureFormat.RGBA32 : (TextureFormat)formatCode;
        bool linear = !GraphicsFormatUtility.IsSRGBFormat(originalFormat);
        expectedFormat = expanded ? GraphicsFormatUtility.GetGraphicsFormat(format, !linear) : originalFormat;
        long length = expanded ? (long)width * height * 4 : byteLength;
        if (expanded && new FileInfo(packedRgba).Length != length)
            throw new InvalidDataException("Expanded RGB24 payload length mismatch");
        var config = new Texture2DConfig
        {
            Width = width, Height = height, MipCount = mips, Format = (ExtendedTextureFormat)format,
            Linear = linear, Readable = false
        };
        string path = expanded ? packedRgba : Path.Combine(DataRoot, source);
        return TextureLoader.LoadOwnedTexture2D(config, path, expanded ? 0 : offset, length);
    }
#endif

    internal Task<byte[]> Read(CancellationToken cancellation)
    {
        return StockScaledTextureSource.Read(DataRoot, Source, Offset, Length, Hash, cancellation);
    }

    internal static string DataRoot
    {
        get { return StockScaledTextureSource.DataRoot(Application.dataPath, Application.platform == RuntimePlatform.OSXPlayer); }
    }

    internal Texture2D Rebuild(StockTextureSampler sampler, byte[] bytes)
    {
        var texture = new Texture2D(Width, Height, (TextureFormat)Format, Mips,
                                    !GraphicsFormatUtility.IsSRGBFormat(sampler.GraphicsFormat));
        try
        {
            texture.name = Name;
            sampler.Apply(texture);
            texture.LoadRawTextureData(bytes);
            texture.Apply(false, true);
            if (texture.graphicsFormat != sampler.GraphicsFormat || texture.isReadable || texture.mipmapCount != Mips)
                throw new InvalidDataException("Recreated stock texture differs: " + Name);
            return texture;
        }
        catch
        {
            UnityEngine.Object.Destroy(texture);
            throw;
        }
    }
}

internal struct StockTextureSampler
{
    internal readonly GraphicsFormat GraphicsFormat;
    readonly FilterMode filter;
    readonly int anisotropy;
    readonly TextureWrapMode u, v, w;
    readonly float bias;

    internal StockTextureSampler(Texture texture)
    {
        GraphicsFormat = texture.graphicsFormat;
        filter = texture.filterMode;
        anisotropy = texture.anisoLevel;
        u = texture.wrapModeU;
        v = texture.wrapModeV;
        w = texture.wrapModeW;
        bias = texture.mipMapBias;
    }

    internal void Apply(Texture texture)
    {
        texture.filterMode = filter;
        texture.anisoLevel = anisotropy;
        texture.wrapModeU = u;
        texture.wrapModeV = v;
        texture.wrapModeW = w;
        texture.mipMapBias = bias;
    }
}
