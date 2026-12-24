// A level's ground (T55, SPEC-v3 §9.1): one mesh, three textures blended in world space, so no tile and no seam shows.
// Grass is the base; earth comes through where a slow noise is high, under the decor (vertex blue) and towards the
// walkable edge; the path follows the main path (vertex red) with a noisy border, old stones where a noise lets them
// stay and trodden earth where they are gone; beyond the edge (vertex green)
// the ground darkens, so the edge reads. Each texture is read twice, the second time turned and scaled, and a slow noise
// mixes the two: the repeat of one photo is not seen. URP lighting: main and additional lights, their shadows, SSAO, fog.
Shader "EG/Ground"
{
    Properties
    {
        _GrassMap ("Grass", 2D) = "white" {}
        [Normal] _GrassNormal ("Grass Normal", 2D) = "bump" {}
        _GrassTint ("Grass Tint", Color) = (1,1,1,1)
        _GrassSize ("Grass Tile (m)", Float) = 2.5
        _DirtMap ("Earth", 2D) = "white" {}
        [Normal] _DirtNormal ("Earth Normal", 2D) = "bump" {}
        _DirtTint ("Earth Tint", Color) = (1,1,1,1)
        _DirtSize ("Earth Tile (m)", Float) = 1.3
        _PathMap ("Path", 2D) = "white" {}
        [Normal] _PathNormal ("Path Normal", 2D) = "bump" {}
        _PathTint ("Path Tint", Color) = (1,1,1,1)
        _PathSize ("Path Tile (m)", Float) = 2
        _PathWorn ("Path Stones Gone", Range(0,1)) = 0.45
        _NormalStrength ("Normal Strength", Range(0,2)) = 1
        _NoiseSize ("Noise Size (m)", Float) = 9
        _DirtAmount ("Earth in the Grass", Range(0,1)) = 0.25
        _EdgeDirt ("Earth at the Edge", Range(0,1)) = 0.5
        _EdgeDarken ("Darker beyond the Edge", Range(0,1)) = 0.35
        _MacroVariation ("Slow Light and Dark", Range(0,1)) = 0.25
        _Smoothness ("Smoothness", Range(0,1)) = 0.08
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _GrassTint, _DirtTint, _PathTint;
            float _GrassSize, _DirtSize, _PathSize;
            half _NormalStrength;
            float _NoiseSize;
            half _PathWorn, _DirtAmount, _EdgeDirt, _EdgeDarken, _MacroVariation, _Smoothness;
        CBUFFER_END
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_GrassMap); SAMPLER(sampler_GrassMap);
            TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
            TEXTURE2D(_DirtMap); SAMPLER(sampler_DirtMap);
            TEXTURE2D(_DirtNormal); SAMPLER(sampler_DirtNormal);
            TEXTURE2D(_PathMap); SAMPLER(sampler_PathMap);
            TEXTURE2D(_PathNormal); SAMPLER(sampler_PathNormal);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            };

            Varyings vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.color = input.color;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            // Value noise and three octaves of it: 0..1, smooth, never repeating over a level.
            float Hash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p), u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
            }

            float Fbm(float2 p) { return ValueNoise(p) * 0.5 + ValueNoise(p * 2.03 + 5.1) * 0.3 + ValueNoise(p * 4.11 + 9.7) * 0.2; }

            static const float Turn = 0.61;   // the second reading's turn (radians) and scale
            static const float Shrink = 0.77;

            // One texture read twice (as it is, and turned, scaled, shifted) and mixed by `mix`: its albedo and its normal
            // (tangent space, the turned one turned back so both lean the same way).
            void Read(TEXTURE2D_PARAM(albedoMap, albedoSampler), TEXTURE2D_PARAM(normalMap, normalSampler), float2 uv, float mix, float2 shift,
                      out half3 albedo, out half3 normalTS)
            {
                float s = sin(Turn), c = cos(Turn);
                float2 uv2 = mul(float2x2(c, -s, s, c), uv) * Shrink + shift;
                albedo = lerp(SAMPLE_TEXTURE2D(albedoMap, albedoSampler, uv).rgb, SAMPLE_TEXTURE2D(albedoMap, albedoSampler, uv2).rgb, mix);
                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(normalMap, normalSampler, uv), _NormalStrength);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(normalMap, normalSampler, uv2), _NormalStrength);
                n2.xy = mul(float2x2(c, s, -s, c), n2.xy);   // back from the turned reading's frame
                normalTS = normalize(lerp(n1, n2, mix));
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 w = i.positionWS.xz;
                float slow = Fbm(w / _NoiseSize);                    // patches of earth, light and dark
                float fine = Fbm(w / (_NoiseSize * 0.31) + 41.7);    // the ragged borders of the path and the bare earth
                float mixG = smoothstep(0.3, 0.7, Fbm(w / 7.3 + 3.1)), mixD = smoothstep(0.3, 0.7, Fbm(w / 6.1 + 13.7)), mixP = smoothstep(0.3, 0.7, Fbm(w / 8.9 + 27.3));

                half3 grass, dirt, stones, nGrass, nDirt, nPath;
                Read(TEXTURE2D_ARGS(_GrassMap, sampler_GrassMap), TEXTURE2D_ARGS(_GrassNormal, sampler_GrassNormal), w / _GrassSize, mixG, float2(0.37, 0.71), grass, nGrass);
                Read(TEXTURE2D_ARGS(_DirtMap, sampler_DirtMap), TEXTURE2D_ARGS(_DirtNormal, sampler_DirtNormal), w / _DirtSize, mixD, float2(0.53, 0.19), dirt, nDirt);
                Read(TEXTURE2D_ARGS(_PathMap, sampler_PathMap), TEXTURE2D_ARGS(_PathNormal, sampler_PathNormal), w / _PathSize, mixP, float2(0.11, 0.43), stones, nPath);

                half path = i.color.r, edge = i.color.g, bare = i.color.b;
                half earth = saturate((slow - (1.0 - _DirtAmount)) / 0.12);
                earth = max(earth, smoothstep(0.25, 0.75, bare + (fine - 0.5) * 0.5));
                earth = max(earth, edge * _EdgeDirt);
                half way = smoothstep(0.42, 0.58, path + (fine - 0.5) * 0.45);
                half stone = way * smoothstep(_PathWorn - 0.08, _PathWorn + 0.08, Fbm(w / 4.3 + 61.1));   // where the old stones stay
                earth = max(earth, way * 0.85);                                                         // the rest is trodden earth

                half3 albedo = lerp(lerp(grass * _GrassTint.rgb, dirt * _DirtTint.rgb, earth), stones * _PathTint.rgb, stone);
                albedo *= 1.0 - _EdgeDarken * smoothstep(0.5, 1.0, edge);
                albedo *= 1.0 + (slow - 0.5) * _MacroVariation;
                half3 nTS = normalize(lerp(lerp(nGrass, nDirt, earth), nPath, stone));

                // World-space reading: u along +x, v along +z; the frame leans with the mesh's normal.
                float3 n = normalize(i.normalWS);
                float3 t = normalize(float3(1, 0, 0) - n * n.x);
                float3 b = cross(t, n);
                float3 normalWS = normalize(t * nTS.x + b * nTS.y + n * nTS.z);

                InputData d = (InputData)0;
                d.positionWS = i.positionWS;
                d.positionCS = i.positionCS;
                d.normalWS = normalWS;
                d.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                d.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                d.fogCoord = i.fogFactor;
                d.bakedGI = SampleSH(normalWS);
                d.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                d.shadowMask = half4(1, 1, 1, 1);

                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo;
                s.smoothness = _Smoothness;
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.alpha = 1;

                half4 color = UniversalFragmentPBR(d, s);
                color.rgb = MixFog(color.rgb, i.fogFactor);
                return color;
            }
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
            struct Attributes { float4 positionOS : POSITION; };
            float4 vert(Attributes input) : SV_POSITION { return TransformObjectToHClip(input.positionOS.xyz); }
            half frag() : SV_Target { return 0; }
            ENDHLSL
        }

        // As URP's own (DepthNormalsPass.hlsl), with the mesh's normal: the SSAO here reads depth and normals.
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RealtimeLights.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };

            Varyings vert(Attributes input)
            {
                Varyings o;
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
