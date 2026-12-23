// The globe: day map with relief, sun glint on the oceans, cloud shadows, a warm terminator and city lights at night.
Shader "Orbital/Earth"
{
    Properties
    {
        _Ocean ("Ocean (until the maps are ready)", Color) = (0.03, 0.10, 0.22, 1)
        _MainTex ("Day map (A = city lights)", 2D) = "black" {}
        _BumpMap ("Relief (tangent space)", 2D) = "bump" {}
        _WaterTex ("Water mask (R)", 2D) = "white" {}
        _CloudTex ("Clouds (A)", 2D) = "black" {}
        _MapBlend ("Maps faded in", Range(0, 1)) = 0
        _Relief ("Relief strength", Range(0, 3)) = 1.3
        _NightGain ("City lights", Range(0, 12)) = 5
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

            sampler2D _MainTex, _BumpMap, _WaterTex, _CloudTex;
            float4 _Ocean;
            float _MapBlend, _Relief, _NightGain;
            float4x4 _WorldToCloud;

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

                float4 day = tex2D(_MainTex, i.uv);
                float3 bump = tex2D(_BumpMap, i.uv).xyz * 2.0 - 1.0;
                float water = tex2D(_WaterTex, i.uv).r * _MapBlend;
                float3 albedo = lerp(_Ocean.rgb, day.rgb, _MapBlend);

                // East / north on the sphere: the maps' tangent frame, without needing mesh tangents.
                float3 l = normalize(i.local);
                float3 eastL = normalize(float3(-l.z, 0.0, l.x) + float3(1e-5, 0, 0));
                float3 east = normalize(mul((float3x3)unity_ObjectToWorld, eastL));
                float3 north = normalize(mul((float3x3)unity_ObjectToWorld, cross(l, eastL)));
                float3 N = normalize(N0 + (east * bump.x + north * bump.y) * _Relief * _MapBlend);

                float mu = dot(N0, L);
                float daylight = smoothstep(-0.12, 0.10, mu);
                float3 sun = SunTint(mu);

                // Clouds overhead darken the ground a little way off, towards the sun.
                float3 shadowDir = normalize(mul((float3x3)_WorldToCloud, normalize(N0 + L * 0.018)));
                float cloudShadow = tex2Dlod(_CloudTex, float4(DirToUv(shadowDir), 0, 1.5)).a * _MapBlend;
                float cloudAbove = tex2Dlod(_CloudTex, float4(DirToUv(normalize(mul((float3x3)_WorldToCloud, N0))), 0, 1.5)).a * _MapBlend;

                float diffuse = saturate(dot(N, L)) * smoothstep(-0.02, 0.08, mu);
                float3 col = albedo * sun * diffuse * 1.30 * (1.0 - 0.6 * cloudShadow);

                // Sun glint: a tight core in a wide sheen, stronger at grazing angles.
                float3 H = normalize(L + V);
                float ndh = saturate(dot(N0, H));
                float fresnel = 0.25 + 0.75 * pow(1.0 - saturate(dot(H, V)), 4.0);
                float glint = pow(ndh, 420.0) * 1.1 + pow(ndh, 36.0) * 0.16;
                col += sun * glint * fresnel * water * smoothstep(0.0, 0.15, mu) * (1.0 - 0.8 * cloudShadow);

                // Night: a trace of moonlight, and the cities.
                float night = 1.0 - daylight;
                col += albedo * float3(0.020, 0.030, 0.055) * night;
                float city = day.a * day.a * _MapBlend * night * (1.0 - 0.75 * cloudAbove);
                col += float3(1.0, 0.62, 0.26) * city * _NightGain;

                return float4(col, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
