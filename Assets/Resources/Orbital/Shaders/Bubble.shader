// Energy bubble: bright rim, clear middle, slow scan lines. Shields, the capture range and target markers.
Shader "Orbital/Bubble"
{
    Properties
    {
        [HDR] _Color ("Colour", Color) = (0.4, 0.85, 1, 1)
        _Fill ("Fill", Range(0, 1)) = 0.08
        _Power ("Rim power", Range(0.5, 8)) = 2.4
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+5" "IgnoreProjector" = "True" }
        Pass
        {
            Blend One One
            ZWrite Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "OrbitalCommon.cginc"

            float4 _Color;
            float _Fill, _Power;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; float height : TEXCOORD2; };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.height = v.vertex.y;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 V = normalize(_WorldSpaceCameraPos - i.world);
                float rim = pow(1.0 - saturate(dot(normalize(i.normal), V)), _Power);
                float scan = 0.75 + 0.25 * sin(i.height * 42.0 - _Time.y * 3.0);
                return float4(_Color.rgb * _Color.a * (rim + _Fill * scan), 0.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
