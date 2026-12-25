// SPDX-License-Identifier: MIT
Shader "Hidden/KOE/RingReadback"
{
    Properties
    {
        _MainTex("Reference", 2D) = "white" {}
        _KoeTileAtlas("Tile atlas", 2D) = "white" {}
        _KoeTilePages("Page indices", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        #define KOE_RING_TWO_CHANNEL_PAGES
        #include "RingTileSampling.hlsl"
        Texture2D<float4> _MainTex;
        SamplerState sampler_MainTex;
        Texture2D<float4> _KoeTileAtlas;
        KOE_PAGE_TEXTURE _KoeTilePages;
        SamplerState sampler_KoeTileAtlas;
        float4 _KoeAtlasInfo;
        float4 _KoeMipTable[16];
        float4 _KoeWrapFilter;
        float _Scale;
        float2 query(v2f_img i) { return (i.uv - 0.5) * _Scale + float2(0.085, 0.5); }
        float4 control(v2f_img i) : SV_Target { return _MainTex.Sample(sampler_MainTex,query(i)); }
        float4 compact(v2f_img i) : SV_Target
        {
            float2 uv = query(i);
            uint2 size = uint2(_KoeAtlasInfo.xy);
            uint pageWidth = uint(_KoeAtlasInfo.z), count = uint(_KoeAtlasInfo.w);
            float lod = KoeRingMipLevel(_KoeTileAtlas, sampler_KoeTileAtlas, uv, size, uint2(_KoeMipTable[0].xy), _KoeWrapFilter.z, count);
            if (_KoeWrapFilter.w == 0.0) lod = round(lod);
            uint lower = uint(lod), upper = min(lower + 1u, count - 1u);
            float2 addressed = lerp(saturate(uv), frac(uv), _KoeWrapFilter.xy);
            float4 x = KoeRingSampleMip(_KoeTileAtlas, sampler_KoeTileAtlas, _KoeTilePages, size, pageWidth,
                uint2(_KoeMipTable[lower].xy), uint(_KoeMipTable[lower].z), addressed);
            float4 y = KoeRingSampleMip(_KoeTileAtlas, sampler_KoeTileAtlas, _KoeTilePages, size, pageWidth,
                uint2(_KoeMipTable[upper].xy), uint(_KoeMipTable[upper].z), addressed);
            return lerp(x,y,frac(lod));
        }
        ENDCG
        Pass
        {
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert_img
            #pragma fragment control
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert_img
            #pragma fragment compact
            ENDCG
        }
    }
}
