// "Shadow person": pitch-black, unlit silhouette with flickering dithered edges.
// The texture's alpha is a soft-edged silhouette mask; the shader thresholds it against
// per-pixel noise that changes several times a second, so the outline crawls slightly.
// Fog only partially fades him (_FogInfluence), so in white fog he reads as a dark shape.
Shader "DontSayHello/PS1 Shadow Person"
{
    Properties
    {
        _MainTex ("Silhouette (alpha)", 2D) = "white" {}
        _Color ("Color", Color) = (0,0,0,1)
        _EdgeNoise ("Edge Noise (0-1)", Range(0,1)) = 0.6
        _FlickerFps ("Edge Flicker FPS", Float) = 12
        _FogInfluence ("Fog Influence (0-1)", Range(0,1)) = 0.55
        _TexSize ("Texture Size (px)", Vector) = (64,128,0,0)
        _Dissolve ("Dissolve (0-1)", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" "RenderPipeline"="UniversalPipeline" }
        Cull Off

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half _EdgeNoise;
                float _FlickerFps;
                half _FogInfluence;
                float4 _TexSize;
                half _Dissolve;
            CBUFFER_END

            float _PS1Enabled;
            float4 _PS1SnapRes;
            float _PS1SnapStrength;
            #include "../PS1Fog.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 fog : TEXCOORD1; };

            float hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                float4 cs = TransformWorldToHClip(positionWS);
                // same vertex snap as PS1 Lit
                float amount = saturate(_PS1Enabled * _PS1SnapStrength);
                float2 grid = max(_PS1SnapRes.xy, 1.0);
                float2 ndc = cs.xy / cs.w;
                cs.xy = lerp(ndc, floor(ndc * grid + 0.5) / grid, amount) * cs.w;
                o.positionCS = cs;
                o.uv = v.uv;
                o.fog = PS1FogAt(positionWS, GetCameraPositionWS());
                o.fog.a *= _FogInfluence;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tx = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half a = tx.a;
                float2 px = floor(i.uv * _TexSize.xy);
                float n = hash(px + floor(_Time.y * _FlickerFps) * 17.0);
                // Inside (a≈1) always survives, outside (a≈0) never; the soft rim gets noisy.
                float threshold = lerp(0.5, n, _EdgeNoise);
                clip(a - threshold);
                clip(hash(px * 1.7 + 3.1) - _Dissolve * 1.01); // stable pixel dissolve when he gives up
                // the silhouette is black (rgb 0); only the knife in the stab frames has colour (grey steel, red blood)
                half3 col = lerp(_Color.rgb + tx.rgb, i.fog.rgb, i.fog.a);
                // Alpha 0 marks "stalker pixel" in the PS1 render texture; PS1 Present draws these
                // clean, on top of the sanity glitch (everything else in the scene writes alpha 1).
                return half4(col, 0);
            }
            ENDHLSL
        }
    }
}
