// Everything in the world is drawn with this: painted clay under real light.
// UV0 holds, for buildings: meters along the wall, height, a random number,
// and 1 for houses, 2 for bigger buildings, 0 for roofs. For roads: meters
// from the center line, meters along, and the markings. For grass and plants,
// w is 1.
Shader "Strife/Miniature"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }

        HLSLINCLUDE
        #pragma target 3.5
        #pragma multi_compile_instancing
        #pragma shader_feature_local _KIND_GROUND _KIND_BUILDING _KIND_WATER _KIND_PLANT _KIND_PIECE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

        struct Attributes
        {
            float4 position : POSITION;
            float3 normal : NORMAL;
            half4 color : COLOR;
            float4 data : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        float3 WorldPosition(Attributes v)
        {
            float3 p = TransformObjectToWorld(v.position.xyz);
            #if _KIND_PLANT
            float lean = v.data.w * v.position.y * 0.012;
            p.xz += lean * float2(sin(_Time.y * 1.3 + p.x * 0.07), cos(_Time.y * 1.1 + p.z * 0.06));
            #endif
            return p;
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            TEXTURE2D(_ZoneOwners); SAMPLER(sampler_ZoneOwners);
            TEXTURE2D(_ZoneBorders); SAMPLER(sampler_ZoneBorders);
            float4 _ZoneFrame;
            float _ZoneReach, _Night;
            half4 _AmbientTop, _AmbientSide, _Haze;

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 color : COLOR;
                float4 data : TEXCOORD2;
                half tint : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.world = WorldPosition(v);
                o.clip = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.color = v.color;
                o.data = v.data;
                o.tint = 0;
                #if _KIND_PLANT
                float3 root = TransformObjectToWorld(float3(0, 0, 0));
                o.tint = frac(sin(dot(root.xz, float2(12.9, 78.2))) * 437.5) - 0.5;
                o.data.y = v.position.y;
                #endif
                return o;
            }

            float Hash(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + 1), f.x), f.y);
            }

            half4 Frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 normal = normalize(i.normal);
                float3 view = normalize(_WorldSpaceCameraPos - i.world);
                float away = distance(_WorldSpaceCameraPos, i.world);
                half3 albedo = i.color.rgb * i.color.rgb * (i.color.rgb * 0.305306 + 0.682171) + 0.012522878 * i.color.rgb;
                half3 glow = 0;
                half shine = 0, ground = 1;

                #if _KIND_GROUND
                float grain = Noise(i.world.xz * 0.09) * 0.6 + Noise(i.world.xz * 0.6) * 0.4;
                albedo *= lerp(0.95, 1.05, grain) * lerp(1, lerp(0.86, 1.1, Noise(i.world.xz * 0.03)), i.data.w);
                if (i.data.w > 0.4 && i.data.w < 0.6) // yards: patches of lawn on bare land
                    albedo = lerp(albedo, half3(0.36, 0.47, 0.17), smoothstep(0.38, 0.62, Noise(i.world.xz * 0.045 + 40) * 0.75 + Noise(i.world.xz * 0.2) * 0.25) * 0.7);
                float mark = round(i.data.z);
                float soft = fwidth(i.data.x) + 0.02;
                if (mark == 1 || mark == 2)
                {
                    float lane = mark == 1 ? abs(i.data.x) : abs(abs(i.data.x) - 3.2);
                    float dash = step(frac(i.data.y / 9), mark == 1 ? 0.55 : 0.4);
                    float paint = (1 - smoothstep(0.14, 0.14 + soft, lane)) * dash;
                    if (mark == 2) paint = max(paint, 1 - smoothstep(0.16, 0.16 + soft, abs(i.data.x)));
                    albedo = lerp(albedo, half3(0.92, 0.86, 0.70), paint * 0.75 * saturate(1.5 - away / 900));
                }
                else if (mark == 3) albedo *= lerp(1, step(0.4, frac(i.data.y / 1.4)) * 0.35 + 0.75, saturate(1.5 - away / 500));
                #endif

                #if _KIND_BUILDING
                // Darker near the ground, as in a real corner.
                albedo *= lerp(0.72, 1, saturate(i.data.y / 7));
                if (i.data.w > 0.5)
                {
                    float2 cell = float2(i.data.x / (i.data.w > 1.5 ? 2.6 : 3.4), (i.data.y - 0.6) / 3.1);
                    float2 at = frac(cell), edge = fwidth(cell) + 0.01;
                    float2 box = smoothstep(0.24 - edge, 0.24 + edge, at) * (1 - smoothstep(0.76 - edge, 0.76 + edge, at));
                    float pane = box.x * box.y * step(0, cell.y) * saturate(2.2 - max(edge.x, edge.y) * 3);
                    float pick = Hash(floor(cell) + floor(i.data.z * 900));
                    albedo = lerp(albedo, half3(0.10, 0.14, 0.18), pane * 0.72);
                    shine = pane * 0.6;
                    glow = pane * step(1 - 0.55 * _Night, pick) * _Night * lerp(half3(1, 0.55, 0.2), half3(1, 0.78, 0.45), frac(pick * 7)) * 2.3;
                }
                #endif

                #if _KIND_WATER
                float2 w = i.world.xz;
                float2 ripple = float2(Noise(w * 0.22 + _Time.y * 0.35) - Noise(w * 0.22 + 17 - _Time.y * 0.3), Noise(w * 0.3 - _Time.y * 0.32 + 5) - Noise(w * 0.3 + 31 + _Time.y * 0.28));
                normal = normalize(float3(ripple.x * 0.22, 1, ripple.y * 0.22));
                albedo = lerp(half3(0.05, 0.30, 0.36), half3(0.12, 0.46, 0.48), Noise(w * 0.02 + 3));
                shine = 1;
                #endif

                #if _KIND_PLANT
                albedo *= 1 + i.tint * 0.35;
                albedo.r *= 1 + i.tint * 0.3;
                albedo *= lerp(0.62, 1.08, saturate(i.data.y / 6));
                if (!front) normal = -normal;
                #endif

                // Who holds this land, and how close its border is.
                float2 uv = (i.world.xz - _ZoneFrame.xy) * _ZoneFrame.zw;
                half2 border = SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv, 0).rg;
                half4 owner = SAMPLE_TEXTURE2D_LOD(_ZoneOwners, sampler_ZoneOwners, uv, 0);
                float edgeDistance = border.r * _ZoneReach;
                #if _KIND_GROUND
                half hold = owner.a * lerp(0.13, 0.6, pow(saturate(1 - edgeDistance / 60), 2));
                #elif _KIND_WATER
                half hold = owner.a * 0.08;
                #elif _KIND_PIECE
                half hold = 0;
                #else
                half hold = owner.a * lerp(0.06, 0.35, pow(saturate(1 - edgeDistance / 60), 2));
                #endif
                half gray = dot(albedo, half3(0.3, 0.59, 0.11));
                #if !_KIND_PIECE
                albedo = lerp(albedo, owner.rgb * (0.35 + 0.95 * gray), hold);
                albedo = lerp(lerp(gray, albedo, 0.45) * 0.86, albedo, border.g); // out of play
                #endif

                float4 shadowAt = TransformWorldToShadowCoord(i.world);
                Light sun = GetMainLight(shadowAt);
                half clouds = lerp(0.72, 1, smoothstep(0.36, 0.58, Noise(i.world.xz * 0.0022 + _Time.y * 0.012)));
                half direct = saturate(dot(normal, sun.direction) * 0.88 + 0.12) * sun.shadowAttenuation * clouds;
                half3 light = sun.color * direct + lerp(_AmbientSide.rgb, _AmbientTop.rgb, normal.y * 0.5 + 0.5) * 0.62;
                half3 color = albedo * light + glow;

                half facing = pow(1 - saturate(dot(normal, view)), 4);
                color = lerp(color, _Haze.rgb, shine * (0.12 + 0.5 * facing));
                color += sun.color * shine * sun.shadowAttenuation * pow(saturate(dot(normal, normalize(sun.direction + view))), 180) * 1.4;

                #if _KIND_GROUND || _KIND_WATER
                float width = max(3.4, away * 0.0024);
                half rim = 1 - smoothstep(width, width + fwidth(edgeDistance) + 0.4, edgeDistance);
                half halo = exp(-max(0, edgeDistance - width) / 11) * 0.7;
                // The line is cream and wide enough to hide where the owner colors meet.
                color = lerp(color, owner.rgb * (0.9 + 0.5 * _Night), halo * owner.a);
                color = lerp(color, half3(1.05, 0.98, 0.84) * lerp(1, 0.8, _Night), rim * 0.95);
                #endif

                float far_ = max(1700, _WorldSpaceCameraPos.y * 1.5);
                color = lerp(color, _Haze.rgb, smoothstep(far_, far_ * 2.6, away) * 0.92);
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float3 _LightDirection;

            float4 Vert(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float4 p = TransformWorldToHClip(ApplyShadowBias(WorldPosition(v), TransformObjectToWorldNormal(v.normal), _LightDirection));
                return ApplyShadowClamping(p);
            }
            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Vert(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                return TransformWorldToHClip(WorldPosition(v));
            }
            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
