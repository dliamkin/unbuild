// The take effect: a taken brick dissolves into small cubes that are drawn into
// the tool. Four layers share this shader, selected per material:
//   0  voxels   one instanced cube per cell of the brick, moved entirely here
//   1  shell    the fading outline of the brick left on the wall
//   2  tether   a thin thread of energy between the brick and the tool
//   3  flare    a soft glow at the tool's emitter while the brick arrives
// All times are on the nominal 0.56 s timeline; NeonCityDematerializer scales
// real time onto it.
Shader "NeonCity/Dematerialize"
{
    Properties
    {
        [HideInInspector] _SrcBlend("Source blend", Float) = 1
        [HideInInspector] _DstBlend("Destination blend", Float) = 0
        [HideInInspector] _ZWrite("Depth write", Float) = 1
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _TakeLayer("Layer", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "Forward"
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "NeonCommon.hlsl"

            // Per material.
            float _TakeLayer;

            // Per effect (MaterialPropertyBlock).
            float4 _TakeMin;        // xyz brick min, w hash seed
            float4 _TakeSize;       // xyz brick size
            float4 _TakeCells;      // xyz voxel counts, w age on the nominal timeline
            float4 _TakeHit;        // xyz where the aim ray entered, w reach of the release front
            float4 _TakeNormal;     // xyz normal of the entry face, w flash strength 0..1
            float4 _TakeHue;        // rgb brick hue

            // Per frame (globals).
            float4 _NeonTakeMuzzle;     // xyz the tool's emitter
            float4 _NeonTakeEmitter;    // rgb emitter hue

            static const float3 HotWhite = float3(0.8, 0.9, 1.0);

            // A front spreads through the brick from the hit point and releases
            // each voxel as it passes; a released voxel then flies to the tool.
            static const float ReleaseStart = 0.035;
            static const float ReleaseSpread = 0.29;
            static const float ReleaseJitter = 0.02;
            static const float FlightTime = 0.18;
            static const float FlightJitter = 0.03;
            // Depth into the wall counts for less than distance across the
            // face, so the front digs in faster than it spreads.
            // NeonCityDematerializer measures the brick with the same weight.
            static const float DepthWeight = 0.4;

            // A voxel at rest fills this much of its cell, leaving seams.
            static const float RestScale = 0.92;
            // Seconds the lattice takes to spread over the brick on a take.
            static const float ScanTime = 0.06;
            // Half width in metres of the lines on a voxel.
            static const float VoxelLine = 0.004;
            // Size of a loose voxel as an angle of view, in radians. Sizing by
            // angle keeps the stream a spray of fine particles whether the
            // brick is at arm's length or at the edge of reach.
            static const float FlightAngle = 0.011;
            static const float ArriveAngle = 0.005;
            static const float TetherAngle = 0.0045;
            static const float FlareAngle = 0.042;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                // Voxels and shell: metres from the box centre.
                // Tether and flare: x along, y across.
                float3 localPosition : TEXCOORD0;
                nointerpolation float3 faceNormal : TEXCOORD1;
                nointerpolation float3 halfSize : TEXCOORD2;
                // rgb light, a how solid the face is (0 lines only .. 1 filled).
                nointerpolation float4 color : TEXCOORD3;
            };

            // The stream is laid out as the player sees it: every point on it
            // is a direction from the eye and a distance. Its centre line runs
            // from where the aim ray met the brick to the emitter, so on screen
            // it always ends at the tool, however the two sit in the world.
            struct Stream
            {
                float3 eye;
                float3 hitDir;
                float3 muzzleDir;
                float hitDistance;
                float muzzleDistance;
            };

            Stream GetStream()
            {
                Stream stream;
                stream.eye = _WorldSpaceCameraPos;
                float3 toHit = _TakeHit.xyz + _TakeNormal.xyz * 0.03 - stream.eye;
                float3 toMuzzle = _NeonTakeMuzzle.xyz - stream.eye;
                stream.hitDistance = max(length(toHit), 1e-3);
                stream.muzzleDistance = max(length(toMuzzle), 1e-3);
                stream.hitDir = toHit / stream.hitDistance;
                stream.muzzleDir = toMuzzle / stream.muzzleDistance;
                return stream;
            }

            // Clip position of a point on the stream. join 0..1 moves it from
            // its own depth into the thin slice in front of the world that the
            // tool is drawn in (see NeonProp.shader), so a wall the player
            // stands against cannot cut the stream off. Within that slice it
            // is never nearer than minDistance: the stream stays beyond the
            // prongs until it arrives between them.
            float4 StreamClip(float3 positionWS, float3 eye, float minDistance, float join)
            {
                float4 positionCS = TransformWorldToHClip(positionWS);
                float3 toPoint = positionWS - eye;
                float pointDistance = max(length(toPoint), 1e-3);
                float3 pushed = eye + toPoint * (max(pointDistance, minDistance) / pointDistance);
                float4 pushedCS = TransformWorldToHClip(pushed);
                float depth = pushedCS.z / pushedCS.w * positionCS.w;
                float toolDepth = lerp(positionCS.w * UNITY_NEAR_CLIP_VALUE, depth, 0.1);
                positionCS.z = lerp(positionCS.z, toolDepth, join);
                return positionCS;
            }

            // Rotates v about a unit axis.
            float3 Tumble(float3 v, float3 axis, float angle)
            {
                float sine, cosine;
                sincos(angle, sine, cosine);
                return v * cosine + cross(axis, v) * sine + axis * (dot(axis, v) * (1.0 - cosine));
            }

            Varyings VoxelVertex(Attributes input, uint instanceID)
            {
                Varyings output;
                uint3 cells = (uint3)(_TakeCells.xyz + 0.5);
                uint3 index = uint3(instanceID % cells.x, (instanceID / cells.x) % cells.y,
                                    instanceID / (cells.x * cells.y));
                float3 cellSize = _TakeSize.xyz / _TakeCells.xyz;
                float cubeSide = min(cellSize.x, min(cellSize.y, cellSize.z));
                float3 rest = _TakeMin.xyz + (float3(index) + 0.5) * cellSize;

                uint hash = NeonHash3(int3(index) + (int)_TakeMin.w);
                float4 h = float4(NeonByte(hash, 0), NeonByte(hash, 1),
                                  NeonByte(hash, 2), NeonByte(hash, 3));
                float age = _TakeCells.w;
                float3 normal = _TakeNormal.xyz;
                Stream stream = GetStream();

                // u is the voxel's time since release 0..1. It first comes
                // loose where it sits, drawing in on itself and lifting a few
                // centimetres clear of the wall, and is then pulled in ever
                // faster: s is the way covered.
                float3 fromHit = rest - _TakeHit.xyz;
                float inward = min(dot(fromHit, normal), 0.0);
                float reach = saturate(
                    length(fromHit - normal * (inward * (1.0 - DepthWeight))) / _TakeHit.w);
                float release = ReleaseStart + ReleaseSpread * pow(reach, 0.85) +
                                ReleaseJitter * h.x;
                float u = saturate((age - release) / (FlightTime + FlightJitter * h.y));
                float loose = smoothstep(0.0, 0.28, u);
                float s = NeonSq(saturate((u - 0.15) / 0.85));

                float3 lifted = rest + normal * ((0.02 + 0.04 * h.z) * loose);
                float3 toLifted = lifted - stream.eye;
                float liftedDistance = max(length(toLifted), 1e-3);

                // The funnel. Seen from the eye, the voxel's offset from the
                // centre line shrinks fast and turns as it goes, so the brick
                // drains into one thin stream instead of flying as a cloud.
                float along = 1.0 - pow(1.0 - s, 1.6);
                float3 spine = SafeNormalize(lerp(stream.hitDir, stream.muzzleDir, along));
                float gather = exp(-6.5 * s) * (1.0 - s);
                float swirl = (0.7 + 0.5 * h.y) * (1.0 - exp(-4.0 * s));
                float3 offset = Tumble(toLifted / liftedDistance - stream.hitDir, spine, swirl) * gather;

                // A loose coil gives the stream a little body. It closes to
                // nothing at the emitter.
                float coil = (0.005 + 0.014 * h.w) * pow(saturate(4.0 * s * (1.0 - s)), 0.7);
                float coilSine, coilCosine;
                sincos(6.283 * h.x + 8.0 * s, coilSine, coilCosine);
                float3 wander = (UNITY_MATRIX_V[0].xyz * coilCosine + UNITY_MATRIX_V[1].xyz * coilSine) * coil;

                float flightDistance = lerp(liftedDistance, stream.muzzleDistance, s);
                float3 centre = u > 0.0
                    ? stream.eye + SafeNormalize(spine + offset + wander) * flightDistance
                    : rest;

                // Seams open on the take frame. A loose voxel is a small cube
                // that keeps shrinking, never larger than the cell it came from,
                // and is gone as it reaches the emitter.
                float scan = age - ScanTime * reach;
                float grip = lerp(1.0, RestScale, smoothstep(0.0, 0.04, scan));
                float restAngle = cubeSide * grip / max(distance(rest, stream.eye), 1e-3);
                float flightAngle = min(0.5 * restAngle, FlightAngle);
                float arriveAngle = min(0.5 * flightAngle, ArriveAngle);
                float looseSide = min(lerp(flightAngle, arriveAngle, pow(s, 0.7)) * flightDistance,
                                      cubeSide * grip);
                float3 side = lerp(cellSize * grip, looseSide, loose) *
                              (1.0 - smoothstep(0.93, 1.0, u));

                float3 spinAxis = normalize(h.xyz - 0.5 + float3(1e-3, 0.0, 0.0));
                float3 corner = Tumble(input.positionOS * side, spinAxis,
                                       (h.w - 0.5) * 9.0 * smoothstep(0.28, 1.0, u));
                output.positionCS = StreamClip(centre + corner, stream.eye,
                                               stream.muzzleDistance * (1.12 - 0.12 * s),
                                               smoothstep(0.02, 0.15, s));
                output.localPosition = input.positionOS * side;
                output.faceNormal = abs(input.normalOS);
                output.halfSize = side * 0.5;

                // At rest the lattice is dark and its lines stay under the
                // bloom threshold; they spread over the brick from the hit
                // point on the take frame and fade with depth into the wall.
                // Each voxel lights up as the front reaches it, keeps the
                // brick's hue for most of the flight and burns hot only as it
                // closes on the emitter.
                float depthFade = exp(2.5 * inward);
                float appear = smoothstep(-0.015, 0.02, scan) * depthFade;
                float front = smoothstep(release - 0.045, release, age) * (0.4 + 0.6 * depthFade);
                float flare = _TakeNormal.w * exp(-age / 0.05);
                // A brick that fills the view is lit more gently than one seen
                // across the street.
                float calm = lerp(1.0, 0.4, smoothstep(0.02, 0.09, restAngle));
                float heat = lerp(0.7 * calm, 6.0, pow(s, 1.2));
                float lines = lerp(((0.5 + 0.5 * flare) * appear + 1.1 * front) * calm, heat, loose);
                // The faces fill with light only once the voxel is small, so a
                // brick dissolving right in front of the player stays a dark
                // lattice instead of a wall of lit blocks.
                float faces = lerp(((0.012 + 0.03 * flare) * appear + 0.06 * front) * calm, heat,
                                   smoothstep(0.7, 1.0, loose));

                float3 c = lerp(_TakeHue.rgb, HotWhite, 0.5 * smoothstep(0.35, 1.0, s));
                c = lerp(c, _NeonTakeEmitter.rgb, 0.25 * smoothstep(0.8, 1.0, s));
                // One fixed shade per face, so each voxel reads as a cube.
                c *= lines * dot(output.faceNormal, float3(0.65, 1.0, 0.82));

                output.color = float4(c, saturate(faces / max(lines, 1e-4)));
                return output;
            }

            Varyings ShellVertex(Attributes input)
            {
                Varyings output;
                float3 size = _TakeSize.xyz * 0.992;
                float3 positionWS = _TakeMin.xyz + _TakeSize.xyz * 0.5 + input.positionOS * size;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.localPosition = input.positionOS * size;
                output.faceNormal = abs(input.normalOS);
                output.halfSize = size * 0.5;

                float age = _TakeCells.w;
                float fade = exp(-age / 0.16) * (1.0 - smoothstep(0.42, 0.56, age));
                output.color = float4(_TakeHue.rgb * fade, 0.0);
                return output;
            }

            Varyings TetherVertex(Attributes input)
            {
                Varyings output;
                float t = input.positionOS.x;
                Stream stream = GetStream();
                float3 dir = SafeNormalize(lerp(stream.hitDir, stream.muzzleDir, t));
                float reachDistance = lerp(stream.hitDistance, stream.muzzleDistance, t);
                float3 chord = stream.muzzleDir * stream.muzzleDistance -
                               stream.hitDir * stream.hitDistance;
                float3 across = SafeNormalize(cross(chord, dir));
                float3 positionWS = stream.eye + dir * reachDistance +
                    across * (input.positionOS.y * TetherAngle * lerp(1.0, 0.5, t) * reachDistance);

                output.positionCS = StreamClip(positionWS, stream.eye,
                                               stream.muzzleDistance * (1.12 - 0.12 * t),
                                               smoothstep(0.0, 0.15, t));
                output.localPosition = input.positionOS;
                output.faceNormal = 0.0;
                output.halfSize = 0.0;

                // A snap on the take frame, then a faint thread for as long as
                // voxels are leaving the wall.
                float age = _TakeCells.w;
                float strength = 1.6 * _TakeNormal.w * exp(-age / 0.06) +
                                 0.55 * (1.0 - smoothstep(0.26, 0.46, age));
                output.color = float4(lerp(_TakeHue.rgb, _NeonTakeEmitter.rgb, t) * strength, 0.0);
                return output;
            }

            Varyings FlareVertex(Attributes input)
            {
                Varyings output;
                float2 q = float2(input.positionOS.x * 2.0 - 1.0, input.positionOS.y);
                Stream stream = GetStream();
                float radius = FlareAngle * stream.muzzleDistance;
                float3 positionWS = _NeonTakeMuzzle.xyz +
                    (UNITY_MATRIX_V[0].xyz * q.x + UNITY_MATRIX_V[1].xyz * q.y) * radius;

                // Just in front of the emitter core, between the prongs.
                output.positionCS = StreamClip(positionWS - stream.muzzleDir * 0.06, stream.eye,
                                               0.0, 1.0);
                output.localPosition = float3(q, 0.0);
                output.faceNormal = 0.0;
                output.halfSize = 0.0;

                // Follows NeonCityDematerializer.Arrival.
                float age = _TakeCells.w;
                float arrival = smoothstep(0.24, 0.36, age) * (1.0 - smoothstep(0.48, 0.56, age));
                float3 c = lerp(lerp(_TakeHue.rgb, HotWhite, 0.45), _NeonTakeEmitter.rgb, 0.2);
                output.color = float4(c * (1.5 * arrival), 0.0);
                return output;
            }

            Varyings vert(Attributes input, uint instanceID : SV_InstanceID)
            {
                if (_TakeLayer < 0.5) return VoxelVertex(input, instanceID);
                if (_TakeLayer < 1.5) return ShellVertex(input);
                if (_TakeLayer < 2.5) return TetherVertex(input);
                return FlareVertex(input);
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 px = fwidth(input.localPosition) + 1e-6;
                float3 a = input.halfSize - abs(input.localPosition) + input.faceNormal * 1e4;

                if (_TakeLayer < 0.5)
                {
                    // Each voxel is a small neon brick: lines at rest, solid
                    // light in flight. The lines are hairlines, dimmed where
                    // they are thinner than a pixel so the lattice stays fine.
                    float edge = NeonEdgeEnergy(a, px, VoxelLine, VoxelLine * 1.5);
                    float3 c = input.color.rgb * lerp(edge, 1.0, input.color.a);
                    return float4(c * _NeonGain, 1.0);
                }

                if (_TakeLayer < 1.5)
                {
                    // The brick's outline, a faint fill, and the voxel pitch as hairlines.
                    float edge = NeonEdgeEnergy(a, px, _LineWidth, 2.0);
                    float3 cellSize = _TakeSize.xyz / _TakeCells.xyz;
                    float3 cell = (input.localPosition + input.halfSize) / cellSize;
                    float3 g = abs(frac(cell + 0.5) - 0.5) * cellSize + input.faceNormal * 1e4;
                    float grid = NeonEdgeEnergy(g, px, _LineWidth * 0.25, 0.07);
                    float3 c = input.color.rgb * (edge * 2.0 + grid * 0.3 + 0.05);
                    return float4(c * _NeonGain, 1.0);
                }

                if (_TakeLayer < 2.5)
                {
                    // Tether: a soft core with bands running toward the tool.
                    float across = input.localPosition.y;
                    float core = exp(-across * across * 5.0) * (1.0 - across * across);
                    float bands = 0.6 + 0.4 * sin(6.283 * (input.localPosition.x * 5.0 - _TakeCells.w * 14.0));
                    return float4(input.color.rgb * (core * bands * _NeonGain), 1.0);
                }

                // Flare: a round glow that is zero at the edge of its quad.
                float r2 = dot(input.localPosition.xy, input.localPosition.xy);
                float glow = exp(-4.0 * r2) * saturate(1.0 - r2);
                return float4(input.color.rgb * (glow * _NeonGain), 1.0);
            }
            ENDHLSL
        }
    }
}
