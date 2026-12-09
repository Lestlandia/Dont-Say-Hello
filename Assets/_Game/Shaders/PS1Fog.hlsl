// Shared PS1 fog, set by PS1Camera. Every world shader uses this so everything fades the same way.
//   _PS1FogParams: x = start (m), y = exp2 density, z = horizon band (view-direction height where the fog colour
//                  turns into the sky colour), w = far clip (m, = where the fog is ~99%)
//   _PS1FogColor:  fog colour at the horizon (white), _PS1SkyColor: straight up (black).
// Fog colour depends on the view direction, like the sky dome behind it, so fully fogged things (tall buildings too)
// melt into the background instead of standing out as pale shapes against the black sky.
#ifndef PS1_FOG_INCLUDED
#define PS1_FOG_INCLUDED

float4 _PS1FogColor;
float4 _PS1SkyColor;
float4 _PS1FogParams;

float PS1FogFactor(float dist)
{
    float d = max(dist - _PS1FogParams.x, 0.0) * _PS1FogParams.y;
    return saturate(1.0 - exp(-d * d));
}

float3 PS1FogColorDir(float3 dirWS)
{
    float e = dirWS.y / max(length(dirWS), 1e-4);
    float k = saturate(e / max(_PS1FogParams.z, 1e-3));
    k = k * k * (3.0 - 2.0 * k);
    return lerp(_PS1FogColor.rgb, _PS1SkyColor.rgb, k);
}

// rgb = fog colour for this point, a = fog amount
float4 PS1FogAt(float3 positionWS, float3 cameraWS)
{
    float3 v = positionWS - cameraWS;
    return float4(PS1FogColorDir(v), PS1FogFactor(length(v)));
}

#endif
