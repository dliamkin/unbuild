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

            float3 _CameraWorldPosition;
            float3 _GridColorOne;
            float3 _GridColorTwo;
            float3 _CurbColor;
            float3 _LaneColor;
            float _GlowRange;
            float _DistantFloor;
            float _LineWidth;
            float _BlockPitch;
            float _CityLimit;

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

            float lineEnergy(float a, float px, float w, float g)
            {
                float wd = clamp(w, 0.8 * px, 2.0 * px);
                return (1.0 - smoothstep(wd - px, wd + px, a)) * min(1.0, g / (0.8 * px));
            }

            float4 frag(Varyings input) : SV_Target
            {
                float2 p = input.positionWS.xz;
                float2 px = fwidth(p) + 1e-6;
                float distanceToCamera = distance(input.positionWS, _CameraWorldPosition);
                float nearCurve = exp(-distanceToCamera / _GlowRange);
                float farCurve = _DistantFloor +
                    (1.0 - _DistantFloor) * exp(-distanceToCamera / (_GlowRange * 2.5));

                // 2 m paver grid: distance to the nearest multiple of 2.
                float2 gridDistance = abs(frac(p * 0.5 + 0.5) - 0.5) * 2.0;
                float grid = max(lineEnergy(gridDistance.x, px.x, _LineWidth, 0.07),
                                 lineEnergy(gridDistance.y, px.y, _LineWidth, 0.07));

                // Distance to the nearest street centerline on each axis.
                float2 streetDistance = abs(frac(p / _BlockPitch + 0.5) - 0.5) * _BlockPitch;
                float inCity = step(max(abs(p.x), abs(p.y)), _CityLimit + 4.0);
                float road = inCity * (1.0 - step(4.0, min(streetDistance.x, streetDistance.y)));

                float curb = max(
                    lineEnergy(abs(streetDistance.x - 4.0), px.x, _LineWidth * 1.5, 0.5) *
                        step(4.0, streetDistance.y),
                    lineEnergy(abs(streetDistance.y - 4.0), px.y, _LineWidth * 1.5, 0.5) *
                        step(4.0, streetDistance.x)) * inCity;

                // 4 m on / 4 m off, omitted within 8 m of a crossing centerline.
                float lane = max(
                    lineEnergy(streetDistance.x, px.x, _LineWidth * 1.5, 0.5) *
                        step(0.5, frac(p.y / 8.0)) * step(8.0, streetDistance.y),
                    lineEnergy(streetDistance.y, px.y, _LineWidth * 1.5, 0.5) *
                        step(0.5, frac(p.x / 8.0)) * step(8.0, streetDistance.x)) * inCity;

                float3 color = lerp(_GridColorOne * 0.8, _GridColorTwo * 0.7, road) *
                               grid * nearCurve * lerp(1.6, 0.7, road);
                color += _CurbColor * curb * (farCurve + nearCurve * 1.2);
                color += _LaneColor * lane * (farCurve * 0.8 + nearCurve);
                return float4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
