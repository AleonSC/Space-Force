// Frosted glass for interface panels: shows the blurred scene behind the panel (published by PostFx) under a tint.
// Otherwise a standard UI shader: sprite alpha, vertex colour, stencil masking and rect clipping all work as usual.
Shader "Orbital/UIGlass"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Tint ("How much of the panel colour covers the blur", Range(0, 1)) = 0.78
        _Gain ("Brightness of the blurred scene", Range(0, 4)) = 1.2

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            sampler2D _MainTex, _OrbitalBlurTex;
            float4 _Color, _ClipRect, _OrbitalCanvas; // _OrbitalCanvas.xy = 1 / canvas size
            float _Tint, _Gain;

            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float2 canvas : TEXCOORD1; };

            v2f vert(appdata v)
            {
                v2f o;
                o.canvas = v.vertex.xy; // UI vertices arrive in canvas space, centred on the screen
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color * _Color;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 behind = tex2D(_OrbitalBlurTex, i.canvas * _OrbitalCanvas.xy + 0.5).rgb * _Gain;
                behind /= 1.0 + 1.7 * max(behind.r, max(behind.g, behind.b)); // text stays readable over the bright Earth
                float4 col = float4(lerp(behind, i.color.rgb, _Tint), i.color.a * tex2D(_MainTex, i.uv).a);
                #ifdef UNITY_UI_CLIP_RECT
                col.a *= UnityGet2DClipping(i.canvas, _ClipRect);
                #endif
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
