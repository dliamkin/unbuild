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

            struct InstanceData
            {
                float4 minAndColor;
                float4 sizeAndFx;
            };

            // Per draw (MaterialPropertyBlock).
            StructuredBuffer<InstanceData> _Instances;
            float3 _BuildingMin;
            float3 _BuildingMax;
            float _Mode;

            // Shared (material).
            float4 _Palette[6];
            float3 _CameraWorldPosition;
            float _GlowRange;
            float _DistantFloor;
            float _LineWidth;
            float _BeltSpacing;
            float _PixelMin;
            float _PixelMax;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 localPosition : TEXCOORD1;
                nointerpolation float3 faceNormal : TEXCOORD2;
                nointerpolation float3 localHalfSize : TEXCOORD3;
                nointerpolation float3 instanceColor : TEXCOORD4;
            };

            float lineEnergy(float a, float px, float w, float g)
            {
                float wd = clamp(w, _PixelMin * px, _PixelMax * px);
                return (1.0 - smoothstep(wd - px, wd + px, a)) * min(1.0, g / (_PixelMin * px));
            }

            float edgeEnergy(float3 a, float3 px, float w, float g)
            {
                return max(lineEnergy(a.x, px.x, w, g),
                           max(lineEnergy(a.y, px.y, w, g),
                               lineEnergy(a.z, px.z, w, g)));
            }

            float beltEnergy(float worldY, float px, float3 normal)
            {
                float beltDistance = abs(frac(worldY / _BeltSpacing + 0.5) - 0.5) * _BeltSpacing;
                return lineEnergy(beltDistance, px, _LineWidth * 1.5, 2.0) * (1.0 - normal.y);
            }

            Varyings vert(Attributes input, uint instanceID : SV_InstanceID)
            {
                Varyings output;
                InstanceData instance = _Instances[instanceID];
                float3 worldMin = instance.minAndColor.xyz;
                float3 size = instance.sizeAndFx.xyz;
                float3 positionWS = worldMin + input.positionOS * size;

                output.positionCS = TransformWorldToHClip(positionWS);
                output.positionWS = positionWS;
                output.localPosition = (input.positionOS - 0.5) * size;
                output.faceNormal = abs(input.normalOS);
                output.localHalfSize = size * 0.5;

                int colorIndex = (int)(instance.minAndColor.w + 0.5);
                output.instanceColor = _Palette[colorIndex % 6].rgb;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 normal = input.faceNormal;
                float3 px = fwidth(input.positionWS) + 1e-6;
                float distanceToCamera = distance(input.positionWS, _CameraWorldPosition);
                float nearCurve = exp(-distanceToCamera / _GlowRange);
                float farCurve = _DistantFloor +
                    (1.0 - _DistantFloor) * exp(-distanceToCamera / (_GlowRange * 2.5));

                // Distance to the face border on the two in-face axes. The axis
                // along the face normal is pushed out of range.
                float3 a = input.localHalfSize - abs(input.localPosition) + normal * 1e4;
                float3 c = 0;

                if (_Mode < 0.5)
                {
                    // Brick mode.
                    float lodDistance = clamp(3.5 * _GlowRange, 40.0, 90.0);
                    float edge = edgeEnergy(a, px, _LineWidth, 0.07);
                    float innerDistance = min(a.x, min(a.y, a.z));
                    float fade = 1.0 - smoothstep(0.75 * lodDistance, lodDistance, distanceToCamera);
                    float brickLight = (edge * 3.0 + exp(-innerDistance * 14.0) * 0.08 * nearCurve) *
                                       nearCurve * fade;

                    float3 boundsDistance = min(input.positionWS - _BuildingMin,
                                                _BuildingMax - input.positionWS);
                    float outerSurface = 1.0 - step(0.02, dot(boundsDistance, normal));
                    float structureEdge = edgeEnergy(boundsDistance + normal * 1e4,
                                                     px, _LineWidth * 2.0, 2.0);
                    float belt = beltEnergy(input.positionWS.y, px.y, normal);

                    c = input.instanceColor *
                        (brickLight + outerSurface * (structureEdge * 1.5 + belt * 0.4) * farCurve);
                }
                else
                {
                    // LOD box mode: one box per building part.
                    float structureEdge = edgeEnergy(a, px, _LineWidth * 2.0, 2.0);
                    float belt = beltEnergy(input.positionWS.y, px.y, normal);
                    c = input.instanceColor * (structureEdge * 1.5 + belt * 0.4) * farCurve;
                }

                return float4(c, 1.0);
            }
            ENDHLSL
        }
    }
}
