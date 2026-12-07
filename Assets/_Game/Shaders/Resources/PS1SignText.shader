// Text shader for WorldLabel (legacy TextMesh). Like the built-in text shader, but depth-tested
// (signs don't show through walls) and fogged with the PS1Camera fog.
Shader "DontSayHello/PS1 Sign Text"
{
    Properties
    {
        _MainTex ("Font Texture", 2D) = "white" {}
        _Color ("Text Color", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha
        Offset -1, -1

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            fixed4 _Color;
            fixed4 _PS1FogColor;
            float4 _PS1FogParams;

            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; float fog : TEXCOORD1; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color * _Color;
                o.uv = v.uv;
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float d = distance(wp, _WorldSpaceCameraPos);
                float fd = max(d - _PS1FogParams.x, 0.0) * _PS1FogParams.y;
                o.fog = saturate(1.0 - exp(-fd * fd));
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed a = tex2D(_MainTex, i.uv).a * i.color.a;
                clip(a - 0.05);
                fixed3 c = lerp(i.color.rgb, _PS1FogColor.rgb, i.fog);
                return fixed4(c, a);
            }
            ENDCG
        }
    }
}
