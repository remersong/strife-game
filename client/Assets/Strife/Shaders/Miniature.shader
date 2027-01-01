// Everything solid in the world is drawn with this.
// UV0 holds, for buildings: meters along the wall, height, a random number,
// and 1 for houses, 2 for bigger buildings, 3 for roofs, 0 for the rest. For
// roads: meters from the center line, meters along, and the markings. For
// grass, w is 1, and for bare land 0.5. For models, see Models.cs.
Shader "Strife/Miniature"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }

        HLSLINCLUDE
        #pragma target 3.5
        #pragma multi_compile_instancing
        #pragma instancing_options assumeuniformscaling
        #pragma shader_feature_local _KIND_GROUND _KIND_BUILDING _KIND_WATER _KIND_PLANT _KIND_PIECE
        #include "World.hlsl"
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

        /// How far a piece has come up out of the board, a little past 1 as it pops into place.
        float Risen(float2 root)
        {
            float t = saturate((_Board.y - distance(root, _Horizon.xy)) / 90) - 1;
            float up = 1 + t * t * (2.9 * t + 1.9);
            // The carved town folds flat when seen from above, and leaves a clean board.
            return _Board.z > 0.5 ? up * (1 - smoothstep(0.3, 0.75, _Horizon.w)) : up;
        }

        /// Pieces between the player and the camera sink away.
        float Clear(float2 root)
        {
            float2 sight = _WorldSpaceCameraPos.xz - _Horizon.xy;
            float along = saturate(dot(root - _Horizon.xy, sight) / max(1, dot(sight, sight)));
            return max(_Horizon.w * 2, smoothstep(9, 16, distance(root, _Horizon.xy + sight * along) + along * 30));
        }

        float3 WorldPosition(Attributes v)
        {
            #if _KIND_PIECE
            v.position.z += _Board.x * sin(_Time.y * 4.5 - v.data.x * 0.75) * v.data.x * 0.09; // flags
            #endif
            float3 p = TransformObjectToWorld(v.position.xyz);
            #if _KIND_PLANT || _KIND_BUILDING
            if (_Board.x > 0.5)
            {
                #if _KIND_BUILDING
                if (v.data.w < 4.5)
                {
                    float up = Risen(p.xz);
                    p.y = p.y * up - 4 * step(up, 0.02);
                    return p;
                }
                #endif
                float3 root = TransformObjectToWorld(float3(0, 0, 0));
                if (_Board.z > 0.5)
                {
                    // No two are alike: some taller, and all a little crooked.
                    float3 luck = frac(sin(dot(floor(root.xz), float2(12.9, 78.2)) + float3(0, 2.1, 4.7)) * 437.5);
                    float high = p.y - root.y;
                    p.y = root.y + high * lerp(0.84, 1.36, luck.x * luck.x);
                    p.xz += (luck.yz - 0.5) * high * 0.15;
                }
                p = root + (p - root) * Risen(root.xz) * min(1, Clear(root.xz));
            }
            #endif
            #if _KIND_PLANT
            float lean = min(v.position.y, 8) * 0.028;
            p.xz += lean * float2(sin(_Time.y * 1.4 + p.x * 0.09 + p.z * 0.03), cos(_Time.y * 1.1 + p.z * 0.08));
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
            TEXTURE2D(_Leaves); SAMPLER(sampler_Leaves);
            float4 _ZoneFrame;
            float _ZoneReach;

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 color : COLOR;
                float4 data : TEXCOORD2;
                half2 extra : TEXCOORD3; // plants: a random number, and height
                float3 local : TEXCOORD4; // where on the model, for wood grain
            };

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.world = WorldPosition(v);
                o.clip = TransformWorldToHClip(Bend(o.world));
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.color = v.color;
                o.data = v.data;
                o.extra = 0;
                o.local = v.position.xyz;
                #if _KIND_PLANT
                float3 root = TransformObjectToWorld(float3(0, 0, 0));
                o.extra = half2(frac(sin(dot(root.xz, float2(12.9, 78.2))) * 437.5) - 0.5, v.position.y);
                #elif _KIND_BUILDING
                float3 base = TransformObjectToWorld(float3(0, 0, 0));
                o.extra.x = frac(sin(dot(floor(base.xz), float2(12.9, 78.2))) * 437.5);
                #endif
                return o;
            }

            float Hash(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            half4 Frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                half3 normal = normalize(i.normal);
                float3 toEye = _WorldSpaceCameraPos - i.world;
                float away = length(toEye);

                #if _KIND_BUILDING || _KIND_PLANT
                // Cut open whatever stands between the player and the camera, like a dollhouse.
                float3 player = float3(_Horizon.x, 4, _Horizon.y), sight = _WorldSpaceCameraPos - player;
                float along = saturate(dot(i.world - player, sight) / dot(sight, sight));
                float off = distance(i.world, player + sight * along) - lerp(15, 7, along);
                #if _KIND_PLANT
                bool solid = _Board.x > 0.5;
                #else
                bool solid = i.data.w > 4.5;
                #endif
                if (!solid && i.world.y > 0.7 && _Horizon.w < 0.5)
                    clip(off - frac(52.9829 * frac(dot(floor(i.clip.xy), float2(0.06711, 0.00584)))) * 3);
                #endif
                half3 view = toEye / away;
                half3 albedo = i.color.rgb * (i.color.rgb * (i.color.rgb * 0.305306 + 0.682171) + 0.012522878);
                half3 glow = 0;
                half shine = 0, through = 0;

                #if _KIND_PLANT
                if (i.data.w > 1.5)
                {
                    half4 leaf = SAMPLE_TEXTURE2D(_Leaves, sampler_Leaves, i.data.xy);
                    clip(leaf.a - 0.42);
                    albedo *= leaf.r * 1.28;
                }
                albedo *= 1 + i.extra.x * half3(0.42, 0.2, 0.25) * (1 - 0.35 * _Board.x);
                albedo *= lerp(0.66 + 0.2 * _Board.x, 1.06, saturate(i.extra.y / 5));
                through = 0.35 * (1 - _Board.x);
                if (_Board.z > 0.5 && i.data.w > 0.5)
                {
                    // Greens close to the ground's own, and now and then a blossom.
                    half pick = i.extra.x + 0.5, light_ = dot(albedo, half3(0.3, 0.59, 0.11)) * 2.4;
                    half3 paint = pick < 0.5 ? half3(0.30, 0.52, 0.22) : pick < 0.94 ? half3(0.22, 0.46, 0.25) : half3(0.86, 0.50, 0.52);
                    albedo = paint * light_;
                }
                #endif

                // How worn the paint is here, for carved things.
                half rim = 0;

                // Who holds this land, and how close its border is.
                float2 uv = (i.world.xz - _ZoneFrame.xy) * _ZoneFrame.zw;
                half2 border = SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv, 0).rg;
                half4 owner = SAMPLE_TEXTURE2D_LOD(_ZoneOwners, sampler_ZoneOwners, uv, 0);
                float edge = border.r * _ZoneReach;

                #if _KIND_GROUND
                half4 broad = Noise(i.world.xz * 0.0045), fine = Noise(i.world.xz * 0.031);
                if (_Board.x > 0.5) albedo *= 0.97 + 0.07 * smoothstep(0.42, 0.58, Noise(i.world.xz * 0.0022).a);
                else if (i.data.w > 0.4)
                {
                    half near = saturate(1.6 - away / 420);
                    half blades = Noise(i.world.xz * 0.055).b * 0.6 + Noise(i.world.zx * 0.11 + 0.37).b * 0.4;
                    bool lawn = i.data.w > 0.9;
                    half3 dry = lawn ? half3(0.50, 0.58, 0.20) : half3(0.72, 0.66, 0.42);
                    half3 lush = lawn ? half3(0.17, 0.42, 0.10) : half3(0.36, 0.53, 0.20);
                    albedo = lerp(albedo, dry, smoothstep(0.5, 0.85, broad.r) * 0.5);
                    albedo = lerp(albedo, lush, smoothstep(0.45, 0.8, fine.g * 0.6 + broad.g * 0.4) * 0.45);
                    albedo *= 1 + (blades - 0.34) * 0.62 * near;
                }
                else albedo *= 0.965 + 0.07 * fine.g;
                float mark = round(i.data.z);
                if (mark > 0.5 && away < 1400)
                {
                    float soft = fwidth(i.data.x) + 0.02;
                    if (mark < 2.5)
                    {
                        float lane = mark < 1.5 ? abs(i.data.x) : abs(abs(i.data.x) - 3.2);
                        float paint = (1 - smoothstep(0.13, 0.13 + soft, lane)) * step(frac(i.data.y / 9), mark < 1.5 ? 0.55 : 0.4);
                        if (mark > 1.5) paint = max(paint, 1 - smoothstep(0.15, 0.15 + soft, abs(i.data.x)));
                        albedo = lerp(albedo, half3(0.95, 0.92, 0.82), paint * 0.7 * saturate(1.6 - away / 500));
                    }
                    else albedo *= lerp(1, step(0.4, frac(i.data.y / 1.5)) * 0.3 + 0.8, saturate(1.5 - away / 400));
                }
                #endif

                #if _KIND_BUILDING
                albedo *= lerp(0.8, 1, saturate(i.data.y / 6)); // darker near the ground, as in a real corner
                if (_Board.x > 0.5)
                {
                    bool roof = i.data.w > 6.5 || i.data.w < 3.5;
                    rim = i.data.w > 4.5 ? i.data.x : 0.8 * (1 - saturate(abs(i.data.y - i.data.z) / 0.7));
                    if (_Board.z > 0.5 && !(i.data.w > 5.5 && i.data.w < 6.5))
                    {
                        // Background: only a lighter shade of the land it stands on.
                        half3 pale = roof ? half3(0.56, 0.70, 0.47) : half3(0.76, 0.83, 0.68);
                        albedo = lerp(pale, lerp(owner.rgb, half3(1, 1, 1), roof ? 0.38 : 0.72), owner.a) * lerp(0.86, 1, saturate(i.data.y / 6));
                    }
                    else if (roof) albedo = lerp(albedo, owner.rgb * 1.05 + 0.03, owner.a * 0.92);
                    else if (i.data.w > 5.5) glow = step(0.35, frac(i.extra.x * 7 + round(normal.x) * 0.37 + round(normal.z) * 0.61)) * _Night * half3(1, 0.62, 0.26) * 1.7;
                    else if (i.data.w < 4.5)
                    {
                        // Large windows, which only show when lit.
                        float2 cell = float2(i.data.x / 4.6, (i.data.y - 1) / 4), at = abs(frac(cell) - 0.5), blur = fwidth(cell) + 0.01;
                        float2 pane = 1 - smoothstep(0.24 - blur, 0.24 + blur, at);
                        float lit = pane.x * pane.y * step(0, cell.y) * step(floor(cell.y) + 1, i.data.z / 4 - 0.2) * saturate(1.8 - max(blur.x, blur.y) * 3);
                        albedo *= 1 - lit * 0.16;
                        glow = lit * step(0.55, Hash(floor(cell) + 3)) * _Night * half3(1, 0.62, 0.26) * 1.7;
                    }
                }
                else if (i.data.w > 2.5)
                {
                    half3 painted = owner.rgb * lerp(0.72, 1.12, i.data.z) + 0.05;
                    albedo = lerp(albedo, painted, owner.a * lerp(0.62, 0.85, _Horizon.w));
                    albedo *= 0.94 + 0.1 * step(0.5, frac(i.world.y * 1.6)) * saturate(1.5 - away / 260); // rows of tiles
                }
                else if (i.data.w > 0.5)
                {
                    bool big = i.data.w > 1.5;
                    float2 cell = float2(i.data.x / (big ? 2.6 : 3.6), (i.data.y - 0.5) / (big ? 3.1 : 2.8));
                    float2 at = frac(cell) - 0.5, blur = fwidth(cell) + 0.008;
                    float2 half_ = big ? float2(0.27, 0.3) : float2(0.18, 0.24);
                    float2 pane2 = 1 - smoothstep(half_ - blur, half_ + blur, abs(at));
                    float2 frame2 = 1 - smoothstep(half_ + 0.05 - blur, half_ + 0.05 + blur, abs(at));
                    float seen = saturate(1.8 - max(blur.x, blur.y) * 3) * step(0, cell.y) * step(cell.y, floor(i.data.z + 0.01));
                    float pane = pane2.x * pane2.y * seen;
                    float pick = Hash(floor(cell) + floor(frac(i.data.z) * 90));
                    albedo = lerp(albedo, half3(0.93, 0.9, 0.84), frame2.x * frame2.y * seen * 0.7);
                    albedo = lerp(albedo, half3(0.2, 0.3, 0.38), pane * 0.8);
                    shine = pane * 0.5;
                    glow = pane * step(1 - 0.5 * _Night, pick) * _Night * lerp(half3(1, 0.5, 0.17), half3(1, 0.76, 0.42), frac(pick * 7)) * 2.2;
                }
                #endif

                #if _KIND_WATER
                float2 w = i.world.xz;
                half4 a = Noise(w * 0.021 + _Time.y * float2(0.012, 0.007)), b = Noise(w * 0.034 - _Time.y * float2(0.009, 0.014));
                half2 slope = half2(a.g + b.r - 1, a.r + b.g - 1);
                normal = normalize(half3(slope.x * 0.3, 1, slope.y * 0.3));
                albedo = lerp(half3(0.06, 0.36, 0.42), half3(0.16, 0.56, 0.56), lerp(saturate(a.a * 0.6 + b.r * 0.5), Noise(w * 0.0023).a, _Horizon.w * 0.85));
                normal = normalize(lerp(normal, half3(0, 1, 0), _Horizon.w * 0.8));
                shine = 1;
                if (_Board.x > 0.5)
                {
                    // Smooth resin, with a few slow painted ripples.
                    float2 ripple = SAMPLE_TEXTURE2D_LOD(_WorldNoise, sampler_WorldNoise, w * 0.0028 + _Time.y * 0.0022, 3.5).rg;
                    // Short dashes riding along slow rows.
                    float2 row = float2(w.x / 24 + ripple.y, w.y / 11 + ripple.x * 2.5 + _Time.y * 0.12);
                    row.x += floor(row.y) * 0.37;
                    float2 dash = frac(row) - 0.5;
                    float pick = Hash(floor(row)), soft = fwidth(row.y) + 0.02;
                    float swell = 0.5 + 0.5 * sin(_Time.y * 0.7 + pick * 40);
                    float shape = abs(dash.y + dash.x * dash.x * 1.6) - 0.045 * saturate(1 - abs(dash.x) / (0.1 + 0.3 * swell));
                    half paint = (1 - smoothstep(0, soft, shape)) * step(abs(dash.x), 0.1 + 0.3 * swell) * step(0.72, pick) * swell * (1 - _Horizon.w) * saturate(1.5 - away / 600);
                    albedo = lerp(half3(0.10, 0.46, 0.56), half3(0.17, 0.58, 0.64), smoothstep(0.3, 0.7, ripple.x));
                    albedo = lerp(albedo, half3(0.8, 0.95, 0.95), paint * 0.6);
                    normal = normalize(half3(slope.x * 0.08, 1, slope.y * 0.08));
                    shine = 0.6;
                    if (_Board.z > 0.5)
                    {
                        // Blue-stained wood, cut into rows of waves that slowly slide.
                        float bend = Noise(float2(w.x * 0.004 + _Time.y * 0.002, w.y * 0.004)).r;
                        float row2 = w.y / 8.5 + bend * 5 + sin(w.x / 13 + floor(w.y / 8.5 + bend * 5) * 2 + _Time.y * 0.5 * (frac(floor(w.y / 8.5 + bend * 5) / 2) > 0.2 ? 1 : -1)) * 0.22;
                        float cut2 = frac(row2);
                        half calm = saturate(1.5 - away / 520) * (1 - _Horizon.w);
                        half fiber = Noise(float2(w.x * 0.012, w.y * 0.2)).b;
                        half tone = Hash(float2(floor(row2), 3));
                        albedo = lerp(half3(0.07, 0.36, 0.44), half3(0.16, 0.52, 0.54), lerp(0.5, tone, calm * 0.75));
                        albedo *= 1 + (fiber - 0.34) * 0.4 * calm;
                        albedo = lerp(albedo, half3(0.74, 0.9, 0.86), smoothstep(0.86, 0.93, cut2) * calm * 0.55);
                        albedo *= 1 - smoothstep(0.16, 0, cut2) * 0.35 * calm;
                        normal = normalize(half3(0, 1, (cut2 - 0.5) * 0.7 * calm));
                        shine = 0.22;
                    }
                }
                #endif

                #if _KIND_PIECE
                glow = albedo * i.data.z * (0.25 + 0.55 * _Board.z + _Night * (3 - 1.6 * _Board.z));
                #endif

                #if _KIND_GROUND
                if (_Board.z > 0.5)
                {
                    // Flat land, pale streets, and one wash of color over everything a team
                    // holds. Only where that land ends is there a strong line.
                    bool lawn = i.data.w > 0.9, road = i.data.w < 0.4;
                    half3 open = road ? half3(0.74, 0.82, 0.62) : lawn ? half3(0.36, 0.58, 0.28) : half3(0.46, 0.66, 0.36);
                    half3 tint = road ? lerp(owner.rgb, half3(1, 1, 1), 0.62) : lerp(owner.rgb, half3(1, 1, 1), lawn ? 0.16 : 0.28);
                    albedo = lerp(open, tint, owner.a * (road ? 0.9 : 0.86));
                    float hair = max(lerp(0.7, 3, _Horizon.w), away * 0.0009), soft = fwidth(edge) + 0.15;
                    float rim = lerp(2.2, 13, _Horizon.w) + hair;
                    if (edge < rim + soft)
                    {
                        float2 e = float2(6 * _ZoneFrame.z, 0);
                        float2 in_ = float2(
                            SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv + e.xy, 0).r - SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv - e.xy, 0).r,
                            SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv + e.yx, 0).r - SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv - e.yx, 0).r);
                        half4 other = SAMPLE_TEXTURE2D_LOD(_ZoneOwners, sampler_ZoneOwners, uv - in_ / max(length(in_), 0.0001) * (edge + 7) * _ZoneFrame.zw, 0);
                        half ends = saturate(distance(other.rgb * other.a, owner.rgb * owner.a) * 6);
                        albedo = lerp(albedo, albedo * 0.8 + 0.02, (1 - smoothstep(hair, hair + soft, edge)) * 0.75 * (1 - _Horizon.w));
                        albedo = lerp(albedo, owner.rgb * 0.82, owner.a * ends * (1 - smoothstep(rim, rim + soft, edge)));
                    }
                    // From above it is a board: tiles sawn from painted wood, a little
                    // rounded, with a dark groove between them.
                    half board = _Horizon.w;
                    if (board > 0.01)
                    {
                        float saw = max(2.6, away * 0.00085), round_to = saw * 4.5;
                        float2 e = float2(5 * _ZoneFrame.z, 0);
                        half2 up = half2(
                            SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv + e.xy, 0).r - SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv - e.xy, 0).r,
                            SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv + e.yx, 0).r - SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv - e.yx, 0).r) * 7;
                        normal = normalize(normal - half3(up.x, 0, up.y) * (1 - smoothstep(saw, round_to, edge)) * 0.8 * board);
                        half streak = Noise(float2(i.world.x * 0.0035, i.world.z * 0.05) + broad.r * 0.1).b;
                        albedo *= 1 + board * ((streak - 0.34) * 0.22 + (broad.r - 0.5) * 0.16);
                        albedo *= lerp(1, lerp(0.88, 1.05, smoothstep(0, 75, edge)), board);
                        albedo = lerp(albedo, half3(0.17, 0.12, 0.09), board * 0.85 * border.g * (1 - smoothstep(saw * 0.7, saw * 0.7 + soft, edge)));
                    }
                }
                else {
                // Zones are cut apart by a groove, like pieces of a wooden puzzle.
                float groove = max(lerp(0.55, 3.2, _Horizon.w), away * 0.0011);
                float lip = groove * 3.2;
                half cut = 0;
                if (edge < lip + 2)
                {
                    float2 e = float2(5 * _ZoneFrame.z, 0);
                    half2 up = half2(
                        SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv + e.xy, 0).r - SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv - e.xy, 0).r,
                        SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv + e.yx, 0).r - SAMPLE_TEXTURE2D_LOD(_ZoneBorders, sampler_ZoneBorders, uv - e.yx, 0).r) * 7;
                    half round_ = 1 - smoothstep(groove, lip, edge);
                    normal = normalize(normal - half3(up.x, 0, up.y) * round_ * 0.75);
                    cut = 1 - smoothstep(groove * 0.75, groove * 0.75 + fwidth(edge) + 0.1, edge);
                }
                half hold = owner.a * lerp(0.05, 0.17, _Horizon.w) + owner.a * 0.3 * pow(saturate(1 - edge / 34), 2);
                albedo = lerp(albedo, owner.rgb * (0.35 + 0.8 * dot(albedo, half3(0.3, 0.59, 0.11))), hold);
                if (_Board.x > 0.5)
                {
                    // Held land is painted, with a solid rim just inside its border.
                    bool lawn = i.data.w > 0.9, road = i.data.w < 0.4;
                    half gray0 = dot(albedo, half3(0.3, 0.59, 0.11));
                    half paint = owner.a * (lawn ? 0.1 : road ? 0.12 : 0.8);
                    albedo = lerp(albedo, (owner.rgb * 0.42 + 0.58) * (gray0 * 0.5 + 0.55), paint);
                    float rim = lerp(2.6, 15, _Horizon.w), soft = fwidth(edge) + 0.15;
                    albedo = lerp(albedo, owner.rgb * 1.05, owner.a * (1 - smoothstep(groove + rim, groove + rim + soft, edge)) * 0.9);
                }
                albedo = lerp(albedo, half3(0.2, 0.13, 0.09), cut * 0.8);
                }
                #endif

                #if !_KIND_PIECE
                half gray = dot(albedo, half3(0.3, 0.59, 0.11));
                if (_Board.x > 0.5)
                {
                    // Beyond the zones in play, everything is bare wood.
                    #if !_KIND_WATER
                    half grain = Noise(float2(i.world.x * 0.0022, i.world.z * 0.035) + Noise(i.world.xz * 0.0012).r * 0.12).b;
                    half3 wood = half3(0.72, 0.47, 0.27) * (0.5 + 0.75 * gray) * (0.86 + 0.28 * grain);
                    // For the carved town, blank and pale instead.
                    if (_Board.z > 0.5)
                    {
                        // The table it lies on: bare wood, with the streets only hinted at.
                        half3 table = half3(0.62, 0.47, 0.33) * (0.84 + 0.16 * gray) * (0.84 + 0.34 * grain);
                        wood = lerp(half3(0.70, 0.74, 0.64) * (0.84 + 0.2 * gray), table, _Horizon.w);
                    }
                    albedo = lerp(wood, albedo, border.g);
                    #endif
                }
                else albedo = lerp(lerp(half3(1, 0.98, 0.93) * gray, albedo, 0.4), albedo, max(border.g, 1 - _Horizon.w)); // out of play, from above
                #endif

                #if !_KIND_WATER
                if (_Board.z > 0.5)
                {
                    float3 q = i.local;
                    half close = saturate(1.7 - away / 330) * (1 - _Horizon.w);
                    #if _KIND_GROUND
                    // Brush strokes, and the grain showing through.
                    half stroke = Noise(float2(i.world.x * 0.006, i.world.z * 0.052) + broad.r * 0.1).g;
                    half fiber = Noise(float2(i.world.z * 0.24, i.world.x * 0.017)).b;
                    albedo *= 1 + ((stroke - 0.5) * 0.06 + (fiber - 0.34) * 0.03) * close;
                    #else
                    #if _KIND_PLANT
                    rim = i.data.w > 0.5 && i.data.w < 1.5 ? i.data.x : 0;
                    #elif _KIND_PIECE
                    rim = i.data.y;
                    #endif
                    float shift = i.extra.x * 7;
                    // Pale paint is thin, so warm wood shows through it.
                    half pale = saturate(min(albedo.r, min(albedo.g, albedo.b)) * 1.6 - 0.35);
                    #if !_KIND_BUILDING
                    albedo *= lerp(half3(1, 1, 1), half3(1, 0.83, 0.62), pale * (1 - 0.7 * i.data.z * step(i.data.w, 0.5)));
                    #endif
                    half fiber = Noise(float2((q.x + q.z * 0.8) * 0.16 + shift, q.y * 0.02 + shift)).b;
                    half brush = Noise(float2(q.y * 0.045 + shift, (q.x - q.z) * 0.03)).g;
                    albedo *= 1 + ((fiber - 0.34) * 0.1 + (brush - 0.5) * 0.08) * close;
                    half worn = smoothstep(0.62, 0.95, rim * 0.8 + (Noise(q.xy * 0.09 + q.z * 0.05 + shift).g - 0.5) * 1.3);
                    albedo = lerp(albedo, half3(0.68, 0.43, 0.23), worn * 0.2 * close);
                    #endif
                }
                #endif

                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half clouds = lerp(0.8, 1, max(_Horizon.w * _Board.z, smoothstep(0.35, 0.6, Noise(i.world.xz * 0.00055 + _Time.y * 0.0022).a)));
                half facing = dot(normal, sun.direction);
                half direct = saturate(lerp(facing, facing * 0.5 + 0.5, through + 0.12)) * sun.shadowAttenuation * clouds;
                half3 light = sun.color * direct + lerp(_AmbientSide.rgb, _AmbientTop.rgb, normal.y * 0.5 + 0.5) * 0.7;
                #if _KIND_PLANT
                // Leaves glow a little with the sun behind them.
                glow += albedo * sun.color * pow(saturate(dot(-view, sun.direction)), 3) * 0.6 * sun.shadowAttenuation;
                #endif
                half3 color = albedo * light + glow;

                #if _KIND_PLANT || _KIND_BUILDING || _KIND_PIECE
                // A coat of varnish.
                if (_Board.z > 0.5) color += sun.color * sun.shadowAttenuation * pow(saturate(dot(normal, normalize(sun.direction + view))), 28) * 0.16;
                #endif

                if (shine > 0)
                {
                    half rim = pow(1 - saturate(dot(normal, view)), 4);
                    color = lerp(color, lerp(_Haze.rgb, _Zenith.rgb, 0.5), shine * (0.1 + 0.6 * rim));
                    color += sun.color * shine * sun.shadowAttenuation * pow(saturate(dot(normal, normalize(sun.direction + view))), 160) * 1.5;
                }
                return half4(Hazy(color, away), 1);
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
    }
}
