// Shared helpers for the game's shaders. The sun is passed in globals (set by SpaceBackdrop), so the shaders do not
// depend on a light mode or on which render pipeline runs them.
#ifndef ORBITAL_COMMON_INCLUDED
#define ORBITAL_COMMON_INCLUDED

#include "UnityCG.cginc"

#define ORBITAL_PI 3.14159265

float4 _OrbitalSunDir;   // xyz = world direction towards the sun
float4 _OrbitalSunColor; // linear rgb

float Hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float ValueNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = Hash21(i), b = Hash21(i + float2(1, 0)), c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float Hash31(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yzx + 33.33);
    return frac((p.x + p.y) * p.z);
}

float ValueNoise3(float3 p)
{
    float3 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float4 z0 = float4(Hash31(i), Hash31(i + float3(1, 0, 0)), Hash31(i + float3(0, 1, 0)), Hash31(i + float3(1, 1, 0)));
    float4 z1 = float4(Hash31(i + float3(0, 0, 1)), Hash31(i + float3(1, 0, 1)), Hash31(i + float3(0, 1, 1)), Hash31(i + float3(1, 1, 1)));
    float4 z = lerp(z0, z1, f.z);
    float2 y = lerp(z.xy, z.zw, f.y);
    return lerp(y.x, y.y, f.x);
}

// Sunlight colour by the height of the sun: white overhead, orange at the horizon.
float3 SunTint(float mu)
{
    return lerp(float3(1.0, 0.38, 0.14), _OrbitalSunColor.rgb, smoothstep(-0.05, 0.32, mu));
}

// 1 in sunlight, 0 in the Earth's shadow (a soft-edged cylinder behind the unit sphere).
float SunVisibility(float3 worldPos)
{
    float along = dot(worldPos, _OrbitalSunDir.xyz);
    float off = length(worldPos - along * _OrbitalSunDir.xyz);
    return along > 0.0 ? 1.0 : smoothstep(0.96, 1.02, off);
}

// Something built, in orbit: sunlight with a highlight, blue earthshine from below, a faint rim and a little ambient light.
float3 LitHardware(float3 albedo, float3 N, float3 V, float3 worldPos, float gloss, float ambient, float sun)
{
    float3 L = _OrbitalSunDir.xyz;
    float lit = lerp(0.12, 1.0, SunVisibility(worldPos)) * sun;
    float ndl = saturate(dot(N, L));
    float ndh = saturate(dot(N, normalize(L + V)));
    float power = exp2(3.0 + 7.0 * gloss);
    float spec = pow(ndh, power) * (0.25 + 2.2 * gloss) * ndl;
    float rim = pow(1.0 - saturate(dot(N, V)), 3.0);
    float3 down = -normalize(worldPos);
    float earth = saturate(dot(N, down) * 0.5 + 0.5) * saturate(dot(-down, L) + 0.35);
    float3 col = albedo * (_OrbitalSunColor.rgb * ndl * 1.7 * lit + float3(0.30, 0.42, 0.62) * earth * 0.35 + ambient);
    col += _OrbitalSunColor.rgb * spec * lit;
    return col + float3(0.35, 0.55, 0.8) * rim * 0.12;
}

// Equirectangular lookup matching EarthSurface's maps (u = longitude from +x towards +z, v = latitude).
float2 DirToUv(float3 d)
{
    float u = atan2(d.z, d.x) / (2.0 * ORBITAL_PI);
    return float2(u < 0.0 ? u + 1.0 : u, asin(clamp(d.y, -1.0, 1.0)) / ORBITAL_PI + 0.5);
}

#endif
