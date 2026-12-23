// The far sky: a generated Milky Way / nebula panorama on a dome that follows the camera.
Shader "Orbital/Nebula"
{
    Properties
    {
        _MainTex ("Panorama", 2D) = "black" {}
        _Intensity ("Intensity", Range(0, 4)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Background" "Queue" = "Background" "IgnoreProjector" = "True" }
        Pass
        {
            Cull Off
            ZWrite Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "OrbitalCommon.cginc"

            sampler2D _MainTex;
            float _Intensity;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 c = tex2D(_MainTex, i.uv).rgb;
                return float4(c * _Intensity + float3(0.0010, 0.0014, 0.0030), 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
