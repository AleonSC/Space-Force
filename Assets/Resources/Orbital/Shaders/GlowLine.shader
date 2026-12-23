// Lines drawn as light: a hot core with a soft falloff to each side (uv.y runs across the line), additive.
// _Dashes > 0 breaks the line into dashes that flow along it at _Flow dashes per second.
Shader "Orbital/GlowLine"
{
    Properties
    {
        _Intensity ("Intensity", Range(0, 12)) = 2
        _Dashes ("Dashes along the line", Float) = 0
        _Flow ("Flow (dashes per second)", Float) = 0
        _DashFloor ("Brightness between dashes", Range(0, 1)) = 0.2
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" }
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

            float _Intensity, _Dashes, _Flow, _DashFloor;

            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float x = abs(i.uv.y * 2.0 - 1.0);
                float core = smoothstep(0.42, 0.10, x);
                float halo = (1.0 - x) * (1.0 - x) * 0.22;
                float a = core + halo;
                if (_Dashes > 0.0)
                {
                    float d = frac(i.uv.x * _Dashes - _Time.y * _Flow);
                    a *= lerp(_DashFloor, 1.0, smoothstep(0.0, 0.18, d) * smoothstep(0.62, 0.44, d));
                }
                float3 col = lerp(i.color.rgb, float3(1, 1, 1), core * 0.18);
                return float4(col * (a * i.color.a * _Intensity), 0.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
