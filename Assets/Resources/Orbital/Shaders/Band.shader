// One orbital band as a hologram in the equatorial plane: the ring satellites are aimed at, degree ticks, the band's
// outer edge, a faint fill and a slow radar sweep. Vertices are in world units, so radii compare directly.
Shader "Orbital/Band"
{
    Properties
    {
        _Color ("Colour", Color) = (0.3, 0.9, 0.6, 1)
        _Radii ("Inner, ring, outer", Vector) = (1, 1.1, 1.4, 0)
        _Selected ("Selected", Range(0, 1)) = 0
        _Pulse ("Danger pulse", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "IgnoreProjector" = "True" }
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

            float4 _Color, _Radii;
            float _Selected, _Pulse;

            struct v2f { float4 pos : SV_POSITION; float2 plane : TEXCOORD0; };

            v2f vert(float4 vertex : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.plane = vertex.xz;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float r = length(i.plane);
                float turn = atan2(i.plane.y, i.plane.x) / (2.0 * ORBITAL_PI) + 0.5; // 0..1
                float2 g = float2(ddx(r), ddy(r));
                float px = max(1e-6, length(g)); // world units per pixel, along the radius

                float d = abs(r - _Radii.y) / px;
                float w = lerp(0.8, 1.5, _Selected) * (1.0 + _Pulse);
                float ring = exp(-d * d / (w * w)) + exp(-d / (7.0 * (1.0 + _Pulse))) * 0.22;

                // Ticks every 5 degrees, longer every 30.
                float major = abs(frac(turn * 12.0 + 0.5) - 0.5) / 12.0, minor = abs(frac(turn * 72.0 + 0.5) - 0.5) / 72.0;
                float arc = 2.0 * ORBITAL_PI * r / px;
                float ticks = smoothstep(1.3, 0.4, minor * arc) * step(d, 5.0) + smoothstep(1.6, 0.5, major * arc) * step(d, 11.0);

                // A sweep circling the band brightens the ring as it passes and trails off behind it.
                float behind = frac(turn - _Time.y * 0.045);
                float sweep = pow(behind, 14.0);

                float edge = exp(-abs(r - _Radii.z) / px * 0.9);
                float span = (r < _Radii.y ? _Radii.y - _Radii.x : _Radii.z - _Radii.y);
                float t = saturate(1.0 - abs(r - _Radii.y) / max(1e-4, span));
                float fill = t * t * (0.85 + 0.15 * sin(r / px * 0.9));
                float inside = step(_Radii.x, r) * step(r, _Radii.z);

                float a = ring * (0.22 + 0.50 * _Selected + sweep * 0.9)
                        + ticks * (0.07 + 0.33 * _Selected)
                        + edge * (0.05 + 0.10 * _Selected)
                        + fill * inside * (0.008 + 0.020 * _Selected + 0.05 * _Pulse + sweep * 0.03 * _Selected);
                return float4(_Color.rgb * a * (1.0 + _Pulse * 1.2), 0.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
