using UnityEngine;
using UnityEngine.Rendering;

namespace NeonCity
{
    /// <summary>
    /// Plays the effect of a brick breaking up and being drawn into the tool.
    /// Purely visual: the brick is already gone from the world when this runs.
    /// Publishes _NeonTakeCenter, _NeonTakeHalf and _NeonTakeColor.
    /// </summary>
    /// <remarks>
    /// Each take is one slot of a small ring. A slot costs up to four draws
    /// while it is live: the voxels (one instanced cube per cell, moved entirely
    /// in the vertex shader), the fading shell of the brick, a tether, and a
    /// glow at the tool's emitter. Nothing is simulated or allocated per frame.
    /// Runs before the other components so its lights are first in line for the
    /// few dynamic light slots.
    /// </remarks>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-100)]
    public sealed class NeonCityDematerializer : MonoBehaviour
    {
        public const int MaxActive = 4;

        /// <summary>
        /// Length in seconds of the timeline the effect is authored on. Real time
        /// is scaled so that it spans NeonCityConfig.TakeEffectDuration.
        /// </summary>
        public const float NominalDuration = 0.56f;

        private const float VoxelsPerMetre = 8f;
        private const int MaxVoxels = 2048;
        private const int TetherSegments = 16;
        // Windows of the nominal timeline in which the tether and the glow at
        // the emitter are visible. Outside them their brightness is zero.
        private const float TetherEnd = 0.46f;
        private const float FlareStart = 0.24f;

        // Matches DepthWeight in NeonDematerialize.shader.
        private const float ReleaseDepthWeight = 0.4f;

        // Takes closer together than the cooldown plus this window flash less,
        // so holding the button gives a steady glow instead of a strobe.
        private const float ChainCooldown = 0.22f;
        private const float ChainWindow = 0.4f;

        // Everything the effect draws stays within reach of the player.
        private const float BoundsSize = 16f;
        private const float TeleportDistance = 6f;

        private static readonly int TakeCenterId = Shader.PropertyToID("_NeonTakeCenter");
        private static readonly int TakeHalfId = Shader.PropertyToID("_NeonTakeHalf");
        private static readonly int TakeColorId = Shader.PropertyToID("_NeonTakeColor");

        private static readonly int LayerId = Shader.PropertyToID("_TakeLayer");
        private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
        private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
        private static readonly int CullId = Shader.PropertyToID("_Cull");
        private static readonly int MinId = Shader.PropertyToID("_TakeMin");
        private static readonly int SizeId = Shader.PropertyToID("_TakeSize");
        private static readonly int CellsId = Shader.PropertyToID("_TakeCells");
        private static readonly int HitId = Shader.PropertyToID("_TakeHit");
        private static readonly int NormalId = Shader.PropertyToID("_TakeNormal");
        private static readonly int HueId = Shader.PropertyToID("_TakeHue");
        private static readonly int MuzzleId = Shader.PropertyToID("_NeonTakeMuzzle");
        private static readonly int EmitterId = Shader.PropertyToID("_NeonTakeEmitter");

        private static readonly Vector3 HotWhite = new Vector3(0.8f, 0.9f, 1f);

        private sealed class Slot
        {
            public bool Live;
            public float Start;
            public float Flash;
            public Vector3 Hit;
            public Vector3 Normal;
            public Vector3 Hue;
            public Vector4 Cells;
            public int VoxelCount;
            public MaterialPropertyBlock Block;
        }

        private readonly Vector4[] takeCenters = new Vector4[MaxActive];
        private readonly Vector4[] takeHalves = new Vector4[MaxActive];
        private readonly Vector4[] takeColors = new Vector4[MaxActive];
        private readonly Slot[] slots = new Slot[MaxActive];

        private NeonCityConfig config;
        private NeonCityWorld world;
        private NeonCityLights lights;
        private NeonCityGame game;
        private Camera mainCamera;

        private Material voxelMaterial;
        private Material shellMaterial;
        private Material tetherMaterial;
        private Material flareMaterial;
        private Mesh cube;
        private Mesh ribbon;
        private int newest;
        private int liveCount;
        private int takeCount;
        private bool reactionsPublished;
        private float lastStart = -1000f;
        private Vector3 lastEye;

        public void Initialize(NeonCityConfig cityConfig, NeonCityWorld cityWorld,
                               NeonCityLights cityLights, NeonCityGame cityGame,
                               Camera camera, Shader effectShader)
        {
            config = cityConfig;
            world = cityWorld;
            lights = cityLights;
            game = cityGame;
            mainCamera = camera;
            lastEye = camera.transform.position;

            for (int i = 0; i < slots.Length; i++)
                slots[i] = new Slot { Block = new MaterialPropertyBlock() };

            if (effectShader != null && effectShader.isSupported)
            {
                // Opaque voxels just after the walls; the two glow layers add on top.
                voxelMaterial = CreateMaterial(effectShader, 0f, false, CullMode.Back, 2010);
                shellMaterial = CreateMaterial(effectShader, 1f, true, CullMode.Off, 3010);
                tetherMaterial = CreateMaterial(effectShader, 2f, true, CullMode.Off, 3011);
                flareMaterial = CreateMaterial(effectShader, 3f, true, CullMode.Off, 3012);
                cube = NeonCityGame.CreateBoxMesh();
                ribbon = CreateRibbon(TetherSegments);
            }
            else
            {
                Debug.LogWarning("Neon City: the take effect shader is missing or unsupported. " +
                                 "Bricks will vanish without the effect.");
            }

            game.BrickTaken += Play;
            Upload();
        }

        private void OnDestroy()
        {
            if (game != null) game.BrickTaken -= Play;
            Destroy(voxelMaterial);
            Destroy(shellMaterial);
            Destroy(tetherMaterial);
            Destroy(flareMaterial);
            Destroy(cube);
            Destroy(ribbon);
        }

        private static Material CreateMaterial(Shader shader, float layer, bool additive,
                                               CullMode cull, int queue)
        {
            Material material = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = queue
            };
            material.SetFloat(LayerId, layer);
            material.SetFloat(SrcBlendId, (float)BlendMode.One);
            material.SetFloat(DstBlendId, (float)(additive ? BlendMode.One : BlendMode.Zero));
            material.SetFloat(ZWriteId, additive ? 0f : 1f);
            material.SetFloat(CullId, (float)cull);
            return material;
        }

        /// <summary>A strip of quads: x runs 0..1 along it, y is -1 or 1 across it.</summary>
        private static Mesh CreateRibbon(int segments)
        {
            Vector3[] vertices = new Vector3[(segments + 1) * 2];
            Vector3[] normals = new Vector3[vertices.Length];
            int[] triangles = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                vertices[i * 2] = new Vector3(t, -1f, 0f);
                vertices[i * 2 + 1] = new Vector3(t, 1f, 0f);
                normals[i * 2] = normals[i * 2 + 1] = Vector3.back;
            }
            for (int i = 0; i < segments; i++)
            {
                int v = i * 2;
                int t = i * 6;
                triangles[t] = v;
                triangles[t + 1] = v + 1;
                triangles[t + 2] = v + 3;
                triangles[t + 3] = v;
                triangles[t + 4] = v + 3;
                triangles[t + 5] = v + 2;
            }

            return new Mesh
            {
                name = "Neon Take Tether",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices,
                normals = normals,
                triangles = triangles
            };
        }

        /// <summary>
        /// How strongly matter is pouring into the tool at a point on the nominal
        /// timeline, 0..1. The tool's own reaction follows the same curve.
        /// </summary>
        public static float Arrival(float age)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.24f, 0.36f, age)) *
                   (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.48f, NominalDuration, age)));
        }

        private float TimeScale =>
            NominalDuration / Mathf.Clamp(config.TakeEffectDuration, 0.05f, 5f);

        public void Play(NeonTakeEvent take)
        {
            if (config == null || !config.TakeEffect || voxelMaterial == null) return;

            float now = Time.time;
            float flash = Mathf.Clamp01((now - lastStart - ChainCooldown) / ChainWindow);
            lastStart = now;

            // The ring always overwrites its oldest slot, which with the default
            // timings finished long ago.
            newest = (newest + 1) % MaxActive;
            Slot slot = slots[newest];
            if (!slot.Live) liveCount++;

            Vector3 size = Vector3.Max(take.Size, Vector3.one * 0.01f);
            Vector3 max = take.Min + size;
            float density = VoxelsPerMetre;
            float volume = size.x * size.y * size.z;
            if (volume * density * density * density > MaxVoxels)
                density = Mathf.Pow(MaxVoxels / volume, 1f / 3f);
            int cellsX = Mathf.Max(1, Mathf.FloorToInt(size.x * density + 0.5f));
            int cellsY = Mathf.Max(1, Mathf.FloorToInt(size.y * density + 0.5f));
            int cellsZ = Mathf.Max(1, Mathf.FloorToInt(size.z * density + 0.5f));

            // How far the release front has to travel from the hit point to
            // reach the farthest corner. Depth into the wall counts for less.
            Vector3 hit = take.HitPoint;
            Vector3 normal = take.Normal;
            Vector3 far = new Vector3(Mathf.Max(hit.x - take.Min.x, max.x - hit.x),
                                      Mathf.Max(hit.y - take.Min.y, max.y - hit.y),
                                      Mathf.Max(hit.z - take.Min.z, max.z - hit.z));
            far.x *= Mathf.Lerp(1f, ReleaseDepthWeight, Mathf.Abs(normal.x));
            far.y *= Mathf.Lerp(1f, ReleaseDepthWeight, Mathf.Abs(normal.y));
            far.z *= Mathf.Lerp(1f, ReleaseDepthWeight, Mathf.Abs(normal.z));

            Vector4[] palette = world.Palette;
            Vector4 hue = palette[Mathf.Clamp(take.ColorIndex, 0, palette.Length - 1)];

            slot.Live = true;
            slot.Start = now;
            slot.Flash = flash;
            slot.Hit = hit;
            slot.Normal = normal;
            slot.Hue = hue;
            slot.Cells = new Vector4(cellsX, cellsY, cellsZ, 0f);
            slot.VoxelCount = cellsX * cellsY * cellsZ;

            MaterialPropertyBlock block = slot.Block;
            block.SetVector(SizeId, size);
            // A different scatter for every take, without touching any random stream.
            takeCount++;
            block.SetVector(MinId, new Vector4(take.Min.x, take.Min.y, take.Min.z,
                                               takeCount * 37 % 4096));
            block.SetVector(HitId, new Vector4(hit.x, hit.y, hit.z, Mathf.Max(far.magnitude, 0.05f)));
            block.SetVector(NormalId, new Vector4(normal.x, normal.y, normal.z, flash));
            block.SetVector(HueId, hue);

            // The walls react for longer than the voxels live, so these entries
            // are left to expire by age in the shader.
            Vector3 half = size * 0.5f;
            Vector3 center = take.Min + half;
            takeCenters[newest] = new Vector4(center.x, center.y, center.z, now);
            takeHalves[newest] = new Vector4(half.x, half.y, half.z, Mathf.Lerp(0.3f, 1f, flash));
            takeColors[newest] = new Vector4(hue.x, hue.y, hue.z, 1f);
            Upload();
        }

        /// <summary>Lights: a flash at the brick, then a glow at the emitter as it arrives.</summary>
        private void Update()
        {
            if (config == null) return;
            if (!config.TakeEffect)
            {
                if (liveCount > 0 || reactionsPublished) Clear();
                return;
            }
            if (liveCount == 0) return;

            float now = Time.time;
            float timeScale = TimeScale;
            float intake = 0f;
            foreach (Slot slot in slots)
            {
                if (slot.Live) intake += Arrival((now - slot.Start) * timeScale);
            }
            intake = Mathf.Clamp01(intake);

            Slot latest = slots[newest];
            if (latest.Live)
            {
                float age = (now - latest.Start) * timeScale;
                float level = 4f * latest.Flash * Mathf.Exp(-age / 0.08f) +
                              2f * Mathf.Clamp01(1f - age / 0.25f);
                if (level > 0.01f)
                {
                    lights.Submit(latest.Hit + latest.Normal * 0.3f, latest.Hue * level, 5f, 0.3f);
                }
            }

            if (intake > 0.01f)
            {
                Vector4 emitter = world.Palette[3];
                Vector3 glow = Vector3.Lerp(HotWhite, emitter, 0.5f) * (5f * intake);
                lights.Submit(game.MuzzlePosition, glow, 3f, 0.15f);
            }
        }

        /// <summary>Draws the live effects, after the game has posed the camera and the tool.</summary>
        private void LateUpdate()
        {
            if (config == null || voxelMaterial == null) return;

            // A jump of the camera (the reset after a bust) would drag every
            // stream across the city to the new position.
            Vector3 eye = mainCamera.transform.position;
            if ((eye - lastEye).sqrMagnitude > TeleportDistance * TeleportDistance)
                StopAll();
            lastEye = eye;
            if (liveCount == 0 || !config.TakeEffect) return;

            Shader.SetGlobalVector(MuzzleId, game.MuzzlePosition);
            Shader.SetGlobalVector(EmitterId, world.Palette[3]);

            RenderParams draw = new RenderParams(voxelMaterial)
            {
                camera = mainCamera,
                layer = NeonLayers.PlayerViewOnly,
                worldBounds = new Bounds(eye, Vector3.one * BoundsSize),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };

            float now = Time.time;
            float timeScale = TimeScale;
            for (int i = 0; i < slots.Length; i++)
            {
                Slot slot = slots[i];
                if (!slot.Live) continue;

                float age = (now - slot.Start) * timeScale;
                if (age >= NominalDuration)
                {
                    slot.Live = false;
                    liveCount--;
                    continue;
                }

                slot.Cells.w = age;
                slot.Block.SetVector(CellsId, slot.Cells);
                draw.matProps = slot.Block;

                draw.material = voxelMaterial;
                Graphics.RenderMeshPrimitives(draw, cube, 0, slot.VoxelCount);
                draw.material = shellMaterial;
                Graphics.RenderMeshPrimitives(draw, cube, 0, 1);
                if (age < TetherEnd)
                {
                    draw.material = tetherMaterial;
                    Graphics.RenderMeshPrimitives(draw, ribbon, 0, 1);
                }
                if (age > FlareStart)
                {
                    draw.material = flareMaterial;
                    Graphics.RenderMeshPrimitives(draw, ribbon, 0, 1);
                }
            }
        }

        /// <summary>Ends the visible effects at once. The walls' reaction is left to fade.</summary>
        private void StopAll()
        {
            foreach (Slot slot in slots)
                slot.Live = false;
            liveCount = 0;
        }

        /// <summary>Ends everything, including the reaction on the walls.</summary>
        private void Clear()
        {
            StopAll();
            for (int i = 0; i < MaxActive; i++)
                takeHalves[i] = Vector4.zero;
            Upload();
            reactionsPublished = false;
        }

        private void Upload()
        {
            Shader.SetGlobalVectorArray(TakeCenterId, takeCenters);
            Shader.SetGlobalVectorArray(TakeHalfId, takeHalves);
            Shader.SetGlobalVectorArray(TakeColorId, takeColors);
            reactionsPublished = true;
        }
    }
}
