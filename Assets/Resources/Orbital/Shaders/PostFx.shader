// The camera's finishing passes. 0: first downsample (tames single bright pixels), 1: downsample, 2: upsample and mix,
// 3: composite (bloom, sun flare, colour fringe, tone map, grade, vignette, grain, fades), 4: copy for the glass panels.
Shader "Hidden/Orbital/PostFx"
{
    Properties { _MainTex ("Source", 2D) = "black" {} }
    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex, _LowerTex, _BloomTex;
    float4 _MainTex_TexelSize, _LowerTex_TexelSize;
    float _Scatter, _Bloom, _Exposure, _Fringe, _Vignette, _Grain, _Fade, _Defocus;
    float4 _Sun;      // xy = viewport position, z = visibility, w = aspect
    float4 _Centre;   // xy = viewport centre of the view between the panels
    float4 _Alarm;    // rgb = tint, a = strength

    struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

    v2f vert(float4 vertex : POSITION, float2 uv : TEXCOORD0)
    {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.uv = uv;
        return o;
    }

    float Luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }
    float3 Grab(float2 uv) { return min(tex2Dlod(_MainTex, float4(uv, 0, 0)).rgb, 60.0); }

    // 13-tap downsample: five overlapping 2x2 boxes, which does not shimmer when small bright things move.
    float3 Down(float2 uv, bool tame)
    {
        float2 s = _MainTex_TexelSize.xy;
        float3 a = Grab(uv + s * float2(-2, 2)), b = Grab(uv + s * float2(0, 2)), c = Grab(uv + s * float2(2, 2));
        float3 d = Grab(uv + s * float2(-2, 0)), e = Grab(uv), f = Grab(uv + s * float2(2, 0));
        float3 g = Grab(uv + s * float2(-2, -2)), h = Grab(uv + s * float2(0, -2)), i = Grab(uv + s * float2(2, -2));
        float3 j = Grab(uv + s * float2(-1, 1)), k = Grab(uv + s * float2(1, 1));
        float3 l = Grab(uv + s * float2(-1, -1)), m = Grab(uv + s * float2(1, -1));
        float3 mid = (j + k + l + m) * 0.25;
        float3 tl = (a + b + d + e) * 0.25, tr = (b + c + e + f) * 0.25, bl = (d + e + g + h) * 0.25, br = (e + f + h + i) * 0.25;
        if (!tame) return mid * 0.5 + (tl + tr + bl + br) * 0.125;
        float w0 = 0.5 / (1.0 + Luma(mid) * 0.35), w1 = 0.125 / (1.0 + Luma(tl) * 0.35), w2 = 0.125 / (1.0 + Luma(tr) * 0.35);
        float w3 = 0.125 / (1.0 + Luma(bl) * 0.35), w4 = 0.125 / (1.0 + Luma(br) * 0.35);
        return (mid * w0 + tl * w1 + tr * w2 + bl * w3 + br * w4) / (w0 + w1 + w2 + w3 + w4);
    }

    float4 fragFirst(v2f i) : SV_Target { return float4(Down(i.uv, true), 1.0); }
    float4 fragDown(v2f i) : SV_Target { return float4(Down(i.uv, false), 1.0); }

    float4 fragUp(v2f i) : SV_Target
    {
        float2 s = _LowerTex_TexelSize.xy;
        float3 c = tex2D(_LowerTex, i.uv).rgb * 4.0;
        c += (tex2D(_LowerTex, i.uv + s * float2(1, 0)).rgb + tex2D(_LowerTex, i.uv - s * float2(1, 0)).rgb
            + tex2D(_LowerTex, i.uv + s * float2(0, 1)).rgb + tex2D(_LowerTex, i.uv - s * float2(0, 1)).rgb) * 2.0;
        c += tex2D(_LowerTex, i.uv + s).rgb + tex2D(_LowerTex, i.uv - s).rgb
           + tex2D(_LowerTex, i.uv + s * float2(1, -1)).rgb + tex2D(_LowerTex, i.uv + s * float2(-1, 1)).rgb;
        return float4(lerp(tex2D(_MainTex, i.uv).rgb, c / 16.0, _Scatter), 1.0);
    }

    // Filmic curve (Narkowicz's ACES fit).
    float3 Tonemap(float3 x) { return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14)); }

    // The scene is lit in linear light. A linear project encodes it when it reaches the screen; a gamma one does not.
    float3 Encode(float3 c)
    {
        #ifdef UNITY_COLORSPACE_GAMMA
        return LinearToGammaSpace(c);
        #else
        return c;
        #endif
    }

    float Blob(float2 p, float radius, float soft) { return smoothstep(radius, radius * (1.0 - soft), length(p)); }

    // Lens flare for the sun: a horizontal streak and a few ghosts on the line through the view's centre.
    float3 Flare(float2 uv)
    {
        float2 asp = float2(_Sun.w, 1.0);
        float2 p = (uv - _Sun.xy) * asp;
        float streak = exp(-abs(p.y) * 150.0) * exp(-abs(p.x) * 2.6) * 0.16;
        float3 col = float3(0.55, 0.75, 1.0) * streak;
        float2 axis = (_Centre.xy - _Sun.xy) * asp;
        col += float3(0.30, 0.55, 1.0) * Blob(p - axis * 0.55, 0.030, 0.6) * 0.050;
        col += float3(0.35, 1.00, 0.7) * Blob(p - axis * 1.32, 0.018, 0.5) * 0.060;
        col += float3(1.00, 0.55, 0.3) * Blob(p - axis * 1.62, 0.060, 0.35) * 0.022;
        col += float3(0.45, 0.55, 1.0) * Blob(p - axis * 2.05, 0.110, 0.25) * 0.014;
        return col * _Sun.z;
    }

    float4 fragComposite(v2f i) : SV_Target
    {
        float2 uv = i.uv, uvB = i.uv;
        #if UNITY_UV_STARTS_AT_TOP
        if (_MainTex_TexelSize.y < 0.0) uvB.y = 1.0 - uvB.y;
        #endif
        float2 away = uvB - _Centre.xy;
        float2 shift = away * dot(away, away) * _Fringe;
        float3 col;
        col.r = tex2D(_MainTex, uv - shift).r;
        col.g = tex2D(_MainTex, uv).g;
        col.b = tex2D(_MainTex, uv + shift).b;
        float3 bloom = tex2D(_BloomTex, uvB).rgb;
        col = lerp(col, bloom, _Bloom);
        col = lerp(col, bloom * 0.55, _Defocus);
        col += Flare(uvB);

        col = Tonemap(col * _Exposure);
        // Grade: a little contrast and saturation, cool shadows.
        float l = Luma(col);
        col = lerp(float3(l, l, l), col, 1.12);
        col += float3(-0.0012, 0.0, 0.0030) * (1.0 - smoothstep(0.0, 0.25, l));

        float2 v = away * float2(_Sun.w * 0.62, 1.0);
        col *= 1.0 - _Vignette * smoothstep(0.35, 1.05, length(v));
        col = lerp(col, _Alarm.rgb, _Alarm.a * smoothstep(0.25, 0.85, length(v)));

        // Grain also dithers the dark gradients, which would band otherwise.
        float n = frac(sin(dot(i.pos.xy + frac(_Time.y) * 61.0, float2(12.9898, 78.233))) * 43758.5453) - 0.5;
        col += n * _Grain * (0.35 + 0.65 * sqrt(saturate(l)));
        return float4(Encode(saturate(col) * _Fade), 1.0);
    }

    // Blurred scene for the interface's glass, already in display range.
    float4 fragGlass(v2f i) : SV_Target
    {
        return float4(Encode(Tonemap(tex2D(_MainTex, i.uv).rgb * _Exposure) * _Fade), 1.0);
    }
    ENDCG

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment fragFirst
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment fragDown
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment fragUp
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment fragComposite
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment fragGlass
            ENDCG
        }
    }
    Fallback Off
}
