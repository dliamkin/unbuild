using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace NeonCity
{
    /// <summary>One box in an instance buffer. Matches InstanceData in NeonOutlineBox.shader.</summary>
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
        public BoxInstance[] Bricks;
        public ComputeBuffer BrickBuffer;
        public MaterialPropertyBlock BrickProperties;
    }

    public sealed class NeonCityWorld : MonoBehaviour
    {
        private const int BlocksPerSide = 5;
        private const float GroundExtent = 3000f;

        private static readonly int InstancesId = Shader.PropertyToID("_Instances");
        private static readonly int ModeId = Shader.PropertyToID("_Mode");
        private static readonly int BuildingMinId = Shader.PropertyToID("_BuildingMin");
        private static readonly int BuildingMaxId = Shader.PropertyToID("_BuildingMax");
        private static readonly int PaletteId = Shader.PropertyToID("_Palette");
        private static readonly int CameraWorldPositionId = Shader.PropertyToID("_CameraWorldPosition");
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
        private Mesh unitCube;
        private Mesh groundMesh;
        private Material boxMaterial;
        private Material groundMaterial;
        private ComputeBuffer lodBuffer;
        private BoxInstance[] lodData;
        private MaterialPropertyBlock lodProperties;
        private bool initialized;

        public IReadOnlyList<BuildingPart> Parts => parts;
        public NeonCityConfig Config { get; private set; }
        public int TotalBricks { get; private set; }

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
            PropMaterial = CreateMaterial(propShader, "NeonCity/Prop");
            GenerateCity();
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

        private void CreateLodBuffer()
        {
            lodData = new BoxInstance[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                lodData[i] = new BoxInstance
                {
                    MinAndColor = new Vector4(parts[i].Min.x, parts[i].Min.y,
                                              parts[i].Min.z, parts[i].ColorIndex),
                    SizeAndFx = parts[i].Size
                };
            }
            lodBuffer = new ComputeBuffer(parts.Count, BoxInstance.Stride);
            lodBuffer.SetData(lodData);

            lodProperties = new MaterialPropertyBlock();
            lodProperties.SetBuffer(InstancesId, lodBuffer);
            lodProperties.SetFloat(ModeId, 1f);
        }

        public void EnsureBricks(BuildingPart part)
        {
            if (part.BricksGenerated) return;

            int courseCount = part.Height;
            int brickCountPerCourse = part.Width + part.Depth - 2;
            int brickCount = brickCountPerCourse * courseCount;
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

            part.BricksGenerated = true;
            part.BrickBuffer = new ComputeBuffer(brickCount, BoxInstance.Stride);
            part.BrickBuffer.SetData(part.Bricks);

            part.BrickProperties = new MaterialPropertyBlock();
            part.BrickProperties.SetBuffer(InstancesId, part.BrickBuffer);
            part.BrickProperties.SetFloat(ModeId, 0f);
            part.BrickProperties.SetVector(BuildingMinId, part.Min);
            part.BrickProperties.SetVector(BuildingMaxId, part.Min + part.Size);
        }

        private void AddBrick(BuildingPart part, int index, float x, float y, float z,
                              float sizeX, float sizeZ)
        {
            bool secondHue = random.NextDouble() < 0.06;
            int colorIndex = secondHue ? part.AccentIndex : part.ColorIndex;
            part.Bricks[index] = new BoxInstance
            {
                MinAndColor = new Vector4(x, y, z, colorIndex),
                SizeAndFx = new Vector4(sizeX, 1f, sizeZ, 0f)
            };
        }

        public bool IsSegmentBlocked(Vector2 start, Vector2 end)
        {
            foreach (BuildingPart part in parts)
            {
                if (part.Min.y > 0.01f) continue;
                Vector2 boxMin = new Vector2(part.Min.x, part.Min.z);
                Vector2 boxMax = boxMin + new Vector2(part.Size.x, part.Size.z);
                if (SegmentIntersectsBounds(start, end, boxMin, boxMax)) return true;
            }
            return false;
        }

        public bool IsInsideBuilding(Vector3 position)
        {
            foreach (BuildingPart part in parts)
            {
                if (part.Min.y > 0.01f) continue;
                if (position.x >= part.Min.x - 0.4f &&
                    position.x <= part.Min.x + part.Size.x + 0.4f &&
                    position.z >= part.Min.z - 0.4f &&
                    position.z <= part.Min.z + part.Size.z + 0.4f)
                {
                    return true;
                }
            }
            return false;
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

        private void UpdateSharedProperties(Vector3 cameraPosition)
        {
            Vector4[] palette = Palette;

            boxMaterial.SetVectorArray(PaletteId, palette);
            boxMaterial.SetFloat(BeltSpacingId, Config.BeltSpacing);
            SetGlowProperties(boxMaterial, cameraPosition);
            SetGlowProperties(PropMaterial, cameraPosition);
            SetGlowProperties(groundMaterial, cameraPosition);

            groundMaterial.SetVector(GridColorOneId, palette[1]);
            groundMaterial.SetVector(GridColorTwoId, palette[2]);
            groundMaterial.SetVector(CurbColorId, palette[3]);
            groundMaterial.SetVector(LaneColorId, palette[5]);
            groundMaterial.SetFloat(BlockPitchId, Config.BlockPitch);
            groundMaterial.SetFloat(CityLimitId, 300f);
        }

        private void SetGlowProperties(Material material, Vector3 cameraPosition)
        {
            material.SetVector(CameraWorldPositionId, cameraPosition);
            material.SetFloat(GlowRangeId, Config.GlowRange);
            material.SetFloat(DistantFloorId, Config.DistantFloor);
            material.SetFloat(LineWidthId, Config.LineWidth);
            material.SetFloat(PixelMinId, Config.PixelMin);
            material.SetFloat(PixelMaxId, Config.PixelMax);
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
            // which the brick-mode parts are collapsed to zero size.
            float lodDistance = Mathf.Clamp(3.5f * Config.GlowRange, 40f, 90f);
            bool lodChanged = false;

            for (int i = 0; i < parts.Count; i++)
            {
                BuildingPart part = parts[i];
                bool drawAsBricks =
                    part.Bounds.SqrDistance(cameraPosition) <= lodDistance * lodDistance;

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
                    worldBounds = part.Bounds,
                    matProps = part.BrickProperties,
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = false
                };
                Graphics.RenderMeshPrimitives(brickParams, unitCube, 0, part.Bricks.Length);
            }

            if (lodChanged) lodBuffer.SetData(lodData);

            RenderParams lodParams = new RenderParams(boxMaterial)
            {
                worldBounds = new Bounds(new Vector3(0f, 80f, 0f), new Vector3(700f, 200f, 700f)),
                matProps = lodProperties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderMeshPrimitives(lodParams, unitCube, 0, parts.Count);

            RenderParams groundParams = new RenderParams(groundMaterial)
            {
                worldBounds = new Bounds(Vector3.zero,
                    new Vector3(GroundExtent * 2f, 1f, GroundExtent * 2f)),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderMesh(groundParams, groundMesh, 0, Matrix4x4.identity);
        }
    }
}
