// Buildings. Near parts are drawn brick by brick, far parts as one box each on
// which the same brick pattern is rebuilt analytically, so both look alike
// where they meet. Faces are dark lit masonry, the outlines are its glowing
// mortar, and a few bricks are lit glass. Where a brick has been taken, the
// box behind the wall shows what stands there: see NeonInterior.hlsl.
Shader "NeonCity/OutlineBox"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "Forward"
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "NeonCommon.hlsl"
            #include "NeonInterior.hlsl"

            struct InstanceData
            {
                float4 minAndColor;     // xyz world minimum, w palette index (a brick) or
                                        // colour + 8 * accent (a whole part)
                float4 sizeAndFx;       // xyz size, w 1 for the core behind a part's bricks
            };

            // Per draw (MaterialPropertyBlock).
            StructuredBuffer<InstanceData> _Instances;
            float3 _BuildingMin;        // brick mode: the part the bricks belong to
            float3 _BuildingMax;
            float4 _PartColors;         // brick mode: x colour index, y accent index
            float _Mode;                // 0 one instance per brick, 1 one box per part

            // Per material.
            float _LightReach;          // no local light matters beyond this distance from the viewer

            static const float AimInset = 0.075;        // the aimed brick's inner line, metres from its edge
            static const float3 MasonryAlbedo = float3(0.070, 0.074, 0.086);
            static const float GlassAlbedo = 0.018;
            static const float WindowFrame = 0.07;      // masonry left around the glass, metres
            static const float MullionHalf = 0.03;
            static const float TransomHalf = 0.022;
            static const float RoomDepth = 0.9;
            // What the inside of a lit window averages out to once it is too small to show.
            static const float WindowFar = 0.55;
            // What the lit windows of a wall average out to once they are too small to draw:
            // the share of glass bricks times their mean colour, power, interior and pane area.
            static const float3 WindowMean = float3(0.0106, 0.0090, 0.0083);

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 boxPosition : TEXCOORD1;                 // inside the box, 0..size
                nointerpolation float3 normal : TEXCOORD2;
                nointerpolation float3 size : TEXCOORD3;
                nointerpolation float3 boxMin : TEXCOORD4;
                nointerpolation float3 partColor : TEXCOORD5;
                nointerpolation float3 accentColor : TEXCOORD6;
                // x 1 on the part's outer surface, y aim pulse, z 1 for a glass brick
                // (brick mode), w 1 for the core.
                nointerpolation float4 flags : TEXCOORD7;
                nointerpolation uint hash : TEXCOORD8;          // brick mode: the brick's identity
            };

            Varyings vert(Attributes input, uint instanceID : SV_InstanceID)
            {
                Varyings output;
                InstanceData instance = _Instances[instanceID];
                float3 boxMin = instance.minAndColor.xyz;
                float3 size = instance.sizeAndFx.xyz;
                float3 normal = input.normalOS;
                float3 positionWS = boxMin + input.positionOS * size;

                bool lodMode = _Mode > 0.5;
                bool core = !lodMode && instance.sizeAndFx.w > 0.5;
                float3 partMin = lodMode ? boxMin : _BuildingMin;
                float3 partMax = lodMode ? boxMin + size : _BuildingMax;
                int packed = (int)(instance.minAndColor.w + 0.5);
                int colorIndex = lodMode ? (packed & 7) : (int)(_PartColors.x + 0.5);
                int accentIndex = lodMode ? (packed >> 3) : (int)(_PartColors.y + 0.5);

                // A face is part of the building's surface when it lies in one of
                // the part's bounding planes and faces out of it.
                float3 plane = lerp(partMin, partMax, step(0.0, normal));
                float outer = step(abs(dot(positionWS - plane, abs(normal))), 0.02);
                // The core's sides and floor are interior. Its top closes the roof.
                if (core && normal.y < 0.5) outer = 0.0;

                float pulse = 0.0;
                float window = 0.0;
                uint hash = 0u;
                if (!lodMode && !core)
                {
                    pulse = NeonTargetPulse(boxMin + size * 0.5, size * 0.5);
                    window = packed == accentIndex ? 1.0 : 0.0;
                    hash = NeonHash3((int3)floor(boxMin + 0.5));

                    // The back of a brick that touches nothing but the core can
                    // never be seen. Collapsing it saves the fill it would cost
                    // behind the wall in front of it.
                    float3 before = boxMin - partMin;
                    float3 after = partMax - (boxMin + size);
                    bool alongX = size.x > 1.5;
                    bool back = outer < 0.5 &&
                                (alongX ? abs(normal.z) > 0.5 : abs(normal.x) > 0.5);
                    bool clear = alongX ? (before.x > 0.5 && after.x > 0.5)
                                        : (before.z > 0.5 && after.z > 0.5);
                    if (back && clear) positionWS = boxMin;
                }

                output.positionCS = TransformWorldToHClip(positionWS);
                output.positionWS = positionWS;
                output.boxPosition = input.positionOS * size;
                output.normal = normal;
                output.size = size;
                output.boxMin = boxMin;
                output.partColor = _Palette[colorIndex % 6].rgb;
                output.accentColor = _Palette[accentIndex % 6].rgb;
                output.flags = float4(outer, pulse, window, core ? 1.0 : 0.0);
                output.hash = hash;
                return output;
            }

            // The brick of the running bond that covers a point on a wall of a part
            // drawn as one box. Mirrors NeonCityWorld.EnsureBricks course by course.
            // q: position inside the part. dims: the part's size in metres.
            // brick: the brick's minimum corner relative to the part's.
            // t: distance along the wall from the brick's start. len: the length
            // of the brick's face on this wall (1 where it shows its end).
            void LodBrick(float3 q, float3 normal, int3 dims,
                          out int3 brick, out float t, out float len)
            {
                int course = clamp((int)floor(q.y), 0, dims.y - 1);
                bool odd = (course & 1) != 0;
                len = 2.0;
                if (abs(normal.z) > 0.5)
                {
                    int u = clamp((int)floor(q.x), 0, dims.x - 1);
                    int wallZ = normal.z < 0.0 ? 0 : dims.z - 1;
                    if (!odd)
                    {
                        brick = int3(u & ~1, course, wallZ);
                    }
                    else if (u == 0 || u == dims.x - 1)
                    {
                        // The end of a brick of the wall round the corner.
                        brick = int3(u, course, normal.z < 0.0 ? 0 : dims.z - 2);
                        len = 1.0;
                    }
                    else
                    {
                        brick = int3(((u - 1) & ~1) + 1, course, wallZ);
                    }
                    t = q.x - (float)brick.x;
                }
                else
                {
                    int v = clamp((int)floor(q.z), 0, dims.z - 1);
                    int wallX = normal.x < 0.0 ? 0 : dims.x - 1;
                    if (odd)
                    {
                        brick = int3(wallX, course, v & ~1);
                    }
                    else if (v == 0 || v == dims.z - 1)
                    {
                        brick = int3(normal.x < 0.0 ? 0 : dims.x - 2, course, v);
                        len = 1.0;
                    }
                    else
                    {
                        brick = int3(wallX, course, ((v - 1) & ~1) + 1);
                    }
                    t = q.z - (float)brick.z;
                }
            }

            // Share of a footprint w wide, centred on x, that falls inside [lo, hi].
            float Coverage(float x, float w, float lo, float hi)
            {
                return saturate((min(x + 0.5 * w, hi) - max(x - 0.5 * w, lo)) / w);
            }

            // Light coming out of a glass brick.
            // h: the brick's identity. style: the part's, shared by all its windows.
            // lampLight: the light of the room the window belongs to.
            // t, s: position on the brick's face, t along the wall (0..len), s up (0..1).
            // footprint: size of a pixel along t and s. view: direction to the eye
            // as (along t, up, out of the wall). glass: how much of the pixel is pane.
            float3 WindowLight(uint h, uint style, NeonRoomLamp lampLight, float t, float s, float len,
                               float2 footprint, float3 view, out float glass)
            {
                float pixel = max(footprint.x, footprint.y);
                float soft = max(pixel, 0.004);

                float coverT = Coverage(t, footprint.x, WindowFrame, len - WindowFrame);
                float coverS = Coverage(s, footprint.y, WindowFrame, 1.0 - WindowFrame);
                float inPane = min(min(t, len - t), min(s, 1.0 - s)) - WindowFrame;
                if (len > 1.5)
                {
                    coverT -= Coverage(t, footprint.x, 1.0 - MullionHalf, 1.0 + MullionHalf);
                    inPane = min(inPane, abs(t - 1.0) - MullionHalf);
                }
                // Half of the buildings have a glazing bar across their windows.
                if ((style & 1u) != 0u)
                {
                    float bar = 0.60 + 0.12 * NeonByte(style, 1);
                    coverS -= Coverage(s, footprint.y, bar - TransomHalf, bar + TransomHalf);
                    inPane = min(inPane, abs(s - bar) - TransomHalf);
                }
                glass = saturate(coverT) * saturate(coverS);

                // How bright the window is, and in what colour, is the room's
                // affair: all the windows of a room are lit or dark together.
                // What hangs in the window is the brick's own.
                uint v = NeonHash(h ^ 0x5bd1e995u);
                uint w = NeonHash(v);
                float3 color = lampLight.color;
                float power = lampLight.power;
                float phase = 6.2832 * NeonByte(v, 1);
                float hung = NeonByte(v, 3);

                // The brick is a shallow lit box behind the glass. Follow the view
                // ray to the surface it reaches, so the room shifts as you walk past.
                float3 origin = float3(t, s, 0.0);
                float3 ray = float3(-view.x, -view.y, max(view.z, 0.08));
                float3 room = float3(len, 1.0, RoomDepth);
                float3 ahead = step(0.0, ray);
                float3 exits = (ahead * room - origin) / (ray + lerp(-1e-4, 1e-4, ahead));
                float3 hit = origin + ray * min(exits.x, min(exits.y, exits.z));

                // One lamp per room, high up and toward the back, lights its walls.
                float3 lamp = float3(len * (0.25 + 0.5 * NeonByte(h, 3)), 0.90, RoomDepth * 0.62);
                float3 toLamp = hit - lamp;
                float fall = dot(toLamp, toLamp);
                float lit = 1.0 / (1.0 + 3.0 * fall) + 0.35 / (1.0 + 40.0 * fall);
                // Less light reaches the corners, where two of the room's surfaces
                // meet, and the floor.
                float2 toSide = min(hit.xy, room.xy - hit.xy);
                float toBack = RoomDepth - hit.z;
                float corner = max(min(toSide.x, toSide.y), min(max(toSide.x, toSide.y), toBack));
                float inside = (0.14 + 0.90 * lit) * saturate(0.45 + 3.0 * corner) *
                               lerp(0.55, 1.0, smoothstep(0.0, 0.5, hit.y));
                // Something dark stands against the back wall.
                float left = (len - 0.5) * NeonByte(w, 0);
                float2 extent = float2(0.30 + 0.40 * NeonByte(w, 1), 0.25 + 0.45 * NeonByte(w, 2));
                inside *= 1.0 - 0.6 * Coverage(hit.x, soft, left, left + extent.x) *
                                saturate((extent.y - hit.y) / soft + 0.5) *
                                saturate(1.0 - 30.0 * toBack);

                if (hung < 0.40)
                {
                    // Slatted blinds, let all the way down or stopped part of the way.
                    const float count = 11.0;
                    float fine = max(footprint.y * count, 1e-3);
                    float open = saturate((abs(frac(s * count) - 0.5) - 0.28) / fine + 0.5);
                    float slats = lerp(0.30, 1.0, lerp(open, 0.44, smoothstep(0.25, 0.6, fine)));
                    float hem = NeonByte(w, 3) < 0.45 ? 0.24 + 0.40 * NeonByte(w, 0) : 0.0;
                    float drawn = saturate((s - hem) / max(footprint.y, 0.004) + 0.5);
                    float rail = Coverage(s, footprint.y, hem - 0.02, hem + 0.02) * step(0.01, hem);
                    inside *= lerp(1.0, slats, drawn) * (1.0 - 0.7 * rail);
                }
                else if (hung < 0.57)
                {
                    // Curtains: cloth hanging in folds, lit from behind and brightest
                    // in front of the lamp. Some are drawn only part of the way across.
                    float2 fromLamp = float2(t - lamp.x, s - 0.6);
                    float folds = 0.5 + 0.5 * cos(44.0 * t + 2.5 * sin(9.0 * t + phase));
                    folds = lerp(folds, 0.5, smoothstep(0.15, 0.5, footprint.x * 7.0));
                    float cloth = (0.40 + 0.55 * exp(-1.6 * dot(fromLamp, fromLamp))) *
                                  (0.78 + 0.34 * folds);
                    float edge = NeonByte(w, 3) < 0.4 ? len * (0.35 + 0.30 * NeonByte(w, 0)) : len;
                    inside = lerp(inside, cloth, saturate((edge - t) / soft + 0.5));
                }

                // The glass sits a little way back in its frame, which shades its rim.
                inside *= lerp(0.5, 1.0, saturate(inPane / 0.07));

                // A window too small to show its room is an even glow.
                inside = lerp(inside, WindowFar, smoothstep(0.06, 0.30, pixel));
                // The pool of light under the lamp is whiter than the rest of the room.
                color = lerp(color, float3(1.0, 1.0, 1.0), 0.30 * saturate(inside - 0.6));
                return color * (power * inside * glass);
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 P = input.positionWS;
                float3 N = input.normal;
                float3 nAbs = abs(N);
                float3 q = input.boxPosition;
                float3 size = input.size;
                bool lodMode = _Mode > 0.5;
                bool core = input.flags.w > 0.5;
                bool wall = nAbs.y < 0.5;
                bool alongZ = nAbs.x > 0.5;
                bool reflection = NeonIsReflection();

                float3 px = fwidth(P) + 1e-6;
                float2 footprint = float2(alongZ ? px.z : px.x, wall ? px.y : px.z);
                float pixel = max(footprint.x, footprint.y);

                float nearCurve, farCurve, lodFade;
                NeonGlowCurves(P, nearCurve, farCurve, lodFade);

                // Noise is sampled here, outside every branch, where the hardware
                // can still take its derivatives.
                float2 faceUV = alongZ ? P.zy : (wall ? P.xy : P.xz);
                float3 tangent = alongZ ? float3(0.0, 0.0, 1.0) : float3(1.0, 0.0, 0.0);
                float3 bitangent = wall ? float3(0.0, 1.0, 0.0) : float3(0.0, 0.0, 1.0);
                float grime = NeonNoise(faceUV, 23.0).r;
                float4 grain = NeonNoise(faceUV, 1.7);
                float streak = NeonNoise(faceUV * float2(1.0, 0.11), 5.0).r;

                // ---- Which brick, and where on it ------------------------------
                float3 partPosition;
                float3 partSize;
                float outer = input.flags.x;
                float t = 0.5;
                float s = 0.5;
                float len = 1.0;
                uint h = input.hash;
                bool glassBrick = input.flags.z > 0.5;
                float3 border = float3(1e4, 1e4, 1e4);  // distance to the brick's own edges
                // The middle of the brick's face: metres along the wall from the
                // part's corner, and above the part's base.
                float2 brickMiddle = float2(0.0, 0.0);
                if (lodMode)
                {
                    partPosition = q;
                    partSize = size;
                    if (wall)
                    {
                        int3 brick;
                        LodBrick(q, N, (int3)floor(size + 0.5), brick, t, len);
                        s = q.y - (float)brick.y;
                        h = NeonHash3((int3)floor(input.boxMin + 0.5) + brick);
                        glassBrick = NeonBrickIsWindow(h);
                        brickMiddle = float2((alongZ ? (float)brick.z : (float)brick.x) + 0.5 * len,
                                             (float)brick.y + 0.5);
                    }
                }
                else
                {
                    partPosition = P - _BuildingMin;
                    partSize = _BuildingMax - _BuildingMin;
                    t = alongZ ? q.z : q.x;
                    s = q.y;
                    len = alongZ ? size.z : size.x;
                    if (!core) border = min(q, size - q) + nAbs * 1e4;
                    float3 middle = input.boxMin + 0.5 * size - _BuildingMin;
                    brickMiddle = float2(alongZ ? middle.z : middle.x, middle.y);
                }
                float3 partMin = lodMode ? input.boxMin : _BuildingMin;
                // Which of the part's four walls, and how long the box behind it is.
                int side = (alongZ ? 2 : 0) + (N.x + N.z > 0.0 ? 1 : 0);
                float faceLength = (alongZ ? partSize.z : partSize.x) - 2.0;
                float3 brickColor = glassBrick ? input.accentColor : input.partColor;

                // ---- Lines -----------------------------------------------------
                float3 fromBounds = min(partPosition, partSize - partPosition);
                float3 partBorder = fromBounds + nAbs * 1e4;
                float structureEdge = NeonEdgeEnergy(partBorder, px, _LineWidth * 2.0, 2.0) * outer;
                float belt = NeonBeltEnergy(P.y, px.y, nAbs) * outer;
                float fromStructure = min(partBorder.x, min(partBorder.y, partBorder.z));
                float fromBelt = wall
                    ? abs(frac(P.y / _BeltSpacing + 0.5) - 0.5) * _BeltSpacing : 1e4;

                // How far a face inside a hole lies behind the wall's surface.
                float depth = outer > 0.5 ? 0.0 : saturate(min(fromBounds.x, fromBounds.z));
                float sunk = lerp(1.0, 0.5, depth);

                float edge = 0.0;
                float inFace = 1e4;     // distance to the nearest brick line
                if (!lodMode && !core)
                {
                    edge = NeonEdgeEnergy(border, px, _LineWidth, 0.07);
                    inFace = min(border.x, min(border.y, border.z));
                }
                else if (core && wall)
                {
                    // The back of a hole. The lines round it run where the wall's
                    // joints meet the core, and light it as they light the bricks.
                    float along = alongZ ? partPosition.z : partPosition.x;
                    float joint = fmod(floor(partPosition.y) + (alongZ ? 1.0 : 0.0), 2.0);
                    inFace = min(abs(frac(partPosition.y + 0.5) - 0.5),
                                 abs(frac((along - joint) * 0.5 + 0.5) - 0.5) * 2.0);
                }
                float brickGlow = nearCurve * lodFade * sunk;

                float3 neon = brickColor * (edge * 3.0 * brickGlow) +
                              input.partColor * ((structureEdge * 1.5 + belt * 0.4) * farCurve);

                // ---- Glass -----------------------------------------------------
                float3 V = normalize(_WorldSpaceCameraPos - P);
                float glass = 0.0;
                float3 windowLight = 0.0;
                if (wall && outer > 0.5)
                {
                    // Windows smaller than a pixel would sparkle, so they hand over
                    // to the wall's average glow.
                    float resolved = 1.0 - smoothstep(0.3, 0.9, max(footprint.x * 0.5, footprint.y));
                    windowLight = WindowMean * (1.0 - resolved);
                    if (glassBrick)
                    {
                        float3 view = float3(dot(V, tangent), V.y, dot(V, N));
                        uint style = NeonHash3((int3)floor(partMin + 0.5));
                        // The window belongs to the room behind the middle of its brick.
                        NeonBay bay = NeonBayAt(brickMiddle.x - 1.0, brickMiddle.y, faceLength,
                                                partSize.y, partMin.y < 0.5);
                        NeonRoomLamp lampLight = NeonRoomLight(NeonRoomHash(partMin, bay.cell, side),
                                                               input.accentColor);
                        windowLight += WindowLight(h, style, lampLight, t, s, len, footprint, view,
                                                   glass) * resolved;
                    }
                }

                // How much of what is behind the bricks shows: all of it near by,
                // none of it far away. There the back of a hole is dark masonry.
                float interiors = 0.0;
                if (!lodMode && _NeonInteriors > 0.5)
                    interiors = 1.0 - smoothstep(NeonInteriorNear, NeonInteriorFar,
                                                 distance(P, _NeonViewerPos));
                float behind = core && wall ? interiors : 0.0;

                // ---- Masonry ---------------------------------------------------
                float3 surface = 0.0;
                if (_NeonSurface > 0.0 && behind < 1.0)
                {
                    // Every brick is a little lighter or darker, warmer or cooler
                    // than the next, until bricks are too small to tell apart.
                    float tintFade = (wall && !core) ? 1.0 - smoothstep(0.15, 0.5, pixel) : 0.0;
                    float brickTint = lerp(1.0, 0.72 + 0.56 * NeonByte(h, 2), tintFade);
                    float3 brickHue = 1.0 + float3(0.10, 0.0, -0.10) *
                                            ((NeonByte(h, 3) - 0.5) * tintFade);
                    float3 partHue = input.partColor / max(NeonMax3(input.partColor), 1e-3);
                    float3 albedo = MasonryAlbedo * lerp(float3(1.0, 1.0, 1.0), partHue, 0.10) *
                                    brickHue *
                                    (brickTint * (0.7 + 0.6 * grime) *
                                     (1.0 + 0.25 * (grain.r - 0.5)) *
                                     (wall ? 1.0 - 0.22 * smoothstep(0.45, 0.75, streak) : 1.0) *
                                     (0.75 + 0.25 * smoothstep(0.0, 1.5, P.y)) *
                                     lerp(1.0, 0.7, _NeonWetness));
                    albedo = lerp(albedo, GlassAlbedo, glass);
                    if (core && outer < 0.5) albedo *= 0.6;

                    // The small relief of the surface, for the lights only.
                    float3 Nl = N;
                    if (!reflection)
                        Nl = normalize(N - (tangent * grain.g + bitangent * grain.b) *
                                           (0.20 * (1.0 - glass)));

                    float3 localSpec = 0.0;
                    float3 localDiffuse = 0.0;
                    if (distance(P, _NeonViewerPos) < _LightReach)
                        localDiffuse = NeonLocalLights(P, Nl, V, 40.0, localSpec);

                    // Faces inside a hole see little of the street.
                    float open = outer > 0.5 ? 1.0 : lerp(0.7, 0.22, depth);
                    float3 wash = max(NeonWash(P, N), 0.0);
                    float3 light = NeonAmbient(N, P.y) * lerp(0.4, 1.0, open) +
                                   (wash + localDiffuse) * open;
                    // Every line lights the face it sits on, and the light rakes
                    // over the grain of the surface. The back of a hole is lit by
                    // the lines of all the bricks round it.
                    float lineLight = core ? 1.4 : 0.7 * (0.6 + 0.8 * grain.r);
                    light += brickColor * (_NeonGain * brickGlow * (1.0 - glass) *
                                           (lineLight * exp(-6.0 * inFace) + 0.10));
                    light += input.partColor * (_NeonGain * farCurve * outer *
                                                (0.5 * exp(-3.0 * fromStructure) +
                                                 0.2 * exp(-3.0 * fromBelt)));

                    // Rain leaves the wall glossy, most of all near the street.
                    float wet = _NeonWetness * (0.5 + 0.5 * grime) *
                                lerp(1.0, 0.45, smoothstep(1.0, 16.0, P.y)) * open;
                    float gloss = lerp(1.0, 3.0, glass);
                    float3 shine = 0.0;
                    if (!reflection && _NeonWetness > 0.0)
                    {
                        // At a grazing angle the wet wall mirrors the haze and the
                        // glow of the street it faces.
                        shine = localSpec * (0.12 * wet * gloss) +
                                (NeonSkyBase(reflect(-V, Nl)) + wash * 0.35) *
                                (NeonFresnel(dot(Nl, V)) * wet * gloss);
                    }

                    surface = NeonSoftClip(albedo * light + shine) * _NeonSurface;
                }

                // ---- Aim and take ----------------------------------------------
                float pulse = input.flags.y;
                if (pulse > 0.0)
                {
                    // A wider, whiter outline with a second fine line just inside it,
                    // its glow reaching into the face, and a faint tint over the whole
                    // face that leaves a window readable.
                    float wide = NeonEdgeEnergy(border, px, _LineWidth * 2.5, 0.07);
                    float inner = NeonLineEnergy(abs(inFace - AimInset), pixel, _LineWidth * 0.5, 0.07);
                    neon += lerp(brickColor, float3(1.0, 1.0, 1.0), 0.45) *
                            ((wide * 3.0 + inner * 1.1) * pulse) +
                            brickColor * (pulse * (0.028 * (1.0 - 0.7 * glass) +
                                                   0.24 * exp(-9.0 * inFace)));
                }
                if (!lodMode)
                {
                    float3 ring;
                    float3 rim;
                    NeonTakeReaction(P, ring, rim);
                    float lines = max(edge, max(structureEdge, belt));
                    // The ring travels along the mortar. The heat sits on the lip
                    // of the hole and dies away toward its back.
                    neon += ring * (lines * 4.0 + 0.10) +
                            rim * (lines * 2.0 + lerp(0.6, 0.05, depth));
                }

                neon = neon * _NeonGain + windowLight * _NeonWindowGlow;

                // ---- Behind the bricks -----------------------------------------
                // Its lines glow as the building's edges do, its lamps are as
                // bright as the windows, and its surfaces pick up the glow of
                // the wall as the masonry does.
                float3 gains = float3(_NeonGain * farCurve, _NeonWindowGlow, _NeonGain * _NeonSurface);
                if (behind > 0.0)
                {
                    // The back of a hole is an opening. Follow the view ray
                    // through it: x along the wall, y up, z into the building.
                    float3 view = float3(dot(V, tangent), V.y, dot(V, N));
                    float3 ray = normalize(float3(-view.x, -view.y, max(view.z, 0.05)));
                    float along = (alongZ ? partPosition.z : partPosition.x) - 1.0;
                    float deep = (alongZ ? partSize.x : partSize.z) - 2.0;
                    float3 inner = NeonBehindBricks(float2(along, partPosition.y),
                                                    float2(faceLength, partSize.y), deep, ray,
                                                    partMin, side, input.partColor, input.accentColor,
                                                    distance(_WorldSpaceCameraPos, P), pixel, gains);
                    surface *= 1.0 - behind;
                    neon += inner * behind;
                }
                else if (interiors > 0.0 && !core && outer < 0.5)
                {
                    // Its light also falls on the sides of the hole.
                    neon += NeonHoleSpill(partPosition, partSize, partMin, input.partColor,
                                          input.accentColor, depth, gains) * interiors;
                }

                NeonFog fog = NeonFogEval(P);
                return float4(NeonApplyFog(fog, surface, neon), 1.0);
            }
            ENDHLSL
        }
    }
}
