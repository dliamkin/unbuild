// Outline shader for Unity's built-in cube primitive (object space -0.5..0.5),
// used for citizens, patrol cars and the first-person tool.
Shader "NeonCity/Prop"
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

            // Per renderer (MaterialPropertyBlock). Linear RGB.
            float4 _Color;
            float _Fill;

            // Shared (material).
            float3 _CameraWorldPosition;
            float _GlowRange;
            float _DistantFloor;
            float _LineWidth;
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
            };

            float lineEnergy(float a, float px, float w, float g)
            {
                float wd = clamp(w, _PixelMin * px, _PixelMax * px);
                return (1.0 - smoothstep(wd - px, wd + px, a)) * min(1.0, g / (_PixelMin * px));
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                float4x4 objectToWorld = GetObjectToWorldMatrix();
                float3 scale = float3(length(objectToWorld._m00_m10_m20),
                                      length(objectToWorld._m01_m11_m21),
                                      length(objectToWorld._m02_m12_m22));

                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.localPosition = input.positionOS * scale;
                output.faceNormal = abs(input.normalOS);
                output.localHalfSize = scale * 0.5;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 px = fwidth(input.localPosition) + 1e-6;
                float distanceToCamera = distance(input.positionWS, _CameraWorldPosition);
                float nearCurve = exp(-distanceToCamera / _GlowRange);
                float farCurve = _DistantFloor +
                    (1.0 - _DistantFloor) * exp(-distanceToCamera / (_GlowRange * 2.5));

                float3 a = input.localHalfSize - abs(input.localPosition) + input.faceNormal * 1e4;
                float edge = max(lineEnergy(a.x, px.x, _LineWidth, 2.0),
                                 max(lineEnergy(a.y, px.y, _LineWidth, 2.0),
                                     lineEnergy(a.z, px.z, _LineWidth, 2.0)));

                float3 c = _Color.rgb * (edge * (2.2 * nearCurve + 1.3 * farCurve) + _Fill);
                return float4(c, 1.0);
            }
            ENDHLSL
        }
    }
}
