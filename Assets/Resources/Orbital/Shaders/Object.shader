// Everything built: satellites, stages, fragments, rocks. Colours come from the mesh's vertices (alpha = how strongly
// that part lights up by itself). Lit by the sun, darkened in the Earth's shadow, never fully black. GPU instanced.
Shader "Orbital/Object"
{
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
        [HDR] _Emission ("Self light", Color) = (0, 0, 0, 1)
        _Gloss ("Gloss", Range(0, 1)) = 0.5
        _Ambient ("Ambient", Range(0, 1)) = 0.16
        _Sun ("Sunlight that reaches it", Range(0, 1)) = 1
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
            #pragma multi_compile_instancing
            #include "OrbitalCommon.cginc"

            float4 _Color, _Emission;
            float _Gloss, _Ambient, _Sun;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; float4 color : COLOR; };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.color = v.color;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 N = normalize(i.normal), L = _OrbitalSunDir.xyz;
                float3 V = normalize(_WorldSpaceCameraPos - i.world);
                float3 albedo = i.color.rgb * _Color.rgb;
                float lit = lerp(0.12, 1.0, SunVisibility(i.world)) * _Sun;
                float ndl = saturate(dot(N, L));
                float ndh = saturate(dot(N, normalize(L + V)));
                float power = exp2(3.0 + 7.0 * _Gloss);
                float spec = pow(ndh, power) * (0.25 + 2.2 * _Gloss) * ndl;
                float rim = pow(1.0 - saturate(dot(N, V)), 3.0);

                // Earthshine: soft blue light from below.
                float3 down = -normalize(i.world);
                float earth = saturate(dot(N, down) * 0.5 + 0.5) * saturate(dot(-down, L) + 0.35);
                float3 col = albedo * (_OrbitalSunColor.rgb * ndl * 1.7 * lit + float3(0.30, 0.42, 0.62) * earth * 0.35 + _Ambient);
                col += _OrbitalSunColor.rgb * spec * lit;
                col += float3(0.35, 0.55, 0.8) * rim * 0.12;
                col += _Emission.rgb * i.color.a;
                return float4(col, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
