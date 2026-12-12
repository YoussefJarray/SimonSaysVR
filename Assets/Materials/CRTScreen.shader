// CRT TV screen shader - unlit, works in URP and Built-in, VR single-pass instanced ready.
// Use it as GestureRoundManager's "Screen Material Template" (the RT goes into _MainTex).
Shader "Custom/CRTScreen"
{
    Properties
    {
        [MainTexture] _MainTex ("Screen (Render Texture)", 2D) = "black" {}
        [MainColor] _Color ("Tint", Color) = (1,1,1,1)
        _Brightness ("Brightness (>1 glows with Bloom)", Range(0, 5)) = 1.6
        _Contrast ("Contrast", Range(0.5, 2)) = 1.1
        _BlackLevel ("Black Level (phosphor glow)", Range(0, 0.2)) = 0.025

        [Header(Shape)]
        _Curvature ("Curvature", Range(0, 0.5)) = 0.12
        _CornerRadius ("Corner Radius", Range(0, 0.3)) = 0.06
        _Vignette ("Vignette", Range(0, 2)) = 0.6

        [Header(Scanlines)]
        _ScanlineCount ("Scanline Count", Float) = 240
        _ScanlineIntensity ("Scanline Intensity", Range(0, 1)) = 0.35
        _ScanlineSpeed ("Scanline Scroll Speed", Float) = 0.5

        [Header(Phosphor Mask)]
        _MaskIntensity ("RGB Mask Intensity", Range(0, 1)) = 0.25
        _MaskDensity ("RGB Mask Density", Float) = 320

        [Header(Signal)]
        _Aberration ("Chromatic Aberration", Range(0, 0.02)) = 0.003
        _Jitter ("Horizontal Jitter", Range(0, 0.02)) = 0.0015
        _NoiseIntensity ("Noise / Static", Range(0, 1)) = 0.08
        _Flicker ("Flicker", Range(0, 0.3)) = 0.04
        _RollBarIntensity ("Rolling Bar", Range(0, 1)) = 0.15
        _RollBarSpeed ("Rolling Bar Speed", Float) = 0.25
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _Brightness, _Contrast, _BlackLevel;
            float _Curvature, _CornerRadius, _Vignette;
            float _ScanlineCount, _ScanlineIntensity, _ScanlineSpeed;
            float _MaskIntensity, _MaskDensity;
            float _Aberration, _Jitter, _NoiseIntensity, _Flicker;
            float _RollBarIntensity, _RollBarSpeed;

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv; // raw 0..1 screen UV (GestureRoundManager auto-fits it)
                return o;
            }

            float hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            // Barrel distortion around the center
            float2 Curve(float2 uv)
            {
                float2 c = uv - 0.5;
                float r2 = dot(c, c);
                c *= 1.0 + _Curvature * r2 * 4.0;
                return c + 0.5;
            }

            // Rounded-rectangle mask (1 inside the glass, 0 outside)
            float RoundedMask(float2 uv)
            {
                float2 q = abs(uv - 0.5) - (0.5 - _CornerRadius);
                float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - _CornerRadius;
                return 1.0 - smoothstep(-0.003, 0.003, d);
            }

            float3 SampleRT(float2 uv)
            {
                return tex2D(_MainTex, uv * _MainTex_ST.xy + _MainTex_ST.zw).rgb;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float t = _Time.y;
                float2 uv = Curve(i.uv);
                float inside = RoundedMask(uv);

                // Horizontal line jitter
                float scanRow = floor(uv.y * _ScanlineCount);
                uv.x += (hash12(float2(scanRow, floor(t * 30.0))) - 0.5) * _Jitter;

                // Chromatic aberration (stronger toward the edges)
                float2 dir = (uv - 0.5) * _Aberration * 2.0;
                float3 col;
                col.r = SampleRT(uv + dir).r;
                col.g = SampleRT(uv).g;
                col.b = SampleRT(uv - dir).b;

                // Contrast + black level glow
                col = saturate((col - 0.5) * _Contrast + 0.5);
                col = col * (1.0 - _BlackLevel) + _BlackLevel;

                // Scanlines
                float s = sin((uv.y * _ScanlineCount + t * _ScanlineSpeed) * UNITY_PI * 2.0) * 0.5 + 0.5;
                col *= 1.0 - _ScanlineIntensity * (1.0 - s);

                // RGB phosphor (aperture grille) mask
                float m = fmod(floor(uv.x * _MaskDensity), 3.0);
                float3 mask = m < 0.5 ? float3(1.3, 0.7, 0.7) : (m < 1.5 ? float3(0.7, 1.3, 0.7) : float3(0.7, 0.7, 1.3));
                col *= lerp(float3(1, 1, 1), mask, _MaskIntensity);

                // Rolling bright bar
                float bar = frac(uv.y + t * _RollBarSpeed);
                col *= 1.0 + _RollBarIntensity * smoothstep(0.85, 1.0, bar);

                // Static noise + flicker
                col += (hash12(uv * 1000.0 + frac(t) * 100.0) - 0.5) * _NoiseIntensity;
                col *= 1.0 - _Flicker * hash12(float2(floor(t * 24.0), 7.0));

                // Vignette
                float v = uv.x * uv.y * (1.0 - uv.x) * (1.0 - uv.y);
                col *= pow(saturate(16.0 * v), _Vignette * 0.5);

                col = max(col, 0.0) * _Brightness * _Color.rgb * inside;
                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}
