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

// Equirectangular lookup matching EarthSurface's maps (u = longitude from +x towards +z, v = latitude).
float2 DirToUv(float3 d)
{
    float u = atan2(d.z, d.x) / (2.0 * ORBITAL_PI);
    return float2(u < 0.0 ? u + 1.0 : u, asin(clamp(d.y, -1.0, 1.0)) / ORBITAL_PI + 0.5);
}

#endif
