#include "RingTileSampling.hlsl"
Texture2D<float4> tiles : register(t0);
Texture2D<uint> pages : register(t1);
SamplerState bilinear : register(s0);

cbuffer Parameters : register(b0)
{
    uint2 atlasSize;
    uint pageWidth;
    uint mipCount;
    uint4 mipTable[16];
};

float4 main(float2 uv : TEXCOORD0) : SV_Target
{
    float lod = KoeRingMipLevel(tiles, bilinear, uv, atlasSize, mipTable[0].xy, 0.0, mipCount);
    uint lower = uint(lod);
    uint upper = min(lower + 1u, mipCount - 1u);
    float2 addressed = float2(frac(uv.x), saturate(uv.y));
    float4 a = KoeRingSampleMip(tiles, bilinear, pages, atlasSize, pageWidth,
                               mipTable[lower].xy, mipTable[lower].z, addressed);
    float4 b = KoeRingSampleMip(tiles, bilinear, pages, atlasSize, pageWidth,
                               mipTable[upper].xy, mipTable[upper].z, addressed);
    return lerp(a, b, frac(lod));
}
