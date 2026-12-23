// Cloud shell: soft light through the terminator, with the side away from the sun shaded so the banks look thick.
Shader "Orbital/Clouds"
{
    Properties
    {
        _MainTex ("Clouds (A)", 2D) = "black" {}
        _Opacity ("Opacity", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-40" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "OrbitalCommon.cginc"

            sampler2D _MainTex;
            float _Opacity;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 normal : TEXCOORD1; float3 local : TEXCOORD2; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.local = v.normal;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 N = normalize(i.normal), L = _OrbitalSunDir.xyz;
                float3 l = normalize(i.local);
                float3 eastL = normalize(float3(-l.z, 0.0, l.x) + float3(1e-5, 0, 0));
                float3 east = normalize(mul((float3x3)unity_ObjectToWorld, eastL));
                float3 north = normalize(mul((float3x3)unity_ObjectToWorld, cross(l, eastL)));

                float a = tex2D(_MainTex, i.uv).a;
                // Density a short step towards the sun: more cloud there means this spot is in shade.
                float coslat = max(0.15, sqrt(saturate(1.0 - l.y * l.y)));
                float2 toSun = float2(dot(L, east) / (coslat * 2.0), dot(L, north)) * 0.0035;
                float ahead = tex2D(_MainTex, i.uv + toSun).a;
                float shade = saturate(1.0 - (ahead * 0.75 + (ahead - a) * 1.6));

                float mu = dot(N, L);
                float light = saturate((mu + 0.10) / 1.10);
                float3 col = SunTint(mu) * light * lerp(0.42, 1.12, shade);
                col += float3(0.010, 0.014, 0.024); // moonlit
                float alpha = a * _Opacity * lerp(0.55, 1.0, smoothstep(-0.2, 0.1, mu));
                return float4(col, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
