// Single-scattering atmosphere, marched along the view ray through a thin shell: blue limb by day, orange at the
// terminator, dark at night. The shell is exaggerated (about 5% of the radius) so it reads at every zoom.
Shader "Orbital/Atmosphere"
{
    Properties
    {
        _Top ("Outer radius", Float) = 1.055
        _ScaleHeight ("Scale height", Float) = 0.0115
        _Strength ("Strength", Range(0, 4)) = 1
        [HideInInspector] _Cull ("Cull", Float) = 2
        [HideInInspector] _ZTest ("ZTest", Float) = 4
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-30" "IgnoreProjector" = "True" }
        Pass
        {
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull [_Cull]
            ZTest [_ZTest]
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "OrbitalCommon.cginc"

            float _Top, _ScaleHeight, _Strength;

            struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; };

            v2f vert(float4 vertex : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.world = mul(unity_ObjectToWorld, vertex).xyz;
                return o;
            }

            #define STEPS 14

            float4 frag(v2f i) : SV_Target
            {
                float3 ro = _WorldSpaceCameraPos;
                float3 rd = normalize(i.world - ro);
                float3 L = _OrbitalSunDir.xyz;
                float b = dot(ro, rd), rr = dot(ro, ro);

                float shell = b * b - (rr - _Top * _Top);
                if (shell <= 0.0) return 0.0;
                shell = sqrt(shell);
                float t0 = max(0.0, -b - shell), t1 = -b + shell;
                float ground = b * b - (rr - 1.0);
                if (ground > 0.0 && b < 0.0) t1 = min(t1, -b - sqrt(ground));
                float dt = max(0.0, t1 - t0) / STEPS;

                // Rayleigh (rgb) and Mie, tuned to the real vertical optical depths for the exaggerated scale height.
                float3 betaR = float3(0.050, 0.118, 0.285) / _ScaleHeight;
                float betaM = 0.030 / _ScaleHeight;

                float3 sumR = 0.0, sumM = 0.0;
                float depth = 0.0;
                for (int k = 0; k < STEPS; k++)
                {
                    float3 p = ro + rd * (t0 + (k + 0.5) * dt);
                    float r = length(p);
                    float dens = exp(-max(0.0, r - 1.0) / _ScaleHeight);
                    float seg = dens * dt;
                    depth += seg * 0.5;
                    float mu = dot(p, L) / r;
                    // Air between this point and the sun: grows quickly towards the local horizon, dark below it.
                    float horizon = -sqrt(max(0.0, 1.0 - 1.0 / max(1.0, r * r)));
                    float above = mu - horizon;
                    float lit = smoothstep(-0.02, 0.10, above);
                    float airmass = 1.0 / (saturate(above) + 0.07);
                    float toSun = dens * _ScaleHeight * airmass;
                    float3 through = exp(-(betaR + betaM * 1.1) * (depth + toSun)) * lit;
                    sumR += seg * through;
                    sumM += seg * through;
                    depth += seg * 0.5;
                }

                float c = dot(rd, L);
                float phaseR = 0.0596831 * (1.0 + c * c);
                const float g = 0.78;
                float phaseM = 0.0795775 * (1.0 - g * g) / pow(max(1e-4, 1.0 + g * g - 2.0 * g * c), 1.5);
                float3 col = (sumR * betaR * phaseR + sumM * betaM * phaseM) * 11.0 * _Strength * _OrbitalSunColor.rgb;
                float3 trans = exp(-betaR * depth);
                float alpha = saturate(1.0 - dot(trans, float3(0.3333, 0.3333, 0.3333)));
                return float4(col, alpha * 0.6);
            }
            ENDCG
        }
    }
    Fallback Off
}
