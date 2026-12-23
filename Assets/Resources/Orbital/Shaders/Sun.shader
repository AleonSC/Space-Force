// The sun: a blown-out disc, a soft corona with slow streamers, all additive (bloom does the rest).
Shader "Orbital/Sun"
{
    Properties { _Intensity ("Intensity", Range(0, 40)) = 14 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Background+2" "IgnoreProjector" = "True" }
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

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv * 2.0 - 1.0;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float r = length(i.uv);
                const float disc = 0.085;
                float core = smoothstep(disc, disc * 0.82, r);
                float ang = atan2(i.uv.y, i.uv.x) / (2.0 * ORBITAL_PI) + 0.5;
                // Streamers wrap around: blend two noise lookups across the seam.
                float n1 = ValueNoise(float2(ang * 26.0, r * 3.0 - _Time.y * 0.05));
                float n2 = ValueNoise(float2((ang - 1.0) * 26.0, r * 3.0 - _Time.y * 0.05));
                float rays = lerp(n1, n2, smoothstep(0.9, 1.0, ang));
                float falloff = pow(saturate(1.0 - r), 3.0);
                float corona = exp(-max(0.0, r - disc) * 13.0) * (0.55 + 0.75 * rays);
                float haze = falloff * 0.030;
                float3 col = float3(1.0, 0.95, 0.86) * core
                           + float3(1.0, 0.72, 0.38) * corona * 0.16 * falloff
                           + float3(1.0, 0.62, 0.32) * haze;
                return float4(col * _Intensity, 0.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
