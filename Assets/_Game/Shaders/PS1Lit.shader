// PS1-style world shader for URP.
// - Vertex snapping (wobbly polygons) and affine texture mapping (warping textures)
// - Per-vertex (Gouraud) lighting: main light + additional lights (Forward and Forward+)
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
        CBUFFER_END

        // Globals set by PS1Camera
        float _PS1Enabled;
        float4 _PS1SnapRes;
        float _PS1AffineStrength; // global multiplier (PS1Camera)
        float _PS1SnapStrength;   // global multiplier (PS1Camera)
        half4 _PS1FogColor;
        float4 _PS1FogParams; // x = start, y = exp2 density

        half PS1Fog(float dist)
        {
            float d = max(dist - _PS1FogParams.x, 0.0) * _PS1FogParams.y;
            return saturate(1.0 - exp(-d * d));
        }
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
                half   fog        : TEXCOORD3;
                half4  color      : COLOR;
            };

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
                    Light l = GetAdditionalLight(lightIndex, positionWS);
                    col += l.color * saturate(dot(normalWS, l.direction)) * l.distanceAttenuation;
                LIGHT_LOOP_END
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
                o.positionCS = PS1Snap(positionCS);

                float2 uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.uvPersp = uv;
                o.uvAffine = float3(uv * o.positionCS.w, o.positionCS.w);

                float dist = distance(positionWS, GetCameraPositionWS());
                o.fog = PS1Fog(dist);
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uvAff = i.uvAffine.xy / i.uvAffine.z;
                float2 uv = lerp(i.uvPersp, uvAff, saturate(_AffineAmount * _PS1AffineStrength * _PS1Enabled));
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv) * _BaseColor;
                if (_AlphaClip > 0.5) clip(tex.a - _Cutoff);
                half3 col = tex.rgb * i.light + _EmissionColor.rgb;
                col = lerp(col, _PS1FogColor.rgb, i.fog);
                return half4(col, 1);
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
