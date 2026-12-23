// The Moon: dusty ground with relief, lit by the sun, faintly by the Earth at night, and reddened when the Earth's
// shadow passes over it.
Shader "Orbital/Moon"
{
    Properties
    {
        _Ground ("Ground (until the maps are ready)", Color) = (0.25, 0.25, 0.25, 1)
        _MainTex ("Map", 2D) = "grey" {}
        _BumpMap ("Relief (tangent space)", 2D) = "bump" {}
        _MapBlend ("Maps faded in", Range(0, 1)) = 0
        _Relief ("Relief strength", Range(0, 3)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "OrbitalCommon.cginc"

            sampler2D _MainTex, _BumpMap;
            float4 _Ground;
            float _MapBlend, _Relief;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                float3 normal : TEXCOORD2;
                float3 local : TEXCOORD3;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.local = v.normal;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 N0 = normalize(i.normal);
                float3 V = normalize(_WorldSpaceCameraPos - i.world);
                float3 L = _OrbitalSunDir.xyz;
                float3 l = normalize(i.local);

                // The map is stretched sideways towards the poles: allow for it, or everything there smears towards them.
                float2 across = float2(sqrt(saturate(1.0 - l.y * l.y)), 1.0);
                float2 dx = ddx(i.uv) * across, dy = ddy(i.uv) * across;
                float3 albedo = lerp(_Ground.rgb, tex2Dgrad(_MainTex, i.uv, dx, dy).rgb, _MapBlend);
                float3 bump = tex2Dgrad(_BumpMap, i.uv, dx, dy).xyz * 2.0 - 1.0;

                // East / north on the sphere: the map's tangent frame, without needing mesh tangents.
                float3 eastL = normalize(float3(-l.z, 0.0, l.x) + float3(1e-5, 0, 0));
                float3 east = normalize(mul((float3x3)unity_ObjectToWorld, eastL));
                float3 north = normalize(mul((float3x3)unity_ObjectToWorld, cross(l, eastL)));
                float3 N = normalize(N0 + (east * bump.x + north * bump.y) * _Relief * _MapBlend);

                // Dust throws light back the way it came: hardly any darkening towards the edge of the full Moon.
                float ndl = saturate(dot(N, L)), ndv = saturate(dot(N0, V));
                float lit = 1.55 * ndl / (ndl + 0.35 * ndv + 0.12) * smoothstep(-0.02, 0.05, dot(N0, L));
                float sun = SunVisibility(i.world);
                float3 col = albedo * _OrbitalSunColor.rgb * lit * lerp(float3(0.16, 0.05, 0.02), float3(1, 1, 1), sun);

                // Night: starlight everywhere, earthshine on the side that faces us.
                float earth = saturate(dot(N, -normalize(i.world)));
                col += albedo * (float3(0.045, 0.052, 0.068) * (0.55 + 0.45 * dot(N, V)) + float3(0.040, 0.062, 0.095) * earth);
                return float4(col, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
