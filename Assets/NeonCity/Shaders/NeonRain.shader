// Rain streaks. Every instance is one drop whose position is hashed from its
// instance id inside a box that wraps around the camera, so there is no
// buffer to fill: the draw is six vertices times the drop count.
Shader "NeonCity/Rain"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Rain"
            Blend One One
            Cull Off
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "NeonCommon.hlsl"

            // Per layer (MaterialPropertyBlock).
            float4 _RainBox;        // xyz size of the wrapped volume in metres, w seed
            float4 _RainCenter;     // xyz centre of the volume, w gain
            float4 _RainDrift;      // xz distance the wind has carried the rain, wrapped to
                                    // the box, w fall phase 0..1
            float4 _RainFall;       // x box heights the slowest drop falls per phase cycle,
                                    // y number of speed steps above it, z metres per second
                                    // per box height of that count, w exposure time
            float4 _RainShape;      // x streak width in metres, y minimum width in pixels,
                                    // zw distance over which drops fade in front of the lens

            // Shared (material).
            float4 _RainWind;       // xz wind in metres per second
            float4 _RainCameraVelocity;
            float4 _RainSheet;      // xy distance the sheets of rain have travelled, in noise tiles

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 color : TEXCOORD0;
                float2 uv : TEXCOORD1;
            };

            static const float2 Corners[6] =
            {
                float2(-1.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
                float2(-1.0, 0.0), float2(1.0, 1.0), float2(-1.0, 1.0)
            };

            Varyings vert(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                Varyings output;
                // Outside the clip volume: the triangle is thrown away.
                output.positionCS = float4(2.0, 2.0, 2.0, 1.0);
                output.color = 0.0;
                output.uv = 0.0;

                uint h0 = NeonHash(instanceID + (uint)_RainBox.w);
                uint h1 = NeonHash(h0 + 0x9e3779b9U);
                float3 seed = float3(h0 & 0xFFFFu, h0 >> 16, h1 & 0xFFFFu) / 65535.0;

                // Every drop falls a whole number of box heights per phase cycle,
                // so the cycle wraps without a jump however long the game runs.
                float wraps = _RainFall.x + floor(NeonByte(h1, 2) * _RainFall.y * 0.999);
                float3 local;
                local.xz = seed.xz * _RainBox.xz + _RainDrift.xz;
                local.y = frac(seed.y - wraps * _RainDrift.w) * _RainBox.y;

                // The drops repeat through the world with the period of the box;
                // take the copy that lies in the box around the centre.
                float3 cell = frac((local - _RainCenter.xyz) / _RainBox.xyz + 0.5) - 0.5;
                float3 p = _RainCenter.xyz + cell * _RainBox.xyz;

                float3 view = p - _WorldSpaceCameraPos;
                float dist = length(view);
                float3 V = view / max(dist, 1e-4);

                // Fade toward the sides and the top of the box so the wrap never
                // shows. The bottom needs no fade while it is under the street.
                float bottom = _RainCenter.y - 0.5 * _RainBox.y;
                float fade = 1.0 - smoothstep(0.375, 0.5, length(cell.xz));
                fade *= saturate((0.5 - cell.y) * 4.0);
                fade *= max(saturate((cell.y + 0.5) * 8.0), step(bottom, 0.0));
                fade *= smoothstep(_RainShape.z, _RainShape.w, dist);
                if (fade <= 0.002 || NeonIsReflection()) return output;

                // The streak is the path the drop covers, relative to the camera,
                // while the shutter is open.
                float3 velocity = float3(_RainWind.x, -wraps * _RainFall.z, _RainWind.z);
                float3 halfAxis = (velocity - _RainCameraVelocity.xyz) * (0.5 * _RainFall.w);

                // World size of a pixel at the drop.
                float px = dist * 2.0 / (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y);
                float3 across = halfAxis - V * dot(halfAxis, V);
                float acrossLength = length(across);
                float3 along = acrossLength > 1e-5
                    ? across / acrossLength
                    : normalize(cross(V, float3(1.0, 0.0, 0.0)));
                // A drop falling straight at the eye shows as a dot. Looking up
                // into the rain those would fill the sky like stars, so they
                // fade out and leave the streaks that cross the view.
                fade *= smoothstep(0.12, 0.5, acrossLength / max(length(halfAxis), 1e-5));
                // Seen end on, a streak still covers a pixel and a half.
                halfAxis += along * max(0.75 * px - acrossLength, 0.0);
                float3 sideDir = cross(along, V);

                // Thinner than the minimum width, a streak keeps its width on
                // screen and gives up brightness instead.
                float halfWidth = max(0.5 * _RainShape.x, 0.5 * _RainShape.y * px);
                float energy = sqrt(0.5 * _RainShape.x / halfWidth);

                float2 corner = Corners[vertexID];
                float3 positionWS = p + halfAxis * (corner.y * 2.0 - 1.0) +
                                    sideDir * (halfWidth * corner.x);

                // A drop shows the light around it: the haze behind it, the glow
                // of its street and the nearest lights, which it scatters mostly
                // forward, so it is brightest in front of a light.
                float2 glowUV = p.xz * _NeonGlowMapST.xy + _NeonGlowMapST.zw;
                float3 light = SAMPLE_TEXTURE2D_LOD(_NeonGlowMap, sampler_LinearClamp, glowUV, 0).rgb *
                               exp(-max(p.y, 0.0) / 15.0);
                for (int i = 0; i < _NeonLightCount; i++)
                {
                    float3 toLight = _NeonLightPosRange[i].xyz - p;
                    float d2 = dot(toLight, toLight);
                    float window = saturate(1.0 - NeonSq(d2 * _NeonLightPosRange[i].w));
                    float3 L = toLight * rsqrt(d2 + 1e-4);
                    float phase = 0.35 + 1.4 * NeonSq(NeonSq(saturate(dot(V, L))));
                    light += _NeonLightColor[i].rgb *
                             (window * window * phase / (d2 + _NeonLightColor[i].w));
                }
                // The fill light keeps the rain visible with the sky glow turned off.
                float3 color = NeonSoftClip(_RainCenter.w *
                    (4.0 * NeonSkyBase(V) + 0.25 * _NeonAmbientSky + 0.6 * light));

                // Rain comes in sheets that travel with the wind.
                float sheet = SAMPLE_TEXTURE2D_LOD(_NeonNoiseTex, sampler_NeonNoiseTex,
                                                   p.xz / 160.0 - _RainSheet.xy, 2.0).r;
                float size = 0.45 + 0.55 * NeonByte(h1, 3);
                NeonFog fog = NeonFogEval(p);

                output.positionCS = TransformWorldToHClip(positionWS);
                output.color = color * (energy * fade * fog.trans * size * (0.5 + sheet));
                output.uv = corner;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float across = 1.0 - input.uv.x * input.uv.x;
                float ends = smoothstep(0.0, 0.3, input.uv.y) * smoothstep(1.0, 0.7, input.uv.y);
                return float4(input.color * (across * across * ends), 0.0);
            }
            ENDHLSL
        }
    }
}
