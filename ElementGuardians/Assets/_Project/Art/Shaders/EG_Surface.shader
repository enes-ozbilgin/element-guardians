// Moving surfaces (T65, SPEC-v3 §9.1): clear ice for the Tundra's frozen ponds and glaciers; lava for the Volcano's (T67,
// the _LAVA side, below). URP lighting like EG/Ground (main and additional lights, their shadows, SSAO, fog); fades in front
// of a character like EG/Stylized.
// The ice is dark where it is clear and deep and pale where it is frosted: the vertex alpha says how clear (1 deep, 0
// frosted), the vertex colour carries the kit's baked shade. On its surface a network of white cracks; a fainter one
// deeper in, seen through the clear ice along the view ray; patches of frost; snow dust that the wind drives over it
// (downwind +X, as EG/Stylized's plants sway); glints that twinkle; the sky's sheen. Every pattern is in world space, the
// cracks in each face's own plane: a glacier's walls take them as well as a pond, with no seam between pieces.
Shader "EG/Surface"
{
    Properties
    {
        _DeepColor ("Clear Ice", Color) = (0.03, 0.16, 0.26, 1)
        _ShallowColor ("Frosted Ice", Color) = (0.62, 0.82, 0.92, 1)
        _FrostColor ("Frost and Snow Dust", Color) = (0.9, 0.95, 1, 1)
        _CrackColor ("Cracks", Color) = (0.85, 0.95, 1, 1)
        _CrackSize ("Crack Cells (m)", Float) = 1.4
        _CrackWidth ("Crack Width (of a cell)", Range(0.005, 0.2)) = 0.035
        _Depth ("Deep Cracks Below (m)", Float) = 0.35
        _DeepCracks ("Deep Cracks", Range(0, 1)) = 0.3
        _Frost ("Frost Patches", Range(0, 1)) = 0.25
        _FrostSize ("Frost Patch Size (m)", Float) = 1.5
        _Drift ("Drifting Snow Speed (m/s)", Float) = 0.6
        _DriftAmount ("Drifting Snow", Range(0, 1)) = 0.35
        _Sparkle ("Glints", Range(0, 4)) = 1.5
        _Smoothness ("Smoothness", Range(0, 1)) = 0.88
        _Sheen ("Sky Sheen", Range(0, 1)) = 0.35
        [HDR] _EmissionColor ("Inner Light (lava: its glow)", Color) = (0, 0, 0, 1)
        [Toggle(_LAVA)] _Lava ("Lava, not Ice", Float) = 0
        _CrustColor ("Lava Crust", Color) = (0.06, 0.05, 0.05, 1)
        _Flow ("Lava Flow (m/s)", Float) = 0.15
        _Fade ("Occlusion Fade (screen-door)", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _DeepColor, _ShallowColor, _FrostColor, _CrackColor, _EmissionColor, _CrustColor;
            float _CrackSize, _CrackWidth, _Depth, _FrostSize, _Drift, _Flow;
            half _DeepCracks, _Frost, _DriftAmount, _Sparkle, _Smoothness, _Sheen, _Fade;
        CBUFFER_END

        // 4x4 Bayer screen-door, as EG/Stylized: lets characters show through decor that is in front of them.
        void ClipFade(float4 positionCS)
        {
            if (_Fade <= 0) return;
            static const float bayer[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
            uint2 p = uint2(positionCS.xy) % 4;
            clip((bayer[p.y * 4 + p.x] + 0.5) / 16.0 - _Fade);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local_fragment _LAVA

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;
                half fogFactor : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.color = input.color;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            float Hash13(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            float2 Hash22(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            // Value noise (0..1, smooth) and three octaves of it.
            float Noise(float3 p)
            {
                float3 i = floor(p), f = frac(p), u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash13(i), Hash13(i + float3(1, 0, 0)), u.x), lerp(Hash13(i + float3(0, 1, 0)), Hash13(i + float3(1, 1, 0)), u.x), u.y),
                            lerp(lerp(Hash13(i + float3(0, 0, 1)), Hash13(i + float3(1, 0, 1)), u.x), lerp(Hash13(i + float3(0, 1, 1)), Hash13(i + float3(1, 1, 1)), u.x), u.y), u.z);
            }

            float Fbm(float3 p) { return Noise(p) * 0.5 + Noise(p * 2.03 + 5.1) * 0.3 + Noise(p * 4.11 + 9.7) * 0.2; }

            // The face's own plane, picked by the largest axis of its normal: cracks lie flat on a pond, stand on a wall.
            float2 Plane(float3 p, float3 n)
            {
                float3 a = abs(n);
                return a.y >= a.x && a.y >= a.z ? p.xz : (a.x >= a.z ? p.zy : p.xy);
            }

            // How far p is from the nearest wall between cells (one unit wide, a point scattered in each): F2 - F1, about
            // twice the distance. The walls are the cracks, plates of ice between them. In the face's plane, not in 3D: a
            // plane cutting 3D cells at a slant draws wide soft bands.
            float CellWall(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float d1 = 8.0, d2 = 8.0;
                [unroll] for (int y = -1; y <= 1; y++)
                [unroll] for (int x = -1; x <= 1; x++)
                {
                    float2 g = float2(x, y);
                    float2 r = g + Hash22(i + g) - f;
                    float d = dot(r, r);
                    if (d < d1) { d2 = d1; d1 = d; }
                    else if (d < d2) d2 = d;
                }
                return sqrt(d2) - sqrt(d1);
            }

            // A line `width` wide along the cell walls, soft by a pixel's worth so it does not crawl; `soft` widens the blur.
            half Crack(float wall, float width, float soft)
            {
                float aa = fwidth(wall) + soft;
                return 1.0 - smoothstep(width - aa, width + aa, wall);
            }

            // A surface is not quite flat: a height h bends its normal (bump mapping from the screen-space derivatives of the
            // height, Mikkelsen 2010), so the sun's glare breaks up.
            float3 Bump(float3 P, float3 N, float h)
            {
                float3 dpdx = ddx(P), dpdy = ddy(P);
                float3 r1 = cross(dpdy, N), r2 = cross(N, dpdx);
                float det = dot(dpdx, r1);
                float3 bumped = normalize(abs(det) * N - sign(det) * (ddx(h) * r1 + ddy(h) * r2));
                return det != 0 ? bumped : N;
            }

            // Glints: a few points in every few centimetres flash now and then.
            half Glint(float3 P)
            {
                float3 g = P / 0.04, cell = floor(g);
                float pick = Hash13(cell + 0.5);
                float3 at = Hash33(cell) * 0.6 + 0.2;
                return step(0.97, pick) * (1.0 - smoothstep(0.08, 0.3, length(frac(g) - at)))
                     * pow(saturate(sin(_Time.y * (1.5 + pick * 5.0) + pick * 61.0)), 12.0);
            }

            // URP's lighting and the fog.
            half4 Lit(Varyings i, float3 P, float3 N, float3 V, half3 albedo, half smoothness, half3 emission)
            {
                InputData d = (InputData)0;
                d.positionWS = P;
                d.positionCS = i.positionCS;
                d.normalWS = N;
                d.viewDirectionWS = V;
                d.shadowCoord = TransformWorldToShadowCoord(P);
                d.fogCoord = i.fogFactor;
                d.bakedGI = SampleSH(N);
                d.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                d.shadowMask = half4(1, 1, 1, 1);

                SurfaceData sd = (SurfaceData)0;
                sd.albedo = albedo;
                sd.smoothness = smoothness;
                sd.normalTS = half3(0, 0, 1);
                sd.occlusion = 1;
                sd.alpha = 1;
                sd.emission = emission;

                half4 color = UniversalFragmentPBR(d, sd);
                color.rgb = MixFog(color.rgb, i.fogFactor);
                return color;
            }

            // Lava (T67): molten where the vertex alpha is high, a crust where it has cooled. The surface creeps downhill
            // along its face (on a level pool, slowly one way) and churns as it goes; the crust breaks into plates that ride
            // on it, the molten lava glowing in the cracks between them and along their still hot rims, sparks on the crust.
            // All its light is _EmissionColor's hue family: hotter toward yellow, a cooling skin toward deep red.
            half4 Lava(Varyings i, float3 P, float3 N, float3 V)
            {
                half heat = saturate(i.color.a);
                float3 down = float3(0.3, -1.0, 0.2);
                float3 Q = P - (down - N * dot(down, N)) * (_Time.y * _Flow);   // the surface, carried along its face
                float2 face = Plane(Q, N);
                float t = _Time.y * _Flow * 0.5;
                float2 warp = float2(Noise(float3(face * 0.8, t)), Noise(float3(face * 0.8 + 4.7, t + 2.3))) - 0.5;
                float molten = Fbm(float3(face * 1.2 + warp * 1.8, t));
                half3 glow = _EmissionColor.rgb;
                half3 lava = lerp(glow * half3(0.5, 0.2, 0.1), glow, smoothstep(0.3, 0.55, molten));
                lava = lerp(lava, glow * half3(1.0, 1.4, 1.8), smoothstep(0.62, 0.85, molten));
                lava *= lerp(half3(0.55, 0.3, 0.2), half3(1, 1, 1), heat);   // a crust's cracks: dimmer and redder than an open flow

                // The crust: plates of a cell pattern, all of it where the lava has cooled, none where it is hottest; hairline
                // cracks between cool plates, rivers of lava between the islands where it is still hot.
                half cover = saturate(1.25 - heat * 1.5 + (Noise(Q * 0.7 + 3.0) - 0.5) * 0.5);
                float wall = CellWall(face / _CrackSize + 7.1 + warp * 0.3);
                float gap = _CrackWidth + 0.5 * (1.0 - cover);
                half plate = (1.0 - Crack(wall, gap, 0.0)) * step(0.05, cover);
                half rim = plate * (1.0 - smoothstep(gap, gap + 0.12, wall));

                half3 albedo = lerp(half3(0.02, 0.015, 0.01), _CrustColor.rgb * (0.75 + 0.5 * Noise(Q * 3.1)) * i.color.rgb, plate);
                half3 emission = lava * (1.0 - plate) + glow * half3(0.5, 0.2, 0.1) * rim + Glint(Q) * plate * _Sparkle * lava;
                return Lit(i, P, Bump(P, N, 0.012 * plate), V, albedo, lerp(0.55, 0.15, plate), emission);
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                ClipFade(i.positionCS);
                float3 P = i.positionWS;
                float3 N = normalize(i.normalWS);
                float3 V = GetWorldSpaceNormalizeViewDir(P);
            #if defined(_LAVA)
                return Lava(i, P, N, V);
            #else
                half clarity = saturate(i.color.a);

                // The cracks: on the surface, wider and narrower along their length, where a slow noise lets them run, a
                // finer set branching off between them; and deeper in, seen through the clear ice further along the view ray
                // (an orthographic camera sees them at one fixed offset), softer.
                float2 face = Plane(P, N);
                face += _CrackSize * 0.16 * float2(Noise(P * 2.3) - 0.5, Noise(P * 2.3 + 9.2) - 0.5);   // walls that wander, not straight
                half crack = Crack(CellWall(face / _CrackSize + 7.1), _CrackWidth * (0.5 + Noise(P * 2.3)), 0.0)
                           * smoothstep(0.38, 0.58, Fbm(P / (_CrackSize * 1.6) + 3.3));
                crack = max(crack, 0.6 * Crack(CellWall(face / (_CrackSize * 0.45) + 11.3), _CrackWidth * 0.8, 0.0)
                                 * smoothstep(0.5, 0.7, Fbm(P / (_CrackSize * 0.9) + 8.1)));
                float3 below = P - V * (_Depth / max(dot(N, V), 0.3));
                half deep = Crack(CellWall(Plane(below, N) / (_CrackSize * 1.8) + 17.3), _CrackWidth, 0.012)
                          * smoothstep(0.35, 0.55, Fbm(below / (_CrackSize * 2.2) + 21.0)) * _DeepCracks;

                // Frost in patches; on a face that looks up, the less clear the ice the more of it (a shore that is all
                // frost); a wall's pale ice stays ice.
                float t = 0.68 - _Frost * 0.3 - (1.0 - clarity) * 0.32 * saturate(N.y);
                half frost = smoothstep(t - 0.06, t + 0.06, Fbm(P / _FrostSize)) * (0.75 + 0.25 * Noise(P * 9.0));

                // Snow dust the wind drives over the upward faces: long streaks that run downwind, coming and going in gusts.
                float2 D = float2(0.958, 0.287), Q = float2(-D.y, D.x);
                float s = dot(P.xz, D), q = dot(P.xz, Q), run = _Time.y * _Drift;
                half gust = smoothstep(0.4, 0.7, Noise(float3((s - run) * 0.08, q * 0.25, 3.7)));
                half drift = smoothstep(0.55, 0.85, Noise(float3((s - run) * 0.45, q * 3.2, 0.5))) * gust * _DriftAmount * saturate(N.y * 3.0 - 2.0);

                half3 body = lerp(_ShallowColor.rgb, _DeepColor.rgb, clarity);
                body = lerp(body, lerp(body, _CrackColor.rgb, 0.35), deep * clarity);
                half3 albedo = lerp(body, _FrostColor.rgb, frost);
                albedo = lerp(albedo, _CrackColor.rgb, crack * (1.0 - frost * 0.6));
                albedo = lerp(albedo, _FrostColor.rgb, drift);
                albedo *= i.color.rgb;   // the kit's baked shade

                // A frozen surface is not quite flat: a slow swell and the cracks' grooves bend its normal.
                N = Bump(P, N, 0.004 * Noise(P * 1.3) - 0.004 * crack);
                half glint = Glint(P) * _Sparkle * (0.35 + 0.65 * max(frost, drift));   // more on frost
                half fresnel = pow(1.0 - saturate(dot(N, V)), 3.0);
                half3 sky = SampleSH(reflect(-V, N)) * _Sheen * lerp(0.25, 1.0, fresnel) * (1.0 - frost) * (1.0 - drift);
                return Lit(i, P, N, V, albedo, lerp(_Smoothness, 0.35, max(frost, drift)) * (1.0 - 0.4 * crack),
                           _EmissionColor.rgb * (0.4 + 0.6 * clarity) * (1.0 - frost) + sky + glint * _FrostColor.rgb * 3.0);
            #endif
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };

            float4 vert(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 p = TransformObjectToWorld(input.positionOS.xyz);
                float3 n = TransformObjectToWorldNormal(input.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDir = normalize(_LightPosition - p);
            #else
                float3 lightDir = _LightDirection;
            #endif
                float4 c = TransformWorldToHClip(ApplyShadowBias(p, n, lightDir));
            #if UNITY_REVERSED_Z
                c.z = min(c.z, UNITY_NEAR_CLIP_VALUE);
            #else
                c.z = max(c.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return c;
            }

            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            float4 vert(Attributes input) : SV_POSITION { UNITY_SETUP_INSTANCE_ID(input); return TransformObjectToHClip(input.positionOS.xyz); }
            half frag() : SV_Target { return 0; }
            ENDHLSL
        }

        // As URP's own (DepthNormalsPass.hlsl) and EG/Ground's, with the mesh's normal: the SSAO here reads depth and normals.
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RealtimeLights.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            void frag(Varyings input, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = PackNormalOctQuadEncode(normalize(input.normalWS));
                outNormalWS = half4(PackFloat2To888(saturate(oct * 0.5 + 0.5)), 0.0);
            #else
                outNormalWS = half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            #endif
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }
    }
    FallBack Off
}
