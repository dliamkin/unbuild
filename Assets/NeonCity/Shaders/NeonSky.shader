// Night sky behind the city: a low overcast lit from below by the streets.
// Assigned as RenderSettings.skybox from code.
Shader "NeonCity/Sky"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Pass
        {
            Name "Sky"
            Cull Off
            ZWrite Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "NeonCommon.hlsl"

            // Set on the material by NeonCityAtmosphere.
            float4 _NeonCloudCover;     // xy density range that becomes cloud, z opacity, w brightness
            float4 _NeonCloudDrift;     // xy offset of the deck, zw of the scud under it, in noise tiles
            float4 _NeonLightningDir;   // xy unit azimuth of the flash, z elevation of its centre
            float3 _NeonLightningColor; // radiance of a full flash
            float _NeonStars;           // 0 under rain cloud .. 1 on a dry night

            // Cells across the sky, from the zenith to the horizon, that can hold a star.
            #define STAR_CELLS 70.0

            // A sparse field of faint stars. Each is a soft dot of constant size
            // on screen, so it neither shimmers nor crawls as the view turns.
            float3 Stars(float3 dir)
            {
                // Stereographic, so the cells stay square all over the upper sky.
                float2 g = dir.xz / (1.0 + max(dir.y, 0.0)) * STAR_CELLS;
                float pixel = max(length(ddx(g)), length(ddy(g))) + 1e-5;
                float2 cell = floor(g);
                uint h = NeonHash3(int3((int)cell.x, (int)cell.y, 17));
                // One cell in seven holds a star, and most of those are dim.
                float present = step(NeonByte(h, 0), 0.14);
                float2 at = 0.25 + 0.5 * float2(NeonByte(h, 1), NeonByte(h, 2));
                float level = NeonSq(NeonSq(NeonByte(h, 3)));
                float r = length(g - cell - at) / pixel;
                float3 tint = lerp(float3(0.72, 0.82, 1.0), float3(1.0, 0.86, 0.72), NeonByte(h, 1));
                return tint * (present * (0.035 + 0.3 * level) * exp(-r * r * 0.9));
            }

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                // The skybox mesh is centred on the camera, so its vertices are directions.
                output.direction = input.positionOS;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.direction);
                float3 sky = NeonSkyBase(dir);

                float h = max(dir.y, 0.0);
                float2 azimuth = dir.xz * rsqrt(dot(dir.xz, dir.xz) + 1e-6);

                // The deck is a ceiling, so the view ray is projected onto it.
                // The offset bends the ceiling down toward the horizon, which
                // keeps the far clouds from shrinking to hairlines.
                float2 q = dir.xz / (h + 0.25);
                float4 deck = SAMPLE_TEXTURE2D(_NeonNoiseTex, sampler_NeonNoiseTex,
                                               q * 0.11 + _NeonCloudDrift.xy);
                float4 scud = SAMPLE_TEXTURE2D(_NeonNoiseTex, sampler_NeonNoiseTex,
                                               q * 0.33 + deck.gb * 0.02 + _NeonCloudDrift.zw);
                float4 wisp = SAMPLE_TEXTURE2D(_NeonNoiseTex, sampler_NeonNoiseTex,
                                               q * 1.0 + scud.gb * 0.015 + _NeonCloudDrift.zw * 2.3);
                float density = 0.52 * deck.r + 0.32 * scud.r + 0.16 * wisp.r;
                float cover = smoothstep(_NeonCloudCover.x, _NeonCloudCover.y, density);

                // Nothing of the deck shows at the horizon itself, where the sky
                // has to match the fog colour exactly.
                float rise = smoothstep(0.02, 0.2, dir.y);

                // Districts differ, so broad patches of the deck lean to one
                // pole or the other whatever side of town they hang over.
                float patch = SAMPLE_TEXTURE2D(_NeonNoiseTex, sampler_NeonNoiseTex,
                                               q * 0.045 + _NeonCloudDrift.xy + 0.37).r;
                // Straight overhead there is no azimuth: the poles even out
                // there instead of meeting in a point. Lower down this is the
                // same split as in NeonSkyBase.
                float sided = smoothstep(0.0, 0.5, length(dir.xz));
                float side = smoothstep(0.15, 0.85,
                                        0.5 + 0.5 * dot(azimuth, _NeonSkyAxis.xy) * sided);
                side = saturate(side + (smoothstep(0.3, 0.7, patch) - 0.5) * rise);
                float3 haze = lerp(_NeonSkyHorizonB, _NeonSkyHorizonA, side);

                // The city lights the underside: strongest low down, where the
                // view grazes the deck above the bright districts, and coloured
                // like the haze on that side of town.
                float under = 0.34 + 0.66 * exp(-2.5 * h);
                float3 belly = haze * (0.75 * under) + _NeonSkyZenith * 0.6 +
                               _NeonSkyLocalGlow * (0.5 * exp(-1.5 * h));
                // Thick parts hang lower and catch more light than the ragged edges.
                belly *= _NeonCloudCover.w * (0.5 + 1.1 * cover * scud.r);
                float amount = cover * _NeonCloudCover.z * rise;
                // Stars show through the breaks, well clear of the haze.
                sky += Stars(dir) * (_NeonStars * smoothstep(0.12, 0.55, dir.y));
                sky = lerp(sky, belly, amount);

                // Sheet lightning: a glow inside the deck on one side of the sky.
                // It shines through the thick parts, and the scud hanging under
                // the deck stays dark against it. The direction is left
                // unnormalised so the glow dies away toward the zenith.
                float toward = saturate(dot(dir.xz, _NeonLightningDir.xy));
                float lobe = NeonSq(NeonSq(toward)) *
                             exp(-NeonSq((h - _NeonLightningDir.z) * 2.6));
                float through = (0.3 + 1.1 * deck.r) * (1.0 - 0.55 * smoothstep(0.45, 0.7, scud.r));
                sky += _NeonLightningColor * (_NeonLightning * lobe * rise * through);

                // Break up banding in the dark gradient.
                sky *= 1.0 + (NeonIGN(input.positionCS.xy) - 0.5) * 0.04;
                return float4(sky, 1.0);
            }
            ENDHLSL
        }
    }
}
