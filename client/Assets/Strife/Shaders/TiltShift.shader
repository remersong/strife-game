// Seen from above, blurs the top and bottom of the picture, as a close-up
// lens would. Does nothing at street level.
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
            #include "World.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.texcoord;
                half3 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                float off = max(smoothstep(0.76, 1.05, uv.y), smoothstep(0.16, -0.05, uv.y) * 0.8) * _Horizon.w;
                if (off < 0.02) return half4(color, 1);
                float2 reach = off * 0.006 * float2(_ScreenParams.y / _ScreenParams.x, 1);
                for (int k = 1; k < 10; k++)
                {
                    float r = sqrt(k / 10.0), a = k * 2.39996;
                    color += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(cos(a), sin(a)) * r * reach).rgb;
                }
                return half4(color / 10, 1);
            }
            ENDHLSL
        }
    }
}
