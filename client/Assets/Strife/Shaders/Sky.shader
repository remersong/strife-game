Shader "Strife/Sky"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Background" "PreviewType" = "Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "World.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Varyings { float4 clip : SV_POSITION; float3 ray : TEXCOORD0; };
            Varyings Vert(float4 p : POSITION)
            {
                Varyings o;
                o.clip = TransformObjectToHClip(p.xyz);
                o.ray = p.xyz;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float3 ray = normalize(i.ray);
                // The camera looks down a little, so bring the sky down into view.
                float3 level = ray;
                ray.y += 0.2;
                half3 color = lerp(_Haze.rgb, _Zenith.rgb, smoothstep(-0.06, 0.3, ray.y));
                if (_Board.z > 0.5)
                {
                    // Painted on the back wall of a toy theater, in broad strokes. The rest hangs from strings.
                    float around = atan2(level.x, level.z) / 6.2832;
                    float2 at = float2(around * 9, ray.y * 2.2);
                    half wander = Noise(at * 0.13).r;
                    half stroke = Noise(float2(around * 3, ray.y * 7 + wander * 0.6)).g * 0.6 + Noise(float2(around * 14, ray.y * 22 + wander)).a * 0.4;
                    color = lerp(_Haze.rgb, _Zenith.rgb, smoothstep(-0.05, 0.34, ray.y + (stroke - 0.5) * 0.12));
                    return half4(color * (0.93 + 0.14 * stroke), 1);
                }
                Light sun = GetMainLight();
                half toward = saturate(dot(level, sun.direction));
                color += sun.color * (pow(toward, 900) * 2 + pow(toward, 12) * 0.12);
                float2 up = ray.xz / max(ray.y + 0.32, 0.08);
                half cloud = Noise(up * 0.22 + _Time.y * 0.0016).a * 0.65 + Noise(up * 0.55 - _Time.y * 0.002).r * 0.35;
                color = lerp(color, lerp(_AmbientTop.rgb, sun.color, 0.5) * lerp(1, 0.45, _Night), smoothstep(0.52, 0.75, cloud) * smoothstep(-0.06, 0.06, ray.y) * 0.75);
                float2 grid = ray.xz / (ray.y + 1.1) * 46, cell = floor(grid);
                float2 pick = frac(sin(float2(dot(cell, float2(127.1, 311.7)), dot(cell, float2(269.5, 183.3)))) * 43758.5);
                float star = 1 - smoothstep(0.02, 0.11, length(frac(grid) - 0.2 - pick * 0.6));
                color += star * step(0.62, pick.x) * pick.y * (0.75 + 0.25 * sin(_Time.y * 2 + pick.x * 40)) * _Night * smoothstep(-0.03, 0.08, ray.y);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
