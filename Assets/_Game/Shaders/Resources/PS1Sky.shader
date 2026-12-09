// Sky dome drawn behind everything by PS1Camera: white fog at the horizon, the sky colour (black) above,
// using the same colours as the fog (PS1Fog.hlsl), so the far edge of the world disappears into it.
Shader "DontSayHello/PS1 Sky"
{
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "RenderPipeline"="UniversalPipeline" "PreviewType"="Skybox" }
        Cull Front ZWrite Off ZTest LEqual

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../PS1Fog.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.dir = positionWS - GetCameraPositionWS();
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // alpha 1 = not the stalker (PS1 Present)
                return half4(PS1FogColorDir(i.dir), 1);
            }
            ENDHLSL
        }
    }
}
