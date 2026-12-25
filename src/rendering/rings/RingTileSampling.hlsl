// SPDX-License-Identifier: MIT
// The atlas holds the original texels and a one-texel border for each page.
// Pass clamped or wrapped UVs and compute derivatives from the original UVs.
#if defined(KOE_RING_TWO_CHANNEL_PAGES)
#define KOE_PAGE_TEXTURE Texture2D<float4>
#else
#define KOE_PAGE_TEXTURE Texture2D<uint>
#endif

float4 KoeRingSampleMip(Texture2D<float4> atlas, SamplerState bilinear, KOE_PAGE_TEXTURE pages,
                       uint2 atlasSize, uint pageWidth, uint2 mipSize, uint firstPage, float2 uv)
{
    const uint tileSize = 16u;
    const uint padded = 18u;
    uint columns = (mipSize.x + tileSize - 1u) / tileSize;
    float2 pixel = uv * mipSize;
    uint2 tile = min(uint2(pixel), mipSize - 1u) / tileSize;
    uint index = firstPage + tile.y * columns + tile.x;
#if defined(KOE_RING_TWO_CHANNEL_PAGES)
    uint2 halves = uint2(round(pages.Load(int3(index % pageWidth, index / pageWidth, 0)).rg * 255.0));
    uint page = halves.x | (halves.y << 8u);
#else
    uint page = pages.Load(int3(index % pageWidth, index / pageWidth, 0));
#endif
    uint atlasColumns = atlasSize.x / padded;
    uint2 base = uint2(page % atlasColumns, page / atlasColumns) * padded;
    return atlas.SampleLevel(bilinear, (base + 1u + pixel - tile * tileSize) / atlasSize, 0.0);
}

float KoeRingMipLevel(Texture2D<float4> atlas, SamplerState samplerState, float2 uv,
                      uint2 atlasSize, uint2 originalSize, float bias, uint mipCount)
{
    // Scale the gradients to the original texel footprint and let the driver choose the LOD.
    float2 referenceUv = uv * (float2(originalSize) / float2(atlasSize));
    float lod = atlas.CalculateLevelOfDetailUnclamped(samplerState, referenceUv);
    return clamp(lod + bias, 0.0, mipCount - 1u);
}
