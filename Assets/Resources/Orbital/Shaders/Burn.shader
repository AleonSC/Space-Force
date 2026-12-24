// Debris in the sweep window, under the laser. The surface is that of Orbital/Object, but it is eaten away from the point
// the beam hits: the edge of the hole glows from white to dark red, the metal round it is charred, and the inside, seen
// through the hole, is red hot. Fracture lines (between the cells round _Seeds) light up before it breaks; then each cell
// is drawn on its own (_Piece), flying apart, and crumbles (_Crumble). The flash of the beam lights up what is around it.
Shader "Orbital/Burn"
{
    Properties
    {
        _Gloss ("Gloss", Range(0, 1)) = 0.5
        _Ambient ("Ambient", Range(0, 1)) = 0.16
        _Hit ("Where the beam hits (model space)", Vector) = (0, 0, 0, 0)
        _Burnt ("Radius burnt away (model units)", Float) = 0
        _Heat ("Heat round the hole", Range(0, 2)) = 0
        _Crack ("Glow of the fracture lines", Range(0, 2)) = 0
        _Crumble ("Share crumbled away", Range(0, 1)) = 0
        _Piece ("Cell to draw, -1 = all", Float) = -1
        _Noise ("Noise offset", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "OrbitalCommon.cginc"

            #define CELLS 6

            float _Gloss, _Ambient, _Burnt, _Heat, _Crack, _Crumble, _Piece, _Noise;
            float4 _Hit;
            float4 _Seeds[CELLS];
            float4 _Flash;      // xyz = world position of the burn, w = 1 / reach
            float4 _FlashColor; // linear rgb

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 local : TEXCOORD2;
                float4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.local = v.vertex.xyz;
                o.color = v.color;
                return o;
            }

            // Light of hot metal, from a dull red glow (0.2) to white (1).
            float3 Hot(float t)
            {
                t = saturate(t);
                return float3(1.0, 0.13, 0.02) * t * 1.5 + float3(1.0, 0.50, 0.12) * t * t * 4.0 + float3(1.0, 0.92, 0.78) * pow(t, 5.0) * 9.0;
            }

            float4 frag(v2f i, float facing : VFACE) : SV_Target
            {
                float grain = ValueNoise3(i.local * 7.0 + _Noise) * 0.62 + ValueNoise3(i.local * 21.0 + _Noise) * 0.38;

                // The two nearest cells: the surface belongs to one, and the fracture runs where they are equally near.
                float first = 1e6, second = 1e6, cell = 0.0;
                for (int k = 0; k < CELLS; k++)
                {
                    float d = distance(i.local, _Seeds[k].xyz);
                    if (d < first) { second = first; first = d; cell = k; }
                    else second = min(second, d);
                }
                float fracture = max(0.0, second - first) + (grain - 0.5) * 0.10;
                if (_Piece >= 0.0) clip(0.5 - abs(cell - _Piece));

                // Distance to the nearest edge that is burning.
                float hole = distance(i.local, _Hit.xyz) + (grain - 0.5) * 0.45 - _Burnt;
                float crumb = (grain * 1.3 - 0.15 - _Crumble) * 0.8;
                clip(_Burnt > 0.0 ? hole : 1.0);
                clip(_Crumble > 0.0 ? crumb : 1.0);
                hole = max(0.0, hole);
                crumb = _Crumble > 0.0 ? max(0.0, crumb) : 10.0;

                float3 N = normalize(i.normal) * (facing > 0.0 ? 1.0 : -1.0);
                float3 V = normalize(_WorldSpaceCameraPos - i.world);
                float soot = saturate(saturate(_Heat) * exp(-hole * 2.6) + exp(-crumb * 9.0) + _Crumble * 0.6);
                float3 albedo = i.color.rgb * lerp(1.0, 0.13, soot);
                float3 col = LitHardware(albedo, N, V, i.world, _Gloss * (1.0 - 0.7 * soot), _Ambient, 1.0);

                float3 toFlash = _Flash.xyz - i.world;
                float gap = length(toFlash), reach = gap * _Flash.w;
                float turned = saturate(dot(N, toFlash) / max(1e-6, gap) * 0.75 + 0.25);
                col += (albedo + 0.05) * _FlashColor.rgb * turned * saturate(1.2 - reach) / (1.0 + reach * reach * 8.0);

                float heat = _Heat * (exp(-hole * 13.0) * (0.7 + 0.5 * grain) + exp(-hole * 3.0) * 0.30);
                heat += _Crack * exp(-max(0.0, fracture) * 26.0) * (0.35 + 0.75 * grain) * exp(-hole * 0.9);
                heat += exp(-crumb * 22.0) * 0.85;
                if (facing < 0.0) heat += _Heat * 0.36 * (0.4 + grain) * exp(-hole * 1.1); // looking into the hole
                col += Hot(heat);
                return float4(col, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
