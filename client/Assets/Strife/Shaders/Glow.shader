// Light on the ground: pools under lamps, headlights, and the ring that
// spreads from the player to show how far they can reach.
Shader "Strife/Glow"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _RING
            #include "World.hlsl"

            struct Attributes { float4 position : POSITION; float4 data : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 clip : SV_POSITION; float2 at : TEXCOORD0; float away : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 p = TransformObjectToWorld(v.position.xyz);
                o.clip = TransformWorldToHClip(Bend(p));
                o.at = v.data.xy;
                o.away = distance(p, _WorldSpaceCameraPos);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float r = length(i.at);
                #if _RING
                float wave = frac(_Time.y * 0.28);
                float line_ = smoothstep(0.955, 0.985, r) * (1 - smoothstep(0.985, 1, r)) * 0.45;
                float pulse = smoothstep(wave - 0.16, wave, r) * step(r, wave) * (1 - wave) * 0.2;
                return half4(half3(1, 0.95, 0.8) * (line_ + pulse) * (1 - _Horizon.w), 1);
                #else
                half fade = saturate(1 - r);
                half away = saturate(1.6 - i.away / 420);
                return half4(half3(1, 0.68, 0.34) * fade * fade * _Night * away * 0.9, 1);
                #endif
            }
            ENDHLSL
        }
    }
}
