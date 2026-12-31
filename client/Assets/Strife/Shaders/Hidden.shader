// For the map SDK's own tiles, which we never show.
Shader "Strife/Nothing"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ColorMask 0 ZWrite Off ZTest Never
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Vert() : SV_POSITION { return float4(2, 2, 2, 1); }
            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
