// Lit stone/cloth shader for the rune-carved art direction: URP PBR lighting + vertex-color tint,
// optional world-space triplanar albedo (arena), emission mask with pulse (runes, cracks) and a rim light
// that separates characters from the dark floor. T56: wind, a vertex sway for plants (the Flora material), the same in
// every pass so shadows and depth sway with them.
Shader "EG/Stylized"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1,1,1,1)
        [Toggle] _VertexColor ("Multiply Vertex Color", Float) = 0
        _WorldUV ("World UV Scale (0 = mesh UV)", Float) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.25
        _Metallic ("Metallic", Range(0,1)) = 0
        _EmissionMap ("Emission Mask", 2D) = "white" {}
        [HDR] _EmissionColor ("Emission Color", Color) = (0,0,0,1)
        _EmissionScroll ("Emission UV Scroll (xy)", Vector) = (0,0,0,0)
        _Pulse ("Emission Pulse Speed", Float) = 0
        [HDR] _RimColor ("Rim Color", Color) = (0,0,0,0)
        _RimPower ("Rim Power", Float) = 3
        _Fade ("Occlusion Fade (screen-door)", Range(0,1)) = 0
        _Wind ("Wind Sway (m)", Float) = 0
        _WindSpeed ("Wind Speed", Float) = 1.7
        _WindHeight ("Full Sway Height (m)", Float) = 0.6
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _EmissionMap_ST;
            half4 _BaseColor;
            half _VertexColor;
            float _WorldUV;
            half _Smoothness;
            half _Metallic;
            half4 _EmissionColor;
            float4 _EmissionScroll;
            half _Pulse;
            half4 _RimColor;
            half _RimPower;
            half _Fade;
            half _Wind;
            float _WindSpeed;
            float _WindHeight;
        CBUFFER_END

        // Wind (T56): plants lean downwind and back, more the higher above the ground (none at their foot), each in its own
        // phase; on average a little downwind (+X), like the Highland's trees.
        float3 Sway(float3 positionWS)
        {
            if (_Wind <= 0) return positionWS;
            float h = saturate(positionWS.y / max(_WindHeight, 0.01));
            float phase = dot(positionWS.xz, float2(0.71, 0.43));
            float gust = sin(_Time.y * _WindSpeed + phase) * 0.65 + sin(_Time.y * _WindSpeed * 2.37 + phase * 1.9) * 0.35;
            positionWS.xz += float2(1.0, 0.3) * (gust * 0.8 + 0.2) * _Wind * h * h;
            return positionWS;
        }

        // 4x4 Bayer screen-door: lets characters show through decor that is in front of them.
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half4 color : TEXCOORD3;
                half fogFactor : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                float3 positionWS = Sway(TransformObjectToWorld(input.positionOS.xyz));
                VertexNormalInputs n = GetVertexNormalInputs(input.normalOS);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.positionWS = positionWS;
                o.normalWS = n.normalWS;
                o.uv = input.uv;
                o.color = input.color;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half3 SampleAlbedo(float3 positionWS, float3 normalWS, float2 uv)
            {
                if (_WorldUV <= 0)
                    return SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv * _BaseMap_ST.xy + _BaseMap_ST.zw).rgb;
                float3 w = pow(abs(normalWS), 4);
                w /= (w.x + w.y + w.z);
                float3 p = positionWS * _WorldUV;
                half3 x = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, p.zy).rgb;
                half3 y = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, p.xz).rgb;
                half3 z = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, p.xy).rgb;
                return x * w.x + y * w.y + z * w.z;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                ClipFade(i.positionCS);
                float3 normalWS = normalize(i.normalWS);
                half3 albedo = SampleAlbedo(i.positionWS, normalWS, i.uv) * _BaseColor.rgb;
                albedo *= lerp(half3(1, 1, 1), i.color.rgb, _VertexColor);

                float2 euv = i.uv * _EmissionMap_ST.xy + _EmissionMap_ST.zw + _EmissionScroll.xy * _Time.y;
                half pulse = _Pulse > 0 ? 0.75 + 0.25 * sin(_Time.y * _Pulse) : 1.0;
                half3 emission = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, euv).rgb * _EmissionColor.rgb * pulse;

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

                half rim = pow(1.0h - saturate(dot(normalWS, d.viewDirectionWS)), _RimPower);

                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo;
                s.metallic = _Metallic;
                s.smoothness = _Smoothness;
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.alpha = 1;
                s.emission = emission + _RimColor.rgb * rim;

                half4 color = UniversalFragmentPBR(d, s);
                color.rgb = MixFog(color.rgb, i.fogFactor);
                return color;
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
                float3 p = Sway(TransformObjectToWorld(input.positionOS.xyz));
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
            float4 vert(Attributes input) : SV_POSITION { UNITY_SETUP_INSTANCE_ID(input); return TransformWorldToHClip(Sway(TransformObjectToWorld(input.positionOS.xyz))); }
            half frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack Off
}
