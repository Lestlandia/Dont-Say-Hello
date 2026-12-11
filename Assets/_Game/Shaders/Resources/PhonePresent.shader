// The phone (frame, screen, charging icon) on its screen-fixed overlay canvas: the same monochrome, levels, sanity
// glitch (row tears, grain) and jumpscare red as the game picture (PS1 Present), which the overlay canvas skips.
// PhoneViewmodel copies the values from PS1Camera.PresentMaterial every frame. A UI shader: tint, alpha blending.
Shader "DontSayHello/Phone Present"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Monochrome ("Monochrome", Float) = 1
        _Levels ("Levels (black, white, gamma)", Vector) = (0, 1, 1, 0)
        _Glitch ("Glitch", Range(0,1)) = 0
        _GlitchTear ("Glitch: Tearing", Range(0,2)) = 0.5
        _GlitchGrain ("Glitch: Grain", Range(0,2)) = 0.5
        _Jump ("Jumpscare (0-1)", Range(0,1)) = 0
        _JumpRed ("Jumpscare: Red", Range(0,1)) = 1
        _JumpShake ("Jumpscare: Shake", Range(0,2)) = 1
        _JumpScan ("Jumpscare: Scanlines", Range(0,1)) = 0.5
        _PixelScale ("Screen pixels per phone pixel", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex; float4 _MainTex_ST; fixed4 _Color;
            float _Monochrome, _Glitch, _GlitchTear, _GlitchGrain, _Jump, _JumpRed, _JumpShake, _JumpScan, _PixelScale;
            float4 _Levels;

            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };

            v2f vert(appdata v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = TRANSFORM_TEX(v.uv, _MainTex); o.color = v.color * _Color; return o; }

            float hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            fixed4 frag(v2f i) : SV_Target
            {
                float g = saturate(_Glitch), j = saturate(_Jump), t = _Time.y;
                float2 px = floor(i.pos.xy / max(_PixelScale, 1.0));   // phone pixels, so grain and tears stay as coarse as the phone
                float2 uv = i.uv;

                // row tears (rows of 3 phone pixels slide sideways), as on the game picture
                float row = floor(px.y / 3.0);
                float tear = step(1.0 - g * 0.25 * saturate(_GlitchTear), hash(float2(row, floor(t * 12.0))));
                uv.x += tear * (hash(float2(row, t)) - 0.5) * 0.08 * g * _GlitchTear;
                if (j > 0.001) uv.x += (hash(float2(floor(t * 24.0), row)) - 0.5) * 0.03 * j * _JumpShake;

                fixed4 c = tex2D(_MainTex, uv) * i.color;

                // grain: never on pure black unless the glitch puts it there
                float lum = dot(c.rgb, float3(0.299, 0.587, 0.114));
                c.rgb += (hash(px + frac(t) * 100.0) - 0.5) * (0.03 * smoothstep(0.0, 0.06, lum) + g * 0.35 * _GlitchGrain);

                // monochrome (Rec.709 luminance) + the game's levels
                if (_Monochrome > 0.5)
                {
                    float y = dot(saturate(c.rgb), float3(0.2126, 0.7152, 0.0722));
                    y = saturate((y - _Levels.x) / max(_Levels.y - _Levels.x, 1e-3));
                    c.rgb = pow(y, max(_Levels.z, 0.01)).xxx;
                }

                // jumpscare: scanlines and the brights go red (the only colour the phone may show)
                if (j > 0.001)
                {
                    c.rgb *= 1.0 - _JumpScan * j * 0.6 * step(0.5, frac(px.y * 0.5));
                    float ry = dot(saturate(c.rgb), float3(0.2126, 0.7152, 0.0722));
                    c.rgb = lerp(c.rgb, float3(saturate(ry * 1.6), ry * ry * 0.55, ry * ry * 0.5), saturate(j * _JumpRed));
                }
                c.rgb = saturate(c.rgb);
                return c;
            }
            ENDCG
        }
    }
}
