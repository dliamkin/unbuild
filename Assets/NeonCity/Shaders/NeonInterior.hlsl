#ifndef NEON_INTERIOR_INCLUDED
#define NEON_INTERIOR_INCLUDED

// What stands behind the bricks of a building. Include after NeonCommon.hlsl.
//
// None of it is geometry. A wall is one brick thick, and behind it a single box
// fills the part. Where a brick is gone, the face of that box is drawn as the
// opening it has become: the view ray is followed into a room, or in between
// the posts of the frame, and the pixel shows what the ray reaches there.
//
// Three courses of brick are a storey. The storey that stands on the street is
// the frame that carries the building, with a work lamp hanging behind every
// bay of its walls. Every storey above it is rooms, one to a bay. The lit glass
// bricks in front of a bay are its windows: they are lit by its lamp.

float _NeonInteriors;       // 0 leaves the back of a hole as dark as the wall

static const float NeonStorey = 3.0;
static const float NeonBayWidth = 4.0;          // a room is about this wide
static const float NeonSlabHalf = 0.14;         // half of what a floor is thick
static const float NeonPostHalf = 0.14;         // half of a post, or of the wall between two rooms
static const float NeonBeamDeep = 0.26;         // a beam of the frame, below the floor it carries
static const float NeonLampBack = 0.60;         // a work lamp of the frame hangs this far behind its wall
// What is behind the bricks is drawn out to the first of these distances from
// the viewer and has given way to the dark wall at the second. That is short of
// the distance at which a part with holes is drawn as one box again.
static const float NeonInteriorNear = 100.0;
static const float NeonInteriorFar = 150.0;

// ---- Where a point lies in the building --------------------------------------

struct NeonBay
{
    float2 size;        // the width of the bay and the height of its storey
    float2 local;       // the point in it, from its lower left corner
    float2 cell;        // which bay along the face, and which storey
    float count;        // how many bays the face has
    bool ground;        // the storey that stands on the street
};

// along: metres along the face of the box behind the bricks, from its start.
// height: above the part's base. faceLength: how long that face is.
// A point of the wall in front of the face's ends belongs to the bay next to it.
// The top storey takes the courses that are left over, so it is the tall one.
NeonBay NeonBayAt(float along, float height, float faceLength, float partHeight, bool onStreet)
{
    NeonBay bay;
    float count = max(1.0, floor(faceLength / NeonBayWidth + 0.5));
    float width = faceLength / count;
    float storeys = max(1.0, floor(partHeight / NeonStorey + 1e-3));
    float column = clamp(floor(along / width), 0.0, count - 1.0);
    float storey = clamp(floor(height / NeonStorey), 0.0, storeys - 1.0);
    float tall = storey > storeys - 1.5 ? partHeight - storey * NeonStorey : NeonStorey;
    bay.size = float2(width, tall);
    bay.local = float2(along - column * width, height - storey * NeonStorey);
    bay.cell = float2(column, storey);
    bay.count = count;
    bay.ground = onStreet && storey < 0.5;
    return bay;
}

// side: which of the part's four walls, 0..3.
uint NeonRoomHash(float3 partMin, float2 cell, int side)
{
    return NeonHash3((int3)floor(partMin + 0.5) +
                     int3((int)cell.x * 7 + side * 131, (int)cell.y * 13, 17));
}

// ---- The light in a room -----------------------------------------------------

struct NeonRoomLamp
{
    float3 color;
    float power;
    bool screen;        // nothing is on but a screen
    bool dark;          // nothing is on
};

// The windows of a bay and what shows behind a hole in it ask for the same
// light, so a lit window never has a dark room behind it.
NeonRoomLamp NeonRoomLight(uint room, float3 accent)
{
    uint v = NeonHash(room ^ 0x5bd1e995u);
    float family = NeonByte(v, 0);
    float tone = NeonByte(v, 1);
    float level = NeonByte(v, 2);
    float life = NeonByte(v, 3);

    // Sodium to warm white, cool white, the building's second hue, and the
    // odd screen left on.
    float3 warm = lerp(float3(1.0, 0.50, 0.16), float3(1.0, 0.74, 0.42), tone);
    float3 cool = lerp(float3(0.55, 0.78, 1.0), float3(0.90, 0.95, 1.0), tone);
    float3 hue = lerp(accent, float3(1.0, 1.0, 1.0), 0.15 + 0.25 * tone);

    NeonRoomLamp lamp;
    lamp.screen = family >= 0.90;
    lamp.dark = life < 0.16;
    lamp.color = family < 0.42 ? warm
               : (family < 0.70 ? cool : (lamp.screen ? float3(0.35, 0.55, 1.0) : hue));

    // Bright enough for the lamp's pool of light to bloom, never so bright
    // that a whole pane burns out to white.
    lamp.power = 0.40 + 0.75 * level * level;
    float phase = 6.2832 * tone;
    // Screens waver, a few lamps breathe, a few rooms are dark. All of it
    // well under 1 Hz.
    if (lamp.screen)
        lamp.power *= 0.62 + 0.24 * sin(_NeonTime * 1.7 + phase) +
                      0.14 * sin(_NeonTime * 4.1 + 2.0 * phase);
    if (life > 0.95)
        lamp.power *= 0.70 + 0.30 * sin(_NeonTime * (1.2 + 2.0 * level) + phase);
    if (lamp.dark) lamp.power = 0.02;
    return lamp;
}

// ---- Tracing -----------------------------------------------------------------

// A line of half width w, seen from d away from its middle.
float NeonStroke(float d, float w)
{
    return exp(-NeonSq(d / w));
}

// The nearest hit of a ray with a box, if it is nearer than best.
bool NeonRayBox(float3 o, float3 r, float3 lo, float3 hi, inout float best, inout float3 normal)
{
    float3 tiny = step(abs(r), float3(1e-5, 1e-5, 1e-5));
    float3 safe = lerp(r, float3(1e-5, 1e-5, 1e-5), tiny);
    float3 t0 = (lo - o) / safe;
    float3 t1 = (hi - o) / safe;
    float3 tn = min(t0, t1);
    float3 tf = max(t0, t1);
    float tNear = max(tn.x, max(tn.y, tn.z));
    float tFar = min(tf.x, min(tf.y, tf.z));
    if (tNear > tFar || tNear < 0.0 || tNear >= best) return false;
    best = tNear;
    if (tn.x >= tn.y && tn.x >= tn.z) normal = float3(safe.x > 0.0 ? -1.0 : 1.0, 0.0, 0.0);
    else if (tn.y >= tn.z) normal = float3(0.0, safe.y > 0.0 ? -1.0 : 1.0, 0.0);
    else normal = float3(0.0, 0.0, safe.z > 0.0 ? -1.0 : 1.0);
    return true;
}

// ---- A room --------------------------------------------------------------------
// local: the point on the opening, metres from the bay's lower left corner.
// bay: the bay's width and its storey's height. depth: how far back the room goes.
// r: the view ray, x along the wall, y up, z into the building.
// seenFrom: metres from the eye to the opening. grain: the size of a pixel one
// metre away. gains: see NeonBehindBricks. The lamp's power already has its gain.
//
// Every room has a door in its back wall and a lamp hanging from its ceiling.
// What else stands in it makes it a living room, a bedroom or a kitchen. It is
// laid out with the door on the left, and half of the rooms are mirrored.
float3 NeonRoom(float2 local, float2 bay, float depth, float3 r, uint room, NeonRoomLamp lampLight,
                float3 part, float3 accent, float seenFrom, float grain, float3 gains)
{
    uint a = NeonHash(room ^ 0x2c1b3c6du);
    uint b = NeonHash(a);
    uint c = NeonHash(b);

    float3 lo = float3(NeonPostHalf, NeonSlabHalf, 0.0);
    float3 hi = float3(bay.x - NeonPostHalf, bay.y - NeonSlabHalf, depth);
    float3 size = hi - lo;

    // The cut end of a floor, or of the wall between two rooms.
    float2 inOpening = min(local - lo.xy, hi.xy - local);
    float rim = min(inOpening.x, inOpening.y);
    float3 outline = part * (0.75 * gains.x * NeonStroke(rim, 0.010 + 1.5 * grain * seenFrom));
    if (rim < 0.0)
        return float3(0.010, 0.010, 0.012) + lampLight.color * (lampLight.power * 0.015) + outline;

    float3 o = float3(local, 0.0);
    if (NeonByte(a, 1) < 0.5)
    {
        o.x = lo.x + hi.x - o.x;
        r.x = -r.x;
    }

    // The room itself.
    float3 ahead = step(0.0, r);
    float3 exits = (lerp(lo, hi, ahead) - o) / (r + lerp(-1e-4, 1e-4, ahead));
    float best = min(exits.x, min(exits.y, exits.z));
    float3 n = float3(0.0, 0.0, -1.0);
    if (exits.x <= exits.y && exits.x <= exits.z) n = float3(r.x > 0.0 ? -1.0 : 1.0, 0.0, 0.0);
    else if (exits.y <= exits.z) n = float3(0.0, r.y > 0.0 ? -1.0 : 1.0, 0.0);
    int what = 0;

    float pick = NeonByte(a, 0);
    int kind = pick < 0.45 ? 0 : (pick < 0.75 ? 1 : 2);     // living room, bedroom, kitchen

    // The back wall: the door, 0.85 wide, and then room for one long thing.
    float doorX = lo.x + 0.22;
    float zoneFrom = lo.x + 1.30;
    float zoneTo = hi.x - 0.15;
    float zone = zoneTo - zoneFrom;
    float back = hi.z;

    // The long thing against the back wall (a sofa, a bed, a counter), what
    // rises behind or over it (its back, a headboard, cupboards), and the tall
    // thing (shelves, a wardrobe, a fridge).
    float wide;
    float left;
    float3 lowLo, lowHi, backLo, backHi, tallLo, tallHi;
    float tallFrom = 0.45 + max(size.z - 2.75, 0.0) * NeonByte(c, 0);
    if (kind == 0)
    {
        wide = min(1.4 + 0.9 * NeonByte(b, 0), zone);
        left = zoneFrom + (zone - wide) * NeonByte(b, 1);
        lowLo = float3(left, lo.y, back - 0.95);
        lowHi = float3(left + wide, lo.y + 0.42, back - 0.05);
        backLo = float3(left, lo.y, back - 0.30);
        backHi = float3(left + wide, lo.y + 0.86, back - 0.05);
        tallLo = float3(lo.x, lo.y, tallFrom);
        tallHi = float3(lo.x + 0.40, lo.y + 1.90, tallFrom + 1.2);
    }
    else if (kind == 1)
    {
        // A double bed where the small table beside it still clears the door.
        wide = NeonByte(b, 0) < 0.5 && zone >= 1.85 ? 1.5 : 1.0;
        left = zoneTo - wide;
        lowLo = float3(left, lo.y, back - 2.05);
        lowHi = float3(left + wide, lo.y + 0.48, back - 0.05);
        backLo = float3(left - 0.04, lo.y, back - 0.11);
        backHi = float3(left + wide + 0.04, lo.y + 1.00, back - 0.03);
        tallLo = float3(lo.x, lo.y, tallFrom);
        tallHi = float3(lo.x + 0.60, lo.y + 2.10, tallFrom + 1.2);
    }
    else
    {
        wide = zone - 0.70;
        left = zoneFrom;
        lowLo = float3(left, lo.y, back - 0.62);
        lowHi = float3(left + wide, lo.y + 0.90, back - 0.03);
        backLo = float3(left, lo.y + 1.45, back - 0.37);
        backHi = float3(left + wide, lo.y + 2.15, back - 0.03);
        tallLo = float3(zoneTo - 0.65, lo.y, back - 0.68);
        tallHi = float3(zoneTo, lo.y + 1.85, back - 0.03);
    }
    if (NeonRayBox(o, r, lowLo, lowHi, best, n)) what = 1;
    if (NeonRayBox(o, r, backLo, backHi, best, n)) what = 2;
    if (NeonRayBox(o, r, tallLo, tallHi, best, n)) what = 3;

    // A table in the middle of the room and its leg, or beside the bed a
    // small table with a lamp on it.
    float2 middle = float2(lo.x + size.x * (0.40 + 0.22 * NeonByte(c, 1)), size.z * 0.42);
    float3 nightLamp = float3(left - 0.29, lo.y + 0.65, back - 0.28);
    if (kind == 1)
    {
        middle = float2(lo.x + 0.5 * size.x, size.z * 0.45);
        if (NeonRayBox(o, r, float3(left - 0.50, lo.y, back - 0.50),
                       float3(left - 0.08, lo.y + 0.50, back - 0.05), best, n)) what = 4;
        if (NeonRayBox(o, r, nightLamp - float3(0.09, 0.15, 0.09),
                       nightLamp + float3(0.09, 0.15, 0.09), best, n)) what = 5;
    }
    else
    {
        if (NeonRayBox(o, r, float3(middle.x - 0.60, lo.y + 0.70, middle.y - 0.40),
                       float3(middle.x + 0.60, lo.y + 0.76, middle.y + 0.40), best, n)) what = 4;
        if (NeonRayBox(o, r, float3(middle.x - 0.07, lo.y, middle.y - 0.07),
                       float3(middle.x + 0.07, lo.y + 0.70, middle.y + 0.07), best, n)) what = 4;
    }

    // The lamp hangs over the table, or over the middle of the bedroom.
    float3 lamp = float3(middle.x, lo.y + min(size.y - 0.62, 2.10), middle.y);
    if (NeonRayBox(o, r, lamp - float3(0.20, 0.07, 0.20), lamp + float3(0.20, 0.07, 0.20),
                   best, n)) what = 6;
    if (NeonRayBox(o, r, float3(lamp.x - 0.012, lamp.y + 0.07, lamp.z - 0.012),
                   float3(lamp.x + 0.012, hi.y, lamp.z + 0.012), best, n)) what = 7;

    float3 p = o + r * best;
    float seen = seenFrom + best;
    float fine = 0.004 + 1.1 * grain * seen;
    bool lit = !lampLight.dark && !lampLight.screen;
    float3 wood = float3(0.24, 0.16, 0.10);
    float3 albedo = float3(0.5, 0.5, 0.5);
    float3 glow = float3(0.0, 0.0, 0.0);
    float shade = 1.0;
    if (what == 0)
    {
        float3 toWalls = min(p - lo, hi - p);
        float toBack = back - p.z;
        if (n.y > 0.5)
        {
            if (kind == 2)
            {
                // Tiles, in two greys.
                float2 tile = float2(p.x, p.z) / 0.30;
                float2 joint = (0.5 - abs(frac(tile) - 0.5)) * 0.30;
                float check = frac(0.5 * (floor(tile.x) + floor(tile.y))) < 0.25 ? 0.80 : 1.0;
                albedo = float3(0.34, 0.35, 0.36) * check *
                         (1.0 - 0.5 * NeonStroke(min(joint.x, joint.y), fine));
            }
            else
            {
                // Boards running into the room.
                float board = p.x / 0.22;
                float joint = (0.5 - abs(frac(board) - 0.5)) * 0.22;
                float tint = 0.85 + 0.30 * NeonByte(NeonHash((uint)(int)floor(board) + c), 0);
                albedo = float3(0.30, 0.19, 0.11) * tint * (1.0 - 0.5 * NeonStroke(joint, fine));
                // A rug under the table, or at the foot of the bed.
                float2 rugAt = kind == 1 ? float2(left + 0.5 * wide, back - 2.75) : middle;
                float2 onRug = abs(float2(p.x, p.z) - rugAt) - float2(0.95, 0.72);
                float rug = max(onRug.x, onRug.y);
                if (rug < 0.0)
                    albedo = lerp(accent, float3(0.5, 0.5, 0.5), 0.45) *
                             (0.42 - 0.16 * NeonStroke(rug + 0.10, 0.02 + fine));
            }
            shade = saturate(0.55 + 1.4 * min(min(toWalls.x, toBack), 0.4));
        }
        else if (n.y < -0.5)
        {
            albedo = float3(0.62, 0.62, 0.60);
            shade = saturate(0.6 + 1.2 * min(min(toWalls.x, toBack), 0.4));
        }
        else
        {
            // Paint over a skirting board.
            float3 paint = lerp(float3(0.58, 0.52, 0.42), float3(0.40, 0.50, 0.56), NeonByte(c, 2));
            paint = lerp(paint, accent * 0.45 + 0.18, NeonByte(c, 3) > 0.7 ? 0.35 : 0.0);
            float height = p.y - lo.y;
            albedo = height < 0.10 ? float3(0.16, 0.14, 0.12) : paint;
            shade = saturate(0.55 + 1.3 * min(min(toWalls.y, abs(n.x) > 0.5 ? toBack : toWalls.x), 0.4));
            if (n.z < -0.5)
            {
                // The door, in its frame.
                float2 onDoor = float2(abs(p.x - doorX - 0.425) - 0.425, height - 2.05);
                float door = max(onDoor.x, onDoor.y);
                if (door < 0.06) albedo = float3(0.34, 0.30, 0.24);
                if (door < 0.0)
                    albedo = float3(0.20, 0.13, 0.08) *
                             (1.0 - 0.35 * NeonStroke(min(-door, 0.3) - 0.12, 0.012 + fine));
                if (kind == 2)
                {
                    // Tiles between the counter and the cupboards.
                    if (p.x > left && p.x < left + wide && height > 0.90 && height < 1.45)
                    {
                        float2 tile = float2(p.x, height) / 0.15;
                        float2 joint = (0.5 - abs(frac(tile) - 0.5)) * 0.15;
                        albedo = float3(0.66, 0.67, 0.64) *
                                 (1.0 - 0.35 * NeonStroke(min(joint.x, joint.y), fine));
                    }
                }
                else
                {
                    // A picture over the sofa, or over the bed.
                    float2 onPicture = abs(float2(p.x - left - 0.5 * wide, height - 1.62)) -
                                       float2(0.34, 0.24);
                    float picture = max(onPicture.x, onPicture.y);
                    if (picture < 0.035) albedo = float3(0.10, 0.08, 0.06);
                    if (picture < 0.0)
                        albedo = lerp(accent, part, 0.5 + 0.5 * sin(9.0 * p.x + 5.0 * p.y)) * 0.55 + 0.08;
                }
            }
        }
    }
    else if (what == 1)
    {
        if (kind == 0)
        {
            albedo = lerp(accent, float3(0.40, 0.40, 0.46), 0.5) * (n.y > 0.5 ? 0.50 : 0.36);
        }
        else if (kind == 1)
        {
            // Sheets at the head of the bed, and a blanket over the rest of it.
            float3 blanket = lerp(accent, float3(0.36, 0.36, 0.42), 0.5) * 0.48;
            float tucked = saturate((back - 0.70 - p.z) / (0.02 + fine));
            albedo = n.y > 0.5 ? lerp(float3(0.60, 0.58, 0.54), blanket, tucked) : blanket * 0.8;
        }
        else
        {
            // Doors under a worktop.
            float seam = (0.5 - abs(frac((p.x - left) / 0.6) - 0.5)) * 0.6;
            float3 front = lerp(float3(0.30, 0.32, 0.34), accent * 0.30 + 0.12, NeonByte(b, 2));
            albedo = n.y > 0.5 ? float3(0.52, 0.51, 0.49)
                               : front * (1.0 - 0.45 * NeonStroke(seam, 0.008 + fine));
            if (n.y < 0.5 && p.y > lowHi.y - 0.04) albedo = float3(0.52, 0.51, 0.49);
        }
    }
    else if (what == 2)
    {
        if (kind == 0)
        {
            albedo = lerp(accent, float3(0.40, 0.40, 0.46), 0.5) * 0.36;
        }
        else if (kind == 1)
        {
            albedo = float3(0.20, 0.13, 0.08);
        }
        else
        {
            float seam = (0.5 - abs(frac((p.x - left) / 0.6) - 0.5)) * 0.6;
            albedo = lerp(float3(0.30, 0.32, 0.34), accent * 0.30 + 0.12, NeonByte(b, 2)) *
                     (1.0 - 0.45 * NeonStroke(seam, 0.008 + fine));
        }
    }
    else if (what == 3)
    {
        if (kind == 0)
        {
            albedo = float3(0.17, 0.11, 0.07);
            if (abs(n.x) > 0.5)
            {
                // Rows of books.
                float shelf = (p.y - lo.y) / 0.38;
                float inRow = frac(shelf);
                float book = floor((p.z - tallFrom) / 0.06);
                uint spine = NeonHash((uint)(int)book * 31u + (uint)(int)floor(shelf) * 977u + c);
                float tall = 0.55 + 0.35 * NeonByte(spine, 1);
                if (inRow > 0.10 && inRow < 0.10 + tall && NeonByte(spine, 2) > 0.12)
                    albedo = lerp(float3(0.45, 0.36, 0.26),
                                  _Palette[(int)(NeonByte(spine, 0) * 5.99)].rgb, 0.55) *
                             (0.30 + 0.30 * NeonByte(spine, 3));
            }
        }
        else if (kind == 1)
        {
            // A wardrobe with two doors.
            float seam = abs(p.z - tallFrom - 0.6);
            albedo = float3(0.30, 0.21, 0.14) *
                     (abs(n.x) > 0.5 ? 1.0 - 0.5 * NeonStroke(seam, 0.008 + fine) : 0.85);
        }
        else
        {
            // A fridge: a door over a drawer.
            float seam = abs(p.y - lo.y - 0.62);
            albedo = float3(0.60, 0.62, 0.64) *
                     (n.z < -0.5 ? 1.0 - 0.5 * NeonStroke(seam, 0.008 + fine) : 0.85);
        }
    }
    else if (what == 4)
    {
        albedo = wood;
    }
    else if (what == 5)
    {
        // The lamp beside the bed is on when the room's is.
        albedo = float3(0.30, 0.26, 0.20);
        if (lit) glow = float3(1.0, 0.62, 0.30) * 1.5;
    }
    else if (what == 6)
    {
        albedo = float3(0.0, 0.0, 0.0);
        glow = lampLight.color * (lit ? 2.6 : 0.05);
    }
    else
    {
        albedo = float3(0.02, 0.02, 0.02);
    }

    float3 light;
    if (lampLight.screen)
    {
        // Nobody put the light on, but a screen is running, somewhere by the
        // wall that is gone.
        float3 toScreen = float3(lo.x + 0.5 * size.x, lo.y + 1.0, 0.35) - p;
        float s2 = dot(toScreen, toScreen);
        light = lampLight.color *
                (lampLight.power * 0.9 * saturate(0.25 + 0.75 * dot(n, toScreen * rsqrt(s2 + 1e-4))) /
                 (1.0 + 0.12 * s2));
    }
    else
    {
        // One lamp lights the room.
        float3 toLamp = lamp - p;
        float d2 = dot(toLamp, toLamp);
        float facing = saturate(dot(n, toLamp * rsqrt(d2 + 1e-4)));
        light = lampLight.color *
                (lampLight.power * 2.0 * shade * (0.30 + 0.70 * facing) / (1.0 + 0.30 * d2));
        if (kind == 1 && lit)
        {
            float3 toNight = nightLamp - p;
            float n2 = dot(toNight, toNight);
            light += float3(1.0, 0.62, 0.30) *
                     (0.30 * saturate(0.3 + 0.7 * dot(n, toNight * rsqrt(n2 + 1e-4))) / (1.0 + 2.5 * n2));
        }
    }
    // What comes in through the hole is the glow of the wall's own lines. A
    // room with nothing on has no other light.
    light += part * (0.095 * gains.z * exp(-p.z / 5.0) * (0.55 - 0.45 * n.z));
    return albedo * light + glow * gains.y + outline;
}

// ---- The frame -----------------------------------------------------------------

// What the work lamp behind a bay of the street storey gives.
NeonRoomLamp NeonFrameLamp(float3 partMin, float cell, int side, float3 accent)
{
    return NeonRoomLight(NeonRoomHash(partMin, float2(cell, 0.0), side), accent);
}

// face: metres along the face, and above the street. bay: the distance from one
// post to the next and the height of the storey. count: how many bays the face
// has. deep: how far it is to the wall on the other side. side: which of the
// part's walls this is. gains: see NeonBehindBricks.
//
// Posts stand on a grid, beams run from post to post under the floor above, and
// nothing of it is closed in. The grid is the same through whichever wall it is
// seen: its rows are the bays of the walls round the corner. A lamp hangs behind
// the middle of every bay of all four walls. Those of this wall light what is
// near them. Those of the other three are far off and only glow.
float3 NeonFrame(float2 face, float2 bay, float count, float deep, float3 r, float3 partMin, int side,
                 float3 part, float3 accent, float seenFrom, float grain, float3 gains)
{
    float3 o = float3(face, 0.0);
    float y0 = NeonSlabHalf;
    float y1 = bay.y - NeonSlabHalf;
    float3 body = float3(0.014, 0.015, 0.018);

    // The front of a post, or the cut end of a floor.
    float postD = abs(frac(o.x / bay.x + 0.5) - 0.5) * bay.x;
    float slabD = min(o.y, bay.y - o.y);
    if (postD < NeonPostHalf || slabD < NeonSlabHalf)
    {
        float e0 = min(postD < NeonPostHalf ? NeonPostHalf - postD : 1e4,
                       slabD < NeonSlabHalf ? NeonSlabHalf - slabD : 1e4);
        return body + part * (gains.x * (NeonStroke(e0, 0.012 + 1.5 * grain * seenFrom) +
                                         0.04 * exp(-e0 / 0.10)));
    }

    float rows = max(1.0, floor(deep / NeonBayWidth + 0.5));
    float gridZ = deep / rows;
    float lastPost = deep - 2.0 * NeonPostHalf;

    // The wall on the other side, the floor and the underside of the floor above.
    float best = (deep - o.z) / r.z;
    float3 n = float3(0.0, 0.0, -1.0);
    int what = 0;
    float ty = r.y > 0.0 ? (y1 - o.y) / max(r.y, 1e-5) : (y0 - o.y) / min(r.y, -1e-5);
    if (ty < best)
    {
        best = ty;
        n = float3(0.0, r.y > 0.0 ? -1.0 : 1.0, 0.0);
        what = 1;
    }

    // Row after row of posts, each row with the beam it carries.
    for (int k = 0; k <= 5; k++)
    {
        if ((float)k <= rows)
        {
            float zLo = clamp((float)k * gridZ - NeonPostHalf, 0.0, lastPost);
            float zHi = zLo + 2.0 * NeonPostHalf;
            float tk = (zLo + NeonPostHalf - o.z) / r.z;
            float axis = floor((o.x + r.x * tk) / bay.x + 0.5) * bay.x;
            if (NeonRayBox(o, r, float3(axis - NeonPostHalf, y0, zLo),
                           float3(axis + NeonPostHalf, y1, zHi), best, n)) what = 2;
            if (NeonRayBox(o, r, float3(-1e4, y1 - NeonBeamDeep, zLo + 0.02),
                           float3(1e4, y1, zHi - 0.02), best, n)) what = 3;
        }
    }
    // The beams that run into the building.
    float stepX = r.x > 0.0 ? 1.0 : -1.0;
    float first = (r.x > 0.0 ? ceil(o.x / bay.x) : floor(o.x / bay.x)) * bay.x;
    for (int j = 0; j < 3; j++)
    {
        float axis = first + stepX * (float)j * bay.x;
        if (NeonRayBox(o, r, float3(axis - 0.12, y1 - NeonBeamDeep, 0.0),
                       float3(axis + 0.12, y1, deep), best, n)) what = 4;
    }

    // The lamps. A ray passes the row behind this wall, the row behind the
    // wall on the other side and one of the two rows along the sides, each
    // at one lamp.
    float3 shade = float3(0.10, 0.07, 0.10);
    float lampY = y1 - NeonBeamDeep - 0.34;
    int lampSide = side;
    float lampCell = clamp(floor((o.x + r.x * (NeonLampBack / r.z)) / bay.x), 0.0, count - 1.0);
    float3 lampAt = float3((lampCell + 0.5) * bay.x, lampY, NeonLampBack);
    if (NeonRayBox(o, r, lampAt - shade, lampAt + shade, best, n)) what = 5;
    if (NeonRayBox(o, r, float3(lampAt.x - 0.012, lampY + shade.y, NeonLampBack - 0.012),
                   float3(lampAt.x + 0.012, y1, NeonLampBack + 0.012), best, n)) what = 6;

    float farCell = clamp(floor((o.x + r.x * ((deep - NeonLampBack) / r.z)) / bay.x), 0.0, count - 1.0);
    float3 farAt = float3((farCell + 0.5) * bay.x, lampY, deep - NeonLampBack);
    if (NeonRayBox(o, r, farAt - shade, farAt + shade, best, n))
    {
        what = 5;
        lampSide = side ^ 1;
        lampCell = farCell;
    }

    float sideX = r.x > 0.0 ? count * bay.x - NeonLampBack : NeonLampBack;
    float toSide = (sideX - o.x) / (abs(r.x) > 1e-5 ? r.x : 1e-5);
    float sideRow = clamp(floor(r.z * toSide / gridZ), 0.0, rows - 1.0);
    float3 sideAt = float3(sideX, lampY, (sideRow + 0.5) * gridZ);
    if (toSide > 0.0 && NeonRayBox(o, r, sideAt - shade, sideAt + shade, best, n))
    {
        what = 5;
        // A wall round the corner counts its bays from the corner of the
        // part. That is this wall's end of the row only if this wall is the
        // first of its pair.
        lampSide = (side < 2 ? 2 : 0) + (r.x > 0.0 ? 1 : 0);
        lampCell = (side & 1) != 0 ? rows - 1.0 - sideRow : sideRow;
    }

    float3 p = o + r * best;
    float fade = exp(-p.z / 10.0);
    float lineWidth = 0.012 + 1.5 * grain * (seenFrom + best);
    float e = 1e4;
    float faint = 0.0;
    float concrete = 0.15;
    float3 glow = float3(0.0, 0.0, 0.0);
    float row = clamp(floor(p.z / gridZ + 0.5), 0.0, rows);
    float rowMiddle = clamp(row * gridZ - NeonPostHalf, 0.0, lastPost) + NeonPostHalf;
    if (what == 1)
    {
        float dz = abs(p.z - rowMiddle);
        float dx = abs(frac(p.x / bay.x + 0.5) - 0.5) * bay.x;
        e = min(dz, dx);
        // Joists under a floor, boards on top of it.
        faint = 0.15 * NeonStroke(abs(frac(p.x + 0.5) - 0.5), lineWidth);
        concrete = n.y > 0.0 ? 0.20 : 0.12;
    }
    else if (what == 2)
    {
        float axis = floor(p.x / bay.x + 0.5) * bay.x;
        e = abs(n.x) > 0.5 ? NeonPostHalf - abs(p.z - rowMiddle) : NeonPostHalf - abs(p.x - axis);
    }
    else if (what == 3)
    {
        e = n.y < -0.5 ? 0.12 - abs(p.z - rowMiddle) : p.y - (y1 - NeonBeamDeep);
    }
    else if (what == 4)
    {
        float axis = floor(p.x / bay.x + 0.5) * bay.x;
        e = n.y < -0.5 ? 0.12 - abs(p.x - axis) : p.y - (y1 - NeonBeamDeep);
    }
    else if (what == 5)
    {
        NeonRoomLamp hung = NeonFrameLamp(partMin, lampCell, lampSide, accent);
        glow = hung.color * ((hung.dark ? 0.04 : 1.2 + 1.6 * hung.power) * gains.y);
        concrete = 0.0;
    }
    else if (what == 6)
    {
        concrete = 0.02;
    }
    else
    {
        // The far wall from behind: only its joints, faintly.
        float joint = min(abs(frac(p.y + 0.5) - 0.5), abs(frac(p.x * 0.5 + 0.5) - 0.5) * 2.0);
        faint = 0.24 * NeonStroke(joint, lineWidth);
    }
    e = max(e, 0.0);

    // The lamp of the bay the point is in and the one next to it. No lamp
    // reaches further than from one bay to the next.
    float inBay = p.x / bay.x;
    float own = clamp(floor(inBay), 0.0, count - 1.0);
    float next = clamp(own + (inBay - own > 0.5 ? 1.0 : -1.0), 0.0, count - 1.0);
    float3 lit = float3(0.0, 0.0, 0.0);
    for (int l = 0; l < 2; l++)
    {
        float cell = l == 0 ? own : next;
        if (l == 0 || next != own)
        {
            NeonRoomLamp hung = NeonFrameLamp(partMin, cell, side, accent);
            float3 toLamp = float3((cell + 0.5) * bay.x, lampY, NeonLampBack) - p;
            float d2 = dot(toLamp, toLamp);
            float reach = NeonSq(saturate(1.0 - d2 / NeonSq(bay.x)));
            float facing = saturate(dot(n, toLamp * rsqrt(d2 + 1e-4)));
            lit += hung.color * (hung.power * gains.y * 4.0 * reach * (0.30 + 0.70 * facing) /
                                 (1.0 + 0.35 * d2));
        }
    }

    float lines = what >= 5 ? 0.0 : NeonStroke(e, lineWidth) + faint + 0.04 * exp(-e / 0.10);
    return (body + lit * concrete + part * (lines * gains.x) + glow) * fade;
}

// ---- The back of a hole ----------------------------------------------------------
// What a point on the face of the box behind a part's bricks shows.
// face: metres along that face from its start, and above the part's base.
// faceSize: the length of the face and the height of the part. deep: the size
// of the box at right angles to the face. r: the view ray, x along the face,
// y up, z into the building. pixel: the size of a pixel on the face.
// gains: what the look's settings make of the three kinds of light in there.
// x for the lines, which glow as the edges of the building do. y for the lamps,
// which are as bright as the windows. z for what the surfaces pick up of the
// glow of the wall round the hole.
float3 NeonBehindBricks(float2 face, float2 faceSize, float deep, float3 r, float3 partMin, int side,
                        float3 part, float3 accent, float seenFrom, float pixel, float3 gains)
{
    NeonBay bay = NeonBayAt(face.x, face.y, faceSize.x, faceSize.y, partMin.y < 0.5);
    float grain = 2.0 / (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y);
    // Too small to make anything out in, a bay is an even glow.
    float detail = 1.0 - smoothstep(0.04, 0.14, pixel);

    uint room = NeonRoomHash(partMin, bay.cell, side);
    NeonRoomLamp lampLight = NeonRoomLight(room, accent);
    lampLight.power *= gains.y;
    float3 shown;
    if (bay.ground)
    {
        shown = float3(0.012, 0.013, 0.016) + part * (0.05 * gains.x) +
                lampLight.color * (lampLight.power * 0.02);
        if (detail > 0.0)
            shown = lerp(shown, NeonFrame(float2(face.x, bay.local.y), bay.size, bay.count, deep, r,
                                          partMin, side, part, accent, seenFrom, grain, gains),
                          detail);
    }
    else
    {
        shown = lampLight.color * (lampLight.power * 0.24) + part * (0.02 * gains.z);
        if (detail > 0.0)
        {
            float depth = min(clamp(0.5 * deep, 2.6, 4.6), deep - 0.3);
            shown = lerp(shown, NeonRoom(bay.local, bay.size, depth, r, room, lampLight, part, accent,
                                         seenFrom, grain, gains), detail);
        }
    }
    return shown;
}

// The light behind the bricks on the sides of the hole it shows through.
// inPart: the point, from the part's minimum corner. reach: 0 at the wall's
// surface, 1 where the hole ends. gains: see NeonBehindBricks.
float3 NeonHoleSpill(float3 inPart, float3 partSize, float3 partMin, float3 part, float3 accent,
                     float reach, float3 gains)
{
    float3 fromBounds = min(inPart, partSize - inPart);
    bool alongZ = fromBounds.x < fromBounds.z;
    float across = alongZ ? inPart.x : inPart.z;
    float span = alongZ ? partSize.x : partSize.z;
    int side = (alongZ ? 2 : 0) + (across > 0.5 * span ? 1 : 0);
    NeonBay bay = NeonBayAt((alongZ ? inPart.z : inPart.x) - 1.0, inPart.y,
                            (alongZ ? partSize.z : partSize.x) - 2.0, partSize.y, partMin.y < 0.5);
    NeonRoomLamp lampLight = NeonRoomLight(NeonRoomHash(partMin, bay.cell, side), accent);
    // The lamps of the frame hang further back than a room's, and its lines
    // shine out as well.
    float share = bay.ground ? 0.05 : 0.14;
    return lampLight.color * (lampLight.power * gains.y * share * reach * reach) +
           part * (bay.ground ? 0.02 * gains.x * reach : 0.0);
}

#endif
