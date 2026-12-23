// Soft round sprites, for particles and the glints around satellites. Additive by default; smoke uses alpha blending.
Shader "Orbital/Particle"
{
    Properties
    {
        [HDR] _Color ("Tint", Color) = (1, 1, 1, 1)
        _Intensity ("Intensity", Range(0, 16)) = 2.5
        _Sharpness ("Core sharpness", Range(1, 12)) = 4
        [HideInInspector] _SrcBlend ("Src", Float) = 5
        [HideInInspector] _DstBlend ("Dst", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "IgnoreProjector" = "True" }
        Pass
        {
            Blend [_SrcBlend] [_DstBlend]
            Cull Off
            ZWrite Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "OrbitalCommon.cginc"

            float4 _Color;
            float _Intensity, _Sharpness;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color * _Color;
                o.uv = v.uv * 2.0 - 1.0;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float r2 = dot(i.uv, i.uv);
                float edge = saturate(1.0 - r2);
                float a = exp(-r2 * _Sharpness) * edge;
                return float4(i.color.rgb * _Intensity, i.color.a * a);
            }
            ENDCG
        }
    }
    Fallback Off
}
