using System.Collections.Generic;
using UnityEngine;

public static class AtlasBlend
{
    static readonly byte[] quantized = MakeQuantization();

    static byte[] MakeQuantization()
    {
        var table = new byte[256];
        for (int i = 0; i < table.Length; i++)
        {
            int tens = i / 10, remainder = i % 10;
            if (remainder > 5 || (remainder == 5 && (tens & 1) != 0)) tens++;
            table[i] = unchecked((byte)(tens * 10));
        }
        return table;
    }

    public static byte Quantize(byte value) { return quantized[value]; }

    public static CBTextureAtlasSO.CBTextureAtlasPoint Read(CBTextureAtlasSO map,
        int minX, int maxX, int minY, int maxY, double centerX, double centerY)
    {
        Color32 lowerLeft = map.GetPixelColor32(minX, minY);
        Color32 lowerRight = map.GetPixelColor32(maxX, minY);
        Color32 upperLeft = map.GetPixelColor32(minX, maxY);
        Color32 upperRight = map.GetPixelColor32(maxX, maxY);
        var result = new CBTextureAtlasSO.CBTextureAtlasPoint();
        float x0 = 1f - Mathf.Abs((float)centerX - minX);
        float x1 = 1f - Mathf.Abs((float)centerX - maxX);
        float y0 = 1f - Mathf.Abs((float)centerY - minY);
        float y1 = 1f - Mathf.Abs((float)centerY - maxY);
        Corner(result, lowerLeft, x0, y0);
        Corner(result, lowerRight, x1, y0);
        Corner(result, upperLeft, x0, y1);
        Corner(result, upperRight, x1, y1);

        var weights = result.TextureAtlasStrengths;
        float total = 0f;
        for (int i = 0; i < weights.Count; i++) total += weights[i];
        for (int i = 0; i < weights.Count; i++) weights[i] /= total;
        return result;
    }

    static void Corner(CBTextureAtlasSO.CBTextureAtlasPoint result, Color32 color, float x, float y)
    {
        Add(result.TextureAtlasIndices, result.TextureAtlasStrengths, quantized[color.r], (float)color.g, x, y);
        Add(result.TextureAtlasIndices, result.TextureAtlasStrengths, quantized[color.b], 255f - (float)color.g, x, y);
    }

    static void Add(List<int> indices, List<float> strengths, int material, float strength, float x, float y)
    {
        int index = indices.IndexOf(material);
        if (index >= 0) strengths[index] += strength * x * y;
        else
        {
            indices.Add(material);
            strengths.Add(0f + strength * x * y);
        }
    }
}
