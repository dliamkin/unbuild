// Citizens, patrol cars and the first-person tool. Each is built from Unity's
// cube primitive (object space -0.5..0.5) and shaded as a dark physical body
// with neon lines along its edges.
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
            #include "NeonCommon.hlsl"

            #define TOOL_LIGHTS 3

            // Per renderer (MaterialPropertyBlock). Linear RGB. A renderer that
            // sets only _Color and _Fill is a black box with full-width lines.
            float4 _Color;      // rgb hue of the edge lines and of the fill, a brightness of the lines
            float _Fill;        // emissive fill of every face, times _Color
            float4 _Body;       // rgb albedo, a gloss 0..1
            float4 _Fx;         // x 1 draws in the first-person depth layer,
                                // y position 0 (back) .. 1 (front) of a glow band along local z,
                                // z strength of that band, w 0 full lines .. 1 hairlines

            // The tool's own emitters lighting its body (NeonCityGame).
            float4 _NeonToolLightPos[TOOL_LIGHTS];      // xyz position, w 1 / range^2
            float4 _NeonToolLightColor[TOOL_LIGHTS];    // rgb intensity, a source radius^2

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
                nointerpolation float3 normalWS : TEXCOORD4;
            };

            // NeonLineEnergy with its own cap on the width in pixels.
            float PropLine(float a, float px, float w, float pixelMax)
            {
                float wd = clamp(w, _PixelMin * px, max(pixelMax, _PixelMin) * px);
                return (1.0 - smoothstep(wd - px, wd + px, a)) * min(1.0, 2.0 / (_PixelMin * px));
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
                // The tool keeps its shape but is squeezed into the nearest tenth
                // of the depth range, in front of any wall the player leans on.
                if (_Fx.x > 0.5)
                {
                    output.positionCS.z = lerp(output.positionCS.w * UNITY_NEAR_CLIP_VALUE,
                                               output.positionCS.z, 0.1);
                }
                output.localPosition = input.positionOS * scale;
                output.faceNormal = abs(input.normalOS);
                output.localHalfSize = scale * 0.5;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 positionWS = input.positionWS;
                float3 normal = normalize(input.normalWS);
                float3 toEye = _WorldSpaceCameraPos - positionWS;
                float3 viewDir = toEye * rsqrt(dot(toEye, toEye) + 1e-6);
                bool mirrored = NeonIsReflection();

                // ---- Body: reflected light, kept under the bloom knee ----
                float gloss = _Body.a;
                float3 specular;
                float3 light = NeonAmbient(normal, positionWS.y) +
                               max(NeonWash(positionWS, normal), 0.0) +
                               NeonLocalLights(positionWS, normal, viewDir,
                                               lerp(12.0, 96.0, gloss), specular);

                if (_Fx.x > 0.5)
                {
                    for (int i = 0; i < TOOL_LIGHTS; i++)
                    {
                        float3 toLight = _NeonToolLightPos[i].xyz - positionWS;
                        float d2 = dot(toLight, toLight);
                        float window = saturate(1.0 - NeonSq(d2 * _NeonToolLightPos[i].w));
                        float3 L = toLight * rsqrt(d2 + 1e-6);
                        float3 c = _NeonToolLightColor[i].rgb *
                                   (window * window / (d2 + _NeonToolLightColor[i].a));
                        light += c * saturate(0.25 + 0.75 * dot(normal, L));
                        specular += c * pow(saturate(dot(normal, normalize(L + viewDir))), 48.0);
                    }
                }

                float3 surface = _Body.rgb * light;
                if (!mirrored)
                {
                    // Wet sheen: highlights of the local lights, and the street's
                    // glow and the sky sliding over faces seen at a grazing angle.
                    float wet = lerp(0.45, 1.0, _NeonWetness);
                    float3 reflected = reflect(-viewDir, normal);
                    float3 surround = NeonAmbient(reflected, positionWS.y) +
                                      max(NeonWash(positionWS, reflected), 0.0);
                    surface += specular * (gloss * gloss * 0.35 * wet) +
                               surround * (NeonFresnel(dot(normal, viewDir)) * 0.4 * gloss * wet);
                }
                surface = NeonSoftClip(surface) * _NeonSurface;

                // ---- Neon: edge lines, fill and the flow band ------------
                float3 px = fwidth(input.localPosition) + 1e-6;
                float nearCurve, farCurve, lodFade;
                NeonGlowCurves(positionWS, nearCurve, farCurve, lodFade);

                float thin = lerp(1.0, 0.45, _Fx.w);
                float width = _LineWidth * thin;
                float pixelMax = _PixelMax * thin;
                // Distance to the face border on the two in-face axes.
                float3 a = input.localHalfSize - abs(input.localPosition) + input.faceNormal * 1e4;
                float edge = max(PropLine(a.x, px.x, width, pixelMax),
                                 max(PropLine(a.y, px.y, width, pixelMax),
                                     PropLine(a.z, px.z, width, pixelMax)));

                float along = input.localPosition.z / (2.0 * input.localHalfSize.z) + 0.5;
                float band = _Fx.z * exp(-NeonSq((along - _Fx.y) / 0.16));

                // A lit box is a little brighter on top, so it keeps its shape.
                float glow = (_Fill + band) * (0.8 + 0.2 * normal.y);
                float3 neon = _Color.rgb *
                              ((edge * _Color.a * (2.2 * nearCurve + 1.3 * farCurve) + glow) * _NeonGain);

                NeonFog fog = NeonFogEval(positionWS);
                return float4(NeonApplyFog(fog, surface, neon), 1.0);
            }
            ENDHLSL
        }
    }
}
