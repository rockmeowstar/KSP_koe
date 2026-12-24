// SPDX-License-Identifier: MIT
// Portable shadow-bank prototype with a fixed fixture bias to exercise both vertex attributes.
cbuffer ShadowTransforms : register(b0)
{
    float4x4 ClipFromObject[24];
};

#if defined(KOE_PORTABLE_SPIRV)
#define KOE_VERTEX_LOCATION(index) [[vk::location(index)]]
#else
#define KOE_VERTEX_LOCATION(index)
#endif

struct ShadowVertex
{
    KOE_VERTEX_LOCATION(0) float3 position : POSITION;
    KOE_VERTEX_LOCATION(1) float3 normal : NORMAL;
#if defined(KOE_SHADOW_BATCH)
    KOE_VERTEX_LOCATION(2) uint objectIndex : TEXCOORD0;
#endif
};

float4 Vert(ShadowVertex vertex) : SV_Position
{
#if defined(KOE_SHADOW_BATCH)
    uint index = vertex.objectIndex;
#else
    uint index = 0;
#endif
    float3 biased = vertex.position + vertex.normal * (1.0 / 64.0);
    return mul(ClipFromObject[index], float4(biased, 1.0));
}
