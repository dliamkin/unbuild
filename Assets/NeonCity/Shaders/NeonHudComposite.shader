// Puts the interface texture into the game camera in three steps, two before
// post-processing and one after it.
//
// The texture holds premultiplied colour and is sampled through an sRGB format,
// so every value read here is linear. Each texel is split into two layers:
//   lit      everything that emits: text, rules, meters. Coverage = its brightest channel.
//   backing  the dark plates and scrims underneath, whatever alpha is left over.
// The backing darkens the scene before post-processing and the glow is added on
// top of it there, so the glow lies over the plates instead of under them and
// the bloom can pick it up. The lit layer goes on after post-processing, where aberration,
// grain and tone mapping cannot touch it.
Shader "NeonCity/HudComposite"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_HudTex);
        float4 _HudTexSize;         // xy size in pixels, zw 1 / size
        float4 _HudScaleBias;       // uv = uv * xy + zw; flips V when drawing to the back buffer
        float4 _HudGlow;            // x gain, y blur radius in pixels, z mip level, w radius kept dark around the centre
        float4 _HudEdge;            // alarm strength: x red on the left, y blue on the right, z red on both
        float4 _HudChroma;          // x chromatic aberration of the post-processing that follows, as a UV scale
        SAMPLER(sampler_trilinear_clamp);

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        Varyings Vert(uint vertexID : SV_VertexID)
        {
            Varyings output;
            output.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
            output.uv = GetFullScreenTriangleTexCoord(vertexID) * _HudScaleBias.xy + _HudScaleBias.zw;
            return output;
        }

        half LitCoverage(half4 texel)
        {
            return saturate(max(texel.r, max(texel.g, texel.b)));
        }

        // Chromatic aberration in the post-processing that follows reads
        // green and blue from nearer the screen centre than red. Left alone
        // that slides the plates out from under their outlines and pulls the
        // glow apart into coloured fringes, exactly where the interface sits.
        // This returns where a channel drawn at uv ends up on screen, so both
        // can be drawn the other way round. steps is 1 for green and 2 for blue.
        float2 SeenAt(float2 uv, float steps)
        {
            float amount = _HudChroma.x * steps / 3.0;
            float2 coords = 2.0 * uv - 1.0;
            float2 seen = uv + coords * dot(coords, coords) * amount;
            coords = 2.0 * seen - 1.0;
            return uv + coords * dot(coords, coords) * amount;
        }
        ENDHLSL

        // Before post-processing, first: the backing takes its share of the scene away.
        Pass
        {
            Name "HudBacking"
            Blend Zero OneMinusSrcColor, Zero One

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            half Backing(float2 uv)
            {
                half4 texel = SAMPLE_TEXTURE2D_LOD(_HudTex, sampler_LinearClamp, uv, 0.0);
                return saturate(1.0 - (1.0 - texel.a) / max(1.0 - LitCoverage(texel), 1.0 / 255.0));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 backing = Backing(input.uv);
                if (_HudChroma.x > 0.0)
                {
                    backing.g = Backing(SeenAt(input.uv, 1.0));
                    backing.b = Backing(SeenAt(input.uv, 2.0));
                }
                return half4(backing, 0.0);
            }
            ENDHLSL
        }

        // Before post-processing, second: glow feed and the alarm at the screen edges.
        Pass
        {
            Name "HudGlow"
            Blend One One, Zero One

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            // A blurred copy of the lit layer: a centre tap and four around it,
            // read from a low mip so five taps cover a wide footprint.
            half3 SoftCopy(float2 uv)
            {
                float2 radius = _HudGlow.y * _HudTexSize.zw * 0.7071;
                half3 sum = SAMPLE_TEXTURE2D_LOD(_HudTex, sampler_trilinear_clamp, uv, _HudGlow.z).rgb * 0.28;
                sum += SAMPLE_TEXTURE2D_LOD(_HudTex, sampler_trilinear_clamp, uv + radius, _HudGlow.z).rgb * 0.18;
                sum += SAMPLE_TEXTURE2D_LOD(_HudTex, sampler_trilinear_clamp, uv - radius, _HudGlow.z).rgb * 0.18;
                radius.x = -radius.x;
                sum += SAMPLE_TEXTURE2D_LOD(_HudTex, sampler_trilinear_clamp, uv + radius, _HudGlow.z).rgb * 0.18;
                sum += SAMPLE_TEXTURE2D_LOD(_HudTex, sampler_trilinear_clamp, uv - radius, _HudGlow.z).rgb * 0.18;
                return sum;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 light = 0.0;
                if (_HudGlow.x > 0.0)
                {
                    // The crosshair has to stay a small hard mark, so nothing glows around it.
                    float fromCentre = length((input.uv - 0.5) * _HudTexSize.xy);
                    float keep = _HudGlow.w > 0.0 ? smoothstep(0.6 * _HudGlow.w, _HudGlow.w, fromCentre) : 1.0;
                    half3 soft = SoftCopy(input.uv);
                    if (_HudChroma.x > 0.0)
                    {
                        soft.g = SoftCopy(SeenAt(input.uv, 1.0)).g;
                        soft.b = SoftCopy(SeenAt(input.uv, 2.0)).b;
                    }
                    // Colour glows, white only half as much: accents read as neon
                    // while labels and numbers in white stay clean.
                    half brightest = max(soft.r, max(soft.g, soft.b));
                    half dimmest = min(soft.r, min(soft.g, soft.b));
                    half colourful = (brightest - dimmest) / max(brightest, 1e-4);
                    light = soft * (_HudGlow.x * keep * lerp(0.5, 1.0, colourful));
                }

                // Alarm: red on the left edge, blue on the right, nothing in the middle.
                float2 p = (input.uv - 0.5) * float2(1.0, 0.8);
                float mask = pow(saturate(length(p) * 1.6 - 0.35), 2.5);
                float side = smoothstep(0.3, 0.7, input.uv.x);
                half3 red = half3(1.0, 0.06, 0.16);
                half3 blue = half3(0.12, 0.32, 1.0);
                light += mask * (red * (_HudEdge.z + _HudEdge.x * (1.0 - side)) + blue * (_HudEdge.y * side));

                return half4(light, 0.0);
            }
            ENDHLSL
        }

        // After post-processing: the lit layer, exactly as it was drawn.
        Pass
        {
            Name "HudLit"
            Blend One OneMinusSrcAlpha, Zero One

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input) : SV_Target
            {
                half4 texel = SAMPLE_TEXTURE2D_LOD(_HudTex, sampler_LinearClamp, input.uv, 0.0);
                return half4(texel.rgb, LitCoverage(texel));
            }
            ENDHLSL
        }
    }
}
