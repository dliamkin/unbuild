// Everything that dresses the city above street level: blade signs, LED
// billboards, light strips, holograms, rooftop beacons and air traffic.
// One pass serves two materials. The opaque one draws the solid boxes; the
// additive one draws halo cards, holograms and traffic. Instances are unit
// cubes or quads placed from a structured buffer filled by NeonCitySigns.
// All sign content is procedural, and every pattern fades to its average
// brightness before it gets smaller than a pixel.
Shader "NeonCity/Sign"
{
    Properties
    {
        [HideInInspector] _SrcBlend("Source blend", Float) = 1
        [HideInInspector] _DstBlend("Destination blend", Float) = 0
        [HideInInspector] _ZWrite("Depth write", Float) = 1
        [HideInInspector] _Cull("Culling", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "Forward"
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            ZTest LEqual
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "NeonCommon.hlsl"

            // Instance kinds. Keep in step with NeonCitySigns.
            #define KIND_BLADE 0
            #define KIND_BOARD 1
            #define KIND_STRIP 2
            #define KIND_CASE 3
            #define KIND_LAMP 4
            #define KIND_HALO 5
            #define KIND_HOLO 6
            #define KIND_FLARE 7
            #define KIND_TRAFFIC 8

            // Vehicles in one air lane. Keep in step with TrafficPerLane in NeonCitySigns.
            #define TRAFFIC_PER_LANE 20u

            #define TWO_PI 6.2831853

            struct SignData
            {
                float4 centerKind;  // xyz centre, w kind
                float4 halfSeed;    // xyz half size (x across the face, y up, z along the facing), w seed
                float4 facing;      // xy facing direction in xz, z variant, w behaviour
                float4 look;        // x first hue, y second hue, z emitter level, w phase 0..1
                float4 extra;       // meaning depends on the kind
            };

            // Per draw (MaterialPropertyBlock).
            StructuredBuffer<SignData> _SignInstances;
            float _SignMode;        // 0 instances from the buffer, 1 air traffic

            // Per material.
            float _SignBrightness;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 faceUV : TEXCOORD1;                      // metres from the centre of the face
                float4 fog : TEXCOORD2;                         // rgb inscatter, a transmittance
                float2 fogNeon : TEXCOORD3;                     // x transmittance for emitters, y gain
                nointerpolation float4 faceInfo : TEXCOORD4;    // xy half size of the face, z kind, w face type
                nointerpolation float4 style : TEXCOORD5;       // variant, behaviour, level, phase
                nointerpolation float4 extra : TEXCOORD6;
                nointerpolation float3 hueA : TEXCOORD7;
                nointerpolation float3 hueB : TEXCOORD8;
                nointerpolation float3 normalWS : TEXCOORD9;
                nointerpolation float3 spinSeed : TEXCOORD10;   // xy cos and sin of a hologram's turn, z seed
            };

            // ---- Small helpers -------------------------------------------

            // Hue indices 0..5 are the palette. The rest are fixed lamp colours.
            // Keep in step with HueColor in NeonCitySigns.
            float3 SignHue(float index)
            {
                int i = (int)(index + 0.5);
                if (i == 7) return float3(1.0, 0.05, 0.03);     // aviation red
                float3 hue = float3(0.45, 0.78, 1.0);           // ice
                if (i < 6) hue = _Palette[i].rgb;
                else if (i == 6) hue = float3(1.0, 0.55, 0.16); // amber
                // At equal peak a yellow or cyan sign would outshine a magenta
                // or blue one several times over. This evens the hues out.
                return hue * clamp(sqrt(0.42 / max(NeonLuma(hue), 0.05)), 0.7, 1.2);
            }

            float SignRand(uint seed, float a, float b)
            {
                uint h = NeonHash(seed + (uint)(int)a * 0x9e3779b1u + (uint)(int)b * 0x85ebca77u);
                return (float)(h & 0xFFFFu) / 65535.0;
            }

            float SignSdRect(float2 p, float2 halfSize, float radius)
            {
                float2 q = abs(p) - halfSize + radius;
                return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
            }

            float SignSdSegment(float2 p, float2 a, float2 b)
            {
                float2 pa = p - a;
                float2 ba = b - a;
                return length(pa - ba * saturate(dot(pa, ba) / dot(ba, ba)));
            }

            // Coverage of the inside of a shape. d: signed distance, px: pixel size, same unit.
            float SignFill(float d, float px)
            {
                return saturate(0.5 - d / px);
            }

            // Coverage of a stroke of half width w around d = 0. A stroke thinner
            // than a pixel keeps its energy instead of its width.
            float SignStroke(float d, float w, float px)
            {
                float wd = max(w, 0.6 * px);
                return saturate((wd - abs(d)) / px + 0.5) * (w / wd);
            }

            // A glass tube of radius w whose centre line is d away.
            // x: lit glass, y: hot centre, z: light spilled on the backing.
            float3 SignTube(float d, float w, float px)
            {
                float body = SignStroke(d, w, px);
                float core = saturate(1.0 - abs(d) / w);
                float spill = exp(-max(abs(d) - w, 0.0) / (w * 3.0)) * (1.0 - body);
                return float3(body, body * core * core, spill);
            }

            // Mostly 1, dropping out in irregular bursts. A step lasts 0.19 s, so
            // the fastest on/off cycle is 2.6 Hz.
            float SignFlicker(uint seed, float t)
            {
                float s = t / 0.19;
                uint h = NeonHash(seed + (uint)floor(s));
                uint window = NeonHash(seed ^ ((uint)floor(s / 21.0) * 7919u));
                bool unstable = (window & 3u) != 0u;
                return (unstable && (h & 255u) < 96u) ? 0.1 : 1.0;
            }

            // Slow aircraft-warning pulse (0.45 Hz) that never goes fully dark.
            float SignBeaconPulse(float phase, float steady)
            {
                float wave = 0.5 + 0.5 * sin(TWO_PI * (_NeonTime / 2.2 + phase));
                float pulse = 0.07 + 0.93 * wave * wave * wave * wave;
                return lerp(pulse, 0.3, steady);
            }

            // ---- Pseudo-glyphs -------------------------------------------
            // A glyph is a random subset of the 17 edges of a lattice of 3 x 4
            // nodes plus, now and then, one diagonal. One stroke group (a spine,
            // a bar or the outer box) is always lit, which is what makes the
            // result read as an alphabet rather than noise.
            // Bits 0-7: horizontal edges, bit = column + 2 * row.
            // Bits 8-16: vertical edges, bit = 8 + column + 3 * row.
            // Bits 17-20: index of the diagonal, bit 21: it is lit.

            uint SignGlyphMask(uint id)
            {
                uint h1 = NeonHash(id);
                uint h2 = NeonHash(id ^ 0x9e3779b9u);
                uint h3 = NeonHash(id + 0x632be5abu);
                uint m = h1 & (h2 | h3) & 0x1FFFFu;
                uint pick = (h3 >> 20) % 7u;
                m |= pick < 2u ? 0x4900u            // left spine
                   : pick == 2u ? 0xC0u             // top bar
                   : pick == 3u ? 0x30u             // middle bar
                   : pick == 4u ? 0x12400u          // right spine
                   : pick == 5u ? 0x49C0u           // top bar and left spine
                   : 0x16DC3u;                      // box
                uint diagonal = (h2 >> 17) & 0x7FFFu;
                if ((diagonal & 127u) < 45u)
                    m |= (0x10u | ((diagonal >> 7) % 12u)) << 17;
                return m;
            }

            // Distance from p to the lit strokes, in lattice units. The glyph
            // spans 0..2 by 0..3.
            float SignGlyphDistance(float2 p, uint m)
            {
                float best = 64.0;
                for (int row = 0; row < 4; row++)
                {
                    float dy = p.y - row;
                    for (int cx = 0; cx < 2; cx++)
                    {
                        float dx = p.x - clamp(p.x, cx, cx + 1.0);
                        float d2 = dx * dx + dy * dy;
                        best = ((m >> (uint)(cx + 2 * row)) & 1u) != 0u ? min(best, d2) : best;
                    }
                }
                for (int column = 0; column < 3; column++)
                {
                    float dx = p.x - column;
                    for (int cy = 0; cy < 3; cy++)
                    {
                        float dy = p.y - clamp(p.y, cy, cy + 1.0);
                        float d2 = dx * dx + dy * dy;
                        best = ((m >> (uint)(8 + column + 3 * cy)) & 1u) != 0u ? min(best, d2) : best;
                    }
                }
                if (((m >> 21) & 1u) != 0u)
                {
                    uint index = (m >> 17) & 15u;
                    bool falling = (index & 1u) != 0u;
                    float2 q = p - float2((float)((index >> 1) & 1u), (float)(index >> 2));
                    q -= falling ? float2(0.0, 1.0) : float2(0.0, 0.0);
                    float2 along = falling ? float2(1.0, -1.0) : float2(1.0, 1.0);
                    q -= along * saturate(dot(q, along) * 0.5);
                    best = min(best, dot(q, q));
                }
                return sqrt(best);
            }

            struct SignText
            {
                float dist;     // metres to the nearest stroke, large where there is none
                float unit;     // lattice spacing in metres
                float2 index;   // column and row of the glyph
                float inside;   // 1 inside the text block
            };

            // A block of glyphs. p: metres from the lower left corner of the
            // block, cell: size of one glyph cell, count: columns and rows,
            // scroll: shift in cells, blanks: share of empty cells, px: pixel
            // size in metres. Strokes too small to resolve are not traced at
            // all: the callers show the block's average instead.
            SignText SignGlyphs(float2 p, float2 cell, float2 count, float scroll, uint seed, float blanks,
                                float px)
            {
                SignText text;
                float2 q = p / cell;
                text.inside = step(0.0, min(q.x, q.y)) * step(q.x, count.x) * step(q.y, count.y);
                q.x += scroll;
                text.index = floor(q);
                text.unit = min(cell.x * 0.36, cell.y * 0.25);
                float2 inCell = (q - text.index) * cell;
                float2 lattice = (inCell - 0.5 * (cell - text.unit * float2(2.0, 3.0))) / text.unit;
                uint id = NeonHash(seed + (uint)(int)text.index.x * 0x9e3779b1u +
                                   (uint)(int)text.index.y * 0x85ebca77u);
                bool blank = (float)((id >> 24) & 255u) < blanks * 255.0;
                text.dist = 1e3;
                [branch] if (text.inside > 0.5 && !blank && px < 1.1 * text.unit)
                    text.dist = SignGlyphDistance(lattice, SignGlyphMask(id)) * text.unit;
                return text;
            }

            // How much of a text block its strokes cover on average, for a
            // stroke radius given in lattice units.
            float SignTextMean(SignText text, float radius, float blanks)
            {
                return 1.35 * radius * text.inside * (1.0 - blanks);
            }

            // 0 while the strokes are resolved, 1 once they are sub-pixel.
            float SignTextFade(SignText text, float px)
            {
                return smoothstep(0.35, 1.1, px / text.unit);
            }

            // Text as glass tubes (see SignTube).
            float3 SignTextTube(SignText text, float radius, float px, float blanks)
            {
                float3 tube = SignTube(text.dist, radius * text.unit, px);
                float mean = SignTextMean(text, radius, blanks);
                return lerp(tube, float3(mean, mean * 0.35, mean * 1.3), SignTextFade(text, px));
            }

            // Text as flat strokes.
            float SignInk(SignText text, float radius, float px, float blanks)
            {
                float ink = SignStroke(text.dist, radius * text.unit, px);
                return lerp(ink, SignTextMean(text, radius, blanks), SignTextFade(text, px));
            }

            // On/off state of one glyph on a misbehaving sign. k counts glyphs
            // in reading order.
            float SignGlyphState(int behaviour, uint seed, float k, float count, float phase)
            {
                if (behaviour == 2)
                {
                    // One glyph is dead or about to go.
                    float bad = floor(count * 0.999 * NeonByte(NeonHash(seed ^ 0x2545f491u), 1));
                    float state = (seed & 1u) != 0u ? 0.05 : SignFlicker(seed, _NeonTime);
                    return k == bad ? state : 1.0;
                }
                if (behaviour == 3)
                {
                    // Chase: glyphs light one after another.
                    float x = frac(0.5 * _NeonTime + phase - k / count);
                    return 0.07 + 0.93 * smoothstep(0.0, 0.06, x) * (1.0 - smoothstep(0.7, 0.76, x));
                }
                return 1.0;
            }

            // ---- Blade signs ---------------------------------------------
            // glow is emitted light relative to the sign's level.

            float3 SignBladeFace(float2 uv, float2 halfSize, float px, uint seed, int variant,
                                 int behaviour, float phase, float3 hueA, float3 hueB)
            {
                float t = _NeonTime;
                float3 glow = 0.0;
                float2 panelHalf = halfSize - 0.07;
                float panel = SignFill(SignSdRect(uv, panelHalf, 0.05), px);
                float W = 2.0 * panelHalf.x;
                float H = 2.0 * panelHalf.y;
                float2 p = uv + panelHalf;

                if (behaviour == 4 && frac(t / 9.0 + phase) < 0.5)
                {
                    float3 swapped = hueA;
                    hueA = hueB;
                    hueB = swapped;
                }
                float breathe = behaviour == 1 ? 1.0 + 0.1 * sin(t * 1.4 + phase * TWO_PI) : 1.0;

                if (variant == 0)
                {
                    // A column of tube letters in a tube frame, with small print
                    // at the foot of the taller signs.
                    float cw = W - 0.26;
                    float ch = cw * 1.2;
                    float sub = cw / 3.0;
                    float subHeight = H > 4.5 * ch ? sub * 2.6 + 0.25 : 0.0;
                    float rows = max(1.0, floor((H - 0.34 - subHeight) / ch));
                    float2 origin = float2(0.5 * (W - cw), H - 0.17 - rows * ch);
                    SignText text = SignGlyphs(p - origin, float2(cw, ch), float2(1.0, rows), 0.0, seed, 0.0, px);
                    float state = SignGlyphState(behaviour, seed, rows - 1.0 - text.index.y, rows, phase);
                    float3 tube = SignTextTube(text, 0.115, px, 0.0);
                    glow += (hueA * (tube.x + 0.06 * tube.z) + 0.16 * tube.y) * state;

                    float3 frame = SignTube(SignSdRect(uv, panelHalf - 0.09, 0.07), 0.017, px);
                    glow += (hueB * (frame.x + 0.05 * frame.z) + 0.14 * frame.y) * 0.5;

                    if (subHeight > 0.0)
                    {
                        SignText small = SignGlyphs(p - float2(0.5 * (W - 3.0 * sub), 0.22),
                                                    float2(sub, sub * 1.3), float2(3.0, 2.0), 0.0,
                                                    seed ^ 0x5bd1e995u, 0.12, px);
                        float3 smallTube = SignTextTube(small, 0.12, px, 0.12);
                        glow += (hueB * (smallTube.x + 0.05 * smallTube.z) + 0.16 * smallTube.y) * 0.6;
                    }
                }
                else if (variant == 1)
                {
                    // A stack of backlit tiles, one letter each: glowing letters
                    // on a dim tile, or dark letters on a lit one with a tube
                    // round its edge. The lit faces stay well under the tubes
                    // in brightness, or they would bleach to a pale card.
                    float rows = max(1.0, round(H / W));
                    float2 tile = float2(W, H / rows);
                    float row = clamp(floor(p.y / tile.y), 0.0, rows - 1.0);
                    float2 f = p - float2(0.0, row * tile.y) - 0.5 * tile;
                    float tileDistance = SignSdRect(f, 0.5 * tile - 0.04, 0.05);
                    float tileFace = SignFill(tileDistance, px);
                    float2 fn = f / tile;
                    // Brighter over the tubes behind the acrylic.
                    float lamp = 0.6 + 0.4 * exp(-dot(fn, fn) * 6.0);
                    SignText text = SignGlyphs(p, tile, float2(1.0, rows), 0.0, seed, 0.0, px);
                    float ink = SignInk(text, 0.17, px, 0.0);
                    float state = SignGlyphState(behaviour, seed, rows - 1.0 - row, rows, phase);
                    bool hotLetters = ((seed >> 3) & 1u) != 0u;
                    float3 rim = SignTube(tileDistance + 0.07, 0.014, px);
                    float3 c = hotLetters
                        ? hueA * 0.06 * lamp + lerp(hueB, 1.0, 0.12) * ink * 0.85
                        : hueA * 0.09 * lamp * (1.0 - 0.95 * ink) + (hueB * rim.x + 0.14 * rim.y) * 0.55;
                    glow += c * tileFace * state;
                }
                else if (variant == 2)
                {
                    // Two columns of smaller letters either side of a tube rule.
                    float cw = 0.5 * (W - 0.24);
                    float ch = cw * 1.25;
                    float rows = max(1.0, floor((H - 0.3) / ch));
                    float2 origin = float2(0.12, 0.5 * (H - rows * ch));
                    SignText text = SignGlyphs(p - origin, float2(cw, ch), float2(2.0, rows), 0.0, seed, 0.06, px);
                    float3 tube = SignTextTube(text, 0.12, px, 0.06);
                    float state = SignGlyphState(behaviour, seed, rows - 1.0 - text.index.y, rows, phase);
                    float3 hue = text.index.x < 0.5 ? hueA : hueB;
                    glow += (hue * (tube.x + 0.06 * tube.z) + 0.16 * tube.y) * state * 0.9;

                    float ruleDistance = SignSdSegment(p, float2(0.5 * W, 0.14), float2(0.5 * W, H - 0.14));
                    float3 rule = SignTube(ruleDistance, 0.012, px);
                    glow += (hueB * (rule.x + 0.05 * rule.z) + 0.14 * rule.y) * 0.4;
                }
                else
                {
                    // An emblem over a column of letters, with chevrons running
                    // down to the street.
                    float cw = W - 0.26;
                    float ch = cw * 1.2;
                    float top = cw;
                    float foot = cw * 1.1;
                    float room = H - 0.34 - top - foot;
                    float rows = max(1.0, floor(room / ch));
                    float2 origin = float2(0.13, foot + 0.17 + 0.5 * (room - rows * ch));
                    SignText text = SignGlyphs(p - origin, float2(cw, ch), float2(1.0, rows), 0.0, seed, 0.0, px);
                    float3 tube = SignTextTube(text, 0.115, px, 0.0);
                    float state = SignGlyphState(behaviour, seed, rows - 1.0 - text.index.y, rows, phase);
                    glow += (hueA * (tube.x + 0.06 * tube.z) + 0.16 * tube.y) * state;

                    float2 e = p - float2(0.5 * W, H - 0.17 - 0.5 * top);
                    float R = 0.36 * cw;
                    float emblem = ((seed >> 5) & 1u) != 0u
                        ? abs(length(e) - R)
                        : abs(abs(e.x) + abs(e.y) - 1.2 * R) * 0.7071;
                    float3 ring = SignTube(emblem, 0.03 * cw, px);
                    float pip = SignFill(length(e) - 0.28 * R, px);
                    glow += hueB * (ring.x + 0.06 * ring.z + 0.8 * pip) + 0.16 * ring.y;

                    float arm = 0.3 * cw;
                    for (int i = 0; i < 3; i++)
                    {
                        float2 q = float2(abs(p.x - 0.5 * W), p.y - (0.17 + foot * (0.8 - 0.29 * i)));
                        float chevron = SignSdSegment(q, float2(0.0, -0.5 * arm), float2(arm, 0.5 * arm));
                        float3 chevronTube = SignTube(chevron, 0.03 * cw, px);
                        float x = frac(0.5 * t + phase - i / 3.0);
                        float on = 0.1 + 0.9 * smoothstep(0.0, 0.08, x) * (1.0 - smoothstep(0.4, 0.5, x));
                        glow += (hueB * (chevronTube.x + 0.06 * chevronTube.z) + 0.16 * chevronTube.y) * on;
                    }
                }

                return glow * panel * breathe;
            }

            // ---- LED billboards ------------------------------------------
            // p: metres from the lower left corner of the screen. The result is
            // relative to the board's level, before the LED lattice.

            float3 SignBoardImage(float2 p, float2 size, float px, uint seed, int variant,
                                  float phase, float3 hueA, float3 hueB)
            {
                float W = size.x;
                float H = size.y;
                float t = _NeonTime;
                float3 c = 0.0;

                if (variant == 0)
                {
                    // Headline over a ticker.
                    float ch = H * 0.5;
                    float cw = ch * 0.74;
                    float n = max(1.0, floor((W - 0.3) / cw));
                    SignText head = SignGlyphs(p - float2(0.5 * (W - n * cw), 0.4 * H), float2(cw, ch),
                                               float2(n, 1.0), 0.0, seed, 0.0, px);
                    c += hueA * SignInk(head, 0.13, px, 0.0);

                    float rule = SignSdRect(p - float2(0.5 * W, 0.33 * H),
                                            float2(0.46 * W, 0.012 * H + 0.012), 0.0);
                    c += hueB * 0.45 * SignFill(rule, px);

                    float th = H * 0.2;
                    float tw = th * 0.74;
                    float tn = max(1.0, floor((W - 0.3) / tw));
                    SignText ticker = SignGlyphs(p - float2(0.5 * (W - tn * tw), 0.07 * H), float2(tw, th),
                                                 float2(tn, 1.0), t * 0.6 + phase * 64.0,
                                                 seed ^ 0x1b873593u, 0.2, px);
                    c += hueB * 0.8 * SignInk(ticker, 0.13, px, 0.2);
                }
                else if (variant == 1)
                {
                    // An emblem beside two lines of text.
                    float side = min(H, 0.42 * W);
                    float2 e = p - float2(0.5 * side + 0.04 * W, 0.5 * H);
                    float R = 0.36 * side;
                    uint shape = (seed >> 4) % 5u;
                    float d;
                    if (shape == 0u)
                    {
                        d = abs(length(e) - 0.8 * R) - 0.2 * R;
                    }
                    else if (shape == 1u)
                    {
                        d = max(abs(e.x) * 0.866 + e.y * 0.5, -e.y - 0.5 * R) - 0.5 * R;
                    }
                    else if (shape == 2u)
                    {
                        float v = e.x + abs(e.y);
                        d = max(abs(abs(v) - 0.42 * R) - 0.17 * R, abs(e.y) - R) * 0.7071;
                    }
                    else if (shape == 3u)
                    {
                        d = SignSdRect(abs(e) - 0.5 * R, float2(0.36 * R, 0.36 * R), 0.0);
                    }
                    else
                    {
                        d = min(max(length(e) - R, -e.y),
                                SignSdRect(e + float2(0.0, 0.34 * R), float2(R, 0.12 * R), 0.0));
                    }
                    // A solid shape is a lot of lit screen: held well under the letters.
                    float pulse = 0.8 + 0.2 * sin(t * 1.1 + phase * TWO_PI);
                    c += hueA * SignFill(d, px) * (0.42 * pulse);

                    float x0 = side + 0.08 * W;
                    float room = W - x0 - 0.15;
                    float ch1 = 0.36 * H;
                    float cw1 = ch1 * 0.74;
                    SignText first = SignGlyphs(p - float2(x0, 0.52 * H), float2(cw1, ch1),
                                                float2(max(1.0, floor(room / cw1)), 1.0), 0.0, seed, 0.0, px);
                    c += lerp(hueB, 1.0, 0.12) * SignInk(first, 0.13, px, 0.0);
                    float ch2 = 0.2 * H;
                    float cw2 = ch2 * 0.74;
                    SignText second = SignGlyphs(p - float2(x0, 0.2 * H), float2(cw2, ch2),
                                                 float2(max(1.0, floor(room / cw2)), 1.0), 0.0,
                                                 seed ^ 0x27d4eb2fu, 0.15, px);
                    c += hueA * 0.7 * SignInk(second, 0.13, px, 0.15);
                }
                else if (variant == 2)
                {
                    // Rows of data scrolling against each other, with the odd
                    // level meter in between.
                    float rows = 4.0 + (float)((seed >> 5) % 3u);
                    float rh = H / rows;
                    float row = clamp(floor(p.y / rh), 0.0, rows - 1.0);
                    uint hr = NeonHash(seed + (uint)row * 0x9e3779b1u);
                    float3 hue = fmod(row, 2.0) < 0.5 ? hueA : hueB;
                    if ((hr >> 8) % 5u == 0u)
                    {
                        float tt = t * 0.35 + NeonByte(hr, 2) * 20.0;
                        float level = lerp(SignRand(hr, floor(tt), 0.0), SignRand(hr, floor(tt) + 1.0, 0.0),
                                           smoothstep(0.0, 1.0, frac(tt)));
                        float len = (0.2 + 0.7 * level) * (W - 0.3);
                        float bar = SignSdRect(p - float2(0.15 + 0.5 * len, (row + 0.5) * rh),
                                               float2(0.5 * len, 0.22 * rh), 0.0);
                        c += hue * 0.4 * SignFill(bar, px);
                    }
                    else
                    {
                        float2 cell = float2(rh * 0.62, rh * 0.84);
                        float speed = (NeonByte(hr, 0) - 0.5) * 1.1;
                        SignText text = SignGlyphs(p - float2(0.12, (row + 0.08) * rh), cell,
                                                   float2(max(1.0, floor((W - 0.24) / cell.x)), 1.0),
                                                   t * speed + NeonByte(hr, 1) * 64.0, hr, 0.22, px);
                        c += hue * (0.55 + 0.45 * NeonByte(hr, 3)) * SignInk(text, 0.13, px, 0.22);
                    }
                }
                else if (variant == 3)
                {
                    // Two colour fields that trade places with a ragged wipe
                    // every few seconds, behind a line of letters that always
                    // takes the hue the field under it does not have.
                    uint hb = NeonHash(seed ^ 0x165667b1u);
                    float period = 6.0 + 4.0 * NeonByte(hb, 0);
                    float cycle = t / period + phase;
                    float turn = floor(cycle);
                    float wipe = saturate((cycle - turn) * period / 0.8);
                    float ragged = lerp(SignRand(hb, floor(p.y / 0.35), turn), 0.5, smoothstep(0.1, 0.3, px));
                    float flipped = fmod(turn, 2.0);
                    float state = p.x / W < wipe * 1.3 - 0.3 * ragged ? flipped : 1.0 - flipped;
                    float leftField = SignFill(p.x - (0.36 + 0.28 * NeonByte(hb, 1)) * W, px);
                    float3 field = lerp(hueB, hueA, abs(leftField - state));

                    float ch = 0.56 * H;
                    float cw = ch * 0.74;
                    float n = max(1.0, floor((W - 0.4) / cw));
                    SignText text = SignGlyphs(p - float2(0.5 * (W - n * cw), 0.22 * H), float2(cw, ch),
                                               float2(n, 1.0), 0.0, seed, 0.0, px);
                    float ink = SignInk(text, 0.15, px, 0.0);
                    c += field * 0.04 * (1.0 - ink) + lerp(hueA + hueB - field, 1.0, 0.2) * (0.9 * ink);
                }
                else if (variant == 4)
                {
                    // A spectrum display: columns of blocks rising and falling.
                    float count = clamp(floor(W / 0.45), 6.0, 28.0);
                    float bw = W / count;
                    float segments = 12.0;
                    float sh = 0.84 * H / segments;
                    float coarse = smoothstep(0.25, 0.7, px / min(bw, sh));
                    float bar = clamp(floor(p.x / bw), 0.0, count - 1.0);
                    float tt = t * 0.8 + phase * 16.0;
                    float level = lerp(SignRand(seed, bar, floor(tt)), SignRand(seed, bar, floor(tt) + 1.0),
                                       smoothstep(0.0, 1.0, frac(tt)));
                    float envelope = 0.45 + 0.55 * sin(3.14159 * (bar + 0.5) / count);
                    level = lerp(0.15 + 0.8 * level, 0.55, coarse) * envelope;
                    float y = (p.y - 0.08 * H) / (0.84 * H);
                    float segment = floor(y * segments);
                    float on = step(0.0, y) * step((segment + 0.5) / segments, level);
                    float gx = abs(frac(p.x / bw) - 0.5) * bw;
                    float gy = abs(frac(y * segments) - 0.5) * sh;
                    float block = SignFill(gx - 0.36 * bw, px) * SignFill(gy - 0.36 * sh, px);
                    block = lerp(block, 0.52, coarse);
                    c += lerp(hueA, hueB, saturate(y * 1.2)) * (on * block * 0.36);
                }
                else
                {
                    // A scope: range rings, a turning beam and contacts that
                    // fade after the beam has passed them.
                    bool wide = W > 1.5 * H;
                    float R = 0.44 * min(W, H);
                    float2 q = p - float2(wide ? 0.5 * H + 0.04 * W : 0.5 * W, 0.5 * H);
                    float r = length(q);
                    float within = step(r, R * 1.02);
                    float ringDistance = abs(frac(r / R * 3.0 + 0.5) - 0.5) * R / 3.0;
                    float rings = SignStroke(ringDistance, 0.016 * R, px) * within;
                    float hairs = (SignStroke(q.x, 0.008 * R, px) + SignStroke(q.y, 0.008 * R, px)) * within;
                    float turn = t * 0.08 + phase;
                    float lag = frac(turn - atan2(q.y, q.x) / TWO_PI);
                    float trail = pow(1.0 - lag, 5.0) * within;
                    c += hueA * (0.7 * rings + 0.35 * hairs) + hueB * (0.2 * trail);
                    for (int i = 0; i < 3; i++)
                    {
                        float2 contact = (float2(SignRand(seed, i, 1.0), SignRand(seed, i, 2.0)) - 0.5) * 1.3 * R;
                        float contactLag = frac(turn - atan2(contact.y, contact.x) / TWO_PI);
                        c += lerp(hueB, 1.0, 0.5) * SignFill(length(q - contact) - 0.045 * R, px) *
                             NeonSq(1.0 - contactLag);
                    }
                    if (wide)
                    {
                        float x0 = H + 0.1 * W;
                        float rh = H / 3.0;
                        float row = clamp(floor(p.y / rh), 0.0, 2.0);
                        float2 cell = float2(rh * 0.5, rh * 0.7);
                        SignText text = SignGlyphs(p - float2(x0, (row + 0.15) * rh), cell,
                                                   float2(max(1.0, floor((W - x0 - 0.15) / cell.x)), 1.0),
                                                   0.0, seed + (uint)row * 977u, 0.2, px);
                        c += (row > 1.5 ? hueB : hueA * 0.7) * SignInk(text, 0.13, px, 0.2);
                    }
                }
                return c;
            }

            float3 SignBoardFace(float2 uv, float2 halfSize, float px, uint seed, int variant,
                                 int behaviour, float phase, float pitch, float3 hueA, float3 hueB)
            {
                float2 screenHalf = halfSize - 0.12;
                float screen = SignFill(SignSdRect(uv, screenHalf, 0.0), px);
                float2 size = 2.0 * screenHalf;
                float2 p = uv + screenHalf;
                // Upright screens show the same programmes turned on their side.
                // The script has no right way up, so nobody can tell.
                float2 q = size.y > 1.15 * size.x ? float2(p.y, size.x - p.x) : p;
                float2 qSize = size.y > 1.15 * size.x ? size.yx : size;
                float3 image = SignBoardImage(q, qSize, px, seed, variant, phase, hueA, hueB);
                image += hueA * 0.01;

                // The LED lattice, resolved only up close.
                float2 cell = frac(uv / pitch) - 0.5;
                float cellPx = px / pitch;
                float led = saturate((0.4 - length(cell)) / max(cellPx, 1e-3) + 0.5) / 0.503;
                led = lerp(led, 1.0, smoothstep(0.22, 0.6, cellPx));

                // Cabinets of 16 x 16 LEDs: thin seams, and now and then a dead one.
                float cabinet = pitch * 16.0;
                float2 seam = abs(frac(uv / cabinet + 0.5) - 0.5) * cabinet;
                float seams = SignStroke(min(seam.x, seam.y), 0.006, px);
                float2 cabinetIndex = floor(uv / cabinet);
                uint cabinetHash = NeonHash(seed + (uint)(int)cabinetIndex.x * 0x9e3779b1u +
                                            (uint)(int)cabinetIndex.y * 0x85ebca77u);
                float resolved = 1.0 - smoothstep(0.2, 0.6, px / cabinet);
                float dead = (cabinetHash & 255u) < 5u ? resolved : 0.0;
                if (behaviour == 2)
                {
                    // A failing column of cabinets.
                    float bad = floor((NeonByte(NeonHash(seed ^ 0x2545f491u), 1) - 0.5) * size.x / cabinet);
                    if (cabinetIndex.x == bad) dead = max(dead, 1.0 - SignFlicker(seed, _NeonTime));
                }

                // A slow refresh band rolling up the screen.
                float band = frac(p.y / max(size.y, 5.0) * 0.8 - _NeonTime * 0.07 + phase) - 0.5;
                float scan = 1.0 + 0.3 * exp(-NeonSq(band * 7.0));
                float breathe = behaviour == 1 ? 1.0 + 0.1 * sin(_NeonTime * 1.4 + phase * TWO_PI) : 1.0;

                return image * (screen * led * (1.0 - 0.7 * seams) * (1.0 - 0.96 * dead) * scan * breathe);
            }

            // ---- Holograms -----------------------------------------------

            // Lines of a wireframe solid turning about the vertical axis.
            // q: position relative to the solid's centre in units of its radius.
            float SignHoloSolid(float2 q, float2 spin, float scale, bool cube, float px)
            {
                static const float3 octahedron[6] =
                {
                    float3(1.0, 0.0, 0.0), float3(-1.0, 0.0, 0.0), float3(0.0, 0.0, 1.0),
                    float3(0.0, 0.0, -1.0), float3(0.0, 1.45, 0.0), float3(0.0, -1.45, 0.0)
                };
                static const int octahedronEdges[24] =
                {
                    0, 2, 2, 1, 1, 3, 3, 0, 4, 0, 4, 1, 4, 2, 4, 3, 5, 0, 5, 1, 5, 2, 5, 3
                };
                static const int cubeEdges[24] =
                {
                    0, 1, 1, 3, 3, 2, 2, 0, 4, 5, 5, 7, 7, 6, 6, 4, 0, 4, 1, 5, 2, 6, 3, 7
                };
                // A fixed tilt toward the street, so the solid shows its depth.
                const float tiltCos = 0.9211;
                const float tiltSin = 0.3894;

                float3 projected[8];
                for (int i = 0; i < 8; i++)
                {
                    float3 v = cube
                        ? float3((i & 1) != 0 ? 0.78 : -0.78, (i & 2) != 0 ? 0.78 : -0.78, (i & 4) != 0 ? 0.78 : -0.78)
                        : octahedron[min(i, 5)];
                    v *= scale;
                    float x = -(v.x * spin.x + v.z * spin.y);
                    float depth = -v.x * spin.y + v.z * spin.x;
                    projected[i] = float3(x, v.y * tiltCos - depth * tiltSin, v.y * tiltSin + depth * tiltCos);
                }

                float sum = 0.0;
                for (int e = 0; e < 12; e++)
                {
                    float3 a = projected[cube ? cubeEdges[2 * e] : octahedronEdges[2 * e]];
                    float3 b = projected[cube ? cubeEdges[2 * e + 1] : octahedronEdges[2 * e + 1]];
                    float d = SignSdSegment(q, a.xy, b.xy);
                    // Edges on the far side are dimmer.
                    float nearness = 0.3 + 0.7 * saturate(0.5 + 0.5 * (a.z + b.z));
                    sum = max(sum, (SignStroke(d, 0.022, px) + 0.25 * exp(-d / 0.07)) * nearness);
                }
                return sum;
            }

            // Brightness of a hologram's picture at uv (metres from the centre
            // of its card).
            float SignHoloImage(float2 uv, float2 halfSize, float px, uint seed, int variant,
                                float phase, float2 spin)
            {
                float t = _NeonTime;
                float image = 0.0;
                if (variant == 0)
                {
                    // Two nested solids turning against each other above a
                    // ring of ticks, with a caption below.
                    float R = 0.56 * min(halfSize.x, halfSize.y * 0.62);
                    float2 centre = float2(0.0, 0.22 * halfSize.y);
                    float2 q = (uv - centre) / R;
                    float unitPx = px / R;
                    bool cube = (seed & 1u) != 0u;
                    image += SignHoloSolid(q, spin, 1.0, cube, unitPx);
                    image += 0.7 * SignHoloSolid(q, float2(spin.x, -spin.y), 0.46, !cube, unitPx);

                    // The ring lies flat, so it shows as an ellipse.
                    float2 ringQ = float2(q.x, (q.y + 1.75) / 0.36);
                    float ringRadius = length(ringQ);
                    float ringDistance = abs(ringRadius - 1.25) * lerp(0.36, 1.0, NeonSq(ringQ.x / max(ringRadius, 1e-3)));
                    float ticks = step(0.5, frac(atan2(ringQ.y, ringQ.x) / TWO_PI * 36.0 + t * 0.12));
                    ticks = lerp(ticks, 0.5, smoothstep(0.03, 0.1, unitPx));
                    image += SignStroke(ringDistance, 0.02, unitPx) * (0.35 + 0.65 * ticks);
                    float innerDistance = abs(ringRadius - 0.8) * lerp(0.36, 1.0, NeonSq(ringQ.x / max(ringRadius, 1e-3)));
                    image += 0.5 * SignStroke(innerDistance, 0.012, unitPx);

                    float ch = 0.13 * halfSize.y;
                    float cw = ch * 0.74;
                    float n = max(1.0, floor(1.6 * halfSize.x / cw));
                    SignText caption = SignGlyphs(uv - float2(-0.5 * n * cw, -0.9 * halfSize.y), float2(cw, ch),
                                                  float2(n, 1.0), 0.0, seed, 0.15, px);
                    image += 0.8 * SignInk(caption, 0.12, px, 0.15);
                }
                else if (variant == 1)
                {
                    // A column of giant outlined letters, read from either side.
                    float cw = 1.5 * halfSize.x;
                    float ch = cw * 1.2;
                    float rows = max(1.0, floor(1.9 * halfSize.y / ch));
                    SignText text = SignGlyphs(uv - float2(-0.5 * cw, -0.5 * rows * ch), float2(cw, ch),
                                               float2(1.0, rows), 0.0, seed, 0.0, px);
                    float outline = SignStroke(text.dist - 0.2 * text.unit, 0.035 * text.unit, px);
                    float body = SignFill(text.dist - 0.2 * text.unit, px);
                    float fade = SignTextFade(text, px);
                    image += lerp(outline + 0.22 * body, 0.3 * text.inside, fade);
                    // A bright bar sweeps up through the letters.
                    float sweep = frac(uv.y / (4.0 * halfSize.y) - t * 0.06 + phase) - 0.5;
                    image += body * 0.9 * exp(-NeonSq(sweep * 16.0)) * (1.0 - fade);
                }
                else
                {
                    // A dial: arcs turning at different speeds round a core,
                    // bracketed like a targeting display.
                    float R = 0.8 * min(halfSize.x, halfSize.y * 0.7);
                    float2 q = (uv - float2(0.0, 0.2 * halfSize.y)) / R;
                    float unitPx = px / R;
                    float r = length(q);
                    float angle = atan2(q.y, q.x) / TWO_PI;
                    for (int i = 0; i < 3; i++)
                    {
                        float radius = 0.42 + 0.27 * i;
                        float speed = (i == 1 ? -0.05 : 0.035) * (1.0 + 0.5 * i);
                        float arc = frac(angle * (2.0 + i) + t * speed * (2.0 + i) + SignRand(seed, i, 3.0));
                        float gate = smoothstep(0.0, 0.03, arc) * (1.0 - smoothstep(0.55, 0.58, arc));
                        image += SignStroke(r - radius, 0.016 + 0.01 * i, unitPx) * (0.25 + 0.75 * gate);
                    }
                    image += SignFill(r - 0.13, unitPx) * (0.75 + 0.25 * sin(t * 1.3 + phase * TWO_PI));
                    image += 0.6 * SignStroke(r - 0.22, 0.012, unitPx);
                    float2 corner = abs(q) - 1.08;
                    float bracket = max(SignStroke(corner.x, 0.014, unitPx) * step(-0.3, corner.y) * step(corner.y, 0.014),
                                        SignStroke(corner.y, 0.014, unitPx) * step(-0.3, corner.x) * step(corner.x, 0.014));
                    image += 0.8 * bracket;

                    float ch = 0.12 * halfSize.y;
                    float cw = ch * 0.74;
                    float n = max(1.0, floor(1.5 * halfSize.x / cw));
                    SignText caption = SignGlyphs(uv - float2(-0.5 * n * cw, -0.92 * halfSize.y), float2(cw, ch),
                                                  float2(n, 1.0), t * 0.3, seed, 0.2, px);
                    image += 0.8 * SignInk(caption, 0.12, px, 0.2);
                }
                return image;
            }

            float3 SignHoloFace(Varyings input, float2 uv, float2 halfSize, float px, uint seed,
                                int variant, float phase, float3 hueA, float3 hueB)
            {
                float t = _NeonTime;

                // Now and then a band of the picture slips sideways for a moment.
                uint glitch = NeonHash(seed + (uint)floor(t / 0.45 + phase * 16.0) * 2246822519u);
                float slipping = (glitch & 15u) == 0u ? 1.0 : 0.0;
                float bandCentre = (NeonByte(glitch, 1) * 2.0 - 1.0) * halfSize.y;
                float band = slipping * (1.0 - smoothstep(0.5, 0.9, abs(uv.y - bandCentre)));
                uv.x += band * (NeonByte(glitch, 2) - 0.5) * 0.25 * halfSize.x;

                // The picture, and a displaced ghost of it in the second hue.
                float2 spin = input.spinSeed.xy;
                float image = SignHoloImage(uv, halfSize, px, seed, variant, phase, spin);
                float ghost = SignHoloImage(uv + float2(0.022 * halfSize.x, 0.0), halfSize, px, seed,
                                            variant, phase, spin);
                float3 c = hueA * image + lerp(hueB, float3(1.0, 0.15, 0.45), 0.5) * (0.4 * ghost);

                // The projector's fan of light under the picture and a faint
                // body of lit haze behind it.
                float rise = uv.y + halfSize.y;
                float fan = exp(-NeonSq(uv.x / (0.12 + 0.42 * rise))) *
                            exp(-rise / (0.55 * halfSize.y));
                float2 n = uv / halfSize;
                float haze = saturate(1.0 - dot(n, n));
                c += hueA * (0.1 * fan + 0.035 * haze);

                // Scan lines drifting upward, fixed in the world.
                float scan = 0.72 + 0.28 * sin(input.positionWS.y * (TWO_PI / 0.3) - t * 2.0);
                c *= lerp(scan, 0.72, smoothstep(0.08, 0.22, px));

                // Unsteady power: a slow waver with the odd dip.
                uint dip = NeonHash(seed ^ ((uint)floor(t / 0.4 + phase * 8.0) * 668265263u));
                c *= (0.86 + 0.14 * sin(t * 2.3 + phase * 40.0)) * ((dip & 31u) == 0u ? 0.55 : 1.0);

                // Soft edges, so the card never shows.
                float2 border = (halfSize - abs(uv)) / (0.16 * halfSize.x);
                return c * saturate(min(border.x, border.y));
            }

            // ---- Vertex --------------------------------------------------

            // Size of one pixel in metres at a world position.
            float SignPixelSize(float3 positionWS)
            {
                return distance(positionWS, _WorldSpaceCameraPos) /
                       (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y * 0.5);
            }

            void SignWriteFog(float3 positionWS, inout Varyings output)
            {
                NeonFog fog = NeonFogEval(positionWS);
                output.fog = float4(fog.inscatter, fog.trans);
                output.fogNeon.x = fog.transNeon;
            }

            // Air traffic needs no instance data. Vehicles fly in lanes: one
            // direction of travel above one street at one height, with the
            // oncoming lane beside it. Lane and place in the lane follow from
            // the instance number, the position from the time.
            void SignTrafficVertex(Attributes input, uint instanceID, inout Varyings output)
            {
                const float wrap = 760.0;
                uint lane = instanceID / TRAFFIC_PER_LANE;
                uint slot = instanceID % TRAFFIC_PER_LANE;
                // Two lanes share a corridor, and every street carries one
                // corridor along x or along z in turn.
                uint corridor = lane / 2u;
                bool alongX = (corridor & 1u) != 0u;
                float heading = (lane & 1u) != 0u ? 1.0 : -1.0;
                float street = 60.0 * ((float)((corridor / 2u) % 9u) - 4.0);
                uint hc = NeonHash(corridor * 2654435761u + 0x51ed270bu);
                uint hl = NeonHash(lane + 0x9e3779b9u);
                uint hm = NeonHash(instanceID + 0x85ebca6bu);

                // Three levels per direction. The two axes use different
                // heights, so crossing lanes never meet.
                float altitude = (alongX ? 38.0 : 47.0) + 25.0 * (float)(hc % 3u);
                float speed = 22.0 + 16.0 * NeonByte(hl, 0);
                float place = ((float)slot + 0.7 * NeonByte(hm, 0)) * (wrap / (float)TRAFFIC_PER_LANE);
                float s = frac((_NeonTime * speed + place) / wrap + NeonByte(hl, 1)) * wrap - 0.5 * wrap;
                float side = heading * 2.6 + (NeonByte(hm, 1) - 0.5) * 1.4;
                float3 travel = alongX ? float3(heading, 0.0, 0.0) : float3(0.0, 0.0, heading);
                float3 center = alongX
                    ? float3(heading * s, altitude, street - side)
                    : float3(street + side, altitude, heading * s);
                center.y += (NeonByte(hm, 2) - 0.5) * 2.0;

                // A square that always faces the camera for the lamp, stretched
                // back along the direction of travel as seen from here.
                float3 toCamera = _WorldSpaceCameraPos - center;
                float distanceToCamera = length(toCamera);
                float3 view = toCamera / max(distanceToCamera, 1e-3);
                float3 flat = travel - view * dot(travel, view);
                float seen = length(flat);
                float3 axis = seen > 1e-3 ? flat / seen : UNITY_MATRIX_V[0].xyz;
                float3 across = cross(view, axis);

                // The lamp's glow is never smaller than a few pixels, or it would
                // twinkle as it crosses the pixel grid. It dims as it is grown,
                // but less than its area: far lanes should still read as light.
                float radius = 0.6;
                float grown = max(radius, 2.6 * SignPixelSize(center));
                float streak = speed * 0.28 * seen;
                float2 local = input.positionOS.xy * 2.0 - 1.0;
                float along = lerp(-(streak + grown), grown, 0.5 + 0.5 * local.x);
                float3 positionWS = center + axis * along + across * (local.y * grown);

                // Headlamps when it comes toward the player, tail lamps when it
                // leaves. The player's eye decides, also in the street mirror.
                float approach = dot(travel, normalize(_NeonViewerPos - center));
                float3 lamp = lerp(float3(1.0, 0.08, 0.05) * 2.5, float3(1.0, 0.85, 0.6) * 3.75,
                                   smoothstep(-0.2, 0.2, approach));
                float ends = 1.0 - smoothstep(300.0, 372.0, abs(s));

                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.faceUV = float2(along, local.y * grown);
                output.faceInfo = float4(streak, grown, KIND_TRAFFIC, 0.0);
                output.hueA = lamp * (ends * radius / grown);
                output.fogNeon.y = 1.0;
                SignWriteFog(center, output);
            }

            Varyings vert(Attributes input, uint instanceID : SV_InstanceID)
            {
                Varyings output = (Varyings)0;
                if (_SignMode > 0.5)
                {
                    SignTrafficVertex(input, instanceID, output);
                    return output;
                }

                SignData data = _SignInstances[instanceID];
                int kind = (int)(data.centerKind.w + 0.5);
                float3 center = data.centerKind.xyz;
                float3 halfSize = data.halfSeed.xyz;
                float3 local = input.positionOS * 2.0 - 1.0;
                float3 normal = float3(data.facing.x, 0.0, data.facing.y);
                float3 up = float3(0.0, 1.0, 0.0);
                float2 spin = 0.0;
                float gain = 1.0;

                if (kind == KIND_HOLO && data.facing.z < 0.5)
                {
                    // The projected solid is a real shape in the world: its card
                    // turns to face the player while the solid keeps its own
                    // heading, so walking round it shows its other sides.
                    float2 toViewer = _NeonViewerPos.xz - center.xz;
                    toViewer *= rsqrt(dot(toViewer, toViewer) + 1e-4);
                    normal = float3(toViewer.x, 0.0, toViewer.y);
                    float angle = _NeonTime * 0.22 + data.look.w * TWO_PI - atan2(toViewer.x, toViewer.y);
                    spin = float2(cos(angle), sin(angle));
                }
                // right x up = normal, like the mesh's own axes, so faces keep their winding.
                float3 right = float3(normal.z, 0.0, -normal.x);
                if (kind == KIND_FLARE)
                {
                    right = UNITY_MATRIX_V[0].xyz;
                    up = UNITY_MATRIX_V[1].xyz;
                    normal = cross(right, up);
                }

                float3 positionWS = center + right * (local.x * halfSize.x) +
                                    up * (local.y * halfSize.y) + normal * (local.z * halfSize.z);

                if (kind == KIND_STRIP || kind == KIND_LAMP)
                {
                    // Thin emitters never get narrower than a pixel. They grow
                    // instead and dim by the same amount, so a distant strip is
                    // a steady line rather than a crawling row of dashes.
                    float3 grown = max(halfSize, 0.75 * SignPixelSize(positionWS));
                    float3 ratio = halfSize / grown;
                    gain = kind == KIND_LAMP
                        ? ratio.x * ratio.y
                        : max(min(ratio.x, ratio.y), min(max(ratio.x, ratio.y), ratio.z));
                    halfSize = grown;
                    positionWS = center + right * (local.x * halfSize.x) +
                                 up * (local.y * halfSize.y) + normal * (local.z * halfSize.z);
                }
                else if (kind == KIND_HALO)
                {
                    // A halo on a wall is nudged toward the camera, further with
                    // distance, so it never fights the wall for depth.
                    float3 toCamera = _WorldSpaceCameraPos - positionWS;
                    positionWS += toCamera * (data.facing.w * 0.0012);
                }
                else if (kind == KIND_FLARE)
                {
                    positionWS += normalize(_WorldSpaceCameraPos - center) * 0.5;
                }

                float3 n = input.normalOS;
                float2 faceUV;
                float2 faceHalf;
                float faceType;
                if (abs(n.z) > 0.5)
                {
                    // Front and back. u runs to the right of whoever looks at the
                    // face, on either side, so text is never mirrored.
                    faceUV = float2(-local.x * n.z, local.y) * halfSize.xy;
                    faceHalf = halfSize.xy;
                    faceType = n.z > 0.0 ? 0.0 : 1.0;
                }
                else if (abs(n.x) > 0.5)
                {
                    faceUV = local.zy * halfSize.zy;
                    faceHalf = halfSize.zy;
                    faceType = 2.0;
                }
                else
                {
                    faceUV = local.xz * halfSize.xz;
                    faceHalf = halfSize.xz;
                    faceType = 3.0;
                }

                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.faceUV = faceUV;
                output.faceInfo = float4(faceHalf, kind, faceType);
                output.style = float4(data.facing.z, data.facing.w, data.look.z, data.look.w);
                output.extra = data.extra;
                output.hueA = SignHue(data.look.x);
                output.hueB = SignHue(data.look.y);
                output.normalWS = right * n.x + up * n.y + normal * n.z;
                output.spinSeed = float3(spin, data.halfSeed.w);
                output.fogNeon.y = gain;
                SignWriteFog(positionWS, output);
                return output;
            }

            // ---- Fragment ------------------------------------------------

            // Dark housing with the thin edge line every object in the city carries.
            void SignCase(Varyings input, float2 uv, float2 halfSize, float px, float3 hue,
                          out float3 surface, out float3 neon)
            {
                float3 n = input.normalWS;
                float3 light = NeonAmbient(n, input.positionWS.y) + NeonWash(input.positionWS, n);
                surface = float3(0.030, 0.032, 0.038) * light * _NeonSurface;
                float edge = min(halfSize.x - abs(uv.x), halfSize.y - abs(uv.y));
                float d = distance(input.positionWS, _NeonViewerPos);
                float energy = NeonLineEnergy(edge, px, _LineWidth, 0.6) * (0.25 + 0.75 * exp(-d / 45.0));
                neon = hue * (energy * 0.35 * _NeonGain);
            }

            float4 frag(Varyings input) : SV_Target
            {
                int kind = (int)(input.faceInfo.z + 0.5);
                int faceType = (int)(input.faceInfo.w + 0.5);
                float2 uv = input.faceUV;
                float2 halfSize = input.faceInfo.xy;
                // Taken before any branch: derivatives are undefined inside them.
                float2 footprint = fwidth(uv);
                float px = max(max(footprint.x, footprint.y), 1e-4);

                int variant = (int)(input.style.x + 0.5);
                int behaviour = (int)(input.style.y + 0.5);
                float phase = input.style.w;
                float level = input.style.z * _SignBrightness * _NeonGain;
                uint seed = (uint)input.spinSeed.z;
                float3 hueA = input.hueA;
                float3 hueB = input.hueB;
                float transNeon = input.fogNeon.x;
                float gain = input.fogNeon.y;

                // ---- Additive kinds ----
                if (kind == KIND_TRAFFIC)
                {
                    // x runs back along the streak from the lamp at 0. halfSize is
                    // the streak's length and the radius of the glow.
                    float radius = halfSize.y;
                    float lamp = exp(-dot(uv, uv) / (0.1 * radius * radius));
                    float halo = 0.22 * exp(-length(uv) / (0.3 * radius));
                    float tail = saturate(1.0 + uv.x / max(halfSize.x, 1e-3)) * step(uv.x, 0.0);
                    float trail = 0.6 * tail * tail * exp(-uv.y * uv.y / (0.1 * radius * radius));
                    float border = saturate((radius - max(abs(uv.y), uv.x)) / (0.4 * radius));
                    float3 c = hueA * ((lamp + halo + trail) * border * _NeonGain);
                    return float4(c * transNeon, 0.0);
                }
                if (kind == KIND_HALO)
                {
                    // Light scattered by the wet air round a sign. The panel
                    // itself hides the middle of the card.
                    float margin = input.extra.x;
                    float2 q = uv + float2(0.0, input.style.x);
                    float away = max(SignSdRect(q, input.extra.yz, 0.0), 0.0);
                    float border = min(halfSize.x - abs(uv.x), halfSize.y - abs(uv.y));
                    float window = smoothstep(0.0, 1.0, saturate(border / margin));
                    float reach = 0.3 + 2.0 * (1.0 - input.fog.a);
                    float3 c = lerp(hueA, hueB, 0.2) * (input.style.z * _SignBrightness * _NeonGain *
                                                       0.12 * exp(-away / reach) * window);
                    return float4(c * transNeon, 0.0);
                }
                if (kind == KIND_FLARE)
                {
                    float r = length(uv) / halfSize.x;
                    float reach = 0.1 + 0.2 * (1.0 - input.fog.a);
                    float glow = exp(-r / reach) * NeonSq(saturate(1.0 - r));
                    float3 c = hueA * (level * 0.5 * glow * SignBeaconPulse(phase, input.extra.x));
                    return float4(c * transNeon, 0.0);
                }
                if (kind == KIND_HOLO)
                {
                    float3 c = SignHoloFace(input, uv, halfSize, px, seed, variant, phase, hueA, hueB) * level;
                    // A flat projection thins out when seen edge on.
                    float3 view = normalize(_NeonViewerPos - input.positionWS);
                    float facing = variant == 0 ? 1.0 : sqrt(abs(dot(view, input.normalWS)));
                    return float4(c * (facing * transNeon), 0.0);
                }

                // ---- Solid kinds ----
                float3 surface;
                float3 neon;
                SignCase(input, uv, halfSize, px, hueA, surface, neon);

                if (kind == KIND_BLADE && faceType < 2)
                {
                    neon += SignBladeFace(uv, halfSize, px, seed, variant, behaviour, phase, hueA, hueB) * level;
                }
                else if (kind == KIND_BOARD && faceType == 0)
                {
                    neon += SignBoardFace(uv, halfSize, px, seed, variant, behaviour, phase,
                                          input.extra.x, hueA, hueB) * level;
                }
                else if (kind == KIND_STRIP)
                {
                    bool upright = halfSize.y > halfSize.x;
                    float along = upright ? uv.y : uv.x;
                    float across = upright ? uv.x / halfSize.x : uv.y / halfSize.y;
                    float core = saturate(1.0 - across * across);
                    float pattern = 1.0;
                    if (variant == 1)
                    {
                        // A pulse of light running along the tube.
                        float x = frac(along / 24.0 - _NeonTime * 0.12 + phase) - 0.5;
                        pattern = 0.55 + 1.1 * exp(-NeonSq(x * 9.0));
                    }
                    else if (variant == 2)
                    {
                        // Separate lengths of tube with gaps between them.
                        float dash = abs(frac(along / 1.6) - 0.5) * 1.6;
                        pattern = lerp(SignFill(dash - 0.62, px), 0.78, smoothstep(0.15, 0.45, px));
                    }
                    else if (variant == 3)
                    {
                        // One length of the tube is failing.
                        float start = (NeonByte(seed, 1) - 0.5) * 1.6 * max(halfSize.x, halfSize.y);
                        float broken = step(start, along) * step(along, start + 2.4);
                        pattern = lerp(1.0, SignFlicker(seed, _NeonTime) * 0.9 + 0.05, broken);
                    }
                    // Hot along the middle and in the tube's own colour toward
                    // the edges, which is what keeps a wide strip from going white.
                    float hot = core * core;
                    neon = (hueA * (0.42 + 0.58 * hot) + 0.1 * hot * hot) * (level * pattern * gain);
                    surface = 0.0;
                }
                else if (kind == KIND_LAMP)
                {
                    neon = hueA * (level * gain * SignBeaconPulse(phase, input.extra.x));
                    surface = 0.0;
                }

                // The fog was evaluated per vertex. It is applied here by the
                // shared function, so signs sit in the haze like everything else.
                NeonFog fog = (NeonFog)0;
                fog.inscatter = input.fog.rgb;
                fog.trans = input.fog.a;
                fog.transNeon = transNeon;
                return float4(NeonApplyFog(fog, surface, neon), 1.0);
            }
            ENDHLSL
        }
    }
}
