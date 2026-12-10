using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace NeonCity
{
    /// <summary>
    /// Dresses the city above street level: signs, light strips, holograms,
    /// rooftop beacons and air traffic. Registers their light with
    /// NeonCityLights and publishes the glow map (_NeonGlowMap).
    /// Everything is placed once from the city layout with its own hash-based
    /// random numbers, so the same city always gets the same signs.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NeonCitySigns : MonoBehaviour
    {
        /// <summary>One box or card. Matches SignData in NeonSign.shader.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct SignInstance
        {
            public Vector4 CenterKind;  // xyz centre, w kind
            public Vector4 HalfSeed;    // xyz half size (x across the face, y up, z along the facing), w seed
            public Vector4 Facing;      // xy facing direction in xz, z variant, w behaviour
            public Vector4 Look;        // x first hue, y second hue, z emitter level, w phase
            public Vector4 Extra;       // depends on the kind

            public const int Stride = sizeof(float) * 20;
        }

        /// <summary>One vertical wall of a building part.</summary>
        private struct Face
        {
            public int Part;
            public Vector3 Normal;
            public Vector3 Along;
            public Vector3 Origin;      // at street level, where Along starts
            public float Width;
            public float Bottom;
            public float Top;
            public bool Street;         // seen from a street, rather than hidden in an alley
            public bool Lot;            // seen across an empty lot

            public Vector3 Point(float along, float height, float outward)
            {
                return Origin + Along * along + Normal * outward + Vector3.up * height;
            }
        }

        private struct Building
        {
            public int First;
            public int Last;
            public float Height;
        }

        /// <summary>
        /// Random numbers from a hash chain. Independent of the world's
        /// generator, which bricks are still drawn from while the game runs.
        /// </summary>
        private struct Dice
        {
            private uint state;

            public Dice(uint seed)
            {
                state = Hash(seed ^ 0x9e3779b9u);
            }

            public uint Bits()
            {
                state = Hash(state + 0x6d2b79f5u);
                return state;
            }

            public float Next()
            {
                return (Bits() >> 8) * (1f / 16777216f);
            }

            public float Range(float min, float max)
            {
                return min + (max - min) * Next();
            }

            /// <summary>A seed small enough to survive the trip through a float.</summary>
            public float Seed()
            {
                return Bits() >> 9;
            }
        }

        // Instance kinds. Keep in step with NeonSign.shader.
        private const int KindBlade = 0;
        private const int KindBoard = 1;
        private const int KindStrip = 2;
        private const int KindCase = 3;
        private const int KindLamp = 4;
        private const int KindHalo = 5;
        private const int KindHolo = 6;
        private const int KindFlare = 7;

        // Hue indices past the six palette entries, resolved by SignHue in the shader.
        private const int HueAmber = 6;
        private const int HueBeaconRed = 7;
        private const int HueIce = 8;

        // Changing this reshuffles the signage without touching the city.
        private const uint LayoutSeed = 0x44A3u;

        // Nothing hangs lower than this: the highest brick the player can
        // reach ends at 8 m (eye 1.7 m plus a reach of 5.5 m, rounded up to a course).
        private const float MinClearance = 8.5f;
        // Solid parts start a little higher, so their halo has room above the limit.
        private const float SignFloor = 8.6f;

        // A wall counts as facing a street when the street starts no further
        // than this in front of it. Upper tiers are set back by 2 to 12 m.
        private const float MaxStreetGap = 12.5f;
        // Further back it still counts if nothing is built in between: the
        // wall then looks out over an empty lot.
        private const float MaxLotGap = 38f;
        private const float ViewReach = 14f;

        private const float BladeThickness = 0.25f;
        private const float BoardDepth = 0.3f;
        private const float StripDepth = 0.14f;

        // Blades hang in slots this far apart along a street wall.
        private const float BladeSpacing = 9f;

        // Emitter levels of the brightest strokes, before SignBrightness and
        // NeonGain. With both at their defaults a blade peaks near 7.
        private const float BladeLevel = 4.5f;
        private const float BoardLevel = 3.1f;
        private const float StripLevel = 2.1f;
        private const float HoloLevel = 1.9f;
        private const float BeaconLevel = 9f;

        // Share of a sign's face that is lit, for its halo and its cast light.
        private const float BladeCoverage = 0.3f;
        private const float BoardCoverage = 0.3f;

        // Signs closer together than this, facing the same way, share one
        // light. NeonCityLights shows the 16 nearest, so fewer and stronger
        // lights reach further down the street than one per sign would.
        private const float LightMergeDistance = 8f;
        private const float MaxLightIntensity = 130f;
        private const float MaxLightRange = 20f;

        private const int MaxHolograms = 16;
        private const float HologramSpacing = 58f;

        // Two lanes, one each way, above each of the nine inner streets in
        // both directions. Keep TrafficPerLane in step with TRAFFIC_PER_LANE
        // in NeonSign.shader.
        private const int TrafficLanes = 36;
        private const int TrafficPerLane = 20;

        private const int GlowMapSize = 128;
        private const float GlowReach = 45f;
        // Scales summed sign light to the irradiance the surface shaders
        // expect: a street lined with signs reads about 0.8.
        private const float GlowScale = 1f;

        private static readonly int InstancesId = Shader.PropertyToID("_SignInstances");
        private static readonly int ModeId = Shader.PropertyToID("_SignMode");
        private static readonly int BrightnessId = Shader.PropertyToID("_SignBrightness");
        private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
        private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
        private static readonly int CullId = Shader.PropertyToID("_Cull");

        private static readonly Bounds DrawBounds =
            new Bounds(new Vector3(0f, 100f, 0f), new Vector3(860f, 280f, 860f));

        private NeonCityConfig config;
        private NeonCityWorld world;
        private NeonCityLights lights;
        private NeonCityAtmosphere atmosphere;

        private Mesh cubeMesh;
        private Mesh quadMesh;
        private Material solidMaterial;
        private Material glowMaterial;
        private Texture2D glowMap;

        private ComputeBuffer signSolidBuffer;
        private ComputeBuffer signGlowBuffer;
        private ComputeBuffer beaconSolidBuffer;
        private ComputeBuffer beaconGlowBuffer;
        private ComputeBuffer trafficBuffer;
        private MaterialPropertyBlock signSolidProperties;
        private MaterialPropertyBlock signGlowProperties;
        private MaterialPropertyBlock beaconSolidProperties;
        private MaterialPropertyBlock beaconGlowProperties;
        private MaterialPropertyBlock trafficProperties;
        private int signSolidCount;
        private int signGlowCount;
        private int beaconSolidCount;
        private int beaconGlowCount;
        private bool signsBuilt;
        private bool beaconsBuilt;

        // The box round every sign placed. The signs keep clear of each other
        // by it, and it is kept afterwards for what else has to: see ClearHeight.
        private List<Bounds> occupied;

        // Only alive while the city is being dressed.
        private IReadOnlyList<BuildingPart> parts;
        private Vector4[] palette;
        private List<SignInstance> solids;
        private List<SignInstance> glows;
        private List<NeonLight> signLights;
        private readonly Face[] faces = new Face[4];
        private float pitch;
        private float halfStreet;
        private float density;
        private float lightScale;

        /// <summary>Blades, billboards and strips placed. Zero until the signs are built.</summary>
        public int SignCount { get; private set; }

        /// <summary>Holograms placed.</summary>
        public int HologramCount { get; private set; }

        /// <summary>Lights handed to NeonCityLights.</summary>
        public int LightCount { get; private set; }

        /// <summary>Rooftop warning lamps placed.</summary>
        public int BeaconCount { get; private set; }

        /// <summary>Sign light arriving at street level. See NeonCityAtmosphere.SetGlowMap.</summary>
        public Texture2D GlowMap => glowMap;

        public void Initialize(NeonCityConfig cityConfig, NeonCityWorld cityWorld,
                               NeonCityLights cityLights, NeonCityAtmosphere cityAtmosphere,
                               Camera camera, Shader signShader)
        {
            config = cityConfig;
            world = cityWorld;
            lights = cityLights;
            atmosphere = cityAtmosphere;

            if (signShader == null) signShader = Shader.Find("NeonCity/Sign");
            if (signShader == null)
            {
                Debug.LogError("Neon City: shader 'NeonCity/Sign' was not found. " +
                               "The city will have no signs.");
                PublishGlowMap(null);
                return;
            }

            cubeMesh = CreateUnitCube();
            quadMesh = CreateUnitQuad();

            solidMaterial = new Material(signShader) { hideFlags = HideFlags.HideAndDontSave };
            solidMaterial.SetFloat(SrcBlendId, (float)BlendMode.One);
            solidMaterial.SetFloat(DstBlendId, (float)BlendMode.Zero);
            solidMaterial.SetFloat(ZWriteId, 1f);
            solidMaterial.SetFloat(CullId, (float)CullMode.Back);

            // Halos, holograms and traffic add light to whatever is behind them.
            glowMaterial = new Material(signShader) { hideFlags = HideFlags.HideAndDontSave };
            glowMaterial.SetFloat(SrcBlendId, (float)BlendMode.One);
            glowMaterial.SetFloat(DstBlendId, (float)BlendMode.One);
            glowMaterial.SetFloat(ZWriteId, 0f);
            glowMaterial.SetFloat(CullId, (float)CullMode.Off);
            glowMaterial.renderQueue = (int)RenderQueue.Transparent;

            // Traffic reads nothing from the buffer, but one must be bound.
            trafficBuffer = new ComputeBuffer(1, SignInstance.Stride);
            trafficBuffer.SetData(new SignInstance[1]);
            trafficProperties = new MaterialPropertyBlock();
            trafficProperties.SetBuffer(InstancesId, trafficBuffer);
            trafficProperties.SetFloat(ModeId, 1f);

            if (config.Signs) BuildSigns();
            else PublishGlowMap(null);
            if (config.Beacons) BuildBeacons();
        }

        /// <summary>
        /// The underside of the lowest sign over a patch of ground, which is
        /// given by two opposite corners in x and z. Infinity where nothing
        /// hangs, and while the signs are switched off. A sign is as large
        /// here as the box round it, which for one on a corner is too large.
        /// </summary>
        public float ClearHeight(Vector2 min, Vector2 max)
        {
            float clear = float.PositiveInfinity;
            if (occupied == null || !config.Signs) return clear;

            for (int i = 0; i < occupied.Count; i++)
            {
                Bounds box = occupied[i];
                Vector3 low = box.min;
                Vector3 high = box.max;
                if (low.x < max.x && high.x > min.x && low.z < max.y && high.z > min.y)
                    clear = Mathf.Min(clear, low.y);
            }
            return clear;
        }

        private void OnDestroy()
        {
            signSolidBuffer?.Release();
            signGlowBuffer?.Release();
            beaconSolidBuffer?.Release();
            beaconGlowBuffer?.Release();
            trafficBuffer?.Release();
            Destroy(cubeMesh);
            Destroy(quadMesh);
            Destroy(solidMaterial);
            Destroy(glowMaterial);
            Destroy(glowMap);
        }

        private void LateUpdate()
        {
            if (solidMaterial == null) return;

            // Switched on after the start: dress the city now.
            if (config.Signs && !signsBuilt) BuildSigns();
            if (config.Beacons && !beaconsBuilt) BuildBeacons();

            solidMaterial.SetFloat(BrightnessId, config.SignBrightness);
            glowMaterial.SetFloat(BrightnessId, config.SignBrightness);

            if (config.Signs)
            {
                Draw(solidMaterial, cubeMesh, signSolidProperties, signSolidCount);
                Draw(glowMaterial, quadMesh, signGlowProperties, signGlowCount);
            }
            if (config.Beacons)
            {
                Draw(solidMaterial, cubeMesh, beaconSolidProperties, beaconSolidCount);
                Draw(glowMaterial, quadMesh, beaconGlowProperties, beaconGlowCount);
            }
            if (config.Traffic)
                Draw(glowMaterial, quadMesh, trafficProperties, TrafficLanes * TrafficPerLane);
        }

        /// <summary>
        /// Everything is on the default layer, so it is also drawn into the
        /// street reflection.
        /// </summary>
        private static void Draw(Material material, Mesh mesh, MaterialPropertyBlock properties,
                                 int count)
        {
            if (count <= 0) return;
            RenderParams renderParams = new RenderParams(material)
            {
                layer = 0,
                worldBounds = DrawBounds,
                matProps = properties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderMeshPrimitives(renderParams, mesh, 0, count);
        }

        private ComputeBuffer Upload(List<SignInstance> instances, out MaterialPropertyBlock properties,
                                     out int count)
        {
            count = instances.Count;
            properties = new MaterialPropertyBlock();
            properties.SetFloat(ModeId, 0f);
            if (count == 0) return null;

            ComputeBuffer buffer = new ComputeBuffer(count, SignInstance.Stride);
            buffer.SetData(instances);
            properties.SetBuffer(InstancesId, buffer);
            return buffer;
        }

        // ---- Signs -------------------------------------------------------

        private void BuildSigns()
        {
            signsBuilt = true;
            BeginBuild();
            signLights = new List<NeonLight>(1024);
            occupied = new List<Bounds>(1024);

            List<Building> buildings = FindBuildings();
            foreach (Building building in buildings)
            {
                for (int i = building.First; i <= building.Last; i++)
                    DressPart(i);
            }
            SignCount = occupied.Count;
            PlaceHolograms(buildings);

            signSolidBuffer = Upload(solids, out signSolidProperties, out signSolidCount);
            signGlowBuffer = Upload(glows, out signGlowProperties, out signGlowCount);

            // The glow map takes every sign where it hangs. The lights the
            // surface shaders loop over are thinned out first.
            PublishGlowMap(signLights);
            if (lightScale > 0f)
            {
                List<NeonLight> merged = MergeLights(signLights);
                lights.AddStatic(merged);
                LightCount = merged.Count;
            }

            signLights = null;
            EndBuild();
        }

        private void BeginBuild()
        {
            parts = world.Parts;
            palette = world.Palette;
            pitch = config.BlockPitch;
            halfStreet = config.StreetWidth * 0.5f;
            density = Mathf.Max(0f, config.SignDensity);
            // The shader multiplies emitters by SignBrightness and NeonGain.
            // The light they cast follows, relative to the default gain.
            lightScale = config.SignBrightness * config.NeonGain / 1.6f;
            solids = new List<SignInstance>(2048);
            glows = new List<SignInstance>(1024);
        }

        private void EndBuild()
        {
            parts = null;
            palette = null;
            solids = null;
            glows = null;
        }

        /// <summary>Groups the parts into buildings: a ground part and the tiers stacked on it.</summary>
        private List<Building> FindBuildings()
        {
            List<Building> buildings = new List<Building>();
            int first = -1;
            for (int i = 0; i <= parts.Count; i++)
            {
                bool startsBuilding = i == parts.Count || parts[i].Min.y < 0.01f;
                if (!startsBuilding) continue;
                if (first >= 0)
                {
                    BuildingPart top = parts[i - 1];
                    buildings.Add(new Building
                    {
                        First = first,
                        Last = i - 1,
                        Height = top.Min.y + top.Size.y
                    });
                }
                first = i;
            }
            return buildings;
        }

        private void DressPart(int index)
        {
            BuildingPart part = parts[index];
            bool ground = part.Min.y < 0.01f;
            Vector3 middle = part.Bounds.center;
            float central = Mathf.Clamp01(
                1.15f - new Vector2(middle.x, middle.z).magnitude / 300f);
            int accent = DistrictAccent(middle.x, middle.z);
            Dice dice = new Dice(PartSeed(part));

            for (int side = 0; side < 4; side++)
                faces[side] = MakeFace(index, side);

            // Faces 0 and 1 look along x, faces 2 and 3 along z.
            if (ground)
            {
                for (int corner = 0; corner < 4; corner++)
                {
                    TryCornerBlade(ref faces[corner >> 1], ref faces[2 + (corner & 1)],
                                   part, central, accent, ref dice);
                }
            }

            // Largest first: smaller signs then fit themselves into what is left.
            for (int side = 0; side < 4; side++)
            {
                if (!faces[side].Street) continue;
                TryBoards(ref faces[side], part, ground, central, accent, ref dice);
                if (ground) TryBlades(ref faces[side], part, central, accent, ref dice);
                TryBelts(ref faces[side], part, accent, ref dice);
            }

            TryCrown(part, central, accent, ref dice);
            TryEdges(part, central, accent, ref dice);
        }

        private Face MakeFace(int index, int side)
        {
            BuildingPart part = parts[index];
            Vector3 min = part.Min;
            Vector3 max = part.Min + part.Size;
            Face face = new Face { Part = index, Bottom = min.y, Top = max.y };
            float plane;
            switch (side)
            {
                case 0:
                    face.Normal = Vector3.right;
                    face.Along = Vector3.forward;
                    face.Origin = new Vector3(max.x, 0f, min.z);
                    face.Width = part.Size.z;
                    plane = max.x;
                    break;
                case 1:
                    face.Normal = Vector3.left;
                    face.Along = Vector3.forward;
                    face.Origin = new Vector3(min.x, 0f, min.z);
                    face.Width = part.Size.z;
                    plane = min.x;
                    break;
                case 2:
                    face.Normal = Vector3.forward;
                    face.Along = Vector3.right;
                    face.Origin = new Vector3(min.x, 0f, max.z);
                    face.Width = part.Size.x;
                    plane = max.z;
                    break;
                default:
                    face.Normal = Vector3.back;
                    face.Along = Vector3.right;
                    face.Origin = new Vector3(min.x, 0f, min.z);
                    face.Width = part.Size.x;
                    plane = min.z;
                    break;
            }

            // Street centre lines are BlockPitch apart with the blocks between
            // them. The gap is how far in front of the wall the street starts.
            float inBlock = Mathf.Repeat(plane, pitch);
            float gap = (side & 1) == 0
                ? pitch - halfStreet - inBlock
                : inBlock - halfStreet;
            face.Street = gap > -0.05f && gap <= MaxStreetGap;
            if (gap > MaxStreetGap && gap <= MaxLotGap)
            {
                face.Lot = HasClearView(ref face, 0f, face.Width, face.Bottom, face.Top, gap);
                face.Street = face.Lot;
            }
            return face;
        }

        /// <summary>
        /// The district a point belongs to decides which three palette hues its
        /// signs may use. Districts are two blocks square, so colour changes
        /// from one neighbourhood to the next instead of from sign to sign.
        /// The crossing at the origin lies in the middle of a district.
        /// </summary>
        private int DistrictAccent(float x, float z)
        {
            int blockX = Mathf.FloorToInt(x / pitch);
            int blockZ = Mathf.FloorToInt(z / pitch);
            int districtX = Mathf.FloorToInt((blockX + 1) * 0.5f);
            int districtZ = Mathf.FloorToInt((blockZ + 1) * 0.5f);
            return (int)(Hash(districtX, districtZ, (int)LayoutSeed) % 6u);
        }

        /// <summary>
        /// Picks the two hues of a sign from its district's set: the accent,
        /// its neighbour in the palette and the hue three steps on. A sign never
        /// takes its building's own outline hue, which it would melt into.
        /// </summary>
        private static void PickHues(ref Dice dice, int accent, int hostHue,
                                     out int first, out int second)
        {
            int near = (accent + 1) % 6;
            int far = (accent + 3) % 6;
            float roll = dice.Next();
            first = roll < 0.58f ? accent : roll < 0.80f ? near : roll < 0.92f ? far : HueAmber;
            if (first == hostHue) first = first == accent ? near : accent;

            float otherRoll = dice.Next();
            second = otherRoll < 0.12f ? HueIce : otherRoll < 0.60f ? far : near;
            if (second == first) second = first == accent ? far : accent;
        }

        /// <summary>
        /// How a sign behaves: 0 steady, 1 breathing, 2 one part failing,
        /// 3 chase, 4 swapping its two hues.
        /// </summary>
        private static int PickBehaviour(ref Dice dice)
        {
            float roll = dice.Next();
            return roll < 0.55f ? 0 : roll < 0.70f ? 1 : roll < 0.82f ? 2 : roll < 0.92f ? 3 : 4;
        }

        // ---- Blades ------------------------------------------------------

        /// <summary>A blade standing out diagonally from a corner that looks onto a crossing.</summary>
        private void TryCornerBlade(ref Face faceX, ref Face faceZ, BuildingPart part,
                                    float central, int accent, ref Dice dice)
        {
            Vector3 corner = new Vector3(faceX.Origin.x, 0f, faceZ.Origin.z);
            // The crossing the game starts on always gets its four corner signs.
            bool startCrossing = Mathf.Abs(corner.x) < pitch * 0.5f &&
                                 Mathf.Abs(corner.z) < pitch * 0.5f;
            float chance = (startCrossing ? 1f : 0.35f + 0.45f * central) * density;
            float roll = dice.Next();
            float sizeRoll = dice.Next();
            float liftRoll = dice.Next();
            if (!faceX.Street || !faceZ.Street || roll >= chance) return;

            float limit = Mathf.Min(faceX.Top - 1f, 32f);
            float bottom = SignFloor + (liftRoll < 0.3f ? liftRoll * 6f : 0f);
            float height = Mathf.Min(Mathf.Lerp(6f, 14f, sizeRoll), limit - bottom);
            if (height < 4f) return;
            float projection = Mathf.Min(Mathf.Lerp(1.5f, 2.2f, sizeRoll), 0.5f + height * 0.22f);

            Vector3 outward = (faceX.Normal + faceZ.Normal).normalized;
            // Sunk a hand's width into the corner so no gap shows.
            Vector3 center = corner + outward * (projection * 0.5f - 0.1f) +
                             Vector3.up * (bottom + height * 0.5f);
            Vector2 facing = new Vector2(-outward.z, outward.x);
            AddBlade(center, projection, height, facing, outward, faceX.Part, part.ColorIndex,
                     accent, ref dice);
        }

        /// <summary>
        /// Blades standing out square from a street wall, in slots along it and
        /// clear of its corners. A tall wall may carry one much larger sign too.
        /// </summary>
        private void TryBlades(ref Face face, BuildingPart part, float central, int accent,
                               ref Dice dice)
        {
            float width = face.Width;
            float chance = (0.32f + 0.48f * central) * density;

            // The giant goes up first, so the ordinary blades keep clear of it.
            float giantRoll = dice.Next();
            float giantAlong = dice.Range(0.25f, 0.75f) * width;
            if (width >= 16f && face.Top >= 30f &&
                giantRoll < 0.3f * (0.4f + 0.6f * central) * density)
            {
                TryGiant(ref face, part, giantAlong, accent, ref dice);
            }

            if (width < 13f)
            {
                TryBlade(ref face, part, width * 0.5f, chance, accent, ref dice);
                return;
            }

            const float cornerClearance = 3f;
            float span = width - 2f * cornerClearance;
            int slots = Mathf.Max(1, Mathf.RoundToInt(span / BladeSpacing));
            float step = span / slots;

            // The wall gets its share of blades in whole numbers, spread over
            // the slots at random. Rolling for every slot on its own would
            // leave some walls bare and crowd others.
            int wanted = Mathf.Min(slots, Mathf.FloorToInt(slots * chance + dice.Next()));
            for (int slot = 0; slot < slots; slot++)
            {
                float along = cornerClearance + (slot + dice.Range(0.25f, 0.75f)) * step;
                bool chosen = dice.Next() * (slots - slot) < wanted;
                if (chosen) wanted--;
                TryBlade(ref face, part, along, chosen ? 1f : 0f, accent, ref dice);
            }
        }

        /// <summary>
        /// A sign several storeys tall that reads from far down the street:
        /// a banner of tube letters, or an LED screen with a face on each side.
        /// </summary>
        private void TryGiant(ref Face face, BuildingPart part, float along, int accent,
                              ref Dice dice)
        {
            float sizeRoll = dice.Next();
            float liftRoll = dice.Next();
            bool screen = dice.Next() < 0.5f;

            float bottom = SignFloor + 1.5f + liftRoll * 6f;
            float room = Mathf.Min(face.Top - 1.5f, 46f) - bottom;
            float projection = screen
                ? Mathf.Lerp(3.2f, 4.6f, sizeRoll)
                : Mathf.Lerp(2.4f, 3.2f, sizeRoll);
            float height = screen
                ? projection * Mathf.Lerp(1.7f, 2.4f, liftRoll)
                : Mathf.Lerp(14f, 22f, sizeRoll);
            height = Mathf.Min(height, room);
            if (height < (screen ? projection * 1.3f : 11f)) return;

            Vector3 center = face.Point(along, bottom + height * 0.5f, projection * 0.5f);
            Vector2 facing = new Vector2(face.Along.x, face.Along.z);
            if (screen)
            {
                AddScreen(center, projection, height, facing, face.Normal, face.Part,
                          part.ColorIndex, accent, ref dice);
            }
            else
            {
                AddBlade(center, projection, height, facing, face.Normal, face.Part,
                         part.ColorIndex, accent, ref dice);
            }
        }

        private void TryBlade(ref Face face, BuildingPart part, float along, float chance,
                              int accent, ref Dice dice)
        {
            float roll = dice.Next();
            float classRoll = dice.Next();
            float sizeRoll = dice.Next();
            float liftRoll = dice.Next();
            float stackRoll = dice.Next();
            if (roll >= chance) return;

            // Three size classes, roughly 1 : 3 : 6 in area.
            float projection;
            float height;
            if (classRoll < 0.4f)
            {
                projection = Mathf.Lerp(1.2f, 1.4f, sizeRoll);
                height = Mathf.Lerp(4f, 5.5f, sizeRoll);
            }
            else if (classRoll < 0.8f)
            {
                projection = Mathf.Lerp(1.4f, 1.7f, sizeRoll);
                height = Mathf.Lerp(6.5f, 9.5f, sizeRoll);
            }
            else
            {
                projection = Mathf.Lerp(1.8f, 2.0f, sizeRoll);
                height = Mathf.Lerp(10.5f, 14f, sizeRoll);
            }

            float limit = Mathf.Min(face.Top - 1f, 30f);
            float bottom = SignFloor;
            if (limit - bottom > 14f && liftRoll < 0.3f) bottom += 8f;
            height = Mathf.Min(height, limit - bottom);
            if (height < 3.6f) return;
            projection = Mathf.Min(projection, 0.5f + height * 0.22f);

            Vector3 center = face.Point(along, bottom + height * 0.5f, projection * 0.5f);
            Vector2 facing = new Vector2(face.Along.x, face.Along.z);
            AddBlade(center, projection, height, facing, face.Normal, face.Part, part.ColorIndex,
                     accent, ref dice);

            // Now and then a second, smaller sign hangs above the first.
            float upperBottom = bottom + height + 1.6f;
            float upperHeight = Mathf.Min(Mathf.Lerp(4f, 6.5f, liftRoll), limit - upperBottom);
            if (stackRoll >= 0.3f || upperHeight < 3.6f) return;

            float upperProjection = Mathf.Min(projection, 1.3f);
            center = face.Point(along, upperBottom + upperHeight * 0.5f, upperProjection * 0.5f);
            AddBlade(center, upperProjection, upperHeight, facing, face.Normal, face.Part,
                     part.ColorIndex, accent, ref dice);
        }

        /// <summary>
        /// A double-sided blade. facing is the direction its lit face looks in,
        /// outward the direction it stands out from the building.
        /// </summary>
        private void AddBlade(Vector3 center, float projection, float height, Vector2 facing,
                              Vector3 outward, int host, int hostHue, int accent, ref Dice dice)
        {
            Vector3 half = new Vector3(projection * 0.5f, height * 0.5f, BladeThickness * 0.5f);
            Bounds box = OrientedBounds(center, half, facing);
            int variantRoll = (int)(dice.Bits() % 100u);
            int behaviour = PickBehaviour(ref dice);
            PickHues(ref dice, accent, hostHue, out int hueA, out int hueB);
            float level = BladeLevel * dice.Range(0.8f, 1.15f);
            float seed = dice.Seed();
            float phase = dice.Next();
            if (!IsFree(box, host, 0.7f)) return;

            // 0 tube letters, 1 backlit tiles, 2 two columns, 3 emblem and
            // chevrons. The last needs a tall sign.
            int variant = variantRoll < 40 ? 0 : variantRoll < 68 ? 1 : variantRoll < 84 ? 2 : 3;
            if (variant == 3 && height < 4.4f * projection) variant = 0;

            solids.Add(new SignInstance
            {
                CenterKind = new Vector4(center.x, center.y, center.z, KindBlade),
                HalfSeed = new Vector4(half.x, half.y, half.z, seed),
                Facing = new Vector4(facing.x, facing.y, variant, behaviour),
                Look = new Vector4(hueA, hueB, level, phase)
            });
            AddHalo(center, new Vector2(half.x, half.y), facing, hueA, hueB,
                    level * BladeCoverage, 0f);

            float area = projection * height;
            Vector3 lightPosition = center + outward * (projection * 0.5f + 0.4f) +
                                    Vector3.down * (height * 0.25f);
            AddLight(lightPosition, hueA, Mathf.Min(3.3f * area * level / BladeLevel, 110f), area,
                     outward, 0.35f);
            occupied.Add(box);
        }

        /// <summary>
        /// An LED screen standing out from a wall like a blade, made of two
        /// billboards back to back that show the same programme.
        /// </summary>
        private void AddScreen(Vector3 center, float projection, float height, Vector2 facing,
                               Vector3 outward, int host, int hostHue, int accent, ref Dice dice)
        {
            Vector3 half = new Vector3(projection * 0.5f, height * 0.5f, BoardDepth);
            Bounds box = OrientedBounds(center, half, facing);
            int variant = (int)(dice.Bits() % 6u);
            int behaviour = PickBehaviour(ref dice);
            PickHues(ref dice, accent, hostHue, out int hueA, out int hueB);
            float level = BoardLevel * dice.Range(0.9f, 1.15f);
            float seed = dice.Seed();
            float phase = dice.Next();
            float ledPitch = 0.06f * (2 + (int)(dice.Bits() % 2u));
            if (!IsFree(box, host, 0.7f)) return;

            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 sideFacing = facing * side;
                Vector3 faceCenter = center + new Vector3(sideFacing.x, 0f, sideFacing.y) *
                                     (BoardDepth * 0.5f);
                solids.Add(new SignInstance
                {
                    CenterKind = new Vector4(faceCenter.x, faceCenter.y, faceCenter.z, KindBoard),
                    HalfSeed = new Vector4(half.x, half.y, BoardDepth * 0.5f, seed),
                    Facing = new Vector4(sideFacing.x, sideFacing.y, variant, behaviour),
                    Look = new Vector4(hueA, hueB, level, phase),
                    Extra = new Vector4(ledPitch, 0f, 0f, 0f)
                });
            }
            AddHalo(center, new Vector2(half.x, half.y), facing, hueA, hueB,
                    level * BoardCoverage, 0f);

            float area = projection * height;
            Vector3 lightPosition = center + outward * (projection * 0.5f + 0.4f) +
                                    Vector3.down * (height * 0.25f);
            AddLight(lightPosition, hueA, Mathf.Min(3f * area * level / BoardLevel, 110f), area,
                     outward, 0.35f);
            occupied.Add(box);
        }

        // ---- Billboards --------------------------------------------------

        /// <summary>LED screens flat against a street wall: one, or two side by side on a long wall.</summary>
        private void TryBoards(ref Face face, BuildingPart part, bool ground, float central,
                               int accent, ref Dice dice)
        {
            if (face.Width < 30f)
            {
                TryBoard(ref face, part, ground, central, accent, 0f, face.Width, ref dice);
                return;
            }
            float middle = face.Width * 0.5f;
            TryBoard(ref face, part, ground, central, accent, 0f, middle, ref dice);
            TryBoard(ref face, part, ground, central, accent, middle, face.Width, ref dice);
        }

        /// <summary>A screen on the stretch of wall between from and to, measured along the face.</summary>
        private void TryBoard(ref Face face, BuildingPart part, bool ground, float central,
                              int accent, float from, float to, ref Dice dice)
        {
            // A wall above a lower roof or an empty lot is seen from further
            // away, so it gets the bigger screens, and more of them.
            bool open = !ground || face.Lot;
            float chance = (face.Lot ? 0.5f : ground ? 0.28f : 0.34f) *
                           (0.55f + 0.45f * central) * density;
            float roll = dice.Next();
            float sizeRoll = dice.Next();
            float shapeRoll = dice.Next();
            float alongRoll = dice.Next();
            float liftRoll = dice.Next();
            if (roll >= chance) return;

            float span = to - from;
            float floor = Mathf.Max(SignFloor, face.Bottom + 1.2f);
            float room = face.Top - 1f - floor;
            if (span < 9f || room < 3f) return;

            float width;
            float height;
            if (shapeRoll < 0.3f && room >= 9f)
            {
                // Upright screen.
                width = Mathf.Clamp(span * Mathf.Lerp(0.28f, 0.45f, sizeRoll), 4f, 8f);
                height = Mathf.Min(width * Mathf.Lerp(1.5f, 2.3f, shapeRoll / 0.3f),
                                   Mathf.Min(room, 16f));
            }
            else
            {
                width = Mathf.Clamp(span * Mathf.Lerp(0.42f, 0.78f, sizeRoll), 6f,
                                    Mathf.Min(open ? 18f : 14f, span - 2f));
                height = Mathf.Clamp(width * Mathf.Lerp(0.40f, 0.56f, shapeRoll), 3f,
                                     Mathf.Min(room, open ? 9.5f : 6.5f));
            }

            // Street-level screens hang low where they are seen; those on a
            // tower sit a little way up their tier.
            float spare = room - height;
            float bottom = ground
                ? floor + Mathf.Floor(spare * liftRoll * liftRoll / 4f) * 4f
                : floor + spare * (0.1f + 0.5f * liftRoll);
            float along = Mathf.Lerp(from + 1f + width * 0.5f, to - 1f - width * 0.5f, alongRoll);

            Vector3 center = face.Point(along, bottom + height * 0.5f, BoardDepth * 0.5f);
            Vector3 half = new Vector3(width * 0.5f, height * 0.5f, BoardDepth * 0.5f);
            Vector2 facing = new Vector2(face.Normal.x, face.Normal.z);
            Bounds box = OrientedBounds(center, half, facing);

            int variant = (int)(dice.Bits() % 6u);
            int behaviour = PickBehaviour(ref dice);
            PickHues(ref dice, accent, part.ColorIndex, out int hueA, out int hueB);
            float level = BoardLevel * dice.Range(0.85f, 1.15f);
            float seed = dice.Seed();
            float phase = dice.Next();
            // LED pitch: fine, medium or coarse.
            float ledPitch = 0.06f * (1 + (int)(dice.Bits() % 3u));
            if (!HasClearView(ref face, along - width * 0.5f, along + width * 0.5f,
                              bottom, bottom + height, ViewReach) ||
                !IsFree(box, face.Part, 0.8f))
            {
                return;
            }

            solids.Add(new SignInstance
            {
                CenterKind = new Vector4(center.x, center.y, center.z, KindBoard),
                HalfSeed = new Vector4(half.x, half.y, half.z, seed),
                Facing = new Vector4(facing.x, facing.y, variant, behaviour),
                Look = new Vector4(hueA, hueB, level, phase),
                Extra = new Vector4(ledPitch, 0f, 0f, 0f)
            });
            // The halo lies on the wall behind the screen.
            AddHalo(face.Point(along, bottom + height * 0.5f, 0.04f), new Vector2(half.x, half.y),
                    facing, hueA, hueB, level * BoardCoverage, 1f);

            float area = width * height;
            Vector3 lightPosition = face.Point(along, bottom + height * 0.25f, 1f);
            AddLight(lightPosition, hueA, Mathf.Min(2.1f * area * level / BoardLevel, 120f), area,
                     face.Normal, 0.9f);
            occupied.Add(box);
        }

        // ---- Light strips ------------------------------------------------

        /// <summary>Lengths of tube along the belt lines of a street wall.</summary>
        private void TryBelts(ref Face face, BuildingPart part, int accent, ref Dice dice)
        {
            int placed = 0;
            for (int k = 2; k <= 5 && placed < 2; k++)
            {
                float height = k * config.BeltSpacing;
                float roll = dice.Next();
                float lengthRoll = dice.Next();
                float alongRoll = dice.Next();
                if (height < face.Bottom + 1.5f || height > face.Top - 1.5f) continue;
                if (height - 0.2f < MinClearance || roll >= 0.18f * density) continue;

                float length = face.Width * Mathf.Lerp(0.6f, 1.05f, lengthRoll);
                float along = face.Width * 0.5f;
                if (length >= face.Width)
                {
                    length = face.Width;
                }
                else
                {
                    float slack = (face.Width - length) * 0.5f;
                    along += Mathf.Lerp(-slack, slack, alongRoll);
                }

                int hue = PickStripHue(ref dice, part.ColorIndex, accent);
                Vector3 center = face.Point(along, height, StripDepth * 0.5f);
                Vector3 half = new Vector3(length * 0.5f, 0.17f, StripDepth * 0.5f);
                if (!AddStrip(center, half, new Vector2(face.Normal.x, face.Normal.z), hue,
                              face.Part, 0.25f, ref dice))
                {
                    continue;
                }
                placed++;
                AddStripLight(face.Point(along, height - 0.5f, 1f), hue, length, face.Normal);
            }
        }

        /// <summary>A band of tube round the top of a tower, or along the parapet of a low roof.</summary>
        private void TryCrown(BuildingPart part, float central, int accent, ref Dice dice)
        {
            float roof = part.Min.y + part.Size.y;
            bool tall = roof >= 30f;
            // A roof too low to carry signs on its walls gets a lit parapet more often.
            float chance = tall ? (0.30f + 0.20f * central) * density
                : roof < 14f ? 0.32f * density : 0.12f * density;
            float roll = dice.Next();
            if (roll >= chance || roof - 0.55f < MinClearance) return;

            int hue = PickStripHue(ref dice, part.ColorIndex, accent);
            uint pattern = dice.Bits();
            for (int side = 0; side < 4; side++)
            {
                Face face = faces[side];
                // Low parapets are lit only where the street can see them.
                if (!tall && !face.Street) continue;

                Vector3 center = face.Point(face.Width * 0.5f, roof - 0.35f, StripDepth * 0.5f);
                Vector3 half = new Vector3(face.Width * 0.5f + StripDepth, 0.2f, StripDepth * 0.5f);
                Dice sideDice = new Dice(pattern);
                if (!AddStrip(center, half, new Vector2(face.Normal.x, face.Normal.z), hue,
                              face.Part, -1f, ref sideDice))
                {
                    continue;
                }
                if (!tall && face.Street)
                    AddStripLight(face.Point(face.Width * 0.5f, roof - 1f, 1f), hue, face.Width,
                                  face.Normal);
            }
        }

        /// <summary>Upright tubes on the four corners of a tall tier.</summary>
        private void TryEdges(BuildingPart part, float central, int accent, ref Dice dice)
        {
            float roof = part.Min.y + part.Size.y;
            float bottom = Mathf.Max(part.Min.y + 0.5f, SignFloor);
            float top = roof - 0.8f;
            float roll = dice.Next();
            if (roof < 36f || top - bottom < 12f) return;
            if (roll >= 0.14f * (0.5f + central) * density) return;

            int hue = PickStripHue(ref dice, part.ColorIndex, accent);
            uint pattern = dice.Bits();
            for (int corner = 0; corner < 4; corner++)
            {
                Face faceX = faces[corner >> 1];
                Face faceZ = faces[2 + (corner & 1)];
                Vector3 outward = (faceX.Normal + faceZ.Normal).normalized;
                Vector3 center = new Vector3(faceX.Origin.x, (bottom + top) * 0.5f, faceZ.Origin.z) +
                                 outward * 0.1f;
                Vector3 half = new Vector3(0.14f, (top - bottom) * 0.5f, 0.14f);
                Dice cornerDice = new Dice(pattern);
                AddStrip(center, half, new Vector2(outward.x, outward.z), hue, faceX.Part, 0.2f,
                         ref cornerDice);
            }
        }

        /// <summary>Strips mostly repeat their building's outline hue, as if the outline were lit up.</summary>
        private static int PickStripHue(ref Dice dice, int hostHue, int accent)
        {
            float roll = dice.Next();
            return roll < 0.6f ? hostHue : roll < 0.9f ? accent : HueAmber;
        }

        /// <summary>
        /// Adds a strip unless something is in the way. A negative margin skips
        /// the test against other signs: the four sides of a crown overlap at
        /// the corners on purpose.
        /// </summary>
        private bool AddStrip(Vector3 center, Vector3 half, Vector2 facing, int hue, int host,
                              float margin, ref Dice dice)
        {
            // 0 steady, 1 a travelling pulse, 2 dashes, 3 one failing length.
            uint roll = dice.Bits() % 100u;
            int variant = roll < 50u ? 0 : roll < 70u ? 1 : roll < 90u ? 2 : 3;
            float level = StripLevel * dice.Range(0.85f, 1.15f);
            float seed = dice.Seed();
            float phase = dice.Next();

            Bounds box = OrientedBounds(center, half, facing);
            if (margin < 0f ? !IsClearOfParts(box, host) : !IsFree(box, host, margin)) return false;

            solids.Add(new SignInstance
            {
                CenterKind = new Vector4(center.x, center.y, center.z, KindStrip),
                HalfSeed = new Vector4(half.x, half.y, half.z, seed),
                Facing = new Vector4(facing.x, facing.y, variant, 0f),
                Look = new Vector4(hue, hue, level, phase)
            });
            occupied.Add(box);
            return true;
        }

        private void AddStripLight(Vector3 position, int hue, float length, Vector3 direction)
        {
            // Strips high on a tower light nothing the player can see.
            if (position.y > 30f) return;
            float area = length * 0.34f;
            AddLight(position, hue, 5.2f * area, Mathf.Max(area, length * length * 0.1f),
                     direction, 0.9f);
        }

        // ---- Holograms ---------------------------------------------------

        /// <summary>
        /// Projections above tall roofs, kept well apart from each other. The
        /// towers that can be seen from most of the streets round them go first.
        /// </summary>
        private void PlaceHolograms(List<Building> buildings)
        {
            int limit = Mathf.RoundToInt(MaxHolograms * Mathf.Min(density, 1.5f));
            if (limit <= 0) return;

            Vector3[] partMin = new Vector3[parts.Count];
            Vector3[] partMax = new Vector3[parts.Count];
            float cityReach = 0f;
            for (int i = 0; i < parts.Count; i++)
            {
                partMin[i] = parts[i].Min;
                partMax[i] = parts[i].Min + parts[i].Size;
                cityReach = Mathf.Max(cityReach, Mathf.Max(
                    Mathf.Max(-partMin[i].x, partMax[i].x), Mathf.Max(-partMin[i].z, partMax[i].z)));
            }
            cityReach += config.StreetWidth;

            List<int> candidates = new List<int>();
            List<float> ranks = new List<float>();
            for (int i = 0; i < buildings.Count; i++)
            {
                if (buildings[i].Height < 42f) continue;

                BuildingPart top = parts[buildings[i].Last];
                Vector3 middle = top.Bounds.center + Vector3.up * (top.Size.y * 0.5f + 14f);
                float central = Mathf.Clamp01(
                    1.15f - new Vector2(middle.x, middle.z).magnitude / 300f);
                // The hash only settles ties, so the choice never follows the build order.
                float tieBreak = (PartSeed(top) >> 8) * (1f / 16777216f);
                candidates.Add(i);
                ranks.Add(-(StreetViews(middle, partMin, partMax, cityReach) * (0.5f + central) +
                            tieBreak));
            }
            int[] order = candidates.ToArray();
            System.Array.Sort(ranks.ToArray(), order);

            List<Vector3> chosen = new List<Vector3>();
            foreach (int index in order)
            {
                if (chosen.Count >= limit) break;
                BuildingPart top = parts[buildings[index].Last];
                Vector3 roofCenter = top.Bounds.center + Vector3.up * (top.Size.y * 0.5f);
                bool crowded = false;
                foreach (Vector3 other in chosen)
                {
                    float dx = other.x - roofCenter.x;
                    float dz = other.z - roofCenter.z;
                    crowded |= dx * dx + dz * dz < HologramSpacing * HologramSpacing;
                }
                if (crowded) continue;

                chosen.Add(roofCenter);
                AddHologram(top, roofCenter);
            }
            HologramCount = chosen.Count;
        }

        /// <summary>
        /// In how many places along the two streets nearest to it a point
        /// above a roof is in plain view of somebody standing in the street.
        /// </summary>
        private int StreetViews(Vector3 target, Vector3[] partMin, Vector3[] partMax, float cityReach)
        {
            const float spacing = 12f;
            const float reach = 180f;
            float streetX = Mathf.Round(target.x / pitch) * pitch;
            float streetZ = Mathf.Round(target.z / pitch) * pitch;
            int views = 0;
            for (float along = -reach; along <= reach; along += spacing)
            {
                Vector3 onStreetX = new Vector3(streetX, config.EyeHeight, target.z + along);
                Vector3 onStreetZ = new Vector3(target.x + along, config.EyeHeight, streetZ);
                if (Mathf.Abs(onStreetX.z) <= cityReach &&
                    IsClearLine(onStreetX, target, partMin, partMax))
                {
                    views++;
                }
                if (Mathf.Abs(onStreetZ.x) <= cityReach &&
                    IsClearLine(onStreetZ, target, partMin, partMax))
                {
                    views++;
                }
            }
            return views;
        }

        /// <summary>True when no building part stands on the straight line between two points.</summary>
        private static bool IsClearLine(Vector3 from, Vector3 to, Vector3[] partMin, Vector3[] partMax)
        {
            Vector3 delta = to - from;
            Vector3 low = Vector3.Min(from, to);
            Vector3 high = Vector3.Max(from, to);
            for (int i = 0; i < partMin.Length; i++)
            {
                Vector3 min = partMin[i];
                Vector3 max = partMax[i];
                if (max.x < low.x || min.x > high.x || max.z < low.z || min.z > high.z) continue;

                // The stretch of the line inside each pair of the box's sides.
                float enter = 0f;
                float leave = 1f;
                if (ClipLine(from.x, delta.x, min.x, max.x, ref enter, ref leave) &&
                    ClipLine(from.y, delta.y, min.y, max.y, ref enter, ref leave) &&
                    ClipLine(from.z, delta.z, min.z, max.z, ref enter, ref leave))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool ClipLine(float origin, float delta, float min, float max,
                                     ref float enter, ref float leave)
        {
            if (Mathf.Abs(delta) < 1e-5f) return origin > min && origin < max;

            float a = (min - origin) / delta;
            float b = (max - origin) / delta;
            enter = Mathf.Max(enter, Mathf.Min(a, b));
            leave = Mathf.Min(leave, Mathf.Max(a, b));
            return enter < leave;
        }

        private void AddHologram(BuildingPart top, Vector3 roofCenter)
        {
            Dice dice = new Dice(PartSeed(top) ^ 0x7f4a7c15u);
            int accent = DistrictAccent(roofCenter.x, roofCenter.z);
            float footprint = Mathf.Min(top.Size.x, top.Size.z);

            // 0 a turning solid, 1 a column of giant letters, 2 a dial.
            uint roll = dice.Bits() % 100u;
            int variant = roll < 50u ? 0 : roll < 75u ? 1 : 2;
            float width;
            float height;
            // Wider than the roof it stands on: from the street only what
            // rises above the roof lines in between is seen at all.
            if (variant == 1)
            {
                width = Mathf.Clamp(footprint * 0.7f, 6f, 10f);
                height = Mathf.Clamp(width * dice.Range(2.4f, 3.2f), 16f, 30f);
            }
            else
            {
                width = Mathf.Clamp(footprint * dice.Range(1.1f, 1.5f), 12f, 22f);
                height = Mathf.Clamp(width * dice.Range(1.35f, 1.7f), 16f, 32f);
            }

            // Flat projections face along the axis that points most nearly at
            // the city centre. They read from both sides.
            Vector2 facing = Mathf.Abs(roofCenter.x) > Mathf.Abs(roofCenter.z)
                ? new Vector2(-Mathf.Sign(roofCenter.x), 0f)
                : new Vector2(0f, -Mathf.Sign(roofCenter.z));

            // Shrunk until it stands clear of any taller neighbour. The
            // turning solid faces the viewer, so it needs room all round.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                Vector3 half = new Vector3(width * 0.5f, height * 0.5f,
                                           variant == 0 ? width * 0.5f : 0.1f);
                Bounds box = OrientedBounds(roofCenter + Vector3.up * (0.4f + half.y), half, facing);
                if (IsClearOfParts(box, -1)) break;
                width *= 0.8f;
                height *= 0.8f;
            }

            float rollHue = dice.Next();
            int hueA = rollHue < 0.6f ? accent : rollHue < 0.85f ? (accent + 3) % 6 : 5;
            int hueB = hueA == accent ? (accent + 1) % 6 : accent;

            Vector3 center = roofCenter + Vector3.up * (0.4f + height * 0.5f);
            glows.Add(new SignInstance
            {
                CenterKind = new Vector4(center.x, center.y, center.z, KindHolo),
                HalfSeed = new Vector4(width * 0.5f, height * 0.5f, 0f, dice.Seed()),
                Facing = new Vector4(facing.x, facing.y, variant, 0f),
                Look = new Vector4(hueA, hueB, HoloLevel * dice.Range(0.85f, 1.15f), dice.Next())
            });

            // The projector it rises from.
            solids.Add(new SignInstance
            {
                CenterKind = new Vector4(roofCenter.x, roofCenter.y + 0.2f, roofCenter.z, KindCase),
                HalfSeed = new Vector4(0.7f, 0.2f, 0.7f, 0f),
                Facing = new Vector4(0f, 1f, 0f, 0f),
                Look = new Vector4(hueA, hueA, 0f, 0f)
            });
        }

        // ---- Beacons -----------------------------------------------------

        /// <summary>
        /// Red warning lamps: one pulsing on a mast on every tall building,
        /// plus steady ones on the roof corners of the tallest.
        /// </summary>
        private void BuildBeacons()
        {
            beaconsBuilt = true;
            BeginBuild();

            int count = 0;
            foreach (Building building in FindBuildings())
            {
                if (building.Height < 40f) continue;

                BuildingPart top = parts[building.Last];
                Dice dice = new Dice(PartSeed(top) ^ 0x3c6ef372u);
                Vector3 min = top.Min;
                Vector3 max = top.Min + top.Size;
                float phase = dice.Next();

                // The mast stands just inside one corner, clear of a hologram
                // over the middle of the roof.
                uint cornerBits = dice.Bits();
                float mastHeight = dice.Range(3f, 6f);
                Vector3 foot = new Vector3(
                    (cornerBits & 1u) != 0u ? max.x - 0.9f : min.x + 0.9f, max.y,
                    (cornerBits & 2u) != 0u ? max.z - 0.9f : min.z + 0.9f);
                solids.Add(new SignInstance
                {
                    CenterKind = new Vector4(foot.x, foot.y + mastHeight * 0.5f, foot.z, KindCase),
                    HalfSeed = new Vector4(0.07f, mastHeight * 0.5f, 0.07f, 0f),
                    Facing = new Vector4(0f, 1f, 0f, 0f),
                    Look = new Vector4(HueBeaconRed, HueBeaconRed, 0f, 0f)
                });
                AddLamp(foot + Vector3.up * (mastHeight + 0.25f), 0.25f, 2.6f, phase, false);
                count++;

                if (building.Height < 70f) continue;
                for (int corner = 0; corner < 4; corner++)
                {
                    Vector3 position = new Vector3(
                        (corner & 1) != 0 ? max.x - 0.3f : min.x + 0.3f, max.y + 0.16f,
                        (corner & 2) != 0 ? max.z - 0.3f : min.z + 0.3f);
                    AddLamp(position, 0.16f, 1.3f, phase, true);
                    count++;
                }
            }
            BeaconCount = count;

            beaconSolidBuffer = Upload(solids, out beaconSolidProperties, out beaconSolidCount);
            beaconGlowBuffer = Upload(glows, out beaconGlowProperties, out beaconGlowCount);
            EndBuild();
        }

        private void AddLamp(Vector3 position, float halfSize, float flareRadius, float phase,
                             bool steady)
        {
            Vector4 look = new Vector4(HueBeaconRed, HueBeaconRed, BeaconLevel, phase);
            Vector4 extra = new Vector4(steady ? 1f : 0f, 0f, 0f, 0f);
            solids.Add(new SignInstance
            {
                CenterKind = new Vector4(position.x, position.y, position.z, KindLamp),
                HalfSeed = new Vector4(halfSize, halfSize, halfSize, 0f),
                Facing = new Vector4(0f, 1f, 0f, 0f),
                Look = look,
                Extra = extra
            });
            glows.Add(new SignInstance
            {
                CenterKind = new Vector4(position.x, position.y, position.z, KindFlare),
                HalfSeed = new Vector4(flareRadius, flareRadius, 0f, 0f),
                Facing = new Vector4(0f, 1f, 0f, 0f),
                Look = look,
                Extra = extra
            });
        }

        // ---- Shared placement helpers ------------------------------------

        /// <summary>
        /// The soft glow round a sign. Its card is the panel plus a margin,
        /// cut short at the bottom so nothing reaches below the clearance.
        /// onWall is 1 for a card lying on a wall.
        /// </summary>
        private void AddHalo(Vector3 panelCenter, Vector2 panelHalf, Vector2 facing, int hueA,
                             int hueB, float level, float onWall)
        {
            float margin = Mathf.Clamp(0.3f * Mathf.Min(panelHalf.x, panelHalf.y) + 0.9f, 1.2f, 2.5f);
            float top = panelCenter.y + panelHalf.y + margin;
            float bottom = Mathf.Max(panelCenter.y - panelHalf.y - margin, MinClearance);
            float centerY = (top + bottom) * 0.5f;
            glows.Add(new SignInstance
            {
                CenterKind = new Vector4(panelCenter.x, centerY, panelCenter.z, KindHalo),
                HalfSeed = new Vector4(panelHalf.x + margin, (top - bottom) * 0.5f, 0f, 0f),
                // For a halo the variant slot carries how far the card's centre
                // sits above the panel's, and the behaviour slot the depth nudge.
                Facing = new Vector4(facing.x, facing.y, centerY - panelCenter.y, onWall),
                Look = new Vector4(hueA, hueB, level, 0f),
                Extra = new Vector4(margin, panelHalf.x, panelHalf.y, 0f)
            });
        }

        /// <summary>
        /// The light a sign throws. intensity is for the default brightness
        /// settings, area the lit area in square metres.
        /// </summary>
        private void AddLight(Vector3 position, int hue, float intensity, float area,
                              Vector3 direction, float focus)
        {
            Vector3 color = Vector3.Lerp(HueColor(hue), Vector3.one, 0.1f) * (intensity * lightScale);
            float range = Mathf.Clamp(4f + 2.2f * Mathf.Sqrt(area), 10f, MaxLightRange);
            float radius = Mathf.Clamp(Mathf.Sqrt(area / Mathf.PI), 0.6f, 4f);
            signLights.Add(new NeonLight(position, color, range, radius, direction, focus));
        }

        /// <summary>
        /// Folds lights that hang close together on the same wall into one,
        /// strongest first, so every group forms round its brightest sign.
        /// </summary>
        private List<NeonLight> MergeLights(List<NeonLight> source)
        {
            int count = source.Count;
            float[] strength = new float[count];
            int[] order = new int[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 color = source[i].Color;
                strength[i] = -Mathf.Max(color.x, Mathf.Max(color.y, color.z));
                order[i] = i;
            }
            System.Array.Sort(strength, order);

            float limit = MaxLightIntensity * lightScale;
            bool[] taken = new bool[count];
            List<NeonLight> merged = new List<NeonLight>(count);
            for (int a = 0; a < count; a++)
            {
                if (taken[order[a]]) continue;
                taken[order[a]] = true;

                NeonLight light = source[order[a]];
                float total = -strength[a];
                Vector3 position = light.Position * total;
                Vector3 color = light.Color;
                float focus = light.Focus * total;
                float radiusSquared = light.Radius * light.Radius;
                for (int b = a + 1; b < count; b++)
                {
                    if (taken[order[b]]) continue;
                    NeonLight other = source[order[b]];
                    Vector3 offset = other.Position - light.Position;
                    // Only lights in front of the same wall: the middle of the
                    // group must not end up inside a building.
                    if (offset.sqrMagnitude > LightMergeDistance * LightMergeDistance ||
                        Vector3.Dot(other.Direction, light.Direction) < 0.9f ||
                        Mathf.Abs(Vector3.Dot(offset, light.Direction)) > 1.3f)
                    {
                        continue;
                    }

                    taken[order[b]] = true;
                    float weight = -strength[b];
                    total += weight;
                    position += other.Position * weight;
                    color += other.Color;
                    focus += other.Focus * weight;
                    radiusSquared += other.Radius * other.Radius;
                    light.Range = Mathf.Max(light.Range, other.Range);
                }

                if (total > 0f)
                {
                    Vector3 middle = position / total;
                    if (!IsInsideAnyPart(middle, 0.3f)) light.Position = middle;
                    light.Focus = focus / total;
                }
                float peak = Mathf.Max(color.x, Mathf.Max(color.y, color.z));
                light.Color = peak > limit ? color * (limit / peak) : color;
                light.Radius = Mathf.Min(Mathf.Sqrt(radiusSquared), 5f);
                merged.Add(light);
            }
            return merged;
        }

        private bool IsInsideAnyPart(Vector3 point, float margin)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                Vector3 min = parts[i].Min;
                Vector3 max = min + parts[i].Size;
                if (point.x > min.x - margin && point.x < max.x + margin &&
                    point.y > min.y - margin && point.y < max.y + margin &&
                    point.z > min.z - margin && point.z < max.z + margin)
                {
                    return true;
                }
            }
            return false;
        }

        private Vector3 HueColor(int hue)
        {
            // Keep in step with SignHue in NeonSign.shader.
            Vector3 color;
            if (hue < 6)
            {
                Vector4 entry = palette[hue];
                color = new Vector3(entry.x, entry.y, entry.z);
            }
            else if (hue == HueAmber)
            {
                color = new Vector3(1f, 0.55f, 0.16f);
            }
            else if (hue == HueBeaconRed)
            {
                return new Vector3(1f, 0.05f, 0.03f);
            }
            else
            {
                color = new Vector3(0.45f, 0.78f, 1f);
            }

            // At equal peak a yellow or cyan sign would outshine a magenta or
            // blue one several times over. This evens the hues out.
            float luma = 0.2126f * color.x + 0.7152f * color.y + 0.0722f * color.z;
            return color * Mathf.Clamp(Mathf.Sqrt(0.42f / Mathf.Max(luma, 0.05f)), 0.7f, 1.2f);
        }

        /// <summary>World box round a sign whose lit face looks along facing.</summary>
        private static Bounds OrientedBounds(Vector3 center, Vector3 half, Vector2 facing)
        {
            // The sign's own x axis lies square to its facing in the xz plane.
            Vector3 extent = new Vector3(
                Mathf.Abs(facing.y) * half.x + Mathf.Abs(facing.x) * half.z,
                half.y,
                Mathf.Abs(facing.x) * half.x + Mathf.Abs(facing.y) * half.z);
            return new Bounds(center, extent * 2f);
        }

        private static bool Overlaps(Bounds a, Vector3 min, Vector3 max)
        {
            Vector3 aMin = a.min;
            Vector3 aMax = a.max;
            return aMin.x < max.x && aMax.x > min.x &&
                   aMin.y < max.y && aMax.y > min.y &&
                   aMin.z < max.z && aMax.z > min.z;
        }

        /// <summary>True when the box touches no building part other than its host.</summary>
        private bool IsClearOfParts(Bounds box, int host)
        {
            // Resting against a neighbour is fine; cutting into it is not.
            box.Expand(-0.02f);
            for (int i = 0; i < parts.Count; i++)
            {
                if (i == host) continue;
                BuildingPart part = parts[i];
                if (Overlaps(box, part.Min, part.Min + part.Size)) return false;
            }
            return true;
        }

        /// <summary>True when the box is clear of other buildings and, by margin, of other signs.</summary>
        private bool IsFree(Bounds box, int host, float margin)
        {
            if (!IsClearOfParts(box, host)) return false;

            box.Expand(margin * 2f);
            foreach (Bounds other in occupied)
            {
                if (Overlaps(box, other.min, other.max)) return false;
            }
            return true;
        }

        /// <summary>
        /// True when nothing stands within reach metres in front of a stretch
        /// of wall. along0..along1 and bottom..top bound the stretch.
        /// </summary>
        private bool HasClearView(ref Face face, float along0, float along1, float bottom, float top,
                                  float reach)
        {
            Vector3 a = face.Point(along0, bottom, 0.05f);
            Vector3 b = face.Point(along1, top, reach);
            Bounds view = new Bounds();
            view.SetMinMax(Vector3.Min(a, b), Vector3.Max(a, b));
            for (int i = 0; i < parts.Count; i++)
            {
                if (i == face.Part) continue;
                BuildingPart part = parts[i];
                if (Overlaps(view, part.Min, part.Min + part.Size)) return false;
            }
            return true;
        }

        // ---- Glow map ----------------------------------------------------

        /// <summary>
        /// Bakes the light every sign sends down to the street into a small
        /// map the surface and haze shaders sample. A map of the same size
        /// holding nothing is published when there are no signs.
        /// </summary>
        private void PublishGlowMap(List<NeonLight> sources)
        {
            const int size = GlowMapSize;
            float extent = NeonCityAtmosphere.GlowMapExtent;
            float texel = 2f * extent / size;
            Vector3[] sum = new Vector3[size * size];

            if (sources != null)
            {
                foreach (NeonLight light in sources)
                {
                    Vector2 origin = new Vector2(light.Position.x, light.Position.z);
                    Vector2 direction = new Vector2(light.Direction.x, light.Direction.z);
                    float heightSquared = light.Position.y * light.Position.y;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((origin.x - GlowReach + extent) / texel));
                    int x1 = Mathf.Min(size - 1, Mathf.FloorToInt((origin.x + GlowReach + extent) / texel));
                    int y0 = Mathf.Max(0, Mathf.FloorToInt((origin.y - GlowReach + extent) / texel));
                    int y1 = Mathf.Min(size - 1, Mathf.FloorToInt((origin.y + GlowReach + extent) / texel));
                    for (int y = y0; y <= y1; y++)
                    {
                        for (int x = x0; x <= x1; x++)
                        {
                            Vector2 offset = new Vector2((x + 0.5f) * texel - extent,
                                                         (y + 0.5f) * texel - extent) - origin;
                            float reach = offset.sqrMagnitude / (GlowReach * GlowReach);
                            if (reach >= 1f) continue;

                            // Nothing arrives behind the wall the sign hangs on.
                            float front = Mathf.Clamp01((Vector2.Dot(offset, direction) + 1.5f) / 3f);
                            float fall = (1f - reach) * (1f - reach) /
                                         (offset.sqrMagnitude + heightSquared + 4f);
                            sum[y * size + x] += light.Color * (fall * front * GlowScale);
                        }
                    }
                }
                Blur(sum, size);
            }

            Color[] pixels = new Color[size * size];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new Color(sum[i].x, sum[i].y, sum[i].z, 1f);

            if (glowMap == null)
            {
                glowMap = new Texture2D(size, size, GraphicsFormat.R16G16B16A16_SFloat,
                                        TextureCreationFlags.None)
                {
                    name = "Neon Glow Map",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
            }
            glowMap.SetPixels(pixels);
            // Stays readable: the atmosphere samples it at the camera.
            glowMap.Apply(false, false);
            atmosphere.SetGlowMap(glowMap);
        }

        /// <summary>One pass of a 1-2-1 blur each way, so no single sign shows as a square.</summary>
        private static void Blur(Vector3[] map, int size)
        {
            Vector3[] row = new Vector3[size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                    row[x] = map[y * size + x];
                for (int x = 0; x < size; x++)
                {
                    Vector3 left = row[Mathf.Max(x - 1, 0)];
                    Vector3 right = row[Mathf.Min(x + 1, size - 1)];
                    map[y * size + x] = (left + row[x] * 2f + right) * 0.25f;
                }
            }
            for (int x = 0; x < size; x++)
            {
                for (int y = 0; y < size; y++)
                    row[y] = map[y * size + x];
                for (int y = 0; y < size; y++)
                {
                    Vector3 below = row[Mathf.Max(y - 1, 0)];
                    Vector3 above = row[Mathf.Min(y + 1, size - 1)];
                    map[y * size + x] = (below + row[y] * 2f + above) * 0.25f;
                }
            }
        }

        // ---- Hashing and meshes ------------------------------------------

        /// <summary>The same integer hash as NeonHash in NeonCommon.hlsl.</summary>
        private static uint Hash(uint x)
        {
            unchecked
            {
                x ^= x >> 16;
                x *= 0x7feb352dU;
                x ^= x >> 15;
                x *= 0x846ca68bU;
                x ^= x >> 16;
                return x;
            }
        }

        private static uint Hash(int a, int b, int c)
        {
            unchecked
            {
                return Hash((uint)a + Hash((uint)b + Hash((uint)c + 0x9e3779b9U)));
            }
        }

        /// <summary>A part's seed comes from where it stands, not from its place in the list.</summary>
        private static uint PartSeed(BuildingPart part)
        {
            return Hash(Mathf.RoundToInt(part.Min.x), Mathf.RoundToInt(part.Min.y),
                        Mathf.RoundToInt(part.Min.z)) ^ LayoutSeed;
        }

        /// <summary>A 0..1 cube with one flat normal per face.</summary>
        private static Mesh CreateUnitCube()
        {
            Vector3[] faceNormals =
            {
                Vector3.right, Vector3.left, Vector3.up,
                Vector3.down, Vector3.forward, Vector3.back
            };
            // cross(u, v) equals the face normal, which gives Unity's clockwise front faces.
            Vector3[] faceU =
            {
                Vector3.up, Vector3.forward, Vector3.forward,
                Vector3.right, Vector3.right, Vector3.up
            };
            Vector3[] faceV =
            {
                Vector3.forward, Vector3.up, Vector3.right,
                Vector3.forward, Vector3.up, Vector3.right
            };

            Vector3[] vertices = new Vector3[24];
            Vector3[] normals = new Vector3[24];
            int[] triangles = new int[36];
            for (int face = 0; face < 6; face++)
            {
                Vector3 normal = faceNormals[face];
                Vector3 origin = Vector3.Max(normal, Vector3.zero);
                int v = face * 4;
                vertices[v] = origin;
                vertices[v + 1] = origin + faceU[face];
                vertices[v + 2] = origin + faceU[face] + faceV[face];
                vertices[v + 3] = origin + faceV[face];
                for (int k = 0; k < 4; k++) normals[v + k] = normal;

                int t = face * 6;
                triangles[t] = v;
                triangles[t + 1] = v + 1;
                triangles[t + 2] = v + 2;
                triangles[t + 3] = v;
                triangles[t + 4] = v + 2;
                triangles[t + 5] = v + 3;
            }

            return new Mesh
            {
                name = "Neon Sign Cube",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices,
                normals = normals,
                triangles = triangles
            };
        }

        /// <summary>A 0..1 quad in the middle of the unit cube, facing +z.</summary>
        private static Mesh CreateUnitQuad()
        {
            return new Mesh
            {
                name = "Neon Sign Quad",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = new[]
                {
                    new Vector3(0f, 0f, 0.5f), new Vector3(0f, 1f, 0.5f),
                    new Vector3(1f, 1f, 0.5f), new Vector3(1f, 0f, 0.5f)
                },
                normals = new[]
                {
                    Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
        }
    }
}
