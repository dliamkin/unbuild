#ifndef NEON_COMMON_INCLUDED
#define NEON_COMMON_INCLUDED

// Shared by every Neon City shader. Include after URP's Core.hlsl.
// Everything declared here is a global uploaded from C# once per frame, so no
// material or property block needs to set it.

#define NEON_MAX_LIGHTS 16
#define NEON_MAX_TAKES 4

// ---- Outline look (NeonCityWorld) ------------------------------------------
float4 _Palette[6];
float3 _NeonViewerPos;      // the player's camera, also while the reflection renders
float _GlowRange;
float _DistantFloor;
float _LineWidth;
float _PixelMin;
float _PixelMax;
float _BeltSpacing;
float _NeonGain;            // multiplies every neon line term
float _NeonSurface;         // 0 keeps surfaces pure black, 1 is the lit look
float _NeonWindowGlow;

// ---- Atmosphere (NeonCityAtmosphere) ---------------------------------------
float4 _NeonFog;            // x density per metre at the ground, y 1 / height scale,
                            // z extinction exponent for neon, w fog-free distance
float3 _NeonSkyZenith;
float3 _NeonSkyHorizonA;    // haze toward the sky axis
float3 _NeonSkyHorizonB;    // haze away from it
float4 _NeonSkyAxis;        // xy unit azimuth in xz, z horizon falloff
float3 _NeonSkyLocalGlow;   // glow of the district the viewer stands in
float3 _NeonAmbientSky;
float3 _NeonAmbientGround;
float _NeonWetness;         // 0 dry .. 1 soaked
float _NeonRain;            // 0 .. 1
float _NeonLightning;       // 0 .. 1 flash
float _NeonTime;            // Time.time

TEXTURE2D(_NeonNoiseTex);   // R tileable value noise 0..1, GB its gradient
SAMPLER(sampler_NeonNoiseTex);
TEXTURE2D(_NeonGlowMap);    // coloured light arriving at street level, per 5 m
float4 _NeonGlowMapST;      // uv = P.xz * xy + zw

// ---- Local lights (NeonCityLights) -----------------------------------------
float4 _NeonLightPosRange[NEON_MAX_LIGHTS];   // xyz position, w 1 / range^2
float4 _NeonLightColor[NEON_MAX_LIGHTS];      // rgb intensity, w source radius^2
float4 _NeonLightDir[NEON_MAX_LIGHTS];        // xyz emit direction, w 0 omni .. 1 one-sided
int _NeonLightCount;

// ---- Take effect and aim (NeonCityDematerializer, NeonCityGame) ------------
float4 _NeonTakeCenter[NEON_MAX_TAKES];       // xyz brick centre, w start time
float4 _NeonTakeHalf[NEON_MAX_TAKES];         // xyz half size, w strength (0 unused)
float4 _NeonTakeColor[NEON_MAX_TAKES];        // rgb brick hue
float4 _NeonTargetCenter;                     // xyz, w 1 while a brick is aimed at
float4 _NeonTargetHalf;

// ---- Street reflection (NeonCityReflection) --------------------------------
TEXTURE2D(_NeonReflTex);
float4x4 _NeonReflVP;       // world to the reflection camera's clip space
float _NeonReflStrength;    // 0 while reflections are off

// ---- Small helpers ---------------------------------------------------------

float NeonSq(float x) { return x * x; }
float NeonMax3(float3 v) { return max(v.x, max(v.y, v.z)); }
float NeonLuma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

// Integer hash. NeonCityWorld.Hash mirrors it bit for bit, so C# and the
// shaders agree on which bricks are windows.
uint NeonHash(uint x)
{
    x ^= x >> 16; x *= 0x7feb352dU;
    x ^= x >> 15; x *= 0x846ca68bU;
    x ^= x >> 16;
    return x;
}

uint NeonHash3(int3 p)
{
    return NeonHash((uint)p.x + NeonHash((uint)p.y + NeonHash((uint)p.z + 0x9e3779b9U)));
}

// 6 % of bricks are lit glass.
bool NeonBrickIsWindow(uint h) { return (h & 0xFFFFu) < 3932u; }

// Byte n (0..3) of a hash as 0..1.
float NeonByte(uint h, int n) { return (float)((h >> (uint)(8 * n)) & 255u) / 255.0; }

float3 NeonHashToUnit3(uint h)
{
    return float3(NeonByte(h, 0), NeonByte(h, 1), NeonByte(h, 2));
}

// Interleaved gradient noise of a pixel position, for dithering.
float NeonIGN(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

// Value noise from the shared texture. metresPerTile sets the scale.
float4 NeonNoise(float2 p, float metresPerTile)
{
    return SAMPLE_TEXTURE2D(_NeonNoiseTex, sampler_NeonNoiseTex, p / metresPerTile);
}

// The same without screen-space derivatives, for use inside branches and in
// vertex shaders.
float4 NeonNoiseLod(float2 p, float metresPerTile, float lod)
{
    return SAMPLE_TEXTURE2D_LOD(_NeonNoiseTex, sampler_NeonNoiseTex, p / metresPerTile, lod);
}

float NeonSdBox(float3 p, float3 center, float3 halfSize)
{
    float3 q = abs(p - center) - halfSize;
    return length(max(q, 0.0)) + min(NeonMax3(q), 0.0);
}

// ---- Outline energy --------------------------------------------------------
// a: distance to the line, px: world size of a pixel along that axis,
// w: half width in metres, g: distance over which the line keeps full energy.

float NeonLineEnergy(float a, float px, float w, float g)
{
    float wd = clamp(w, _PixelMin * px, _PixelMax * px);
    return (1.0 - smoothstep(wd - px, wd + px, a)) * min(1.0, g / (_PixelMin * px));
}

float NeonEdgeEnergy(float3 a, float3 px, float w, float g)
{
    return max(NeonLineEnergy(a.x, px.x, w, g),
               max(NeonLineEnergy(a.y, px.y, w, g),
                   NeonLineEnergy(a.z, px.z, w, g)));
}

// Horizontal belt line every _BeltSpacing metres, on vertical faces only.
float NeonBeltEnergy(float worldY, float px, float3 absNormal)
{
    float beltDistance = abs(frac(worldY / _BeltSpacing + 0.5) - 0.5) * _BeltSpacing;
    return NeonLineEnergy(beltDistance, px, _LineWidth * 1.5, 2.0) * (1.0 - absNormal.y);
}

float NeonLodDistance() { return clamp(3.5 * _GlowRange, 40.0, 90.0); }

// Proximity glow. nearCurve drives brick and paving lines, farCurve the
// skyline, lodFade takes brick-only detail to zero at the LOD switch.
void NeonGlowCurves(float3 positionWS, out float nearCurve, out float farCurve, out float lodFade)
{
    float d = distance(positionWS, _NeonViewerPos);
    float lod = NeonLodDistance();
    nearCurve = exp(-d / _GlowRange);
    farCurve = _DistantFloor + (1.0 - _DistantFloor) * exp(-d / (_GlowRange * 2.5));
    lodFade = 1.0 - smoothstep(0.75 * lod, lod, d);
}

// ---- Sky and fog -----------------------------------------------------------

bool NeonIsReflection() { return _WorldSpaceCameraPos.y < 0.0; }

// Colour of the haze in a direction. The sky shader returns exactly this near
// the horizon, so fully fogged geometry is indistinguishable from the sky.
float3 NeonSkyBase(float3 dir)
{
    float h = max(dir.y, 0.0);
    float2 azimuth = dir.xz * rsqrt(dot(dir.xz, dir.xz) + 1e-6);
    float side = smoothstep(0.15, 0.85, 0.5 + 0.5 * dot(azimuth, _NeonSkyAxis.xy));
    float3 horizon = lerp(_NeonSkyHorizonB, _NeonSkyHorizonA, side);
    // A wide dome of city glow with a brighter, tighter band hugging the horizon.
    float dome = 0.62 * exp(-_NeonSkyAxis.z * h) + 0.38 * exp(-3.5 * _NeonSkyAxis.z * h);
    float3 c = lerp(_NeonSkyZenith, horizon, dome);
    c += _NeonSkyLocalGlow * exp(-3.0 * h);
    c *= 1.0 + 0.35 * _NeonLightning * exp(-2.0 * h);
    return c;
}

// Where the fog path to a point starts. In the reflection pass the camera sits
// under the street, and only the part of the ray above it is in the air.
float3 NeonRayOrigin(float3 positionWS)
{
    float3 c = _WorldSpaceCameraPos;
    if (c.y >= 0.0) return c;
    return lerp(c, positionWS, saturate(c.y / (c.y - positionWS.y - 1e-4)));
}

struct NeonFog
{
    float3 inscatter;
    float trans;        // for lit surfaces
    float transNeon;    // for emitters, which punch through further
};

// Exponential height fog, integrated analytically along the view ray.
NeonFog NeonFogEval(float3 positionWS)
{
    NeonFog fog;
    float3 origin = NeonRayOrigin(positionWS);
    float3 v = positionWS - origin;
    float len = length(v);
    // The first metres stay clear, easing in so no edge shows where the haze starts.
    float path = len * len / (len + _NeonFog.w + 1e-4);
    float ya = max(origin.y, 0.0);
    float yb = max(positionWS.y, 0.0);
    float y0 = ya * _NeonFog.y;
    float dy = yb * _NeonFog.y - y0;
    float slope = abs(dy) > 1e-3 ? (1.0 - exp(-dy)) / dy : 1.0 - 0.5 * dy;
    // Above the rooftops of the mid-rise blocks the air thickens again toward
    // the cloud base, so the tallest towers lose their tops in it. The density
    // ramp is linear in height, which integrates to a difference of squares.
    const float cloudBase = 50.0;
    const float cloudRamp = 1.0 / 30.0;
    float ca = max(ya - cloudBase, 0.0);
    float cb = max(yb - cloudBase, 0.0);
    float span = yb - ya;
    float cloud = abs(span) > 1e-2 ? (cb * cb - ca * ca) / (2.0 * span) : 0.5 * (ca + cb);
    float tau = _NeonFog.x * path * (exp(-y0) * slope + cloud * cloudRamp);
    // Close the world off well inside the far plane.
    tau += 6.0 * NeonSq(smoothstep(900.0, 1500.0, len));
    fog.trans = exp(-tau);
    fog.transNeon = exp(-tau * _NeonFog.z);
    fog.inscatter = NeonSkyBase(v / max(len, 1e-4)) * (1.0 - fog.trans);
    return fog;
}

// surface: reflected light. neon: emitted light.
float3 NeonApplyFog(NeonFog fog, float3 surface, float3 neon)
{
    return surface * fog.trans + neon * fog.transNeon + fog.inscatter;
}

// ---- Surface lighting ------------------------------------------------------

float NeonFresnel(float nDotV)
{
    return 0.04 + 0.96 * pow(1.0 - saturate(nDotV), 5.0);
}

// Keeps reflected light under the bloom knee: identity below 0.2, never above 0.36.
float3 NeonSoftClip(float3 c)
{
    float m = NeonMax3(c);
    return m <= 0.2 ? c : c * (0.2 + 0.16 * (1.0 - exp(-(m - 0.2) / 0.16))) / m;
}

// Hemisphere light from the sky and the street, dimmer near the ground where
// the canyon closes in.
float3 NeonAmbient(float3 normalWS, float height)
{
    return lerp(_NeonAmbientGround, _NeonAmbientSky, 0.5 + 0.5 * normalWS.y) *
           lerp(0.45, 1.0, saturate(height / 40.0));
}

// Far-field light from signage: the glow map sampled a little way out from the
// surface, so a wall takes the colour of the street it faces.
float3 NeonWash(float3 positionWS, float3 normalWS)
{
    float2 p = positionWS.xz + normalWS.xz * 4.0;
    float3 glow = SAMPLE_TEXTURE2D_LOD(_NeonGlowMap, sampler_LinearClamp,
                                       p * _NeonGlowMapST.xy + _NeonGlowMapST.zw, 0).rgb;
    return glow * exp(-max(positionWS.y, 0.0) / 18.0);
}

// Diffuse and specular light from the nearest local lights. viewDir points
// from the surface to the eye. Lights are not shadowed.
float3 NeonLocalLights(float3 positionWS, float3 normalWS, float3 viewDir,
                       float specPower, out float3 specular)
{
    float3 diffuse = 0.0;
    specular = 0.0;
    for (int i = 0; i < _NeonLightCount; i++)
    {
        float3 toLight = _NeonLightPosRange[i].xyz - positionWS;
        float d2 = dot(toLight, toLight);
        float window = saturate(1.0 - NeonSq(d2 * _NeonLightPosRange[i].w));
        if (window <= 0.0) continue;

        float3 L = toLight * rsqrt(d2 + 1e-4);
        float sided = lerp(1.0, saturate(0.2 + 0.8 * dot(_NeonLightDir[i].xyz, -L)),
                           _NeonLightDir[i].w);
        float3 c = _NeonLightColor[i].rgb *
                   (window * window * sided / (d2 + _NeonLightColor[i].w));
        float nDotL = dot(normalWS, L);
        diffuse += c * saturate(0.15 + 0.85 * nDotL);
        specular += c * pow(saturate(dot(normalWS, normalize(L + viewDir))), specPower) *
                    step(0.0, nDotL);
    }
    return diffuse;
}

// ---- Take effect and aim ---------------------------------------------------

// Light thrown onto the wall around a brick that was just taken.
// ring: a pulse running outward along the outlines. rim: heat hugging the hole.
void NeonTakeReaction(float3 positionWS, out float3 ring, out float3 rim)
{
    ring = 0.0;
    rim = 0.0;
    for (int i = 0; i < NEON_MAX_TAKES; i++)
    {
        float strength = _NeonTakeHalf[i].w;
        float age = _NeonTime - _NeonTakeCenter[i].w;
        if (strength <= 0.0 || age < 0.0 || age > 1.5) continue;

        float d = max(NeonSdBox(positionWS, _NeonTakeCenter[i].xyz, _NeonTakeHalf[i].xyz), 0.0);
        float front = (d - 9.0 * age) / 0.3;
        ring += _NeonTakeColor[i].rgb * (strength * 1.5 * exp(-front * front) * exp(-age / 0.14));
        rim += _NeonTakeColor[i].rgb * (strength * exp(-d / 0.10) * exp(-age / 0.35));
    }
}

// 0..1 pulse on the brick under the crosshair. boxCenter and boxHalf describe
// the brick being shaded.
float NeonTargetPulse(float3 boxCenter, float3 boxHalf)
{
    float3 delta = abs(boxCenter - _NeonTargetCenter.xyz) + abs(boxHalf - _NeonTargetHalf.xyz);
    float same = step(NeonMax3(delta), 0.01) * _NeonTargetCenter.w;
    return same * (0.7 + 0.3 * sin(9.0 * _NeonTime));
}

#endif
