// Full-screen presentation of the low-res PS1 render texture (used on a UI RawImage).
// Adds the sanity glitch: colour drain, row jitter, slight colour split, vignette (no static).
// _Glitch (0-1) is driven by SanityGlitch; _Res is the render texture size.
Shader "DontSayHello/PS1 Present"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Glitch ("Glitch", Range(0,1)) = 0
        _Res ("Resolution", Vector) = (320,240,0,0)
        _ColorDepth ("Colour Levels (0 = off)", Float) = 32
        _Dither ("Dither Strength", Range(0,1)) = 0.6
        _Vignette ("Base Vignette", Range(0,1)) = 0.25
        _Monochrome ("Monochrome", Float) = 1
        _GlitchTear ("Glitch: Tearing", Range(0,2)) = 0.5
        _GlitchSplit ("Glitch: Colour Split", Range(0,2)) = 0.5
        _GlitchDrain ("Glitch: Colour Drain", Range(0,2)) = 0.5
        _GlitchGrain ("Glitch: Grain", Range(0,2)) = 0.5
        _GlitchStatic ("Glitch: Static", Range(0,2)) = 0
        _GlitchVignette ("Glitch: Vignette", Range(0,2)) = 0.5
        _Levels ("Levels (black, white, gamma)", Vector) = (0, 1, 1, 0)
        _Jump ("Jumpscare (0-1)", Range(0,1)) = 0
        _JumpRed ("Jumpscare: Red", Range(0,1)) = 1
        _JumpBlocks ("Jumpscare: Blocks", Range(0,2)) = 1
        _JumpShake ("Jumpscare: Shake", Range(0,2)) = 1
        _JumpGlitch ("Jumpscare: Glitch", Range(0,2)) = 1
        _JumpScan ("Jumpscare: Scanlines", Range(0,1)) = 0.5
        _Haze ("Concussion haze: blur + double vision + dark edges (0-1)", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Opaque" "IgnoreProjector"="True" "PreviewType"="Plane" }
        Cull Off ZWrite Off ZTest Always Blend Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Glitch, _ColorDepth, _Dither, _Vignette, _Monochrome;
            float _GlitchTear, _GlitchSplit, _GlitchDrain, _GlitchGrain, _GlitchStatic, _GlitchVignette;
            float4 _Levels;
            float _Jump, _JumpRed, _JumpBlocks, _JumpShake, _JumpGlitch, _JumpScan, _Haze;
            float4 _Res;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.uv; return o; }

            float hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            static const float bayer[16] = { 0,8,2,10, 12,4,14,6, 3,11,1,9, 15,7,13,5 };

            fixed4 frag(v2f i) : SV_Target
            {
                float g = saturate(_Glitch);
                float t = _Time.y;
                float2 uv = i.uv;
                float2 px = floor(uv * _Res.xy);

                // The stalker (alpha 0 in the render texture) is drawn clean, untouched by any glitch.
                fixed4 clean = tex2D(_MainTex, i.uv);
                bool stalker = clean.a < 0.5;
                if (stalker)
                {
                    fixed3 sc = clean.rgb;
                    if (_Monochrome > 0.5)
                    {
                        float sy = dot(saturate(sc), float3(0.2126, 0.7152, 0.0722));
                        sy = saturate((sy - _Levels.x) / max(_Levels.y - _Levels.x, 1e-3));
                        bool red = clean.r > 0.25 && clean.r > 3.0 * max(clean.g, clean.b);   // the blood on his knife (only his sprite has colour)
                        sc = red ? float3(clean.r, clean.r * 0.06, clean.r * 0.06) : pow(sy, max(_Levels.z, 0.01)).xxx;
                    }
                    return fixed4(saturate(sc), 1);
                }

                // Jumpscare (driven by JumpscareFX): shake, blocks jumping sideways, big tears. Updates at 24 fps for a stuttery feel.
                float j = saturate(_Jump);
                if (j > 0.001)
                {
                    float tj = floor(t * 24.0);
                    uv += (float2(hash(float2(tj, 1.3)), hash(float2(tj, 7.1))) - 0.5) * 0.035 * j * _JumpShake;
                    float2 blk = floor(uv * _Res.xy / float2(24.0, 10.0));
                    if (hash(blk + tj * 0.37) > 1.0 - 0.4 * j * saturate(_JumpBlocks))
                        uv.x += (hash(blk.yx + tj) - 0.5) * 0.3 * j * _JumpBlocks;
                    float row2 = floor(uv.y * _Res.y / 2.0);
                    uv.x += step(1.0 - 0.35 * j * saturate(_JumpGlitch), hash(float2(row2, tj * 1.7))) * (hash(float2(tj, row2)) - 0.5) * 0.18 * j * _JumpGlitch;
                    g = max(g, saturate(0.45 * j * _JumpGlitch)); // some sanity-glitch grain/split too, but keep the image readable
                }

                // Row jitter: random horizontal tears that get more frequent with glitch
                float row = floor(uv.y * _Res.y / 3.0);
                float tear = step(1.0 - g * 0.25 * saturate(_GlitchTear), hash(float2(row, floor(t * 12.0))));
                uv.x += tear * (hash(float2(row, t)) - 0.5) * 0.08 * g * _GlitchTear;
                // don't smear torn copies of him across the screen
                if (tex2D(_MainTex, uv).a < 0.5) uv = i.uv;

                // Chromatic split
                float split = g * g * 0.006 * _GlitchSplit;
                fixed3 col;
                fixed4 sr = tex2D(_MainTex, uv + float2(split, 0));
                col.r = sr.a < 0.5 ? tex2D(_MainTex, uv).r : sr.r;
                col.g = tex2D(_MainTex, uv).g;
                fixed4 sb = tex2D(_MainTex, uv - float2(split, 0));
                col.b = sb.a < 0.5 ? tex2D(_MainTex, uv).b : sb.b;

                // Concussion haze (car death wake-up): soft blur, a drifting double image, dark heavy edges.
                // Blood stays red: the blood mask below still comes from the sharp centre sample.
                float hz = saturate(_Haze);
                if (hz > 0.001)
                {
                    float r = hz * 0.010;
                    fixed3 acc = col;
                    acc += tex2D(_MainTex, uv + float2( r, 0)).rgb; acc += tex2D(_MainTex, uv + float2(-r, 0)).rgb;
                    acc += tex2D(_MainTex, uv + float2(0,  r * 1.33)).rgb; acc += tex2D(_MainTex, uv + float2(0, -r * 1.33)).rgb;
                    acc += tex2D(_MainTex, uv + float2( r,  r) * 0.7).rgb; acc += tex2D(_MainTex, uv + float2(-r, -r) * 0.7).rgb;
                    acc += tex2D(_MainTex, uv + float2( r, -r) * 0.7).rgb; acc += tex2D(_MainTex, uv + float2(-r,  r) * 0.7).rgb;
                    col = acc / 9.0;
                    float2 go = float2(0.028 + 0.012 * sin(t * 0.43), 0.006 * sin(t * 0.31)) * hz;
                    fixed3 ghost = (tex2D(_MainTex, uv + go).rgb + tex2D(_MainTex, uv + go * 1.15 + float2(r, 0)).rgb) * 0.5;
                    col = lerp(col, ghost, 0.42 * hz);
                }

                // Jumpscare ghost image (never a torn copy of him)
                if (j > 0.001)
                {
                    fixed4 gh = tex2D(_MainTex, uv + float2(0.025, 0.004) * j * _JumpGlitch);
                    if (gh.a > 0.5) col = lerp(col, max(col, gh.rgb), 0.5 * j);
                }

                // Blood keeps its colour in the grey world: its materials write alpha 0.6 (PS1 Lit _MaskAlpha) into the
                // render texture; everything else writes 1 (the stalker 0). Only those pixels skip the monochrome pass.
                float bloodR = col.r;
                float ma = tex2D(_MainTex, uv).a;
                float blood = step(0.52, ma) * step(ma, 0.7);   // only materials marked with _MaskAlpha 0.6 (the blood)

                // Colour drain
                float lum = dot(col, float3(0.299, 0.587, 0.114));
                col = lerp(col, lum.xxx * float3(0.9, 0.95, 1.0), saturate(g * 1.2 * _GlitchDrain));

                // Grain + rolling static band. Base grain is masked on pure black so the sky stays (0,0,0);
                // only the glitch itself (low sanity) is allowed to put noise into black areas.
                float blackMask = smoothstep(0.0, 0.06, lum);
                float grain = hash(px + frac(t) * 100.0) - 0.5;
                col += grain * (0.03 * blackMask + g * 0.35 * _GlitchGrain);

                // Static (off by default): rolling noise band + full-frame static flashes at very low sanity
                if (_GlitchStatic > 0.001)
                {
                    float band = smoothstep(0.08, 0.0, abs(frac(uv.y * 0.7 - t * 0.25) - 0.5) - 0.42);
                    col = lerp(col, hash(px * 1.3 + t).xxx, saturate(band * g * 0.6 * _GlitchStatic));
                    float flash = step(0.985, hash(float2(floor(t * 8.0), 3.0))) * smoothstep(0.7, 1.0, g);
                    col = lerp(col, hash(px + t * 7.0).xxx, saturate(flash * 0.8 * _GlitchStatic));
                }

                // Vignette (darker as glitch rises)
                float2 d = i.uv - 0.5;
                col *= 1.0 - dot(d, d) * (_Vignette + g * 1.6 * _GlitchVignette + hz * 2.6);
                col *= 1.0 - 0.35 * hz;   // dim

                // Monochrome (Rec.709 luminance) + levels. Black stays exactly 0 as long as the black point is >= 0.
                if (_Monochrome > 0.5)
                {
                    float y = dot(saturate(col), float3(0.2126, 0.7152, 0.0722));
                    y = saturate((y - _Levels.x) / max(_Levels.y - _Levels.x, 1e-3));
                    y = pow(y, max(_Levels.z, 0.01));
                    col = y.xxx;
                    if (blood > 0.5)
                    {
                        float br = saturate((bloodR * 1.15 - _Levels.x) / max(_Levels.y - _Levels.x, 1e-3));
                        br = pow(br, max(_Levels.z, 0.01) * 0.8);
                        // coarse PS1 steps with a visible ordered dither, so the blood reads as pixels like everything else
                        int bb = (int)fmod(px.x, 4.0) + (int)fmod(px.y, 4.0) * 4;
                        br = floor(br * 10.0 + bayer[bb] / 16.0) / 10.0;
                        col = float3(br, br * 0.07, br * 0.06);
                    }
                }

                // Jumpscare: scanlines, and the brights go red (black stays black -> red -> light red)
                if (j > 0.001)
                {
                    col *= 1.0 - _JumpScan * j * 0.6 * step(0.5, frac(px.y * 0.5));
                    float ry = dot(saturate(col), float3(0.2126, 0.7152, 0.0722));
                    float3 redCol = float3(saturate(ry * 1.6), ry * ry * 0.55, ry * ry * 0.5);
                    col = lerp(col, redCol, saturate(j * _JumpRed));
                }

                // PS1 colour quantisation with ordered dither
                if (_ColorDepth > 0.5)
                {
                    int bi = (int)fmod(px.x, 4.0) + (int)fmod(px.y, 4.0) * 4;
                    float dth = (bayer[bi] / 16.0 - 0.5) * _Dither / _ColorDepth;
                    dth *= step(1e-4, max(col.r, max(col.g, col.b))); // never dither black up to grey
                    col = floor((col + dth) * _ColorDepth + 0.5) / _ColorDepth;
                }
                return fixed4(saturate(col), 1);
            }
            ENDCG
        }
    }
}
