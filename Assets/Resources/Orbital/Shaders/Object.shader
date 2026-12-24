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
                float3 V = normalize(_WorldSpaceCameraPos - i.world);
                float3 col = LitHardware(i.color.rgb * _Color.rgb, normalize(i.normal), V, i.world, _Gloss, _Ambient, _Sun);
                col += _Emission.rgb * i.color.a;
                return float4(col, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
