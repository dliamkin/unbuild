using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace NeonCity
{
    /// <summary>
    /// One box in an instance buffer. Matches InstanceData in NeonOutlineBox.shader.
    /// MinAndColor.w is a brick's palette index, or ColorIndex + 8 * AccentIndex for
    /// a whole part drawn as one box. SizeAndFx.w is 1 for the dark core that fills
    /// a part behind its bricks and 0 otherwise.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BoxInstance
    {
        public Vector4 MinAndColor;
        public Vector4 SizeAndFx;

        public const int Stride = sizeof(float) * 8;
    }

    public sealed class BuildingPart
    {
        public Bounds Bounds;
        public Vector3 Min;
        public Vector3 Size;
        public int ColorIndex;
        public int AccentIndex;
        public int Width;
        public int Depth;
        public int Height;
        public bool BricksGenerated;
        public bool DrawnAsBricks;
        public int[] Removed;
        public int RemovedCount;

        /// <summary>
        /// Bricks taken in an earlier session, one bit per brick, until the
        /// part's bricks are generated and the holes are cut into them.
        /// </summary>
        public byte[] SavedHoles;
        public BoxInstance[] Bricks;
        public ComputeBuffer BrickBuffer;
        public MaterialPropertyBlock BrickProperties;
    }

    /// <summary>A dumpster standing against a wall inside a block. The player can hide in it.</summary>
    public sealed class NeonDumpster
    {
        /// <summary>Centre on the ground, as (x, z).</summary>
        public Vector2 Center;

        /// <summary>Unit direction from the wall behind it out into the open.</summary>
        public Vector2 Facing;

        /// <summary>Half the footprint along the world axes.</summary>
        public Vector2 HalfSize;
    }

    /// <summary>A vendor's kiosk standing against a wall deep inside a block. It buys bricks.</summary>
    public sealed class NeonKiosk
    {
        /// <summary>Centre on the ground, as (x, z).</summary>
        public Vector2 Center;

        /// <summary>Unit direction from the wall behind it out into the open.</summary>
        public Vector2 Facing;

        /// <summary>Half the footprint along the world axes.</summary>
        public Vector2 HalfSize;
    }

    public sealed class NeonCityWorld : MonoBehaviour
    {
        private const int BlocksPerSide = 5;
        private const float GroundExtent = 3000f;

        // A part the player has taken bricks from keeps drawing brick by brick
        // out to this distance, so its holes do not close when it would
        // otherwise collapse to a single box. Further away a hole is barely
        // darker than the wall round it, so nothing is seen to close. What
        // shows behind the bricks has faded to that dark before then
        // (NeonInteriorFar in NeonInterior.hlsl).
        private const float HoleLodDistance = 160f;

        // Lights are chosen up to the light view distance from the viewer and
        // shine up to their range beyond it. Walls further away than that plus
        // this margin, which covers the longest range, skip the light loop.
        private const float LightReachMargin = 50f;

        // Unity's default layer. The street reflection draws it too.
        private const int CityLayer = 0;

        // Blocks start this far from a street's centre line and are this wide.
        private const float BlockInset = 8f;
        private const float BlockSpan = 44f;

        public const float DumpsterLength = 2f;
        public const float DumpsterDepth = 1.15f;
        public const float DumpsterHeight = 1.3f;
        private const float DumpsterWallGap = 0.12f;
        private const float DumpsterChance = 0.4f;

        public const float KioskLength = 1.8f;
        public const float KioskDepth = 1f;
        public const float KioskHeight = 2.9f;         // with the sign on its roof
        private const float KioskWallGap = 0.06f;
        private const float KioskCornerClearance = 2.2f;
        private const float KioskDumpsterClearance = 3.5f;

        // The block the game starts beside. A kiosk is kept close to it.
        private static readonly Vector2Int HomeBlock = new Vector2Int(0, 0);

        private static readonly int InstancesId = Shader.PropertyToID("_Instances");
        private static readonly int ModeId = Shader.PropertyToID("_Mode");
        private static readonly int BuildingMinId = Shader.PropertyToID("_BuildingMin");
        private static readonly int BuildingMaxId = Shader.PropertyToID("_BuildingMax");
        private static readonly int PartColorsId = Shader.PropertyToID("_PartColors");
        private static readonly int LightReachId = Shader.PropertyToID("_LightReach");
        private static readonly int PaletteId = Shader.PropertyToID("_Palette");
        private static readonly int GlowRangeId = Shader.PropertyToID("_GlowRange");
        private static readonly int DistantFloorId = Shader.PropertyToID("_DistantFloor");
        private static readonly int LineWidthId = Shader.PropertyToID("_LineWidth");
        private static readonly int BeltSpacingId = Shader.PropertyToID("_BeltSpacing");
        private static readonly int PixelMinId = Shader.PropertyToID("_PixelMin");
        private static readonly int PixelMaxId = Shader.PropertyToID("_PixelMax");
        private static readonly int GridColorOneId = Shader.PropertyToID("_GridColorOne");
        private static readonly int GridColorTwoId = Shader.PropertyToID("_GridColorTwo");
        private static readonly int CurbColorId = Shader.PropertyToID("_CurbColor");
        private static readonly int LaneColorId = Shader.PropertyToID("_LaneColor");
        private static readonly int BlockPitchId = Shader.PropertyToID("_BlockPitch");
        private static readonly int CityLimitId = Shader.PropertyToID("_CityLimit");
        private static readonly int ViewerPosId = Shader.PropertyToID("_NeonViewerPos");
        private static readonly int NeonGainId = Shader.PropertyToID("_NeonGain");
        private static readonly int NeonSurfaceId = Shader.PropertyToID("_NeonSurface");
        private static readonly int NeonWindowGlowId = Shader.PropertyToID("_NeonWindowGlow");
        private static readonly int NeonInteriorsId = Shader.PropertyToID("_NeonInteriors");

        private static readonly Vector4[][] Palettes =
        {
            // Spectrum
            new[]
            {
                new Vector4(1f, 0.10f, 0.60f, 1f), new Vector4(0.62f, 0.22f, 1f, 1f),
                new Vector4(0.16f, 0.42f, 1f, 1f), new Vector4(0f, 0.85f, 1f, 1f),
                new Vector4(0.15f, 1f, 0.45f, 1f), new Vector4(1f, 0.92f, 0.12f, 1f)
            },
            // Magenta haze
            new[]
            {
                new Vector4(1f, 0.08f, 0.55f, 1f), new Vector4(1f, 0.2f, 0.9f, 1f),
                new Vector4(0.62f, 0.22f, 1f, 1f), new Vector4(0.42f, 0.2f, 1f, 1f),
                new Vector4(1f, 0.3f, 0.45f, 1f), new Vector4(0.8f, 0.5f, 1f, 1f)
            },
            // Acid
            new[]
            {
                new Vector4(0f, 0.85f, 1f, 1f), new Vector4(0f, 1f, 0.7f, 1f),
                new Vector4(0.15f, 1f, 0.45f, 1f), new Vector4(0.7f, 1f, 0.1f, 1f),
                new Vector4(0.16f, 0.42f, 1f, 1f), new Vector4(1f, 0.92f, 0.12f, 1f)
            }
        };

        private readonly System.Random random = new System.Random(11);
        private readonly List<BuildingPart> parts = new List<BuildingPart>();
        private readonly List<NeonDumpster> dumpsters = new List<NeonDumpster>();
        private readonly List<NeonKiosk> kiosks = new List<NeonKiosk>();

        /// <summary>The ground a dumpster or a kiosk stands on.</summary>
        private struct Footprint
        {
            public Vector2 Center;
            public Vector2 HalfSize;
        }

        /// <summary>A ground-floor wall that faces an alley or a yard, not the street.</summary>
        private struct InnerWall
        {
            public Vector2Int Block;

            /// <summary>One end of the wall, as (x, z).</summary>
            public Vector2 Start;

            /// <summary>Unit direction the wall runs in.</summary>
            public Vector2 Along;
            public float Length;

            /// <summary>Unit normal of the wall.</summary>
            public Vector2 Outward;
        }

        // What stands on the ground, block by block, so that a collision or
        // sight query only looks at the blocks it reaches into.
        private List<BuildingPart>[] blockParts;
        private List<Footprint>[] blockProps;
        private float blockSlack;
        private Mesh unitCube;
        private Mesh groundMesh;
        private Material boxMaterial;
        private Material groundMaterial;
        private ComputeBuffer lodBuffer;
        private BoxInstance[] lodData;
        private readonly BoxInstance[] coreScratch = new BoxInstance[1];
        private MaterialPropertyBlock lodProperties;
        private bool initialized;

        public IReadOnlyList<BuildingPart> Parts => parts;
        public IReadOnlyList<NeonDumpster> Dumpsters => dumpsters;
        public IReadOnlyList<NeonKiosk> Kiosks => kiosks;

        /// <summary>Distance from the origin to the centre line of the outermost streets.</summary>
        public float StreetLimit => BlocksPerSide * Config.BlockPitch;
        public NeonCityConfig Config { get; private set; }
        public int TotalBricks { get; private set; }

        /// <summary>
        /// A number that changes when the city is built differently. A saved
        /// game only fits the city it was played in.
        /// </summary>
        public int Fingerprint { get; private set; }

        /// <summary>Shared material for citizens, cars and the tool. Colour is set per renderer.</summary>
        public Material PropMaterial { get; private set; }

        public Vector4[] Palette =>
            Palettes[Mathf.Clamp((int)Config.Palette, 0, Palettes.Length - 1)];

        public void Initialize(NeonCityConfig config, Shader outlineShader,
                               Shader groundShader, Shader propShader)
        {
            Config = config;
            unitCube = CreateUnitCube();
            groundMesh = CreateGroundMesh();
            boxMaterial = CreateMaterial(outlineShader, "NeonCity/OutlineBox");
            groundMaterial = CreateMaterial(groundShader, "NeonCity/Ground");
            // After the buildings, so the depth test rejects the street they hide.
            groundMaterial.renderQueue = 2050;
            PropMaterial = CreateMaterial(propShader, "NeonCity/Prop");
            GenerateCity();
            Fingerprint = ComputeFingerprint();
            IndexBlocks();
            GenerateDumpsters();
            GenerateKiosks();
            CreateLodBuffer();
            initialized = true;
        }

        private void OnDestroy()
        {
            lodBuffer?.Release();
            foreach (BuildingPart part in parts)
                part.BrickBuffer?.Release();

            Destroy(unitCube);
            Destroy(groundMesh);
            Destroy(boxMaterial);
            Destroy(groundMaterial);
            Destroy(PropMaterial);
        }

        private static Material CreateMaterial(Shader shader, string shaderName)
        {
            if (shader == null) shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError($"Neon City: shader '{shaderName}' was not found.");
                shader = Shader.Find("Hidden/InternalErrorShader");
            }
            else if (!shader.isSupported)
            {
                Debug.LogError($"Neon City: shader '{shaderName}' is not supported here. " +
                               "Check that it compiled and that a URP asset is assigned " +
                               "(run Tools > Neon City > Build Scene).");
            }
            return new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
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
                name = "Neon Unit Cube",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices,
                normals = normals,
                triangles = triangles
            };
        }

        private static Mesh CreateGroundMesh()
        {
            Mesh mesh = new Mesh
            {
                name = "Neon Ground",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = new[]
                {
                    new Vector3(-GroundExtent, 0f, -GroundExtent),
                    new Vector3(-GroundExtent, 0f, GroundExtent),
                    new Vector3(GroundExtent, 0f, GroundExtent),
                    new Vector3(GroundExtent, 0f, -GroundExtent)
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Integer hash. Mirrors NeonHash in NeonCommon.hlsl bit for bit.</summary>
        public static uint Hash(uint x)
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

        /// <summary>Hash of a brick's integer world position. Mirrors NeonHash3.</summary>
        public static uint Hash(int x, int y, int z)
        {
            unchecked
            {
                return Hash((uint)x + Hash((uint)y + Hash((uint)z + 0x9e3779b9U)));
            }
        }

        /// <summary>
        /// Whether the brick whose minimum corner is at this position is lit glass.
        /// Mirrors NeonBrickIsWindow, so the shader finds the same bricks on parts
        /// that are drawn as a single box.
        /// </summary>
        public static bool IsWindowBrick(int x, int y, int z)
        {
            return (Hash(x, y, z) & 0xFFFFu) < 3932u;
        }

        private float Next()
        {
            return (float)random.NextDouble();
        }

        private int PickColor()
        {
            float r = Next();
            if (r < 0.26f) return 0;
            if (r < 0.48f) return 1;
            if (r < 0.66f) return 2;
            if (r < 0.80f) return 3;
            if (r < 0.92f) return 4;
            return 5;
        }

        private void AddBuilding(float x0, float z0, float x1, float z1, float tall)
        {
            if (x1 - x0 > 12f && Next() < 0.30f)
            {
                if (Next() < 0.5f) x0 += 2f;
                else x1 -= 2f;
            }
            if (z1 - z0 > 12f && Next() < 0.30f)
            {
                if (Next() < 0.5f) z0 += 2f;
                else z1 -= 2f;
            }

            float randomHeight = Next();
            float heightRandom = Next();
            int h = Mathf.RoundToInt(
                6f + Mathf.Pow(randomHeight, 1.5f) * 18f +
                Mathf.Pow(tall, 1.5f) * 95f * (0.35f + 0.65f * heightRandom));
            int color = PickColor();
            int accent = (color + 1 + Mathf.FloorToInt(Next() * 4f)) % 6;
            float y = 0f;

            while (h > 0 && x1 - x0 >= 6f && z1 - z0 >= 6f)
            {
                int tier = h > 44 ? 20 + 2 * Mathf.FloorToInt(Next() * 11f) : h;
                if (h - tier < 6) tier = h;

                int width = Mathf.RoundToInt(x1 - x0);
                int depth = Mathf.RoundToInt(z1 - z0);
                Vector3 min = new Vector3(x0, y, z0);
                Vector3 size = new Vector3(width, tier, depth);
                parts.Add(new BuildingPart
                {
                    Min = min,
                    Size = size,
                    Bounds = new Bounds(min + size * 0.5f, size),
                    ColorIndex = color,
                    AccentIndex = accent,
                    Width = width,
                    Depth = depth,
                    Height = tier
                });
                TotalBricks += (width + depth - 2) * tier;

                y += tier;
                h -= tier;
                float inset = Next() < 0.5f ? 2f : 4f;
                x0 += inset;
                x1 -= inset;
                z0 += inset;
                z1 -= inset;
            }
        }

        private void GenerateCity()
        {
            for (int i = -BlocksPerSide; i < BlocksPerSide; i++)
            {
                for (int j = -BlocksPerSide; j < BlocksPerSide; j++)
                {
                    float blockX = i * Config.BlockPitch + 8f;
                    float blockZ = j * Config.BlockPitch + 8f;
                    float distanceFromOrigin = Mathf.Sqrt(
                        (blockX + 22f) * (blockX + 22f) +
                        (blockZ + 22f) * (blockZ + 22f));
                    float tall = Mathf.Max(0f, 1f - distanceFromOrigin / 320f);
                    float layout = Next();

                    if (layout < 0.20f)
                    {
                        AddBuilding(blockX, blockZ, blockX + 44f, blockZ + 44f, tall);
                    }
                    else if (layout < 0.50f)
                    {
                        if (Next() < 0.5f)
                        {
                            AddBuilding(blockX, blockZ, blockX + 20f, blockZ + 44f, tall);
                            AddBuilding(blockX + 24f, blockZ, blockX + 44f, blockZ + 44f, tall);
                        }
                        else
                        {
                            AddBuilding(blockX, blockZ, blockX + 44f, blockZ + 20f, tall);
                            AddBuilding(blockX, blockZ + 24f, blockX + 44f, blockZ + 44f, tall);
                        }
                    }
                    else
                    {
                        int skip = layout > 0.85f ? Mathf.FloorToInt(Next() * 4f) : -1;
                        for (int q = 0; q < 4; q++)
                        {
                            if (q == skip) continue;
                            float xInset = (q & 1) * 24f;
                            float zInset = (q >> 1) * 24f;
                            AddBuilding(blockX + xInset, blockZ + zInset,
                                        blockX + xInset + 20f, blockZ + zInset + 20f, tall);
                        }
                    }
                }
            }
        }

        /// <summary>Hash of where every part stands and how many bricks it has.</summary>
        private int ComputeFingerprint()
        {
            unchecked
            {
                uint hash = (uint)parts.Count;
                foreach (BuildingPart part in parts)
                {
                    hash = Hash(hash + (uint)Mathf.RoundToInt(part.Min.x));
                    hash = Hash(hash + (uint)Mathf.RoundToInt(part.Min.y));
                    hash = Hash(hash + (uint)Mathf.RoundToInt(part.Min.z));
                    hash = Hash(hash + (uint)part.Width);
                    hash = Hash(hash + (uint)part.Depth);
                    hash = Hash(hash + (uint)part.Height);
                }
                return (int)hash;
            }
        }

        /// <summary>
        /// The ground-floor walls that face into their block, in the order the
        /// city was built.
        /// </summary>
        private List<InnerWall> FindInnerWalls()
        {
            float pitch = Config.BlockPitch;
            var walls = new List<InnerWall>();
            foreach (BuildingPart part in parts)
            {
                if (part.Min.y > 0.01f) continue;

                float x0 = part.Min.x;
                float z0 = part.Min.z;
                float x1 = x0 + part.Size.x;
                float z1 = z0 + part.Size.z;
                var block = new Vector2Int(
                    Mathf.FloorToInt((0.5f * (x0 + x1) - BlockInset) / pitch),
                    Mathf.FloorToInt((0.5f * (z0 + z1) - BlockInset) / pitch));
                float blockX = block.x * pitch + BlockInset;
                float blockZ = block.y * pitch + BlockInset;

                // A wall more than a setback away from the block's edge faces inwards.
                if (blockX + BlockSpan - x1 > 3f)
                    walls.Add(Wall(block, new Vector2(x1, z0), Vector2.up, z1 - z0, Vector2.right));
                if (x0 - blockX > 3f)
                    walls.Add(Wall(block, new Vector2(x0, z0), Vector2.up, z1 - z0, Vector2.left));
                if (blockZ + BlockSpan - z1 > 3f)
                    walls.Add(Wall(block, new Vector2(x0, z1), Vector2.right, x1 - x0, Vector2.up));
                if (z0 - blockZ > 3f)
                    walls.Add(Wall(block, new Vector2(x0, z0), Vector2.right, x1 - x0, Vector2.down));
            }
            return walls;
        }

        private static InnerWall Wall(Vector2Int block, Vector2 start, Vector2 along, float length,
                                      Vector2 outward)
        {
            return new InnerWall
            {
                Block = block, Start = start, Along = along, Length = length, Outward = outward
            };
        }

        /// <summary>
        /// Stands dumpsters against the walls that face an alley or a yard. Where
        /// they go depends on the walls alone, so the city's own random sequence
        /// is left untouched.
        /// </summary>
        private void GenerateDumpsters()
        {
            if (!Config.Dumpsters) return;

            var served = new HashSet<Vector2Int>();
            var spare = new Dictionary<Vector2Int, NeonDumpster>();
            foreach (InnerWall wall in FindInnerWalls())
            {
                AddDumpsters(wall.Block, wall.Start, wall.Along, wall.Length, wall.Outward,
                             served, spare);
            }

            // Every block with somewhere to put one gets at least one.
            foreach (KeyValuePair<Vector2Int, NeonDumpster> entry in spare)
            {
                if (!served.Contains(entry.Key) && HasRoomForDumpster(entry.Value))
                    AddDumpster(entry.Value);
            }
        }

        /// <param name="start">One end of the wall, as (x, z).</param>
        /// <param name="along">Unit direction the wall runs in.</param>
        /// <param name="outward">Unit normal of the wall.</param>
        private void AddDumpsters(Vector2Int block, Vector2 start, Vector2 along, float length,
                                  Vector2 outward, HashSet<Vector2Int> served,
                                  Dictionary<Vector2Int, NeonDumpster> spare)
        {
            const float cornerClearance = 3.5f;
            int slots = length > 30f ? 2 : 1;
            float slotLength = length / slots;
            if (slotLength < 2f * cornerClearance + 0.5f) return;

            for (int slot = 0; slot < slots; slot++)
            {
                int face = outward.x > 0.5f ? 0 : outward.x < -0.5f ? 1 : outward.y > 0.5f ? 2 : 3;
                uint hash = Hash(Mathf.RoundToInt(start.x * 2f), slot + 4 * face,
                                 Mathf.RoundToInt(start.y * 2f));
                float t = slot * slotLength + cornerClearance +
                          ((hash >> 16) & 0xFFFFu) / 65535f * (slotLength - 2f * cornerClearance);

                var dumpster = new NeonDumpster
                {
                    Center = start + along * t + outward * (DumpsterWallGap + 0.5f * DumpsterDepth),
                    Facing = outward,
                    HalfSize = new Vector2(
                        0.5f * (Mathf.Abs(along.x) * DumpsterLength + Mathf.Abs(outward.x) * DumpsterDepth),
                        0.5f * (Mathf.Abs(along.y) * DumpsterLength + Mathf.Abs(outward.y) * DumpsterDepth))
                };
                if (!HasRoomForDumpster(dumpster)) continue;

                if ((hash & 0xFFFFu) < DumpsterChance * 65536f)
                {
                    AddDumpster(dumpster);
                    served.Add(block);
                }
                else if (!spare.ContainsKey(block))
                {
                    spare.Add(block, dumpster);
                }
            }
        }

        /// <summary>
        /// A dumpster needs open ground in front of it, must stay inside its
        /// block and may not crowd another one.
        /// </summary>
        private bool HasRoomForDumpster(NeonDumpster dumpster)
        {
            Vector2 front = dumpster.Center + dumpster.Facing * (0.5f * DumpsterDepth + 1.1f);
            if (!IsOffRoad(front) || IsInsideBuilding(new Vector3(front.x, 0f, front.y)))
                return false;
            if (IsInsideBuilding(new Vector3(dumpster.Center.x, 0f, dumpster.Center.y) +
                                 new Vector3(dumpster.Facing.x, 0f, dumpster.Facing.y) * 0.4f))
                return false;

            foreach (NeonDumpster other in dumpsters)
            {
                if ((other.Center - dumpster.Center).sqrMagnitude < 4f * 4f) return false;
            }
            return true;
        }

        private void AddDumpster(NeonDumpster dumpster)
        {
            dumpsters.Add(dumpster);
            AddFootprint(dumpster.Center, dumpster.HalfSize);
        }

        /// <summary>
        /// Stands one kiosk in every square of blocks, against the wall that
        /// lies deepest inside its block. Like the dumpsters, where they go
        /// depends on the walls alone.
        /// </summary>
        private void GenerateKiosks()
        {
            int side = 2 * BlocksPerSide;
            int spacing = Mathf.Clamp(Config.KioskSpacing, 1, side);
            int squares = (side + spacing - 1) / spacing;
            var best = new NeonKiosk[squares * squares];
            var bestScore = new float[squares * squares];
            int homeSquare = SquareOf(HomeBlock, spacing, squares);
            Vector2 home = BlockCentre(HomeBlock);

            foreach (InnerWall wall in FindInnerWalls())
            {
                if (wall.Length < 2f * KioskCornerClearance) continue;

                // As near the middle of the block as the wall comes, then step
                // by step to either side until there is room.
                Vector2 centre = BlockCentre(wall.Block);
                float middle = Mathf.Clamp(Vector2.Dot(centre - wall.Start, wall.Along),
                                           KioskCornerClearance, wall.Length - KioskCornerClearance);
                NeonKiosk kiosk = null;
                for (int step = 0; step < 9 && kiosk == null; step++)
                {
                    float t = middle + ((step & 1) == 0 ? 2f : -2f) * ((step + 1) / 2);
                    if (t < KioskCornerClearance || t > wall.Length - KioskCornerClearance) continue;
                    NeonKiosk candidate = KioskAt(wall, t);
                    if (HasRoomForKiosk(candidate)) kiosk = candidate;
                }
                if (kiosk == null) continue;

                // The further from every street the better. Only the square
                // the game starts in takes the one nearest the start instead.
                int square = SquareOf(wall.Block, spacing, squares);
                Vector2 offset = kiosk.Center - centre;
                float depth = 0.5f * BlockSpan - Mathf.Max(Mathf.Abs(offset.x), Mathf.Abs(offset.y));
                float score = square == homeSquare ? -Vector2.Distance(kiosk.Center, home) : depth;
                if (best[square] != null && score <= bestScore[square]) continue;
                best[square] = kiosk;
                bestScore[square] = score;
            }

            foreach (NeonKiosk kiosk in best)
            {
                if (kiosk == null) continue;
                kiosks.Add(kiosk);
                AddFootprint(kiosk.Center, kiosk.HalfSize);
            }
        }

        private static int SquareOf(Vector2Int block, int spacing, int squares)
        {
            int i = Mathf.Clamp((block.x + BlocksPerSide) / spacing, 0, squares - 1);
            int j = Mathf.Clamp((block.y + BlocksPerSide) / spacing, 0, squares - 1);
            return j * squares + i;
        }

        private Vector2 BlockCentre(Vector2Int block)
        {
            float offset = BlockInset + 0.5f * BlockSpan;
            return new Vector2(block.x * Config.BlockPitch + offset, block.y * Config.BlockPitch + offset);
        }

        private static NeonKiosk KioskAt(InnerWall wall, float t)
        {
            Vector2 along = wall.Along;
            Vector2 outward = wall.Outward;
            return new NeonKiosk
            {
                Center = wall.Start + along * t + outward * (KioskWallGap + 0.5f * KioskDepth),
                Facing = outward,
                HalfSize = new Vector2(
                    0.5f * (Mathf.Abs(along.x) * KioskLength + Mathf.Abs(outward.x) * KioskDepth),
                    0.5f * (Mathf.Abs(along.y) * KioskLength + Mathf.Abs(outward.y) * KioskDepth))
            };
        }

        /// <summary>
        /// A kiosk needs open ground in front of it and at both ends, and keeps
        /// its distance from the dumpsters so that the alley stays passable.
        /// </summary>
        private bool HasRoomForKiosk(NeonKiosk kiosk)
        {
            Vector2 front = kiosk.Center + kiosk.Facing * (0.5f * KioskDepth + 1.1f);
            if (!IsOffRoad(front) || IsInsideBuilding(new Vector3(front.x, 0f, front.y)))
                return false;

            Vector2 along = new Vector2(-kiosk.Facing.y, kiosk.Facing.x);
            for (int end = -1; end <= 1; end++)
            {
                Vector2 point = kiosk.Center + along * (0.5f * KioskLength * end) + kiosk.Facing * 0.4f;
                if (IsInsideBuilding(new Vector3(point.x, 0f, point.y))) return false;
            }

            foreach (NeonDumpster dumpster in dumpsters)
            {
                if ((dumpster.Center - kiosk.Center).sqrMagnitude <
                    KioskDumpsterClearance * KioskDumpsterClearance) return false;
            }
            return true;
        }

        private void AddFootprint(Vector2 center, Vector2 halfSize)
        {
            blockProps[BlockSlot(center)].Add(new Footprint { Center = center, HalfSize = halfSize });
            blockSlack = Mathf.Max(blockSlack, Overhang(center - halfSize, center + halfSize));
        }

        private void IndexBlocks()
        {
            int count = 4 * BlocksPerSide * BlocksPerSide;
            blockParts = new List<BuildingPart>[count];
            blockProps = new List<Footprint>[count];
            for (int i = 0; i < count; i++)
            {
                blockParts[i] = new List<BuildingPart>(4);
                blockProps[i] = new List<Footprint>(4);
            }

            foreach (BuildingPart part in parts)
            {
                if (part.Min.y > 0.01f) continue;
                Vector2 min = new Vector2(part.Min.x, part.Min.z);
                Vector2 max = min + new Vector2(part.Size.x, part.Size.z);
                blockParts[BlockSlot((min + max) * 0.5f)].Add(part);
                blockSlack = Mathf.Max(blockSlack, Overhang(min, max));
            }
        }

        /// <summary>Index of the block a point is in, or of the nearest one.</summary>
        private int BlockSlot(Vector2 point)
        {
            float pitch = Config.BlockPitch;
            int i = Mathf.Clamp(Mathf.FloorToInt((point.x - BlockInset) / pitch),
                                -BlocksPerSide, BlocksPerSide - 1);
            int j = Mathf.Clamp(Mathf.FloorToInt((point.y - BlockInset) / pitch),
                                -BlocksPerSide, BlocksPerSide - 1);
            return (j + BlocksPerSide) * 2 * BlocksPerSide + i + BlocksPerSide;
        }

        /// <summary>
        /// How far a rectangle sticks out of the block it is filed under.
        /// Nothing should, but the queries allow for whatever does.
        /// </summary>
        private float Overhang(Vector2 min, Vector2 max)
        {
            float pitch = Config.BlockPitch;
            Vector2 centre = (min + max) * 0.5f;
            float blockX = Mathf.Clamp(Mathf.Floor((centre.x - BlockInset) / pitch),
                                       -BlocksPerSide, BlocksPerSide - 1) * pitch + BlockInset;
            float blockZ = Mathf.Clamp(Mathf.Floor((centre.y - BlockInset) / pitch),
                                       -BlocksPerSide, BlocksPerSide - 1) * pitch + BlockInset;
            return Mathf.Max(
                Mathf.Max(blockX - min.x, max.x - blockX - BlockSpan),
                Mathf.Max(Mathf.Max(blockZ - min.y, max.y - blockZ - BlockSpan), 0f));
        }

        /// <summary>The run of blocks along one axis that the span min..max reaches into.</summary>
        private void BlockRun(float min, float max, float margin, out int first, out int last)
        {
            float pitch = Config.BlockPitch;
            margin += blockSlack;
            first = Mathf.Max(-BlocksPerSide,
                              Mathf.CeilToInt((min - margin - BlockInset - BlockSpan) / pitch));
            last = Mathf.Min(BlocksPerSide - 1,
                             Mathf.FloorToInt((max + margin - BlockInset) / pitch));
        }

        private void CreateLodBuffer()
        {
            lodData = new BoxInstance[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                lodData[i] = new BoxInstance
                {
                    MinAndColor = new Vector4(parts[i].Min.x, parts[i].Min.y, parts[i].Min.z,
                                              parts[i].ColorIndex + 8 * parts[i].AccentIndex),
                    SizeAndFx = parts[i].Size
                };
            }
            lodBuffer = new ComputeBuffer(parts.Count, BoxInstance.Stride);
            lodBuffer.SetData(lodData);

            lodProperties = new MaterialPropertyBlock();
            lodProperties.SetBuffer(InstancesId, lodBuffer);
            lodProperties.SetFloat(ModeId, 1f);
        }

        /// <summary>How many bricks a part is built from. Known before they are generated.</summary>
        public static int BrickCount(BuildingPart part)
        {
            return (part.Width + part.Depth - 2) * part.Height;
        }

        public void EnsureBricks(BuildingPart part)
        {
            if (part.BricksGenerated) return;

            int courseCount = part.Height;
            int brickCount = BrickCount(part);
            part.Removed = new int[brickCount];
            part.Bricks = new BoxInstance[brickCount];
            int index = 0;

            for (int course = 0; course < courseCount; course++)
            {
                int y = Mathf.RoundToInt(part.Min.y) + course;
                if ((course & 1) == 0)
                {
                    for (int i = 0; i < part.Width / 2; i++)
                    {
                        AddBrick(part, index++, part.Min.x + 2 * i, y, part.Min.z, 2, 1);
                        AddBrick(part, index++, part.Min.x + 2 * i, y, part.Min.z + part.Depth - 1, 2, 1);
                    }
                    for (int i = 0; i < (part.Depth - 2) / 2; i++)
                    {
                        AddBrick(part, index++, part.Min.x, y, part.Min.z + 1 + 2 * i, 1, 2);
                        AddBrick(part, index++, part.Min.x + part.Width - 1, y, part.Min.z + 1 + 2 * i, 1, 2);
                    }
                }
                else
                {
                    for (int i = 0; i < part.Depth / 2; i++)
                    {
                        AddBrick(part, index++, part.Min.x, y, part.Min.z + 2 * i, 1, 2);
                        AddBrick(part, index++, part.Min.x + part.Width - 1, y, part.Min.z + 2 * i, 1, 2);
                    }
                    for (int i = 0; i < (part.Width - 2) / 2; i++)
                    {
                        AddBrick(part, index++, part.Min.x + 1 + 2 * i, y, part.Min.z, 2, 1);
                        AddBrick(part, index++, part.Min.x + 1 + 2 * i, y, part.Min.z + part.Depth - 1, 2, 1);
                    }
                }
            }

            // The walls are one brick thick. One more box fills the space behind
            // them, so a hole shows a dark interior instead of the sky. It sits
            // after the bricks: buffer index and brick index stay the same.
            coreScratch[0] = new BoxInstance
            {
                MinAndColor = new Vector4(part.Min.x + 1f, part.Min.y, part.Min.z + 1f,
                                          part.ColorIndex),
                SizeAndFx = new Vector4(part.Width - 2, part.Height, part.Depth - 2, 1f)
            };

            // Bricks taken in an earlier session are gone from the start.
            if (part.SavedHoles != null)
            {
                for (int i = 0; i < brickCount; i++)
                {
                    if ((part.SavedHoles[i >> 3] & (1 << (i & 7))) == 0) continue;
                    part.Removed[i] = 1;
                    part.Bricks[i].SizeAndFx = Vector4.zero;
                }
                part.SavedHoles = null;
            }

            part.BricksGenerated = true;
            part.BrickBuffer = new ComputeBuffer(brickCount + 1, BoxInstance.Stride);
            part.BrickBuffer.SetData(part.Bricks, 0, 0, brickCount);
            part.BrickBuffer.SetData(coreScratch, 0, brickCount, 1);

            part.BrickProperties = new MaterialPropertyBlock();
            part.BrickProperties.SetBuffer(InstancesId, part.BrickBuffer);
            part.BrickProperties.SetFloat(ModeId, 0f);
            part.BrickProperties.SetVector(BuildingMinId, part.Min);
            part.BrickProperties.SetVector(BuildingMaxId, part.Min + part.Size);
            part.BrickProperties.SetVector(PartColorsId,
                new Vector4(part.ColorIndex, part.AccentIndex, 0f, 0f));
        }

        private void AddBrick(BuildingPart part, int index, float x, float y, float z,
                              float sizeX, float sizeZ)
        {
            // Glass bricks carry the part's second hue. The choice depends on the
            // position alone, never on the order in which parts are generated.
            bool window = IsWindowBrick(Mathf.FloorToInt(x + 0.5f), Mathf.FloorToInt(y + 0.5f),
                                        Mathf.FloorToInt(z + 0.5f));
            int colorIndex = window ? part.AccentIndex : part.ColorIndex;
            part.Bricks[index] = new BoxInstance
            {
                MinAndColor = new Vector4(x, y, z, colorIndex),
                SizeAndFx = new Vector4(sizeX, 1f, sizeZ, 0f)
            };
        }

        /// <summary>Whether a building stands between two points at street level.</summary>
        public bool IsSegmentBlocked(Vector2 start, Vector2 end)
        {
            return IsLineBlocked(start, end, 0f, false);
        }

        public bool IsInsideBuilding(Vector3 position)
        {
            return IsPointBlocked(position, false);
        }

        /// <summary>
        /// Whether the player cannot stand here: a building, a dumpster or a
        /// kiosk is in the way.
        /// </summary>
        public bool IsBlocked(Vector3 position)
        {
            return IsPointBlocked(position, true);
        }

        /// <summary>
        /// Whether someone on foot cannot walk the straight line from start to
        /// end while keeping the margin clear of every wall, dumpster and kiosk.
        /// </summary>
        public bool IsWalkBlocked(Vector2 start, Vector2 end, float margin)
        {
            return IsLineBlocked(start, end, margin, true);
        }

        /// <summary>
        /// The wall someone at street level has in front of them: where a
        /// line from a point first meets a building within reach, which way
        /// that wall faces and how high it stands. The point is kept the
        /// clearance away from both ends of the wall.
        /// </summary>
        public bool TryFindWall(Vector2 from, Vector2 direction, float reach, float clearance,
                                out Vector2 point, out Vector2 outward, out float height)
        {
            point = from;
            outward = Vector2.zero;
            height = 0f;
            float length = direction.magnitude;
            if (length < 0.0001f) return false;
            direction /= length;

            Vector2 end = from + direction * reach;
            BlockRun(Mathf.Min(from.x, end.x), Mathf.Max(from.x, end.x), 0f, out int i0, out int i1);
            BlockRun(Mathf.Min(from.y, end.y), Mathf.Max(from.y, end.y), 0f, out int j0, out int j1);
            int side = 2 * BlocksPerSide;
            float nearest = reach;
            bool found = false;
            for (int j = j0; j <= j1; j++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    int slot = (j + BlocksPerSide) * side + i + BlocksPerSide;
                    foreach (BuildingPart part in blockParts[slot])
                    {
                        Vector2 boxMin = new Vector2(part.Min.x, part.Min.z);
                        Vector2 boxMax = boxMin + new Vector2(part.Size.x, part.Size.z);

                        // Where the line goes into the footprint, and through which side.
                        float enter = 0f;
                        float leave = nearest;
                        int entered = -1;
                        for (int axis = 0; axis < 2 && enter <= leave; axis++)
                        {
                            float origin = axis == 0 ? from.x : from.y;
                            float delta = axis == 0 ? direction.x : direction.y;
                            float min = axis == 0 ? boxMin.x : boxMin.y;
                            float max = axis == 0 ? boxMax.x : boxMax.y;
                            if (Mathf.Abs(delta) < 0.0001f)
                            {
                                if (origin < min || origin > max) leave = -1f;
                                continue;
                            }
                            float t0 = (min - origin) / delta;
                            float t1 = (max - origin) / delta;
                            if (t0 > t1) (t0, t1) = (t1, t0);
                            if (t0 > enter)
                            {
                                enter = t0;
                                entered = axis;
                            }
                            leave = Mathf.Min(leave, t1);
                        }
                        // No side to go in through means the line starts inside.
                        if (entered < 0 || enter > leave) continue;

                        nearest = enter;
                        found = true;
                        point = from + direction * enter;
                        height = part.Size.y;
                        if (entered == 0)
                        {
                            outward = new Vector2(direction.x > 0f ? -1f : 1f, 0f);
                            point.x = direction.x > 0f ? boxMin.x : boxMax.x;
                            point.y = AlongWall(point.y, boxMin.y, boxMax.y, clearance);
                        }
                        else
                        {
                            outward = new Vector2(0f, direction.y > 0f ? -1f : 1f);
                            point.y = direction.y > 0f ? boxMin.y : boxMax.y;
                            point.x = AlongWall(point.x, boxMin.x, boxMax.x, clearance);
                        }
                    }
                }
            }
            return found;
        }

        /// <summary>A place along a wall, kept the clearance away from its two ends.</summary>
        private static float AlongWall(float at, float start, float end, float clearance)
        {
            return end - start > 2f * clearance
                ? Mathf.Clamp(at, start + clearance, end - clearance)
                : 0.5f * (start + end);
        }

        private bool IsPointBlocked(Vector3 position, bool propsToo)
        {
            // Half the width of whoever is asking.
            const float body = 0.4f;
            BlockRun(position.x, position.x, body, out int i0, out int i1);
            BlockRun(position.z, position.z, body, out int j0, out int j1);
            int side = 2 * BlocksPerSide;
            for (int j = j0; j <= j1; j++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    int slot = (j + BlocksPerSide) * side + i + BlocksPerSide;
                    foreach (BuildingPart part in blockParts[slot])
                    {
                        if (position.x >= part.Min.x - body &&
                            position.x <= part.Min.x + part.Size.x + body &&
                            position.z >= part.Min.z - body &&
                            position.z <= part.Min.z + part.Size.z + body)
                        {
                            return true;
                        }
                    }
                    if (!propsToo) continue;

                    foreach (Footprint prop in blockProps[slot])
                    {
                        if (Mathf.Abs(position.x - prop.Center.x) <= prop.HalfSize.x + body &&
                            Mathf.Abs(position.z - prop.Center.y) <= prop.HalfSize.y + body)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private bool IsLineBlocked(Vector2 start, Vector2 end, float margin, bool propsToo)
        {
            Vector2 pad = new Vector2(margin, margin);
            BlockRun(Mathf.Min(start.x, end.x), Mathf.Max(start.x, end.x), margin, out int i0, out int i1);
            BlockRun(Mathf.Min(start.y, end.y), Mathf.Max(start.y, end.y), margin, out int j0, out int j1);
            int side = 2 * BlocksPerSide;
            for (int j = j0; j <= j1; j++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    int slot = (j + BlocksPerSide) * side + i + BlocksPerSide;
                    foreach (BuildingPart part in blockParts[slot])
                    {
                        Vector2 boxMin = new Vector2(part.Min.x, part.Min.z);
                        Vector2 boxMax = boxMin + new Vector2(part.Size.x, part.Size.z);
                        if (SegmentIntersectsBounds(start, end, boxMin - pad, boxMax + pad)) return true;
                    }
                    if (!propsToo) continue;

                    foreach (Footprint prop in blockProps[slot])
                    {
                        if (SegmentIntersectsBounds(start, end,
                                                    prop.Center - prop.HalfSize - pad,
                                                    prop.Center + prop.HalfSize + pad))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Whether the point lies inside a block, where no car can go: buildings,
        /// the alleys between them and their yards.
        /// </summary>
        public bool IsOffRoad(Vector2 point)
        {
            float pitch = Config.BlockPitch;
            float edge = StreetLimit - BlockInset;
            if (Mathf.Abs(point.x) >= edge || Mathf.Abs(point.y) >= edge) return false;
            return Mathf.Repeat(point.x - BlockInset, pitch) < BlockSpan &&
                   Mathf.Repeat(point.y - BlockInset, pitch) < BlockSpan;
        }

        private static bool SegmentIntersectsBounds(Vector2 a, Vector2 b,
                                                    Vector2 boxMin, Vector2 boxMax)
        {
            Vector2 direction = b - a;
            float nearT = 0f;
            float farT = 1f;
            for (int axis = 0; axis < 2; axis++)
            {
                float origin = axis == 0 ? a.x : a.y;
                float delta = axis == 0 ? direction.x : direction.y;
                float min = axis == 0 ? boxMin.x : boxMin.y;
                float max = axis == 0 ? boxMax.x : boxMax.y;
                if (Mathf.Abs(delta) < 0.0001f)
                {
                    if (origin < min || origin > max) return false;
                    continue;
                }
                float t0 = (min - origin) / delta;
                float t1 = (max - origin) / delta;
                if (t0 > t1) (t0, t1) = (t1, t0);
                nearT = Mathf.Max(nearT, t0);
                farT = Mathf.Min(farT, t1);
                if (nearT > farT) return false;
            }
            return true;
        }

        public bool TryGetTarget(Ray ray, float reach, out BuildingPart part, out int brickIndex)
        {
            part = null;
            brickIndex = -1;
            float nearestDistance = reach;

            foreach (BuildingPart candidate in parts)
            {
                // A brick within reach means its building part is within reach too.
                if (candidate.Bounds.SqrDistance(ray.origin) > reach * reach) continue;

                EnsureBricks(candidate);
                for (int i = 0; i < candidate.Removed.Length; i++)
                {
                    if (candidate.Removed[i] != 0) continue;
                    Vector3 min = candidate.Bricks[i].MinAndColor;
                    Vector3 size = candidate.Bricks[i].SizeAndFx;
                    Bounds brickBounds = new Bounds(min + size * 0.5f, size);
                    if (!brickBounds.IntersectRay(ray, out float distance)) continue;
                    if (distance <= nearestDistance)
                    {
                        nearestDistance = distance;
                        part = candidate;
                        brickIndex = i;
                    }
                }
            }
            return part != null;
        }

        public void RemoveBrick(BuildingPart part, int brickIndex)
        {
            if (part == null || !part.BricksGenerated ||
                brickIndex < 0 || brickIndex >= part.Removed.Length ||
                part.Removed[brickIndex] != 0) return;

            part.Removed[brickIndex] = 1;
            part.RemovedCount++;
            part.Bricks[brickIndex].SizeAndFx = Vector4.zero;
            part.BrickBuffer.SetData(part.Bricks, brickIndex, brickIndex, 1);
        }

        // ---- Holes, for the saved game -----------------------------------
        // Which bricks of a part are gone is one bit per brick, in the order
        // the bricks are generated in.

        /// <summary>The bricks taken from a part, or null if it is whole.</summary>
        public byte[] GetHoles(BuildingPart part)
        {
            if (part.RemovedCount == 0) return null;
            if (!part.BricksGenerated) return part.SavedHoles;

            byte[] holes = new byte[(part.Removed.Length + 7) / 8];
            for (int i = 0; i < part.Removed.Length; i++)
            {
                if (part.Removed[i] != 0) holes[i >> 3] |= (byte)(1 << (i & 7));
            }
            return holes;
        }

        /// <summary>
        /// Takes the bricks of a saved game out of a part again. Returns how
        /// many that is, or 0 if the holes do not fit the part. The part must
        /// not be the one under the crosshair.
        /// </summary>
        public int SetHoles(int partIndex, int brickCount, byte[] holes)
        {
            if (partIndex < 0 || partIndex >= parts.Count || holes == null) return 0;

            BuildingPart part = parts[partIndex];
            if (brickCount != BrickCount(part) || holes.Length != (brickCount + 7) / 8) return 0;

            int removed = 0;
            for (int i = 0; i < brickCount; i++)
            {
                if ((holes[i >> 3] & (1 << (i & 7))) != 0) removed++;
            }

            // The holes are cut when the part's bricks are next generated.
            DropBricks(part);
            part.SavedHoles = removed > 0 ? holes : null;
            part.RemovedCount = removed;
            return removed;
        }

        /// <summary>Puts every taken brick back. Nothing may be under the crosshair.</summary>
        public void RestoreAllBricks()
        {
            foreach (BuildingPart part in parts)
            {
                if (part.RemovedCount == 0) continue;
                DropBricks(part);
                part.SavedHoles = null;
                part.RemovedCount = 0;
            }
        }

        /// <summary>Forgets a part's bricks. They are generated afresh when next needed.</summary>
        private static void DropBricks(BuildingPart part)
        {
            if (!part.BricksGenerated) return;
            part.BrickBuffer.Release();
            part.BrickBuffer = null;
            part.Bricks = null;
            part.Removed = null;
            part.BricksGenerated = false;
        }

        private void UpdateSharedProperties(Vector3 cameraPosition)
        {
            Vector4[] palette = Palette;

            // Read by every shader through NeonCommon.hlsl.
            Shader.SetGlobalVectorArray(PaletteId, palette);
            Shader.SetGlobalVector(ViewerPosId, cameraPosition);
            Shader.SetGlobalFloat(GlowRangeId, Config.GlowRange);
            Shader.SetGlobalFloat(DistantFloorId, Config.DistantFloor);
            Shader.SetGlobalFloat(LineWidthId, Config.LineWidth);
            Shader.SetGlobalFloat(PixelMinId, Config.PixelMin);
            Shader.SetGlobalFloat(PixelMaxId, Config.PixelMax);
            Shader.SetGlobalFloat(BeltSpacingId, Config.BeltSpacing);
            Shader.SetGlobalFloat(NeonGainId, Config.NeonGain);
            Shader.SetGlobalFloat(NeonSurfaceId, Config.SurfaceLight);
            Shader.SetGlobalFloat(NeonWindowGlowId, Config.WindowGlow);
            Shader.SetGlobalFloat(NeonInteriorsId, Config.Interiors ? 1f : 0f);

            boxMaterial.SetFloat(LightReachId,
                Config.LocalLights ? Config.LightViewDistance + LightReachMargin : 0f);

            groundMaterial.SetVector(GridColorOneId, palette[1]);
            groundMaterial.SetVector(GridColorTwoId, palette[2]);
            groundMaterial.SetVector(CurbColorId, palette[3]);
            groundMaterial.SetVector(LaneColorId, palette[5]);
            groundMaterial.SetFloat(BlockPitchId, Config.BlockPitch);
            groundMaterial.SetFloat(CityLimitId, 300f);
        }

        private void LateUpdate()
        {
            if (!initialized) return;

            Camera mainCamera = Camera.main;
            Vector3 cameraPosition = mainCamera != null
                ? mainCamera.transform.position
                : Vector3.zero;
            UpdateSharedProperties(cameraPosition);

            // Parts within the LOD distance draw as individual bricks. Everything
            // else draws as one box per part, from a single instance buffer in
            // which the brick-mode parts are collapsed to zero size. The shader
            // fades all brick-only detail out by the LOD distance and rebuilds
            // the brick pattern on the boxes, so the switch is not visible.
            float lodDistance = Mathf.Clamp(3.5f * Config.GlowRange, 40f, 90f);
            float holeDistance = Mathf.Max(lodDistance, HoleLodDistance);
            bool lodChanged = false;

            for (int i = 0; i < parts.Count; i++)
            {
                BuildingPart part = parts[i];
                float reach = part.RemovedCount > 0 ? holeDistance : lodDistance;
                bool drawAsBricks = part.Bounds.SqrDistance(cameraPosition) <= reach * reach;

                if (drawAsBricks != part.DrawnAsBricks)
                {
                    part.DrawnAsBricks = drawAsBricks;
                    lodData[i].SizeAndFx = drawAsBricks ? Vector4.zero : (Vector4)part.Size;
                    lodChanged = true;
                }
                if (!drawAsBricks) continue;

                EnsureBricks(part);
                RenderParams brickParams = new RenderParams(boxMaterial)
                {
                    layer = CityLayer,
                    worldBounds = part.Bounds,
                    matProps = part.BrickProperties,
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = false
                };
                Graphics.RenderMeshPrimitives(brickParams, unitCube, 0, part.Bricks.Length + 1);
            }

            if (lodChanged) lodBuffer.SetData(lodData);

            RenderParams lodParams = new RenderParams(boxMaterial)
            {
                layer = CityLayer,
                worldBounds = new Bounds(new Vector3(0f, 80f, 0f), new Vector3(700f, 200f, 700f)),
                matProps = lodProperties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderMeshPrimitives(lodParams, unitCube, 0, parts.Count);

            // The street reflection is rendered from below, so it must not see the street.
            RenderParams groundParams = new RenderParams(groundMaterial)
            {
                layer = NeonLayers.PlayerViewOnly,
                worldBounds = new Bounds(Vector3.zero,
                    new Vector3(GroundExtent * 2f, 1f, GroundExtent * 2f)),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderMesh(groundParams, groundMesh, 0, Matrix4x4.identity);
        }
    }
}
