// PS1-style world shader for URP.
// - Vertex snapping (wobbly polygons) and affine texture mapping (warping textures)
// - Per-vertex (Gouraud) lighting: main light + additional point lights (Forward and Forward+)
// - Spot lights (car headlights) per pixel, banded into 8 steps with a 4x4 ordered dither so they keep the PS1 look
// - Linear distance fog driven by PS1Camera globals
// The PS1 parts are switched off globally by PS1Camera (F1), via _PS1Enabled.
Shader "DontSayHello/PS1 Lit"
{
    Properties
    {
        _BaseMap ("Texture", 2D) = "white" {}
        _BaseColor ("Color", Color) = (1,1,1,1)
        [HDR] _EmissionColor ("Emission", Color) = (0,0,0,0)
        _AffineAmount ("Affine Warp (0-1, x PS1Camera global)", Range(0,1)) = 1
        _SnapAmount ("Vertex Snap (0-1, x PS1Camera global)", Range(0,1)) = 1
        [Toggle] _Unlit ("Unlit", Float) = 0
        [Toggle] _AlphaClip ("Alpha Clip", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0,1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _MaskAlpha ("Present Mask (1 = normal, 0.6 = keeps its colour in the grey world: blood)", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _EmissionColor;
            half _AffineAmount;
            half _SnapAmount;
            half _Unlit;
            half _AlphaClip;
            half _Cutoff;
            half _MaskAlpha;
        CBUFFER_END

        // Globals set by PS1Camera
        float _PS1Enabled;
        float4 _PS1SnapRes;
        float _PS1AffineStrength; // global multiplier (PS1Camera)
        float _PS1SnapStrength;   // global multiplier (PS1Camera)
        #include "PS1Fog.hlsl"
        half4 _PS1Ambient;

        float4 PS1Snap(float4 positionCS)
        {
            float amount = saturate(_PS1Enabled * _SnapAmount * _PS1SnapStrength);
            float2 grid = max(_PS1SnapRes.xy, 1.0);
            float2 ndc = positionCS.xy / positionCS.w;
            float2 snapped = floor(ndc * grid + 0.5) / grid;
            positionCS.xy = lerp(ndc, snapped, amount) * positionCS.w;
            return positionCS;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uvPersp    : TEXCOORD0;
                noperspective float3 uvAffine : TEXCOORD1; // uv * w, w
                half3  light      : TEXCOORD2;
                half4  fog        : TEXCOORD3;
                float3 positionWS : TEXCOORD4;
                half3  normalWS   : TEXCOORD5;
                half4  color      : COLOR;
            };

            // spot lights carry an angle attenuation (z != 0); point lights have (0, 1) there
            bool IsSpot(int perObjectLightIndex)
            {
            #if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
                half4 a = _AdditionalLightsBuffer[perObjectLightIndex].attenuation;
            #else
                half4 a = _AdditionalLightsAttenuation[perObjectLightIndex];
            #endif
                return a.z != 0.0;
            }
            int LoopToLightIndex(uint i)
            {
            #if USE_CLUSTER_LIGHT_LOOP
                return (int)i;
            #else
                return GetPerObjectLightIndex(i);
            #endif
            }

            half3 VertexLighting(float3 positionWS, half3 normalWS, float4 positionCS)
            {
                half3 col = _PS1Ambient.rgb;
                Light mainLight = GetMainLight();
                col += mainLight.color * saturate(dot(normalWS, mainLight.direction)) * mainLight.distanceAttenuation;

                InputData inputData = (InputData)0;
                inputData.positionWS = positionWS;
                float4 sp = ComputeScreenPos(positionCS);
                inputData.normalizedScreenSpaceUV = sp.xy / max(sp.w, 1e-5);

                #if USE_CLUSTER_LIGHT_LOOP
                UNITY_LOOP for (uint li = 0; li < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); li++)
                {
                    Light l = GetAdditionalLight(li, positionWS);
                    col += l.color * saturate(dot(normalWS, l.direction)) * l.distanceAttenuation;
                }
                #endif

                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    if (!IsSpot(LoopToLightIndex(lightIndex)))   // spots: per pixel in frag
                    {
                        Light l = GetAdditionalLight(lightIndex, positionWS);
                        col += l.color * saturate(dot(normalWS, l.direction)) * l.distanceAttenuation;
                    }
                LIGHT_LOOP_END
                return col;
            }

            static const half Bayer4[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

            half3 SpotLighting(float3 positionWS, half3 normalWS, float4 pixelPos)
            {
                half3 col = 0;
                InputData inputData = (InputData)0;
                inputData.positionWS = positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(pixelPos);
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    if (IsSpot(LoopToLightIndex(lightIndex)))
                    {
                        Light l = GetAdditionalLight(lightIndex, positionWS);
                        col += l.color * saturate(dot(normalWS, l.direction)) * l.distanceAttenuation;
                    }
                LIGHT_LOOP_END
                // PS1 look: 8 bands, ordered dither between them (only while the PS1 look is on)
                if (_PS1Enabled > 0.5)
                {
                    uint2 q = (uint2)pixelPos.xy & 3;
                    half d = (Bayer4[q.y * 4 + q.x] + 0.5) / 16.0;
                    col = floor(col * 8.0 + d) / 8.0;
                }
                return col;
            }

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                half3 normalWS = TransformObjectToWorldNormal(v.normalOS);
                float4 positionCS = TransformWorldToHClip(positionWS);

                o.light = _Unlit > 0.5 ? half3(1,1,1) : VertexLighting(positionWS, normalWS, positionCS);
                o.positionWS = positionWS;
                o.normalWS = normalWS;
                o.positionCS = PS1Snap(positionCS);

                float2 uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.uvPersp = uv;
                o.uvAffine = float3(uv * o.positionCS.w, o.positionCS.w);

                o.fog = PS1FogAt(positionWS, GetCameraPositionWS());
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uvAff = i.uvAffine.xy / i.uvAffine.z;
                float2 uv = lerp(i.uvPersp, uvAff, saturate(_AffineAmount * _PS1AffineStrength * _PS1Enabled));
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv) * _BaseColor;
                if (_AlphaClip > 0.5) clip(tex.a - _Cutoff);
                half3 light = i.light;
                if (_Unlit < 0.5) light += SpotLighting(i.positionWS, normalize(i.normalWS), i.positionCS);
                half3 col = tex.rgb * light + _EmissionColor.rgb;
                col = lerp(col, i.fog.rgb, i.fog.a);
                return half4(col, _MaskAlpha);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = PS1Snap(TransformObjectToHClip(v.positionOS.xyz));
                return o;
            }
            half frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack Off
}
