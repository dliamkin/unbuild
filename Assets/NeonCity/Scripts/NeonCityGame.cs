using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace NeonCity
{
    public enum NeonGameMode
    {
        Attract,
        Play,
        Busted
    }

    /// <summary>Everything the effects and the HUD need to know about one taken brick.</summary>
    public struct NeonTakeEvent
    {
        public Vector3 Min;
        public Vector3 Size;
        public int ColorIndex;

        /// <summary>Where the aim ray entered the brick.</summary>
        public Vector3 HitPoint;

        /// <summary>Outward normal of the face the ray entered through.</summary>
        public Vector3 Normal;

        public int Witnesses;
        public float SuspicionDelta;
    }

    [DisallowMultipleComponent]
    public sealed class NeonCityGame : MonoBehaviour
    {
        private sealed class Citizen
        {
            public Transform Root;
            public Renderer[] Body;
            public Renderer Head;
            public Vector2 BlockCorner;
            public float LoopProgress;
            public float Speed;
            public int Direction;
            public bool SeesPlayer;
            public float Alarm;

            // Presentation only: none of this feeds back into detection.
            public Transform Upper;
            public Transform Neck;
            public Transform LegLeft;
            public Transform LegRight;
            public Transform ArmLeft;
            public Transform ArmRight;
            public Renderer Visor;
            public Renderer[] Mark;
            public GameObject MarkRoot;
            public Vector4 Coat;
            public Vector4 Trousers;
            public float HeadYaw;
            public float Point;
            public int Look = -1;
            public bool Shown = true;
        }

        private sealed class PatrolCar
        {
            public Transform Root;
            public Renderer RedLight;
            public Renderer BlueLight;
            public Vector2 Position;
            public Vector2 LastKnown;
            public bool SawPlayer;
            public bool Arrived;

            // Presentation only.
            public Renderer[] TailLights;
            public bool Stopped;
            public int TailLook = -1;
        }

        private const float CitizenLoopSide = 48f;
        private const float MaxPitch = 83.07f; // 1.45 rad

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int FillId = Shader.PropertyToID("_Fill");
        private static readonly int TargetCenterId = Shader.PropertyToID("_NeonTargetCenter");
        private static readonly int TargetHalfId = Shader.PropertyToID("_NeonTargetHalf");

        // Linear RGB, straight from the design handoff.
        private static readonly Color White = new Color(0.8f, 0.9f, 1f);
        private static readonly Color Amber = new Color(1f, 0.78f, 0.15f);
        private static readonly Color Red = new Color(1f, 0.06f, 0.16f);
        private static readonly Color PoliceBlue = new Color(0.12f, 0.32f, 1f);

        private NeonCityConfig config;
        private NeonCityWorld world;
        private NeonCityBootstrap bootstrap;
        private NeonCityLights lights;
        private Camera cameraComponent;

        private NeonGameMode mode = NeonGameMode.Attract;
        private float yaw;
        private float pitch;
        private Vector3 playerPosition = new Vector3(5f, 0f, 5f);
        private float bob;
        private float coolDown;
        private float recoil;
        private float suspicion;
        private int bricksTaken;
        private BuildingPart targetPart;
        private int targetIndex = -1;
        private BuildingPart lastTakenPart;
        private readonly int[] bricksByColor = new int[6];
        private bool inventoryOpen;
        private float lockMeter;
        private float bustedTimer;
        private float huntExitTimer;
        private bool hunted;
        private bool spotted;
        private Vector2 lastKnownPosition;
        private int activeWatcherCount;

        private readonly List<Citizen> citizens = new List<Citizen>();
        private readonly List<PatrolCar> patrolCars = new List<PatrolCar>();
        private readonly System.Random random = new System.Random(50);
        private MaterialPropertyBlock propBlock;
        private Transform toolRoot;
        private Renderer[] toolProngs;

        // ---- Read-only state for the HUD and effects ----------------------

        public NeonGameMode Mode => mode;
        public float Suspicion => suspicion;
        public bool Hunted => hunted;
        public bool Spotted => spotted;
        public float LockMeter => lockMeter;
        public float HuntExitTimer => huntExitTimer;
        public int BricksTaken => bricksTaken;
        public int ActiveWatcherCount => activeWatcherCount;
        public bool InventoryOpen => inventoryOpen;
        public BuildingPart TargetPart => targetPart;
        public BuildingPart LastTakenPart => lastTakenPart;
        public IReadOnlyList<int> BricksByColor => bricksByColor;

        /// <summary>Time.time of the most recent take, or a large negative number.</summary>
        public float LastTakeTime { get; private set; } = -1000f;

        /// <summary>Raised after a brick has been removed from the world.</summary>
        public event System.Action<NeonTakeEvent> BrickTaken;

        public void Initialize(NeonCityConfig cityConfig, NeonCityWorld cityWorld,
                               NeonCityBootstrap cityBootstrap, NeonCityLights cityLights,
                               Camera camera)
        {
            config = cityConfig;
            world = cityWorld;
            bootstrap = cityBootstrap;
            lights = cityLights;
            cameraComponent = camera;
            propBlock = new MaterialPropertyBlock();
            boxMesh = CreateBoxMesh();
            CreateCitizens();
            CreateTool();
        }

        private void OnDestroy()
        {
            Destroy(boxMesh);
        }

        private void Update()
        {
            if (world == null) return;

            Simulate();

            // Presentation only, so it keeps running while the game is paused or
            // busted: lights that stopped being submitted would go out.
            UpdatePatrolLights();
            UpdateTool();
        }

        private void Simulate()
        {
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            bool clicked = mouse != null && mouse.leftButton.wasPressedThisFrame;

            coolDown = Mathf.Max(0f, coolDown - Time.deltaTime);
            recoil = Mathf.MoveTowards(recoil, 0f, Time.deltaTime * 4f);

            if (mode != NeonGameMode.Play || inventoryOpen)
                PublishAimTarget(false);

            if (mode == NeonGameMode.Attract)
            {
                // The citizens keep walking behind the title screen.
                Vector3 cameraPosition = cameraComponent.transform.position;
                playerPosition = new Vector3(cameraPosition.x, 0f, cameraPosition.z);
                UpdateCitizens();

                bool start = clicked ||
                             (keyboard != null && keyboard.enterKey.wasPressedThisFrame);
                if (start) TakeControl();
                return;
            }

            if (mode == NeonGameMode.Busted)
            {
                bustedTimer -= Time.deltaTime;
                if (bustedTimer <= 0f) ResetAfterBust();
                return;
            }

            // The inventory pauses the game: nothing below runs while it is open.
            if (keyboard != null && keyboard.tabKey.wasPressedThisFrame)
                inventoryOpen = !inventoryOpen;
            if (inventoryOpen) return;

            if (Cursor.lockState != CursorLockMode.Locked)
            {
                // Escape releases the cursor in the Editor. Click to take it back.
                if (clicked)
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }
                clicked = false;
            }
            else if (mouse != null)
            {
                UpdateMouseLook(mouse.delta.ReadValue());
            }

            UpdateMovement(keyboard);
            UpdateRayTarget();
            if (clicked || (keyboard != null && keyboard.eKey.wasPressedThisFrame))
                TakeBrick();
            UpdateCitizens();
            UpdatePatrols();
        }

        /// <summary>Hands the attract camera over to the player from its current pose.</summary>
        private void TakeControl()
        {
            Vector3 euler = cameraComponent.transform.eulerAngles;
            yaw = euler.y;
            pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, euler.x), -MaxPitch, MaxPitch);
            cameraComponent.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

            mode = NeonGameMode.Play;
            bootstrap.PlayerControlled = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            if (toolRoot != null) toolRoot.gameObject.SetActive(config.ShowTool);
        }

        private void UpdateMouseLook(Vector2 mouseDelta)
        {
            float degreesPerPixel = config.LookSensitivity * Mathf.Rad2Deg;
            yaw += mouseDelta.x * degreesPerPixel;
            pitch = Mathf.Clamp(pitch - mouseDelta.y * degreesPerPixel, -MaxPitch, MaxPitch);
            cameraComponent.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        private void UpdateMovement(Keyboard keyboard)
        {
            Vector2 input = Vector2.zero;
            bool running = false;
            if (keyboard != null)
            {
                if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) input.y += 1f;
                if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) input.y -= 1f;
                if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) input.x += 1f;
                if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) input.x -= 1f;
                running = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            }
            if (input.sqrMagnitude > 1f) input.Normalize();

            float speed = running ? config.RunSpeed : config.WalkSpeed;
            Quaternion heading = Quaternion.Euler(0f, yaw, 0f);
            Vector3 movement = heading * new Vector3(input.x, 0f, input.y) *
                               (speed * Time.deltaTime);

            // Axis-separated so the player slides along walls.
            Vector3 next = playerPosition + movement;
            next.x = Mathf.Clamp(next.x, -303f, 303f);
            next.z = Mathf.Clamp(next.z, -303f, 303f);
            if (!world.IsInsideBuilding(new Vector3(next.x, 0f, playerPosition.z)))
                playerPosition.x = next.x;
            if (!world.IsInsideBuilding(new Vector3(playerPosition.x, 0f, next.z)))
                playerPosition.z = next.z;

            if (movement.sqrMagnitude > 0f)
                bob += speed * Time.deltaTime * 1.7f;
            float eyeHeight = config.EyeHeight + Mathf.Sin(bob) * 0.035f;
            cameraComponent.transform.position =
                new Vector3(playerPosition.x, eyeHeight, playerPosition.z);
        }

        private void UpdateRayTarget()
        {
            Ray ray = cameraComponent.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            world.TryGetTarget(ray, config.TakeReach, out targetPart, out targetIndex);
            PublishAimTarget(targetPart != null);
        }

        /// <summary>Tells the brick shader which brick is under the crosshair.</summary>
        private void PublishAimTarget(bool aiming)
        {
            if (!aiming || targetPart == null)
            {
                Shader.SetGlobalVector(TargetCenterId, Vector4.zero);
                return;
            }

            Vector3 min = targetPart.Bricks[targetIndex].MinAndColor;
            Vector3 half = (Vector3)targetPart.Bricks[targetIndex].SizeAndFx * 0.5f;
            Vector3 center = min + half;
            Shader.SetGlobalVector(TargetCenterId, new Vector4(center.x, center.y, center.z, 1f));
            Shader.SetGlobalVector(TargetHalfId, half);
        }

        private void TakeBrick()
        {
            if (coolDown > 0f || targetPart == null) return;

            // Removing a brick zeroes its size, so read everything first.
            BoxInstance brick = targetPart.Bricks[targetIndex];
            int colorIndex = (int)brick.MinAndColor.w;
            bricksByColor[Mathf.Clamp(colorIndex, 0, bricksByColor.Length - 1)]++;
            NeonTakeEvent take = DescribeTake(brick, colorIndex);
            float suspicionBefore = suspicion;

            world.RemoveBrick(targetPart, targetIndex);
            lastTakenPart = targetPart;
            targetPart = null;
            targetIndex = -1;
            bricksTaken++;
            coolDown = config.TakeCooldown;
            recoil = 1f;
            LastTakeTime = Time.time;
            NoteToolTake(colorIndex);

            int witnesses = CountWitnesses();
            suspicion = Mathf.Min(100f, suspicion + (witnesses > 0
                ? 10f + 8f * Mathf.Min(witnesses, 2)
                : 2f));

            if (suspicion >= 100f && !hunted)
                BeginHunt();

            take.Witnesses = witnesses;
            take.SuspicionDelta = suspicion - suspicionBefore;
            PublishAimTarget(false);
            BrickTaken?.Invoke(take);
        }

        private NeonTakeEvent DescribeTake(BoxInstance brick, int colorIndex)
        {
            Vector3 min = brick.MinAndColor;
            Vector3 size = brick.SizeAndFx;
            Bounds bounds = new Bounds(min + size * 0.5f, size);
            Ray ray = cameraComponent.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            Vector3 hit = bounds.IntersectRay(ray, out float distance)
                ? ray.GetPoint(Mathf.Max(distance, 0f))
                : bounds.center;

            // The entry face is the one the hit point sits closest to.
            Vector3 local = hit - bounds.center;
            Vector3 depth = new Vector3(size.x * 0.5f - Mathf.Abs(local.x),
                                        size.y * 0.5f - Mathf.Abs(local.y),
                                        size.z * 0.5f - Mathf.Abs(local.z));
            Vector3 normal;
            if (depth.x <= depth.y && depth.x <= depth.z)
                normal = new Vector3(Mathf.Sign(local.x), 0f, 0f);
            else if (depth.y <= depth.z)
                normal = new Vector3(0f, Mathf.Sign(local.y), 0f);
            else
                normal = new Vector3(0f, 0f, Mathf.Sign(local.z));

            return new NeonTakeEvent
            {
                Min = min,
                Size = size,
                ColorIndex = colorIndex,
                HitPoint = hit,
                Normal = normal
            };
        }

        // ---- Props -------------------------------------------------------
        // Citizens, cars and the tool are built from boxes drawn with the prop
        // shader. Every box has a body (a dark surface that takes the city's
        // light) and neon: lines along its edges and an optional emissive fill.

        private static readonly int BodyId = Shader.PropertyToID("_Body");
        private static readonly int FxId = Shader.PropertyToID("_Fx");

        private static readonly Vector4 NoFx = Vector4.zero;

        private Mesh boxMesh;

        /// <summary>A cube from -0.5 to 0.5 with one flat normal per face.</summary>
        internal static Mesh CreateBoxMesh()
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

            Vector3[] vertices = new Vector3[24];
            Vector3[] normals = new Vector3[24];
            int[] triangles = new int[36];
            for (int face = 0; face < 6; face++)
            {
                Vector3 normal = faceNormals[face];
                Vector3 u = faceU[face];
                Vector3 v = Vector3.Cross(normal, u);
                int first = face * 4;
                vertices[first] = (normal - u - v) * 0.5f;
                vertices[first + 1] = (normal + u - v) * 0.5f;
                vertices[first + 2] = (normal + u + v) * 0.5f;
                vertices[first + 3] = (normal - u + v) * 0.5f;
                for (int k = 0; k < 4; k++) normals[first + k] = normal;

                int t = face * 6;
                triangles[t] = first;
                triangles[t + 1] = first + 1;
                triangles[t + 2] = first + 2;
                triangles[t + 3] = first;
                triangles[t + 4] = first + 2;
                triangles[t + 5] = first + 3;
            }

            Mesh mesh = new Mesh
            {
                name = "Neon Prop Box",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = vertices,
                normals = normals,
                triangles = triangles
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        private Transform CreatePivot(string pivotName, Transform parent, Vector3 localPosition)
        {
            Transform pivot = new GameObject(pivotName).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = localPosition;
            pivot.gameObject.layer = parent.gameObject.layer;
            return pivot;
        }

        /// <param name="lines">Brightness of the edge lines, 1 for the full outline look.</param>
        /// <param name="body">rgb albedo, w gloss.</param>
        private Renderer CreateBox(string boxName, Transform parent, Vector3 localPosition,
                                   Vector3 localScale, Color color, float lines, float fill,
                                   Vector4 body)
        {
            Transform box = CreatePivot(boxName, parent, localPosition);
            box.localScale = localScale;
            box.gameObject.AddComponent<MeshFilter>().sharedMesh = boxMesh;

            MeshRenderer boxRenderer = box.gameObject.AddComponent<MeshRenderer>();
            boxRenderer.sharedMaterial = world.PropMaterial;
            boxRenderer.shadowCastingMode = ShadowCastingMode.Off;
            boxRenderer.receiveShadows = false;
            boxRenderer.lightProbeUsage = LightProbeUsage.Off;
            boxRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            Paint(boxRenderer, color, lines, fill, body, NoFx);
            return boxRenderer;
        }

        private void Paint(Renderer boxRenderer, Color color, float lines, float fill,
                           Vector4 body, Vector4 fx)
        {
            // SetVector, not SetColor: the palette is already linear.
            propBlock.SetVector(ColorId, new Vector4(color.r, color.g, color.b, lines));
            propBlock.SetFloat(FillId, fill);
            propBlock.SetVector(BodyId, body);
            propBlock.SetVector(FxId, fx);
            boxRenderer.SetPropertyBlock(propBlock);
        }

        // ---- Citizens ----------------------------------------------------

        private const int LookCalm = 0;
        private const int LookWatching = 1;
        private const int LookAlarm = 2;

        // Metres walked per full stride cycle, as an angular rate.
        private const float StridePhase = 2f * Mathf.PI / 1.5f;
        private const float LegSwing = 14f;
        private const float HipHeight = 0.85f;
        private const float LegLength = 0.85f;
        private const float ArmLength = 0.62f;
        private const float ShoulderHeight = 0.62f;     // above the hip
        private const float ShoulderOffset = 0.31f;
        private const float HeadTurnTime = 0.06f;       // time constant; settles in about 0.2 s
        private const float MaxHeadTurn = 75f;

        // Beyond this a citizen is a pixel or two of fogged line; not worth
        // six draw calls in each of the two views.
        private const float CitizenDrawDistance = 240f;

        // The alarm pulse and the patrol strobes share one clock, so they never beat.
        private const float SharedPulseRate = 12f;      // rad/s, 1.9 Hz

        // Four wet coats. rgb albedo, w gloss.
        private static readonly Vector4[] CoatTints =
        {
            new Vector4(0.060f, 0.075f, 0.110f, 0.5f),
            new Vector4(0.110f, 0.055f, 0.065f, 0.5f),
            new Vector4(0.055f, 0.090f, 0.085f, 0.5f),
            new Vector4(0.100f, 0.095f, 0.085f, 0.5f)
        };
        private static readonly Vector4 SkinBody = new Vector4(0.075f, 0.075f, 0.085f, 0.4f);
        private static readonly Vector4 VisorBody = new Vector4(0.01f, 0.01f, 0.012f, 0.9f);

        private void CreateCitizens()
        {
            Transform group = new GameObject("Citizens").transform;
            group.SetParent(transform, false);

            for (int i = 0; i < 48; i++)
            {
                // Central 6 x 6 blocks. The loop runs 2 m outside the building line.
                int blockI = random.Next(-3, 3);
                int blockJ = random.Next(-3, 3);

                Vector4 coat = CoatTints[i % CoatTints.Length];
                Vector4 trousers = new Vector4(coat.x * 0.55f, coat.y * 0.55f, coat.z * 0.6f, 0.35f);

                Transform root = new GameObject($"Citizen {i}").transform;
                root.SetParent(group, false);
                Transform upper = CreatePivot("Upper", root, new Vector3(0f, HipHeight, 0f));
                Transform neck = CreatePivot("Neck", upper, new Vector3(0f, 0.65f, 0f));
                Transform mark = CreatePivot("Alarm Mark", upper, new Vector3(0f, 1.04f, 0f));

                Vector3 legSize = new Vector3(0.16f, LegLength, 0.16f);
                Vector3 armSize = new Vector3(0.11f, ArmLength, 0.13f);
                Renderer[] body =
                {
                    CreateBox("Torso", upper, new Vector3(0f, 0.325f, 0f),
                              new Vector3(0.5f, 0.65f, 0.26f), White, 1f, 0f, coat),
                    CreateBox("Leg L", root, new Vector3(-0.12f, 0.425f, 0f), legSize,
                              White, 1f, 0f, trousers),
                    CreateBox("Leg R", root, new Vector3(0.12f, 0.425f, 0f), legSize,
                              White, 1f, 0f, trousers),
                    CreateBox("Arm L", upper, new Vector3(-ShoulderOffset, 0.31f, 0f), armSize,
                              White, 1f, 0f, coat),
                    CreateBox("Arm R", upper, new Vector3(ShoulderOffset, 0.31f, 0f), armSize,
                              White, 1f, 0f, coat)
                };
                Renderer head = CreateBox("Head", neck, new Vector3(0f, 0.13f, 0f),
                                          new Vector3(0.26f, 0.26f, 0.26f), White, 1f, 0f, SkinBody);
                // A strip across the face: it shows which way the head is turned.
                Renderer visor = CreateBox("Visor", neck, new Vector3(0f, 0.15f, 0.125f),
                                           new Vector3(0.2f, 0.055f, 0.03f), White, 0f, 0f, VisorBody);
                Renderer[] markParts =
                {
                    CreateBox("Bar", mark, new Vector3(0f, 0.19f, 0f),
                              new Vector3(0.07f, 0.2f, 0.07f), Red, 1f, 0f, VisorBody),
                    CreateBox("Dot", mark, Vector3.zero,
                              new Vector3(0.07f, 0.07f, 0.07f), Red, 1f, 0f, VisorBody)
                };
                mark.gameObject.SetActive(false);

                citizens.Add(new Citizen
                {
                    Root = root,
                    Body = body,
                    Head = head,
                    BlockCorner = new Vector2(blockI * 60f + 6f, blockJ * 60f + 6f),
                    LoopProgress = (float)(random.NextDouble() * CitizenLoopSide * 4f),
                    Speed = 1.1f + (float)random.NextDouble() * 0.6f,
                    Direction = random.NextDouble() < 0.5 ? 1 : -1,
                    Upper = upper,
                    Neck = neck,
                    LegLeft = body[1].transform,
                    LegRight = body[2].transform,
                    ArmLeft = body[3].transform,
                    ArmRight = body[4].transform,
                    Visor = visor,
                    Mark = markParts,
                    MarkRoot = mark.gameObject,
                    Coat = coat,
                    Trousers = trousers
                });
            }
        }

        private void UpdateCitizens()
        {
            activeWatcherCount = 0;
            Vector2 playerFlat = new Vector2(playerPosition.x, playerPosition.z);

            foreach (Citizen citizen in citizens)
            {
                if (citizen.Alarm > 0f)
                {
                    // A witness freezes on the spot.
                    citizen.Alarm -= Time.deltaTime;
                }
                else
                {
                    citizen.LoopProgress = Mathf.Repeat(
                        citizen.LoopProgress +
                        citizen.Speed * citizen.Direction * Time.deltaTime,
                        CitizenLoopSide * 4f);
                }

                LoopPose(citizen.BlockCorner, citizen.LoopProgress,
                         out Vector2 position, out Vector2 travel);
                Vector2 facing = travel * citizen.Direction;
                citizen.Root.SetPositionAndRotation(
                    new Vector3(position.x, 0f, position.y),
                    Quaternion.LookRotation(new Vector3(facing.x, 0f, facing.y), Vector3.up));

                Vector2 toPlayer = playerFlat - position;
                float distance = toPlayer.magnitude;
                citizen.SeesPlayer =
                    mode == NeonGameMode.Play &&
                    distance < 30f &&
                    Vector2.Dot(facing, toPlayer) / (distance + 1e-6f) > 0.3f &&
                    !world.IsSegmentBlocked(position, playerFlat);
                if (citizen.SeesPlayer) activeWatcherCount++;

                bool shown = distance < CitizenDrawDistance;
                if (shown != citizen.Shown)
                {
                    citizen.Shown = shown;
                    citizen.Root.gameObject.SetActive(shown);
                }
                if (!shown) continue;

                AnimateCitizen(citizen, facing, toPlayer);

                // The alarm pulses, so it is repainted every frame; the other
                // looks only when they change.
                int look = citizen.Alarm > 0f ? LookAlarm
                    : citizen.SeesPlayer ? LookWatching
                    : LookCalm;
                if (look != citizen.Look || look == LookAlarm)
                    PaintCitizen(citizen, look);
            }
        }

        /// <summary>
        /// Walk cycle, posture and where the head points. Driven by the distance
        /// walked, so a witness who freezes also freezes mid-stride.
        /// </summary>
        private void AnimateCitizen(Citizen citizen, Vector2 facing, Vector2 toPlayer)
        {
            bool alarmed = citizen.Alarm > 0f;
            float phase = citizen.LoopProgress * StridePhase;
            float swing = Mathf.Sin(phase) * LegSwing;
            float blend = 1f - Mathf.Exp(-Time.deltaTime / HeadTurnTime);

            PoseLimb(citizen.LegLeft, new Vector3(-0.12f, HipHeight, 0f), swing, 0f, LegLength);
            PoseLimb(citizen.LegRight, new Vector3(0.12f, HipHeight, 0f), -swing, 0f, LegLength);

            // Walking leans into the stride; a witness rocks back on their heels.
            float lean = Mathf.Lerp(3f, -5f, citizen.Point);
            citizen.Upper.SetLocalPositionAndRotation(
                new Vector3(0f, HipHeight + 0.015f * Mathf.Cos(2f * phase), 0f),
                Quaternion.Euler(lean, 0f, 0f));

            // Watchers turn their head to the player. A witness keeps staring
            // at where the player was last seen.
            float bearing = Mathf.DeltaAngle(
                Mathf.Atan2(facing.x, facing.y) * Mathf.Rad2Deg,
                Mathf.Atan2(toPlayer.x, toPlayer.y) * Mathf.Rad2Deg);
            float headTarget = citizen.SeesPlayer
                ? Mathf.Clamp(bearing, -MaxHeadTurn, MaxHeadTurn)
                : alarmed ? citizen.HeadYaw : 0f;
            citizen.HeadYaw = Mathf.Lerp(citizen.HeadYaw, headTarget, blend);
            citizen.Neck.localRotation = Quaternion.Euler(0f, citizen.HeadYaw, 0f);

            // The arm on the player's side comes up and points while alarmed.
            citizen.Point = Mathf.Lerp(citizen.Point, alarmed ? 1f : 0f, blend);
            bool pointLeft = citizen.HeadYaw < 0f;
            float raise = -78f * citizen.Point;
            float aim = Mathf.Clamp(citizen.HeadYaw, -60f, 60f) * citizen.Point;
            float leftSwing = Mathf.Lerp(-swing * 0.9f, pointLeft ? raise : 6f, citizen.Point);
            float rightSwing = Mathf.Lerp(swing * 0.9f, pointLeft ? 6f : raise, citizen.Point);
            PoseLimb(citizen.ArmLeft, new Vector3(-ShoulderOffset, ShoulderHeight, 0f),
                     leftSwing, pointLeft ? aim : 0f, ArmLength);
            PoseLimb(citizen.ArmRight, new Vector3(ShoulderOffset, ShoulderHeight, 0f),
                     rightSwing, pointLeft ? 0f : aim, ArmLength);
        }

        /// <summary>Swings a limb box about a pivot at its top end. Angles in degrees.</summary>
        private static void PoseLimb(Transform limb, Vector3 pivot, float pitch, float yaw,
                                     float length)
        {
            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            limb.SetLocalPositionAndRotation(
                pivot + rotation * new Vector3(0f, -length * 0.5f, 0f), rotation);
        }

        /// <summary>
        /// State is never colour alone: a watcher has a lit, turned head; a
        /// witness pulses, points and carries a mark above the head.
        /// </summary>
        private void PaintCitizen(Citizen citizen, int look)
        {
            Color color = White;
            float lines = 0.8f;
            float headFill = 0f;
            float bodyFill = 0f;
            float visorFill = 0.7f;
            if (look == LookAlarm)
            {
                color = Red;
                lines = 1f;
                bodyFill = headFill = 0.35f + 0.25f * Mathf.Sin(Time.time * SharedPulseRate);
                visorFill = 3f;
            }
            else if (look == LookWatching)
            {
                color = Amber;
                lines = 1f;
                headFill = 0.6f;
                visorFill = 3f;
            }

            Paint(citizen.Body[0], color, lines, bodyFill, citizen.Coat, NoFx);
            Paint(citizen.Body[1], color, lines, bodyFill, citizen.Trousers, NoFx);
            Paint(citizen.Body[2], color, lines, bodyFill, citizen.Trousers, NoFx);
            Paint(citizen.Body[3], color, lines, bodyFill, citizen.Coat, NoFx);
            Paint(citizen.Body[4], color, lines, bodyFill, citizen.Coat, NoFx);
            Paint(citizen.Head, color, lines, headFill, SkinBody, NoFx);
            Paint(citizen.Visor, color, 0f, visorFill, VisorBody, NoFx);

            if (look == LookAlarm)
            {
                foreach (Renderer part in citizen.Mark)
                    Paint(part, Red, 1f, 2f + 4f * bodyFill, VisorBody, NoFx);
            }
            if (look != citizen.Look)
            {
                citizen.Look = look;
                citizen.MarkRoot.SetActive(look == LookAlarm);
            }
        }

        /// <summary>Position and travel direction on a square loop walked from its corner.</summary>
        private static void LoopPose(Vector2 corner, float progress,
                                     out Vector2 position, out Vector2 travel)
        {
            progress = Mathf.Repeat(progress, CitizenLoopSide * 4f);
            int edge = Mathf.Min(3, Mathf.FloorToInt(progress / CitizenLoopSide));
            float t = progress - edge * CitizenLoopSide;
            switch (edge)
            {
                case 0:
                    position = corner + new Vector2(t, 0f);
                    travel = Vector2.right;
                    break;
                case 1:
                    position = corner + new Vector2(CitizenLoopSide, t);
                    travel = Vector2.up;
                    break;
                case 2:
                    position = corner + new Vector2(CitizenLoopSide - t, CitizenLoopSide);
                    travel = Vector2.left;
                    break;
                default:
                    position = corner + new Vector2(0f, CitizenLoopSide - t);
                    travel = Vector2.down;
                    break;
            }
        }

        private int CountWitnesses()
        {
            int count = 0;
            foreach (Citizen citizen in citizens)
            {
                if (!citizen.SeesPlayer) continue;
                count++;
                citizen.Alarm = 3f;
            }
            return count;
        }

        // ---- Patrols -----------------------------------------------------

        // Width of the red / blue cross-fade as a fraction of the pulse: 40 ms.
        private const float StrobeFade = 0.24f;
        private const float StrobeIntensity = 20f;
        private const float StrobeRange = 22f;
        private const float HeadlightIntensity = 5f;
        private const float HeadlightRange = 12f;

        // Brightness of a roof lamp's lens, off and lit. Kept low enough that
        // the lit lamp stays its own colour instead of bleaching to white.
        private const float LensOff = 0.1f;
        private const float LensLit = 1.1f;

        // Purer than the red and blue of the rest of the game, for the same reason.
        private static readonly Color StrobeRed = new Color(1f, 0.03f, 0.05f);
        private static readonly Color StrobeBlue = new Color(0.03f, 0.12f, 1f);
        private static readonly Color HeadlightWhite = new Color(1f, 0.92f, 0.78f);
        private static readonly Vector3 StrobeMount = new Vector3(0f, 2f, -0.2f);
        private static readonly Vector3 HeadlightPool = new Vector3(0f, 0.8f, 6f);

        private static readonly Vector4 CarPaint = new Vector4(0.030f, 0.033f, 0.040f, 0.85f);
        private static readonly Vector4 CarGlass = new Vector4(0.010f, 0.012f, 0.016f, 0.95f);
        private static readonly Vector4 CarRubber = new Vector4(0.014f, 0.014f, 0.015f, 0.25f);
        private static readonly Vector4 CarLens = new Vector4(0.02f, 0.02f, 0.02f, 0.9f);

        private void BeginHunt()
        {
            hunted = true;
            lockMeter = 0f;
            huntExitTimer = 12f;
            lastKnownPosition = new Vector2(playerPosition.x, playerPosition.z);

            for (int i = 0; i < 2; i++)
            {
                float angle = (float)(random.NextDouble() * Mathf.PI * 2f);
                float distance = 80f + (float)random.NextDouble() * 60f;
                Vector2 position = lastKnownPosition +
                                   new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                position.x = Mathf.Clamp(position.x, -288f, 288f);
                position.y = Mathf.Clamp(position.y, -288f, 288f);
                patrolCars.Add(CreatePatrol(position));
            }
        }

        private PatrolCar CreatePatrol(Vector2 position)
        {
            // Local +Z is the car's forward.
            Transform root = new GameObject("Patrol Car").transform;
            root.SetParent(transform, false);
            root.position = new Vector3(position.x, 0f, position.y);

            // Shell: sills, shoulder line and cabin.
            CreateBox("Body", root, new Vector3(0f, 0.53f, 0f),
                      new Vector3(2f, 0.62f, 4.6f), White, 1f, 0f, CarPaint);
            CreateBox("Shoulder", root, new Vector3(0f, 0.95f, -0.05f),
                      new Vector3(1.92f, 0.22f, 4.36f), White, 0.5f, 0f, CarPaint);
            CreateBox("Cabin", root, new Vector3(0f, 1.4f, -0.2f),
                      new Vector3(1.8f, 0.7f, 2.4f), White, 1f, 0f, CarPaint);

            // Glass stands a little proud of the cabin so it does not fight it for depth.
            Color glassTint = PoliceBlue * 0.6f;
            CreateBox("Windscreen", root, new Vector3(0f, 1.42f, 1f),
                      new Vector3(1.62f, 0.5f, 0.05f), glassTint, 0.5f, 0.02f, CarGlass);
            CreateBox("Rear Window", root, new Vector3(0f, 1.42f, -1.4f),
                      new Vector3(1.62f, 0.5f, 0.05f), glassTint, 0.5f, 0.02f, CarGlass);
            for (int side = -1; side <= 1; side += 2)
            {
                CreateBox("Side Window", root, new Vector3(0.9f * side, 1.44f, -0.2f),
                          new Vector3(0.05f, 0.46f, 2f), glassTint, 0.5f, 0.02f, CarGlass);
                CreateBox("Stripe", root, new Vector3(1.005f * side, 0.72f, 0f),
                          new Vector3(0.02f, 0.1f, 3.3f), PoliceBlue, 0f, 1.6f, CarLens);
                CreateBox("Headlight", root, new Vector3(0.65f * side, 0.62f, 2.31f),
                          new Vector3(0.4f, 0.14f, 0.04f), HeadlightWhite, 0f, 6f, CarLens);
                CreateBox("Push Bar", root, new Vector3(0.38f * side, 0.6f, 2.4f),
                          new Vector3(0.07f, 0.5f, 0.06f), White, 0.3f, 0f, CarRubber);
                for (int end = -1; end <= 1; end += 2)
                {
                    CreateBox("Wheel", root, new Vector3(0.95f * side, 0.32f, 1.45f * end),
                              new Vector3(0.22f, 0.64f, 0.64f), White, 0f, 0f, CarRubber);
                }
            }
            CreateBox("Front Bumper", root, new Vector3(0f, 0.36f, 2.34f),
                      new Vector3(1.84f, 0.26f, 0.12f), White, 0.3f, 0f, CarRubber);
            CreateBox("Rear Bumper", root, new Vector3(0f, 0.36f, -2.34f),
                      new Vector3(1.9f, 0.22f, 0.1f), White, 0.3f, 0f, CarRubber);
            CreateBox("Grille", root, new Vector3(0f, 0.62f, 2.305f),
                      new Vector3(0.74f, 0.14f, 0.03f), White, 0.3f, 0f, CarRubber);
            CreateBox("Antenna", root, new Vector3(-0.62f, 2.05f, -1.15f),
                      new Vector3(0.025f, 0.6f, 0.025f), White, 0.4f, 0f, CarRubber);

            Renderer[] tailLights =
            {
                CreateBox("Tail Light L", root, new Vector3(-0.7f, 0.7f, -2.31f),
                          new Vector3(0.35f, 0.1f, 0.04f), Red, 0f, 2.5f, CarLens),
                CreateBox("Tail Light R", root, new Vector3(0.7f, 0.7f, -2.31f),
                          new Vector3(0.35f, 0.1f, 0.04f), Red, 0f, 2.5f, CarLens)
            };

            // Roof bar: red on the driver's side, blue on the other.
            CreateBox("Light Bar", root, new Vector3(0f, 1.79f, -0.2f),
                      new Vector3(1.5f, 0.08f, 0.46f), White, 0.3f, 0f, CarRubber);
            CreateBox("Bar Centre", root, new Vector3(0f, 1.9f, -0.2f),
                      new Vector3(0.26f, 0.13f, 0.3f), White, 0.4f, 0.3f, CarLens);
            Renderer red = CreateBox("Red Light", root, new Vector3(-0.46f, 1.91f, -0.2f),
                                     new Vector3(0.56f, 0.16f, 0.38f), StrobeRed, 1f, LensOff, CarLens);
            Renderer blue = CreateBox("Blue Light", root, new Vector3(0.46f, 1.91f, -0.2f),
                                      new Vector3(0.56f, 0.16f, 0.38f), StrobeBlue, 1f, LensOff, CarLens);

            return new PatrolCar
            {
                Root = root,
                RedLight = red,
                BlueLight = blue,
                Position = position,
                LastKnown = position,
                TailLights = tailLights
            };
        }

        private void UpdatePatrols()
        {
            if (!hunted) return;
            spotted = false;
            Vector2 playerFlat = new Vector2(playerPosition.x, playerPosition.z);
            float nearestSeeingCar = float.PositiveInfinity;

            foreach (PatrolCar car in patrolCars)
            {
                float distance = Vector2.Distance(car.Position, playerFlat);
                bool sees = distance < 60f &&
                            !world.IsSegmentBlocked(car.Position, playerFlat);

                if (sees)
                {
                    car.SawPlayer = true;
                    car.Arrived = true;
                    car.LastKnown = playerFlat;
                    lastKnownPosition = playerFlat;
                    spotted = true;
                    nearestSeeingCar = Mathf.Min(nearestSeeingCar, distance);
                }
                else if (Vector2.Distance(car.Position, lastKnownPosition) < 70f)
                {
                    car.Arrived = true;
                }

                float speed = sees ? 17f : 13f;
                Vector2 target = car.SawPlayer ? car.LastKnown : lastKnownPosition;
                Vector2 direction = target - car.Position;
                // Pull up a few metres short of the target instead of parking on it.
                car.Stopped = direction.sqrMagnitude <= 7f * 7f;
                if (!car.Stopped)
                {
                    direction.Normalize();
                    car.Position += direction * (speed * Time.deltaTime);
                    car.Root.SetPositionAndRotation(
                        new Vector3(car.Position.x, 0f, car.Position.y),
                        Quaternion.LookRotation(new Vector3(direction.x, 0f, direction.y),
                                                Vector3.up));
                }
            }

            if (spotted)
            {
                huntExitTimer = 12f;
                lockMeter += (0.22f + 0.5f * Mathf.Clamp01(1f - nearestSeeingCar / 40f)) *
                             Time.deltaTime;
                if (lockMeter >= 1f)
                {
                    mode = NeonGameMode.Busted;
                    bustedTimer = 2.6f;
                }
                return;
            }

            lockMeter = Mathf.Max(0f, lockMeter - 0.15f * Time.deltaTime);

            // The 12 s countdown only runs once a patrol has actually arrived.
            bool anyArrived = false;
            foreach (PatrolCar car in patrolCars)
                anyArrived |= car.Arrived;
            if (!anyArrived) return;

            huntExitTimer -= Time.deltaTime;
            if (huntExitTimer <= 0f) EndHunt();
        }

        /// <summary>
        /// Roof strobes, brake lights and the light the cars throw on the city.
        /// Every car flashes on the same clock: red and blue alternate at
        /// 1.9 Hz with a short cross-fade, never faster.
        /// </summary>
        private void UpdatePatrolLights()
        {
            if (patrolCars.Count == 0) return;

            float clock = Mathf.Sin(Time.time * SharedPulseRate);
            float red = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-StrobeFade, StrobeFade, clock));
            float blue = 1f - red;
            Vector3 strobe = new Vector3(
                StrobeRed.r * red + StrobeBlue.r * blue,
                StrobeRed.g * red + StrobeBlue.g * blue,
                StrobeRed.b * red + StrobeBlue.b * blue) * StrobeIntensity;
            Vector3 headlight = new Vector3(HeadlightWhite.r, HeadlightWhite.g, HeadlightWhite.b) *
                                HeadlightIntensity;

            foreach (PatrolCar car in patrolCars)
            {
                // A lens that is off keeps a little of its colour, so the bar
                // always reads as one red and one blue lamp.
                Paint(car.RedLight, StrobeRed, 1f, Mathf.Lerp(LensOff, LensLit, red), CarLens, NoFx);
                Paint(car.BlueLight, StrobeBlue, 1f, Mathf.Lerp(LensOff, LensLit, blue), CarLens, NoFx);

                int tailLook = car.Stopped ? 1 : 0;
                if (tailLook != car.TailLook)
                {
                    car.TailLook = tailLook;
                    foreach (Renderer tailLight in car.TailLights)
                        Paint(tailLight, Red, 0f, car.Stopped ? 5f : 2.5f, CarLens, NoFx);
                }

                lights.Submit(car.Root.TransformPoint(StrobeMount), strobe, StrobeRange, 0.5f);
            }

            // Dynamic lights are few. The strobes of every car go in before any
            // headlight, so a headlight is what is dropped when they run out.
            foreach (PatrolCar car in patrolCars)
            {
                lights.Submit(car.Root.TransformPoint(HeadlightPool), headlight,
                              HeadlightRange, 1f);
            }
        }

        private void ClearPatrols()
        {
            foreach (PatrolCar car in patrolCars)
                Destroy(car.Root.gameObject);
            patrolCars.Clear();
        }

        private void EndHunt()
        {
            hunted = false;
            spotted = false;
            suspicion = 55f;
            lockMeter = 0f;
            ClearPatrols();
        }

        private void ResetAfterBust()
        {
            suspicion = 0f;
            hunted = false;
            spotted = false;
            lockMeter = 0f;
            ClearPatrols();

            playerPosition = new Vector3(5f, 0f, 30f);
            yaw = 0f;
            pitch = -2.9f;
            cameraComponent.transform.SetPositionAndRotation(
                new Vector3(playerPosition.x, config.EyeHeight, playerPosition.z),
                Quaternion.Euler(pitch, yaw, 0f));
            mode = NeonGameMode.Play;
        }

        // ---- First-person tool -------------------------------------------
        // A scanner-gun: a receiver carrying four energy cells, a shrouded
        // barrel with a conduit along its top, and two prongs around a spinning
        // emitter core, which is where taken bricks arrive.

        private const int ToolCellCount = 4;
        private const int ToolLightCount = 3;       // TOOL_LIGHTS in NeonProp.shader
        private const float ToolYaw = -4f;
        private const float ToolLineGain = 0.32f;
        // The tool sits right under the eye, so its lamps run well below the
        // brightness of the same hue out in the street.
        private const float ToolFillGain = 0.42f;
        private const float ToolAimBlend = 0.08f;
        private const float ToolMaxLag = 1.2f;      // degrees the tool trails a turn by

        private static readonly int ToolLightPosId = Shader.PropertyToID("_NeonToolLightPos");
        private static readonly int ToolLightColorId = Shader.PropertyToID("_NeonToolLightColor");

        private static readonly Vector3 ToolEmitter = new Vector3(0.27f, -0.215f, 1.1f);
        private static readonly Vector3 ToolCellBank = new Vector3(0.27f, -0.17f, 0.58f);
        // A soft key light over the player's left shoulder, in camera space. It
        // stands in for the sky so the tool keeps its shape in a dark street.
        private static readonly Vector3 ToolKeyLight = new Vector3(-0.45f, 0.5f, 0.35f);
        private static readonly Vector4 ToolKeyColor = new Vector4(0.10f, 0.12f, 0.19f, 0.04f);
        private static readonly Vector4 ToolBody = new Vector4(0.050f, 0.055f, 0.065f, 0.6f);
        private static readonly Vector4 ToolGlass = new Vector4(0.015f, 0.018f, 0.022f, 0.9f);
        private static readonly Vector4 ToolFx = new Vector4(1f, 0f, 0f, 1f);
        private static readonly Color FinHot = new Color(1f, 0.35f, 0.05f);

        private Renderer[] toolCells;
        private Renderer[] toolFins;
        private Renderer[] toolPads;
        private Renderer toolCore;
        private Renderer toolConduit;
        private float toolAim;
        private Color toolAimHue = White;
        private float toolHeat;
        private float toolSpin;
        private Vector2 toolLag;
        private Vector2 toolLagVelocity;
        private float toolSeenYaw;
        private float toolSeenPitch;

        // The last few takes, for the cells that light up as each brick arrives.
        private readonly float[] recentTakeTimes = { -1000f, -1000f, -1000f, -1000f };
        private readonly int[] recentTakeHues = new int[4];
        private int recentTakeCursor;
        private readonly float[] cellFlash = new float[ToolCellCount];
        private readonly int[] cellFlashHue = new int[ToolCellCount];
        private readonly Vector4[] toolLightPositions = new Vector4[ToolLightCount];
        private readonly Vector4[] toolLightColors = new Vector4[ToolLightCount];

        /// <summary>World position of the tool's emitter, where taken bricks arrive.</summary>
        public Vector3 MuzzlePosition => toolRoot.TransformPoint(ToolEmitter);

        private Renderer CreateToolBox(string boxName, Vector3 localPosition, Vector3 localScale,
                                       Color color, float lines, float fill, Vector4 body)
        {
            Renderer box = CreateBox(boxName, toolRoot, localPosition, localScale,
                                     color, lines, fill, body);
            Paint(box, color, lines, fill, body, ToolFx);
            return box;
        }

        private void CreateTool()
        {
            toolRoot = new GameObject("First Person Tool").transform;
            toolRoot.SetParent(cameraComponent.transform, false);
            toolRoot.localRotation = Quaternion.Euler(0f, ToolYaw, 0f);
            // Not mirrored in the street, and drawn in its own slice of depth.
            toolRoot.gameObject.layer = NeonLayers.PlayerViewOnly;

            // Box centres in the tool's space: +X right, +Z away from the player.
            Vector4[] palette = world.Palette;
            Color cell = palette[0];
            Color emitter = palette[3];
            float lines = ToolLineGain;

            CreateToolBox("Receiver", new Vector3(0.27f, -0.30f, 0.50f),
                          new Vector3(0.15f, 0.13f, 0.40f), White, lines, 0f, ToolBody);
            CreateToolBox("Shroud", new Vector3(0.27f, -0.305f, 0.86f),
                          new Vector3(0.11f, 0.10f, 0.34f), White, lines * 0.6f, 0f, ToolBody);
            CreateToolBox("Collar", new Vector3(0.27f, -0.30f, 1.02f),
                          new Vector3(0.135f, 0.125f, 0.03f), White, lines, 0f, ToolBody);
            CreateToolBox("Grip", new Vector3(0.27f, -0.46f, 0.46f),
                          new Vector3(0.11f, 0.2f, 0.12f), White, lines, 0f, ToolBody);
            CreateToolBox("Rail", new Vector3(0.192f, -0.30f, 0.52f),
                          new Vector3(0.008f, 0.03f, 0.30f), emitter, lines, 0.15f, ToolGlass);

            toolCells = new Renderer[ToolCellCount];
            for (int i = 0; i < ToolCellCount; i++)
            {
                toolCells[i] = CreateToolBox("Cell", new Vector3(0.27f, -0.218f, 0.4525f + 0.085f * i),
                                             new Vector3(0.08f, 0.034f, 0.065f),
                                             cell, lines, 0.2f, ToolGlass);
            }

            toolConduit = CreateToolBox("Conduit", new Vector3(0.27f, -0.248f, 0.87f),
                                        new Vector3(0.03f, 0.014f, 0.30f),
                                        emitter, lines, 0.25f, ToolGlass);
            toolProngs = new[]
            {
                CreateToolBox("Prong L", new Vector3(0.205f, -0.27f, 1.115f),
                              new Vector3(0.035f, 0.16f, 0.17f), emitter, lines, 0f, ToolBody),
                CreateToolBox("Prong R", new Vector3(0.335f, -0.27f, 1.115f),
                              new Vector3(0.035f, 0.16f, 0.17f), emitter, lines, 0f, ToolBody)
            };
            // Emitter pads on the inner faces of the prongs. Children of the
            // prongs, so position and size are in fractions of a prong.
            toolPads = new Renderer[2];
            for (int i = 0; i < toolPads.Length; i++)
            {
                float inward = i == 0 ? 1f : -1f;
                toolPads[i] = CreateBox("Pad", toolProngs[i].transform,
                                        new Vector3(0.5f * inward, 0.12f, 0.08f),
                                        new Vector3(0.16f, 0.5f, 0.66f),
                                        emitter, lines, 0f, ToolGlass);
            }
            toolCore = CreateToolBox("Core", new Vector3(0.27f, -0.215f, 1.09f),
                                     Vector3.one * 0.045f, emitter, 1f, 0.4f, ToolGlass);

            toolFins = new Renderer[3];
            for (int i = 0; i < toolFins.Length; i++)
            {
                toolFins[i] = CreateToolBox("Fin", new Vector3(0.209f, -0.305f, 0.78f + 0.06f * i),
                                            new Vector3(0.012f, 0.07f, 0.03f),
                                            White, lines, 0f, ToolBody);
            }

            // Hidden behind the title screen until the player takes control.
            toolRoot.gameObject.SetActive(false);
        }

        /// <summary>Remembers a take so the tool can react when the brick arrives.</summary>
        private void NoteToolTake(int colorIndex)
        {
            recentTakeCursor = (recentTakeCursor + 1) % recentTakeTimes.Length;
            recentTakeTimes[recentTakeCursor] = Time.time;
            recentTakeHues[recentTakeCursor] = Mathf.Clamp(colorIndex, 0, 5);
            toolHeat = Mathf.Min(1f, toolHeat + 0.2f);
        }

        private void UpdateTool()
        {
            bool show = config.ShowTool && mode != NeonGameMode.Attract;
            if (toolRoot.gameObject.activeSelf != show)
                toolRoot.gameObject.SetActive(show);
            if (!show) return;

            float deltaTime = Time.deltaTime;
            float now = Time.time;
            Vector4[] palette = world.Palette;
            Color cellHue = palette[0];
            Color emitter = palette[3];

            // A brick under the crosshair opens the prongs a little and tints
            // the emitter with the brick's own hue: the scanner has read it.
            bool aiming = mode == NeonGameMode.Play && !inventoryOpen && targetPart != null;
            toolAim = Mathf.MoveTowards(toolAim, aiming ? 1f : 0f, deltaTime / ToolAimBlend);
            if (aiming)
            {
                int hue = (int)targetPart.Bricks[targetIndex].MinAndColor.w;
                toolAimHue = palette[Mathf.Clamp(hue, 0, palette.Length - 1)];
            }

            float sinceTake = now - LastTakeTime;
            float snap = Mathf.Exp(-sinceTake / 0.10f);
            float flare = Mathf.Exp(-sinceTake / 0.04f);
            float spinUp = Mathf.Clamp01(1f - sinceTake / 0.6f);

            // Ready: the cells drain on a take and refill, back to front, over
            // the cooldown. A short swell marks the moment the tool can fire.
            float ready = 1f - Mathf.Clamp01(coolDown / Mathf.Max(config.TakeCooldown, 0.01f));
            float sinceReady = sinceTake - config.TakeCooldown;
            float readySwell = sinceReady > 0f ? Mathf.Exp(-sinceReady / 0.12f) : 0f;

            // Arrival: as each brick pours in, a band runs down the conduit and
            // the cells flash in the brick's hue, front cell first.
            float intake = 0f;
            float bandAt = 0f;
            float bandStrength = 0f;
            for (int c = 0; c < ToolCellCount; c++)
                cellFlash[c] = 0f;
            if (config.TakeEffect)
            {
                float timeScale = NeonCityDematerializer.NominalDuration /
                                  Mathf.Max(config.TakeEffectDuration, 0.05f);
                for (int i = 0; i < recentTakeTimes.Length; i++)
                {
                    float age = (now - recentTakeTimes[i]) * timeScale;
                    if (age > 1.5f) continue;

                    intake += NeonCityDematerializer.Arrival(age);
                    for (int c = 0; c < ToolCellCount; c++)
                    {
                        float since = age - (0.333f + 0.05f * (ToolCellCount - 1 - c));
                        if (since <= 0f) continue;
                        float level = Mathf.Exp(-since / 0.18f);
                        if (level <= cellFlash[c]) continue;
                        cellFlash[c] = level;
                        cellFlashHue[c] = recentTakeHues[i];
                    }

                    float run = (age - 0.25f) / 0.10f;
                    if (run > 0f && run < 1f)
                    {
                        bandAt = 1f - run;
                        bandStrength = 4f * Mathf.Sin(run * Mathf.PI);
                    }
                }
                intake = Mathf.Clamp01(intake);
            }

            // Cells.
            Vector3 cellLight = Vector3.zero;
            for (int c = 0; c < ToolCellCount; c++)
            {
                float charged = Mathf.Clamp01(ready * ToolCellCount - c);
                float idle = 0.2f + 0.04f * Mathf.Sin(now * Mathf.PI + c * 1.3f);
                float flash = cellFlash[c];
                Color hue = Color.Lerp(cellHue, palette[cellFlashHue[c]], Mathf.Clamp01(flash * 2f));
                float fill = (Mathf.Lerp(0.03f, idle, charged) + 0.25f * readySwell + 1.1f * flash) *
                             ToolFillGain;
                Paint(toolCells[c], hue, ToolLineGain, fill, ToolGlass, ToolFx);
                cellLight += new Vector3(hue.r, hue.g, hue.b) * (fill / ToolCellCount);
            }

            Paint(toolConduit, emitter, ToolLineGain, (0.25f + 0.5f * intake) * ToolFillGain,
                  ToolGlass, new Vector4(1f, bandAt, bandStrength * ToolFillGain, 1f));

            // Prongs: snap open on a take, clamp down as the matter arrives.
            Color prongHue = Color.Lerp(emitter, toolAimHue, 0.75f * toolAim);
            float gap = 0.065f + 0.013f * toolAim + 0.027f * snap - 0.020f * intake;
            float padFill = (0.12f + Mathf.Max(0.6f * toolAim, 2f * snap) + 1.2f * intake) *
                            ToolFillGain;
            for (int i = 0; i < toolProngs.Length; i++)
            {
                float side = i == 0 ? -1f : 1f;
                toolProngs[i].transform.localPosition =
                    new Vector3(0.27f + side * gap, -0.27f, 1.115f);
                Paint(toolProngs[i], prongHue, ToolLineGain * (1f + toolAim), 0f, ToolBody, ToolFx);
                Paint(toolPads[i], prongHue, ToolLineGain, padFill, ToolGlass, ToolFx);
            }

            // Emitter core: idles, flares on the take frame, burns while it swallows.
            float coreFill = (Mathf.Lerp(0.4f, 1.2f, toolAim) + 8f * flare + 3f * intake +
                              0.5f * readySwell) * ToolFillGain;
            Color coreHue = Color.Lerp(prongHue, White, 0.5f * Mathf.Max(intake, flare));
            float revolutions = Mathf.Lerp(0.4f, 1.5f, toolAim) + 5f * spinUp;
            toolSpin = Mathf.Repeat(toolSpin + revolutions * 360f * deltaTime, 360f);
            Transform core = toolCore.transform;
            core.localRotation = Quaternion.Euler(0f, 0f, 45f + toolSpin);
            core.localScale = Vector3.one * (0.045f * (1f + 0.35f * intake + 0.25f * flare));
            Paint(toolCore, coreHue, 0.6f, coreFill, ToolGlass, ToolFx);

            // Cooling fins glow with use.
            toolHeat = Mathf.Max(0f, toolHeat - 0.35f * deltaTime);
            Color finHue = Color.Lerp(White, FinHot, Mathf.Clamp01(toolHeat * 2f));
            foreach (Renderer fin in toolFins)
                Paint(fin, finHue, ToolLineGain, 1.5f * toolHeat * ToolFillGain, ToolBody, ToolFx);

            // Pose: walk bob, a slight trail behind fast turns, a tug toward the
            // brick on a take and a small push back as its mass arrives. The
            // camera itself never moves, so the aim is unaffected.
            Vector2 turn = new Vector2(Mathf.DeltaAngle(toolSeenPitch, pitch),
                                       Mathf.DeltaAngle(toolSeenYaw, yaw));
            toolSeenPitch = pitch;
            toolSeenYaw = yaw;
            Vector2 lagTarget = Vector2.ClampMagnitude(-turn * 0.6f, ToolMaxLag);
            toolLag = Vector2.SmoothDamp(toolLag, lagTarget, ref toolLagVelocity, 0.08f,
                                         Mathf.Infinity, Mathf.Max(deltaTime, 1e-4f));

            float tug = recoil * recoil;
            toolRoot.localPosition = new Vector3(
                Mathf.Sin(bob * 0.5f) * 0.008f,
                Mathf.Abs(Mathf.Cos(bob * 0.5f)) * 0.008f - 0.004f * tug,
                0.028f * tug - 0.012f * intake);
            toolRoot.localRotation = Quaternion.Euler(toolLag.x - 0.6f * tug,
                                                      ToolYaw + toolLag.y, 0f);

            // The emitter and the cells light the tool's own body. w of a
            // position is 1 / range^2, w of a colour the source radius^2.
            Vector3 corePosition = toolRoot.TransformPoint(ToolEmitter);
            Vector3 cellPosition = toolRoot.TransformPoint(ToolCellBank);
            Vector3 keyPosition = cameraComponent.transform.TransformPoint(ToolKeyLight);
            float coreLight = 0.05f * coreFill;
            toolLightPositions[0] = new Vector4(corePosition.x, corePosition.y, corePosition.z,
                                                1f / (0.6f * 0.6f));
            toolLightColors[0] = new Vector4(coreHue.r * coreLight, coreHue.g * coreLight,
                                             coreHue.b * coreLight, 0.0004f);
            toolLightPositions[1] = new Vector4(cellPosition.x, cellPosition.y, cellPosition.z,
                                                1f / (0.4f * 0.4f));
            toolLightColors[1] = new Vector4(cellLight.x * 0.03f, cellLight.y * 0.03f,
                                             cellLight.z * 0.03f, 0.0004f);
            toolLightPositions[2] = new Vector4(keyPosition.x, keyPosition.y, keyPosition.z,
                                                1f / (3f * 3f));
            toolLightColors[2] = ToolKeyColor;
            Shader.SetGlobalVectorArray(ToolLightPosId, toolLightPositions);
            Shader.SetGlobalVectorArray(ToolLightColorId, toolLightColors);
        }
    }
}
