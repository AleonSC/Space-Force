// Stars as camera-facing quads with a size in pixels, so they stay crisp points at any resolution. Bright ones twinkle
// and carry a faint diffraction cross. Vertex: direction; uv = corner; uv2 = (size in px at 1080p, phase).
Shader "Orbital/Stars"
{
    Properties { _Intensity ("Intensity", Range(0, 8)) = 1.6 }
    SubShader
    {
        Tags { "RenderType" = "Background" "Queue" = "Background+1" "IgnoreProjector" = "True" }
        Pass
        {
            Blend One One
            Cull Off
            ZWrite Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "OrbitalCommon.cginc"

            float _Intensity;

            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float2 star : TEXCOORD1; };
            struct v2f { float4 pos : SV_POSITION; float3 color : COLOR; float3 uv : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                float4 clip = UnityObjectToClipPos(v.vertex);
                float px = v.star.x * _ScreenParams.y / 1080.0;
                clip.xy += v.uv * px / _ScreenParams.xy * clip.w * float2(1.0, _ProjectionParams.x < 0.0 ? -1.0 : 1.0);
                o.pos = clip;
                float twinkle = 0.82 + 0.18 * sin(_Time.y * (1.2 + 2.5 * frac(v.star.y * 7.3)) + v.star.y * 40.0);
                o.color = v.color.rgb * twinkle * _Intensity;
                o.uv = float3(v.uv, saturate((v.star.x - 6.0) / 8.0));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float d2 = dot(i.uv.xy, i.uv.xy);
                float core = exp(-d2 * 9.0);
                float2 a = abs(i.uv.xy);
                float cross1 = exp(-min(a.x, a.y) * 26.0) * saturate(1.0 - max(a.x, a.y)) * i.uv.z * 0.45;
                float edge = saturate((1.0 - max(a.x, a.y)) * 4.0);
                return float4(i.color * (core + cross1) * edge, 0.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
