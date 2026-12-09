// Additive light sprite (lamp light pool on the ground, lamp glow billboard).
// Unlit, no depth write, leaves the alpha channel alone (alpha marks the stalker for PS1Present).
// Same vertex snap as PS1 Lit; fog fades it out (_FogInfluence < 1 lets a glow shine through the fog a bit).
Shader "DontSayHello/PS1 Additive"
{
    Properties
    {
        _BaseMap ("Texture (white on black / alpha)", 2D) = "white" {}
        _BaseColor ("Color (x intensity)", Color) = (1,0.6,0.25,1)
        _FogInfluence ("Fog Influence (0-1)", Range(0,1)) = 1
        _SnapAmount ("Vertex Snap", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Blend One One
        ZWrite Off
        ColorMask RGB
        Cull Off
        Offset -1, -1

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _FogInfluence;
                half _SnapAmount;
            CBUFFER_END

            float _PS1Enabled;
            float4 _PS1SnapRes;
            float _PS1SnapStrength;
            #include "../PS1Fog.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half fog : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                float4 cs = TransformWorldToHClip(positionWS);
                float amount = saturate(_PS1Enabled * _SnapAmount * _PS1SnapStrength);
                float2 grid = max(_PS1SnapRes.xy, 1.0);
                float2 ndc = cs.xy / cs.w;
                cs.xy = lerp(ndc, floor(ndc * grid + 0.5) / grid, amount) * cs.w;
                o.positionCS = cs;
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                float dist = distance(positionWS, GetCameraPositionWS());
                o.fog = PS1FogFactor(dist) * _FogInfluence;
                // fade out completely before the far clip, so no glow pops in or out at the edge of the fog
                float far = max(_PS1FogParams.w, 1.0);
                o.fog = max(o.fog, saturate((dist - far * 0.75) / (far * 0.22)));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 t = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half k = t.a * max(t.r, max(t.g, t.b));     // works for white-with-alpha and white-on-black sprites
                return half4(_BaseColor.rgb * _BaseColor.a * k * (1.0 - i.fog), 0);
            }
            ENDHLSL
        }
    }
}
