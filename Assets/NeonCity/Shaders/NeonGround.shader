// The street: one huge quad at y = 0 whose zones (roadway, kerb, sidewalk
// paving, painted markings) are derived from the block grid, shaded as wet
// asphalt that mirrors the city through NeonCityReflection's texture.
// Drawn for the player's camera only, never into the reflection itself.
Shader "NeonCity/Ground"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "Forward"
            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "NeonCommon.hlsl"

            // Street layout. Streets run along both axes on every multiple of
            // _BlockPitch; the roadway is ROAD_HALF either side of that line and
            // the sidewalk fills the rest of the way to the buildings.
            float _BlockPitch;
            float _CityLimit;       // centre line of the outermost streets
            float4 _NeonReflInfo;   // x texels per unit of view-space slope, y highest useful mip

            #define ROAD_HALF 4.0
            #define BUILDING_LINE 8.0
            #define KERB_RADIUS 2.0         // rounding of the sidewalk corners
            #define KERB_WIDTH 0.28

            // Reflections never exceed this fraction of what they mirror.
            #define REFLECTION_CEILING 0.7
            #define REFLECTION_TAPS 5
            // Typical height of the signage, for the stand-in reflection.
            #define SIGN_HEIGHT 8.0

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                return output;
            }

            // 1 where x > 0, with a one pixel ramp. px is the size of a pixel in
            // the units of x.
            float Band(float x, float px)
            {
                return saturate(x / px + 0.5);
            }

            float2 Rotate(float2 p)
            {
                // 37 degrees: keeps two samples of the same noise from lining up.
                return float2(0.7986 * p.x - 0.6018 * p.y, 0.6018 * p.x + 0.7986 * p.y);
            }

            // Painted markings of one street. a: signed offset across the road
            // from its centre line, s: distance along it from the middle of the
            // nearest crossing, lane: positive on the side that drives toward
            // that crossing. x: centre line, y: crosswalk and stop line.
            float2 RoadPaint(float a, float s, float lane, float pxA, float pxS)
            {
                // 4 m dashes and 4 m gaps, mirrored about the middle of the block.
                float dash = Band((0.25 - abs(frac((s - 12.0) / 8.0 + 0.25) - 0.5)) * 8.0, pxS) *
                             Band(s - 11.0, pxS);
                float centre = Band(0.07 - abs(a), pxA) * dash;

                // Zebra bars 0.5 m wide, in line with the crossing street's sidewalk.
                float bars = Band(0.25 - abs(frac(a + 0.5) - 0.5), pxA) * Band(3.3 - abs(a), pxA);
                float zebra = bars * Band(1.3 - abs(s - 6.5), pxS);

                float stop = Band(0.2 - abs(s - 8.9), pxS) * Band(lane - 0.12, pxA) *
                             Band(3.6 - abs(a), pxA);
                return float2(centre, max(zebra, stop));
            }

            // The ring one raindrop leaves in a cell of a jittered grid. q is in
            // cells; a ring never leaves its cell, so no neighbours are needed.
            // Every cycle the drop lands somewhere else, or not at all. Returns
            // the slope the ring adds to the water surface.
            float2 Ripple(float2 q, float period, float density, int layer)
            {
                float2 cell = floor(q);
                uint h = NeonHash3(int3((int)cell.x, (int)cell.y, layer));
                float phase = _NeonTime / period + NeonByte(h, 0);
                float cycle = floor(phase);
                float age = phase - cycle;
                uint drop = NeonHash(h ^ ((uint)(int)cycle * 0x9e3779b9u));
                float3 rnd = NeonHashToUnit3(drop);

                float2 v = q - cell - (0.3 + 0.4 * rnd.xy);
                float r = length(v) + 1e-4;
                float reach = 0.15 + 0.12 * NeonByte(drop, 3);
                float x = (r - reach * age) / 0.05;
                // Steepest as the drop lands, flattening as the ring spreads.
                float band = exp(-x * x) * NeonSq(1.0 - age) * step(rnd.z, density);
                return v / r * (sin(6.2832 * x) * band);
            }

            // Pale stones of the asphalt's aggregate: at most one to a cell of
            // a 12 mm grid, each with its own size, shape and tone, none
            // crossing the edge of its cell.
            float Aggregate(float2 p)
            {
                float2 q = p / 0.012;
                float2 cell = floor(q);
                uint h = NeonHash3(int3((int)cell.x, (int)cell.y, 11));
                uint h2 = NeonHash(h);
                float3 rnd = NeonHashToUnit3(h);
                float radius = 0.08 + 0.37 * NeonSq(NeonByte(h, 3));
                float2 v = q - cell - (radius + (1.0 - 2.0 * radius) * rnd.xy);
                // Longer one way than the other. 0.502 falls between two byte
                // values, so the axis is never zero.
                float2 axis = normalize(float2(NeonByte(h2, 0), NeonByte(h2, 1)) - 0.502);
                float d = length(float2(dot(v, axis), (v.x * axis.y - v.y * axis.x) * (1.0 + NeonByte(h2, 2))));
                return (1.0 - smoothstep(0.5 * radius, radius, d)) * rnd.z * step(0.45, rnd.z);
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 P = float3(input.positionWS.x, 0.0, input.positionWS.z);
                float2 p = P.xz;
                float2 dpdx = ddx(p);
                float2 dpdy = ddy(p);
                float2 px = abs(dpdx) + abs(dpdy) + 1e-6;
                float pxMax = max(px.x, px.y);

                float3 toEye = _WorldSpaceCameraPos - P;
                float dist = length(toEye);
                float3 V = toEye / max(dist, 1e-4);
                float lit = saturate(_NeonSurface);

                // ---- Zones ---------------------------------------------------
                float pitch = _BlockPitch > 1.0 ? _BlockPitch : 60.0;
                float limit = _CityLimit > 1.0 ? _CityLimit : 300.0;

                // Signed offset from the nearest street centre line on each axis.
                float2 fromLine = (frac(p / pitch + 0.5) - 0.5) * pitch;
                float2 sd = abs(fromLine);
                // The paved city ends with the far sidewalk of the outermost
                // streets; beyond it there is only open ground.
                float edge = max(abs(p.x), abs(p.y)) - (limit + BUILDING_LINE);
                float inCity = Band(-edge, pxMax);

                // Signed distance to the kerb of the nearest block, whose corners
                // are rounded: negative on the sidewalk, positive on the roadway.
                float2 blockQ = (0.5 * pitch - sd) - (0.5 * pitch - ROAD_HALF - KERB_RADIUS);
                float kerbD = length(max(blockQ, 0.0)) + min(max(blockQ.x, blockQ.y), 0.0) - KERB_RADIUS;
                float pxK = fwidth(kerbD) + 1e-6;

                // Open ground is surfaced like the roadway.
                float road = lerp(1.0, Band(kerbD, pxK), inCity);
                float kerbStone = Band(-kerbD, pxK) * Band(kerbD + KERB_WIDTH, pxK) * inCity;
                float walk = (1.0 - road) * (1.0 - kerbStone);

                // ---- Noise -------------------------------------------------
                float4 nLow = NeonNoise(p, 53.0);           // puddles, patchiness
                float4 nMid = NeonNoise(Rotate(p), 17.0);   // puddle outline, stains
                float4 nGrain = NeonNoise(p, 2.3);          // grain, micro relief

                // Fine detail fades to its mean once a pixel covers too much of it.
                float stoneK = 1.0 - smoothstep(0.004, 0.011, pxMax);
                float grainK = 1.0 - smoothstep(0.02, 0.12, pxMax);
                float paverK = 1.0 - smoothstep(0.25, 1.0, pxMax);
                float puddleK = 1.0 - smoothstep(0.7, 3.0, pxMax);

                // ---- Markings ----------------------------------------------
                float2 paintZ = RoadPaint(fromLine.x, sd.y, -fromLine.x * sign(fromLine.y), px.x, px.y) *
                                Band(ROAD_HALF - sd.x, px.x);
                float2 paintX = RoadPaint(fromLine.y, sd.x, fromLine.y * sign(fromLine.x), px.y, px.x) *
                                Band(ROAD_HALF - sd.y, px.y);
                float2 paint = max(paintZ, paintX) * road * inCity;
                // Worn: thin where the aggregate shows through.
                float wear = lerp(0.8, 0.5 + 0.5 * smoothstep(0.2, 0.5, nGrain.r), grainK) * (0.75 + 0.25 * nMid.r);
                paint *= wear;
                float paintAny = saturate(paint.x + paint.y);

                // Sidewalk slabs: 1 m, with every second joint carrying the neon.
                float2 jointD = abs(frac(p + 0.5) - 0.5);
                float joint = max(Band(0.012 - jointD.x, px.x), Band(0.012 - jointD.y, px.y)) *
                              min(1.0, 0.024 / (0.8 * pxMax));
                float2 slab = floor(p);
                uint slabHash = NeonHash3(int3((int)slab.x, (int)slab.y, 7));
                float slabTone = lerp(0.5, NeonByte(slabHash, 0), paverK);
                float2 slabTilt = (float2(NeonByte(slabHash, 1), NeonByte(slabHash, 2)) - 0.5) * 0.03 * paverK;

                // ---- Albedo, roughness, relief -------------------------------
                float grain = lerp(0.5, nGrain.r, grainK);

                float asphaltTone = 0.085 * (0.7 + 0.6 * nLow.r) * (0.72 + 0.56 * grain) *
                                    (0.9 + 0.2 * nMid.r);
                // 0.027 is the mean of Aggregate, which it fades to with distance.
                float stones = 0.027;
                if (stoneK > 0.0)
                {
                    stones = lerp(0.027, Aggregate(p), stoneK);
                }
                asphaltTone += 0.16 * stones * (0.5 + grain);
                float3 asphalt = asphaltTone * float3(0.94, 0.97, 1.06);

                float walkTone = 0.17 * (0.8 + 0.4 * slabTone) * (0.85 + 0.3 * grain) *
                                 (0.85 + 0.3 * nMid.r) * (1.0 - 0.6 * joint * walk);
                float3 paving = walkTone * float3(1.0, 0.98, 0.96);

                float3 kerbAlbedo = 0.22 * (0.85 + 0.3 * grain) * (1.0 - 0.5 * joint);

                float3 paintAlbedo = lerp(float3(0.50, 0.50, 0.48), float3(0.55, 0.42, 0.10),
                                          saturate(paint.x / max(paintAny, 1e-3)));

                float3 albedo = asphalt * road + paving * walk + kerbAlbedo * kerbStone;
                albedo = lerp(albedo, paintAlbedo, paintAny);
                // A dark seam of dirt in the gutter makes the kerb read as a step.
                albedo *= 1.0 - 0.45 * road * inCity * (1.0 - smoothstep(0.0, 0.14, kerbD));

                float roughDry = 0.95 * road + 0.80 * walk + 0.70 * kerbStone;
                float roughWet = 0.34 * road + 0.24 * walk + 0.30 * kerbStone;
                roughDry = lerp(roughDry, 0.60, paintAny);
                roughWet = lerp(roughWet, 0.22, paintAny);
                float relief = (0.11 * road + 0.035 * walk + 0.05 * kerbStone) * lerp(1.0, 0.5, paintAny);

                // ---- Water --------------------------------------------------
                float wet = saturate(_NeonWetness);
                // Standing water collects in the gutters and wheel ruts, runs off
                // the crown of the road and the raised sidewalk, and never sits
                // on a kerb stone.
                float gutter = road * inCity * (1.0 - smoothstep(0.05, 1.3, kerbD));
                float crown = road * inCity * smoothstep(2.2, 4.0, kerbD);
                float level = 0.68 * nLow.r + 0.32 * nMid.r
                            + 0.16 * gutter - 0.05 * crown
                            - 0.09 * walk - kerbStone
                            + 0.06 * (1.0 - inCity);
                float waterLine = lerp(1.25, 0.535, pow(wet, 0.7));
                float depth = level - waterLine;
                float puddle = smoothstep(0.0, 0.03, depth);
                puddle = lerp(0.36 * smoothstep(0.55, 0.9, wet) * (1.0 - kerbStone), puddle, puddleK);

                // Everything else is damp: soaked around the puddles, already
                // drying on the high ground between them. A film of water
                // covers the street well before any of it stands in puddles.
                float film = smoothstep(0.0, 0.7, wet);
                float damp = film * lerp(0.5, 1.0, smoothstep(-0.30, -0.02, depth));
                // Wet asphalt and concrete darken; paint hardly does.
                albedo *= lerp(1.0, lerp(0.55, 0.85, paintAny), damp) * lerp(1.0, 0.55, puddle);

                float rough = lerp(lerp(roughDry, roughWet, damp), 0.025, puddle);

                // ---- Normal ---------------------------------------------------
                float2 slope = nGrain.gb * (relief * grainK * (1.0 - puddle) * lerp(1.0, 0.6, damp));
                slope += slabTilt * walk * (1.0 - puddle);

                float rain = saturate(_NeonRain);
                float rippleFar = 0.0;
                float glint = 0.0;
                if (rain > 0.0 && dist < 90.0)
                {
                    // A layer fades out before a pixel grows to half the
                    // wavelength of its rings (0.05 of a cell), so none of them
                    // can shimmer.
                    float kA = 1.0 - smoothstep(0.007, 0.016, pxMax);
                    float kB = 1.0 - smoothstep(0.012, 0.028, pxMax);
                    float kC = 1.0 - smoothstep(0.022, 0.052, pxMax);
                    float kD = 1.0 - smoothstep(0.0024, 0.0056, pxMax);
                    float density = 0.3 + 0.7 * rain;
                    float2 rings = Ripple(p / 0.45, 0.9, density, 1) * kA
                                 + Ripple(p / 0.80 + 5.3, 1.3, density, 2) * kB
                                 + Ripple(p / 1.50 + 9.1, 1.9, density, 3) * kC;
                    float2 drizzle = Ripple(p / 0.16 + 2.1, 0.75, 0.7 * density, 4) * kD;
                    float onWater = lerp(0.22 * damp, 1.0, puddle);
                    float onFilm = lerp(damp, 0.6, puddle);
                    slope += rings * (0.30 * onWater) + drizzle * (0.10 * onFilm);
                    // The side of each crest that faces the light catches it:
                    // what makes drizzle show on asphalt seen from above, where
                    // there is little to mirror.
                    float2 lightSide = float2(0.6, 0.8);
                    glint = max(dot(rings, lightSide), 0.0) * 0.35 * onWater
                          + max(dot(drizzle, lightSide), 0.0) * 0.5 * onFilm;

                    // Standing water never lies still in the rain. Two drifting
                    // copies of the noise keep the far puddles moving after the
                    // rings have faded; mip-mapped, so they cannot shimmer either.
                    // Never the top mips: their gradient is all fine scribble.
                    float chopLod = log2(pxMax * 256.0);
                    float2 chopA = NeonNoiseLod(p + frac(_NeonTime * float2(0.058, 0.037)) * 1.9, 1.9,
                                                max(chopLod - log2(1.9), 2.0)).gb;
                    float2 chopB = NeonNoiseLod(p.yx - frac(_NeonTime * float2(0.031, 0.044)) * 3.1, 3.1,
                                                max(chopLod - log2(3.1), 2.0)).gb;
                    slope += (chopA + chopB.yx) * (0.016 * rain * puddle);

                    // Past that the rings can only be shown as a rougher surface.
                    rippleFar = rain * (1.0 - kC) * puddle;
                }
                rough += 0.06 * rippleFar;

                float3 N = normalize(float3(-slope.x, 1.0, -slope.y));

                // ---- Reflection ---------------------------------------------
                float nDotV = saturate(V.y);
                // Water mirrors far more at a grazing angle than seen from above.
                // The floor is higher than physical, so that a sign still reads
                // in the puddle at the player's feet. A film of water on rough
                // asphalt never becomes a full mirror, and dry asphalt keeps only
                // a faint sheen.
                float grazing = pow(1.0 - nDotV, 3.0);
                float mirrorWater = lerp(0.12, 1.0, grazing);
                float mirrorFilm = lerp(0.03, 0.08, damp) + lerp(0.12, 0.72, damp) * grazing;
                float fresnel = lerp(mirrorFilm, mirrorWater, puddle);
                float kSpec = fresnel * lit;

                float3 R = reflect(-V, N);
                R.y = max(R.y, 0.02);

                // How far the reflected ray travels before it meets a wall, from
                // the street layout: reflections sharpen and stop sliding where
                // they touch the thing they mirror.
                float2 rh = R.xz;
                float2 toWall = (BUILDING_LINE - fromLine * sign(rh)) / max(abs(rh), 1e-3);
                float2 inStreet = step(sd, BUILDING_LINE);
                float travel = inStreet.x * inStreet.y > 0.5 ? max(toWall.x, toWall.y)
                             : inStreet.x > 0.5 ? toWall.x
                             : inStreet.y > 0.5 ? toWall.y : 3.0;
                travel = clamp(travel, 0.3, 120.0);
                float parallax = travel / (travel + dist);

                // Lobe half-height in slope units. Wet asphalt smears lights into
                // long vertical streaks; puddles stay almost sharp.
                float spread = 1.15 * pow(rough, 1.3);
                float tapStep = 2.0 * spread / REFLECTION_TAPS;
                float lod = log2(1.0 + tapStep * parallax * _NeonReflInfo.x);
                lod = min(lod, _NeonReflInfo.y);

                float4 clipP = mul(_NeonReflVP, float4(P, 1.0));
                float4 clipR = mul(_NeonReflVP, float4(R, 0.0));
                float4 clipUp = mul(_NeonReflVP, float4(0.0, 1.0, 0.0, 0.0));

                float3 mirror = 0.0;
                float inside = 0.0;
                // Nothing to read while reflections are off.
                if (_NeonReflStrength > 0.0)
                {
                    for (int k = 0; k < REFLECTION_TAPS; k++)
                    {
                        float o = (k + 0.5) * tapStep - spread;
                        float4 c = clipP + travel * (clipR + o * clipUp);
                        float2 uv = c.xy / max(c.w, 1e-3) * 0.5 + 0.5;
                        float2 border = min(uv, 1.0 - uv);
                        float w = saturate(min(border.x, border.y) * 25.0);
                        mirror += SAMPLE_TEXTURE2D_LOD(_NeonReflTex, sampler_TrilinearClamp, uv, lod).rgb * w;
                        inside += w;
                    }
                    mirror /= REFLECTION_TAPS;
                    inside /= REFLECTION_TAPS;
                }

                // Where there is no mirror image (reflections off, or the ray
                // leaves the texture): the haze in that direction, plus the
                // street glow from where the ray would pass the signs, so the
                // sheen still shifts with the view the way a reflection does.
                float reach = min(SIGN_HEIGHT / R.y, 60.0);
                float3 glow = max(NeonWash(P + float3(R.x, 0.0, R.z) * reach, float3(0.0, 1.0, 0.0)), 0.0);
                float3 fallback = NeonSkyBase(R) + glow * 0.30;
                float useMirror = saturate(_NeonReflStrength * 16.0);
                float3 reflection = mirror * (REFLECTION_CEILING * min(_NeonReflStrength, 1.0 / REFLECTION_CEILING))
                                  + fallback * (1.0 - inside * useMirror);

                // ---- Light -----------------------------------------------------
                float3 lightSpec;
                float specPower = 24.0 / (rough * rough + 0.01);
                float3 lightDiffuse = NeonLocalLights(P, N, V, specPower, lightSpec);
                float3 wash = max(NeonWash(P, float3(0.0, 1.0, 0.0)), 0.0);
                float3 E = NeonAmbient(float3(0.0, 1.0, 0.0), 0.0) + wash + lightDiffuse;
                float3 diffuse = NeonSoftClip(albedo * E * _NeonSurface) * (1.0 - kSpec);

                // Lights smear along the line of sight on the wet surface.
                float specGain = min((specPower + 8.0) / 25.0, 14.0);
                float3 streak = lightSpec * (specGain * kSpec);
                streak = streak / (1.0 + NeonMax3(streak) / 0.9);

                float3 surface = diffuse + reflection * kSpec + streak + E * (glint * lit);

                // ---- Neon -----------------------------------------------------
                float nearCurve, farCurve, lodFade;
                NeonGlowCurves(P, nearCurve, farCurve, lodFade);

                // 2 m paver grid. It glows on the sidewalk.
                float2 gridD = abs(frac(p * 0.5 + 0.5) - 0.5) * 2.0;
                float gridAll = max(NeonLineEnergy(gridD.x, px.x, _LineWidth, 0.07),
                                    NeonLineEnergy(gridD.y, px.y, _LineWidth, 0.07));
                float grid = gridAll * walk;
                float kerbLine = NeonLineEnergy(abs(kerbD), pxK, _LineWidth * 1.5, 0.5) * inCity;
                float laneLine = max(
                    NeonLineEnergy(sd.x, px.x, _LineWidth * 1.5, 0.5) * paintZ.x,
                    NeonLineEnergy(sd.y, px.y, _LineWidth * 1.5, 0.5) * paintX.x) * road * inCity;

                // Toned down where the surfaces are lit; at full strength for the
                // unlit look.
                float3 neon = _Palette[1].rgb * (grid * nearCurve * lerp(1.28, 0.36, lit));
                // The unlit look has nothing but lines to show the ground by, so
                // there the grid runs on across the roadway and out of town.
                neon += lerp(_Palette[1].rgb * 1.28, _Palette[2].rgb * 0.49, inCity) *
                        (gridAll * (1.0 - walk) * nearCurve * (1.0 - lit));
                neon += _Palette[3].rgb * (kerbLine * (farCurve * lerp(1.0, 0.55, lit) + nearCurve * lerp(1.2, 0.60, lit)));
                neon += _Palette[5].rgb * (laneLine * (farCurve * lerp(0.8, 0.35, lit) + nearCurve * lerp(1.0, 0.45, lit)));

                // The pulse of a brick being taken runs on along the paving.
                float3 takeRing, takeRim;
                NeonTakeReaction(P, takeRing, takeRim);
                neon += (takeRing + takeRim) * (0.6 * max(grid, kerbLine) + 0.03 * lit);

                neon *= _NeonGain * (1.0 - 0.5 * puddle * fresnel);

                NeonFog fog = NeonFogEval(P);
                float3 color = NeonApplyFog(fog, surface, neon);

                // Break up banding in the dark gradients. Kept this small, the
                // pattern stays invisible on the bright reflections.
                float jitter = NeonIGN(input.positionCS.xy) - 0.5;
                color *= 1.0 + jitter * 0.012;
                return float4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
