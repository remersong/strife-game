// Shared by everything in the world: the curved horizon, haze and noise.
#ifndef STRIFE_WORLD
#define STRIFE_WORLD
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

float4 _Horizon; // player x and z, curve, and 0 at street level to 1 for the overview
float _Night;
float4 _Board; // 1 for the look of a board game, and how far around the player pieces stand up; z is 1 when they are carved
half4 _AmbientTop, _AmbientSide, _Haze, _Zenith;
TEXTURE2D(_WorldNoise); SAMPLER(sampler_WorldNoise);

float3 Bend(float3 p)
{
    float2 d = p.xz - _Horizon.xy;
    p.y -= dot(d, d) * _Horizon.z;
    return p;
}

half4 Noise(float2 p) { return SAMPLE_TEXTURE2D(_WorldNoise, sampler_WorldNoise, p); }

half3 Hazy(half3 color, float away)
{
    float from = lerp(330, 5000, _Horizon.w);
    half amount = 1 - exp(-max(0, away - from) / lerp(620, 6000, _Horizon.w));
    return lerp(color, _Haze.rgb, amount * 0.94);
}
#endif
