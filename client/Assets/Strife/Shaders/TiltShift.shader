// Blurs the near and far edges of the picture, as a close-up lens would.
Shader "Strife/TiltShift"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.texcoord;
                half3 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                float off = max(smoothstep(0.74, 1.05, uv.y), smoothstep(0.18, -0.05, uv.y) * 0.8);
                if (off < 0.01) return half4(color, 1);
                float2 reach = off * 0.0075 * float2(_ScreenParams.y / _ScreenParams.x, 1);
                half3 sum = color;
                for (int k = 1; k < 20; k++)
                {
                    float r = sqrt(k / 20.0), a = k * 2.39996;
                    sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(cos(a), sin(a)) * r * reach).rgb;
                }
                return half4(sum / 20, 1);
            }
            ENDHLSL
        }
    }
}
