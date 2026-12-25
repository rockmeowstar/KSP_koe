// SPDX-License-Identifier: MIT
Shader "Hidden/KOE/ShadowBankProof"
{
    SubShader
    {
        Cull Off
        ZWrite On
        ZTest LEqual
        HLSLINCLUDE
        float4 Depth(float4 vertex : SV_Position) : SV_Target
        {
            // Quantize the rasterized depth after platform clip conversion.
            float d = vertex.z;
            return float4(d, frac(d * 16.0), frac(d * 256.0), 1);
        }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Depth
            #include "ShadowBatchPosition.hlsl"
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Depth
            #define KOE_SHADOW_BATCH 1
            #include "ShadowBatchPosition.hlsl"
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Depth
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #define KOE_SHADOW_INSTANCE 1
            #include "ShadowBatchPosition.hlsl"
            ENDHLSL
        }
    }
}
