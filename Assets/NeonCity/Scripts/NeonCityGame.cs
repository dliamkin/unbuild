using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace NeonCity
{
    [DisallowMultipleComponent]
    public sealed class NeonCityGame : MonoBehaviour
    {
        private enum GameMode
        {
            Attract,
            Play,
            Busted
        }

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
        }

        private const float CitizenLoopSide = 48f;
        private const float MaxPitch = 83.07f; // 1.45 rad

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int FillId = Shader.PropertyToID("_Fill");

        // Linear RGB, straight from the design handoff.
        private static readonly Color White = new Color(0.8f, 0.9f, 1f);
        private static readonly Color Amber = new Color(1f, 0.78f, 0.15f);
        private static readonly Color Red = new Color(1f, 0.06f, 0.16f);
        private static readonly Color PoliceBlue = new Color(0.12f, 0.32f, 1f);

        private static readonly Color HudInk = new Color(0.902f, 0.957f, 1f);
        private static readonly Color HudMuted = new Color(0.663f, 0.769f, 0.839f);
        private static readonly Color HudCyan = new Color(0.098f, 0.902f, 1f);
        private static readonly Color HudPink = new Color(1f, 0.168f, 0.839f);
        private static readonly Color HudYellow = new Color(1f, 0.914f, 0.232f);

        private NeonCityConfig config;
        private NeonCityWorld world;
        private NeonCityBootstrap bootstrap;
        private Camera cameraComponent;

        private GameMode mode = GameMode.Attract;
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
        private Font hudFont;

        public void Initialize(NeonCityConfig cityConfig, NeonCityWorld cityWorld,
                               NeonCityBootstrap cityBootstrap, Camera camera)
        {
            config = cityConfig;
            world = cityWorld;
            bootstrap = cityBootstrap;
            cameraComponent = camera;
            propBlock = new MaterialPropertyBlock();
            CreateCitizens();
            CreateTool();
        }

        private void Update()
        {
            if (world == null) return;

            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            bool clicked = mouse != null && mouse.leftButton.wasPressedThisFrame;

            coolDown = Mathf.Max(0f, coolDown - Time.deltaTime);
            recoil = Mathf.MoveTowards(recoil, 0f, Time.deltaTime * 4f);

            if (mode == GameMode.Attract)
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

            if (mode == GameMode.Busted)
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
            UpdateTool();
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

            mode = GameMode.Play;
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
        }

        private void TakeBrick()
        {
            if (coolDown > 0f || targetPart == null) return;

            // A removed brick keeps its colour index, but read it first anyway.
            int colorIndex = (int)targetPart.Bricks[targetIndex].MinAndColor.w;
            bricksByColor[Mathf.Clamp(colorIndex, 0, bricksByColor.Length - 1)]++;

            world.RemoveBrick(targetPart, targetIndex);
            lastTakenPart = targetPart;
            targetPart = null;
            targetIndex = -1;
            bricksTaken++;
            coolDown = config.TakeCooldown;
            recoil = 1f;

            int witnesses = CountWitnesses();
            suspicion = Mathf.Min(100f, suspicion + (witnesses > 0
                ? 10f + 8f * Mathf.Min(witnesses, 2)
                : 2f));

            if (suspicion >= 100f && !hunted)
                BeginHunt();
        }

        // ---- Props -------------------------------------------------------

        private Renderer CreateBox(string boxName, Transform parent, Vector3 localPosition,
                                   Vector3 localScale, Color color, float fill = 0f)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = boxName;
            Collider boxCollider = box.GetComponent<Collider>();
            if (boxCollider != null) Destroy(boxCollider);

            box.transform.SetParent(parent, false);
            box.transform.localPosition = localPosition;
            box.transform.localScale = localScale;

            Renderer boxRenderer = box.GetComponent<Renderer>();
            boxRenderer.sharedMaterial = world.PropMaterial;
            boxRenderer.shadowCastingMode = ShadowCastingMode.Off;
            boxRenderer.receiveShadows = false;
            SetBoxColor(boxRenderer, color, fill);
            return boxRenderer;
        }

        private void SetBoxColor(Renderer boxRenderer, Color color, float fill = 0f)
        {
            // SetVector, not SetColor: the palette is already linear.
            propBlock.SetVector(ColorId, new Vector4(color.r, color.g, color.b, 1f));
            propBlock.SetFloat(FillId, fill);
            boxRenderer.SetPropertyBlock(propBlock);
        }

        // ---- Citizens ----------------------------------------------------

        private void CreateCitizens()
        {
            Transform group = new GameObject("Citizens").transform;
            group.SetParent(transform, false);

            for (int i = 0; i < 48; i++)
            {
                // Central 6 x 6 blocks. The loop runs 2 m outside the building line.
                int blockI = random.Next(-3, 3);
                int blockJ = random.Next(-3, 3);

                Transform root = new GameObject($"Citizen {i}").transform;
                root.SetParent(group, false);
                Renderer[] body =
                {
                    CreateBox("Torso", root, new Vector3(0f, 1.175f, 0f),
                              new Vector3(0.5f, 0.65f, 0.26f), White),
                    CreateBox("Leg L", root, new Vector3(-0.12f, 0.425f, 0f),
                              new Vector3(0.16f, 0.85f, 0.16f), White),
                    CreateBox("Leg R", root, new Vector3(0.12f, 0.425f, 0f),
                              new Vector3(0.16f, 0.85f, 0.16f), White)
                };
                Renderer head = CreateBox("Head", root, new Vector3(0f, 1.63f, 0f),
                                          new Vector3(0.26f, 0.26f, 0.26f), White);

                citizens.Add(new Citizen
                {
                    Root = root,
                    Body = body,
                    Head = head,
                    BlockCorner = new Vector2(blockI * 60f + 6f, blockJ * 60f + 6f),
                    LoopProgress = (float)(random.NextDouble() * CitizenLoopSide * 4f),
                    Speed = 1.1f + (float)random.NextDouble() * 0.6f,
                    Direction = random.NextDouble() < 0.5 ? 1 : -1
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
                    mode == GameMode.Play &&
                    distance < 30f &&
                    Vector2.Dot(facing, toPlayer) / (distance + 1e-6f) > 0.3f &&
                    !world.IsSegmentBlocked(position, playerFlat);
                if (citizen.SeesPlayer) activeWatcherCount++;

                Color color = White;
                float headFill = 0f;
                float bodyFill = 0f;
                if (citizen.Alarm > 0f)
                {
                    color = Red;
                    bodyFill = headFill = 0.35f + 0.25f * Mathf.Sin(Time.time * 14f);
                }
                else if (citizen.SeesPlayer)
                {
                    color = Amber;
                    headFill = 0.6f;
                }

                foreach (Renderer part in citizen.Body)
                    SetBoxColor(part, color, bodyFill);
                SetBoxColor(citizen.Head, color, headFill);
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

            CreateBox("Body", root, new Vector3(0f, 0.6f, 0f),
                      new Vector3(2f, 0.9f, 4.6f), White);
            CreateBox("Cabin", root, new Vector3(0f, 1.4f, -0.2f),
                      new Vector3(1.8f, 0.7f, 2.4f), White);
            Renderer red = CreateBox("Red Light", root, new Vector3(-0.45f, 1.85f, -0.2f),
                                     new Vector3(0.5f, 0.2f, 0.4f), Red);
            Renderer blue = CreateBox("Blue Light", root, new Vector3(0.45f, 1.85f, -0.2f),
                                      new Vector3(0.5f, 0.2f, 0.4f), PoliceBlue);

            return new PatrolCar
            {
                Root = root,
                RedLight = red,
                BlueLight = blue,
                Position = position,
                LastKnown = position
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
                if (direction.sqrMagnitude > 7f * 7f)
                {
                    direction.Normalize();
                    car.Position += direction * (speed * Time.deltaTime);
                    car.Root.SetPositionAndRotation(
                        new Vector3(car.Position.x, 0f, car.Position.y),
                        Quaternion.LookRotation(new Vector3(direction.x, 0f, direction.y),
                                                Vector3.up));
                }

                bool redOn = Mathf.Sin(Time.time * 12f) > 0f;
                SetBoxColor(car.RedLight, Red, redOn ? 5f : 0f);
                SetBoxColor(car.BlueLight, PoliceBlue, redOn ? 0f : 5f);
            }

            if (spotted)
            {
                huntExitTimer = 12f;
                lockMeter += (0.22f + 0.5f * Mathf.Clamp01(1f - nearestSeeingCar / 40f)) *
                             Time.deltaTime;
                if (lockMeter >= 1f)
                {
                    mode = GameMode.Busted;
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
            mode = GameMode.Play;
        }

        // ---- First-person tool -------------------------------------------

        private void CreateTool()
        {
            toolRoot = new GameObject("First Person Tool").transform;
            toolRoot.SetParent(cameraComponent.transform, false);
            toolRoot.localRotation = Quaternion.Euler(0f, -4f, 0f);

            // Box centres in camera space. The handoff lists them as min + size
            // with -Z forward, so Z is flipped here.
            Color dim = White * 0.42f;
            Vector4[] palette = world.Palette;
            Color cell = (Color)palette[0] * 0.42f;
            Color prong = (Color)palette[3] * 0.42f;

            CreateBox("Barrel", toolRoot, new Vector3(0.27f, -0.30f, 0.675f),
                      new Vector3(0.14f, 0.12f, 0.75f), dim);
            CreateBox("Cell", toolRoot, new Vector3(0.27f, -0.2125f, 0.58f),
                      new Vector3(0.09f, 0.045f, 0.32f), cell, 0.5f);
            toolProngs = new[]
            {
                CreateBox("Prong L", toolRoot, new Vector3(0.205f, -0.30f, 1.115f),
                          new Vector3(0.04f, 0.14f, 0.17f), prong),
                CreateBox("Prong R", toolRoot, new Vector3(0.335f, -0.30f, 1.115f),
                          new Vector3(0.04f, 0.14f, 0.17f), prong)
            };
            CreateBox("Grip", toolRoot, new Vector3(0.27f, -0.46f, 0.46f),
                      new Vector3(0.11f, 0.2f, 0.12f), dim);

            // Hidden behind the title screen until the player takes control.
            toolRoot.gameObject.SetActive(false);
        }

        private void UpdateTool()
        {
            if (!toolRoot.gameObject.activeSelf) return;

            toolRoot.localPosition = new Vector3(
                Mathf.Sin(bob * 0.5f) * 0.008f,
                Mathf.Abs(Mathf.Cos(bob * 0.5f)) * 0.008f - recoil * 0.03f,
                -recoil * 0.12f);

            Color prong = (Color)world.Palette[3] * 0.42f;
            float fill = targetPart != null ? 0.6f : 0f;
            foreach (Renderer prongRenderer in toolProngs)
                SetBoxColor(prongRenderer, prong, fill);
        }

        // ---- HUD ---------------------------------------------------------
        // TODO: replace IMGUI with UI Toolkit and the Oxanium / JetBrains Mono
        // fonts from the handoff once the TTFs are in the project.

        private void OnGUI()
        {
            if (config == null || !config.ShowHud) return;

            GUI.color = Color.white;
            if (mode == GameMode.Attract)
            {
                DrawAttract();
                return;
            }

            DrawSuspicionHud();
            DrawBricksHud();
            DrawVisibilityHud();
            DrawCrosshair();
            DrawHint();
            if (inventoryOpen)
                DrawInventory();
            if (mode == GameMode.Busted)
                DrawBusted();
        }

        private static float HudMargin => Mathf.Clamp(Screen.width * 0.024f, 16f, 32f);

        private static void DrawRect(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private void DrawAttract()
        {
            float margin = HudMargin;
            GUI.Label(new Rect(margin, Screen.height - 330f, Screen.width - margin * 2f, 20f),
                      "WORKING TITLE · FIRST-PERSON CONCEPT",
                      HudStyle(11, TextAnchor.LowerLeft, HudCyan));

            GUIStyle title = HudStyle(Mathf.Clamp(Screen.width / 10, 56, 176),
                                      TextAnchor.LowerLeft, HudPink);
            GUI.Label(new Rect(margin, Screen.height - 300f, Screen.width - margin * 2f, 220f),
                      "UNBUILD", title);

            GUI.Label(new Rect(margin, Screen.height - 105f, 560f, 50f),
                      "The city is finished. Take it apart, brick by brick, before anyone notices.",
                      HudStyle(16, TextAnchor.UpperLeft, HudInk));
            GUI.Label(new Rect(margin, Screen.height - 52f, 600f, 30f),
                      "CLICK TO PLAY",
                      HudStyle(14, TextAnchor.UpperLeft, HudYellow));
        }

        private void DrawSuspicionHud()
        {
            float margin = HudMargin;
            Color color = hunted ? Red : suspicion >= 60f ? Amber : HudCyan;

            GUI.Label(new Rect(margin, margin, 200f, 20f),
                      "SUSPICION", HudStyle(10, TextAnchor.UpperLeft, HudMuted));
            GUI.Label(new Rect(margin, margin + 24f, 170f, 55f),
                      Mathf.RoundToInt(suspicion).ToString("D3") + "%",
                      HudStyle(44, TextAnchor.UpperLeft, color));

            Color unlit = new Color(HudInk.r, HudInk.g, HudInk.b, 0.16f);
            for (int i = 0; i < 20; i++)
            {
                DrawRect(new Rect(margin + i * 12f, margin + 82f, 9f, 4f),
                         suspicion > i * 5f ? color : unlit);
            }

            string status = hunted ? "REPORTED"
                : suspicion >= 60f ? "RUMORS SPREADING"
                : suspicion >= 20f ? "SOMETHING IS OFF"
                : "UNNOTICED";
            GUI.Label(new Rect(margin, margin + 92f, 300f, 22f),
                      status, HudStyle(13, TextAnchor.UpperLeft, color));
        }

        private void DrawBricksHud()
        {
            float margin = HudMargin;
            float x = Screen.width - margin - 220f;
            GUI.Label(new Rect(x, margin, 220f, 20f),
                      "BRICKS TAKEN", HudStyle(10, TextAnchor.UpperRight, HudMuted));
            GUI.Label(new Rect(x, margin + 24f, 220f, 55f),
                      bricksTaken.ToString("D4"),
                      HudStyle(44, TextAnchor.UpperRight, HudPink));

            int total = Mathf.Max(world.TotalBricks, 1);
            float integrity = 100f * (1f - bricksTaken / (float)total);
            GUI.Label(new Rect(x, margin + 86f, 220f, 20f),
                      "CITY INTEGRITY", HudStyle(10, TextAnchor.UpperRight, HudMuted));
            GUI.Label(new Rect(x, margin + 104f, 220f, 30f),
                      integrity.ToString("F4") + "%",
                      HudStyle(18, TextAnchor.UpperRight, HudInk));
        }

        private void DrawVisibilityHud()
        {
            float margin = HudMargin;
            float centerX = Screen.width * 0.5f;
            bool watched = activeWatcherCount > 0;
            GUI.Label(new Rect(centerX - 100f, margin, 200f, 26f),
                      watched ? $"EYES ON YOU · {activeWatcherCount}" : "UNSEEN",
                      HudStyle(12, TextAnchor.MiddleCenter, watched ? Amber : HudCyan));

            if (!hunted) return;
            string title = spotted ? "SPOTTED" : "PATROL INBOUND";
            string sub = spotted
                ? "BREAK LINE OF SIGHT"
                : "STAY HIDDEN · " + Mathf.CeilToInt(huntExitTimer) + "s";
            GUI.Label(new Rect(centerX - 250f, margin + 38f, 500f, 32f),
                      title, HudStyle(24, TextAnchor.MiddleCenter, Red));
            GUI.Label(new Rect(centerX - 250f, margin + 72f, 500f, 20f),
                      sub, HudStyle(11, TextAnchor.MiddleCenter, HudInk));
            DrawRect(new Rect(centerX - 110f, margin + 96f, 220f, 3f),
                     new Color(HudInk.r, HudInk.g, HudInk.b, 0.16f));
            DrawRect(new Rect(centerX - 110f, margin + 96f,
                              220f * Mathf.Clamp01(lockMeter), 3f), Red);
        }

        private void DrawCrosshair()
        {
            bool canTake = targetPart != null;
            Color color = canTake ? Color.white : new Color(HudInk.r, HudInk.g, HudInk.b, 0.7f);
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;
            DrawRect(new Rect(centerX - 1.5f, centerY - 1.5f, 3f, 3f), color);
            DrawRect(new Rect(centerX - 18f, centerY - 0.5f, 9f, 1f), color);
            DrawRect(new Rect(centerX + 9f, centerY - 0.5f, 9f, 1f), color);
            DrawRect(new Rect(centerX - 0.5f, centerY - 18f, 1f, 9f), color);
            DrawRect(new Rect(centerX - 0.5f, centerY + 9f, 1f, 9f), color);

            if (canTake)
            {
                GUI.Label(new Rect(centerX - 60f, centerY + 30f, 120f, 20f),
                          "TAKE", HudStyle(12, TextAnchor.MiddleCenter, Color.white));
            }
        }

        private static void DrawFrame(Rect rect, Color color, float thickness)
        {
            DrawRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
            DrawRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            DrawRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
            DrawRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }

        private void DrawInventory()
        {
            DrawRect(new Rect(0f, 0f, Screen.width, Screen.height),
                     new Color(0f, 0f, 0f, 0.7f));

            // IMGUI sizes are in pixels, so grow the panel on tall screens to
            // keep the text readable.
            float s = Mathf.Max(1f, Screen.height / 1080f);
            float width = 560f * s;
            float height = 404f * s;
            float pad = 28f * s;
            Rect panel = new Rect((Screen.width - width) * 0.5f,
                                  (Screen.height - height) * 0.5f, width, height);
            DrawRect(panel, new Color(0.02f, 0.03f, 0.06f, 0.96f));
            DrawFrame(panel, HudCyan, Mathf.Max(1f, Mathf.Round(1.5f * s)));

            float x = panel.x + pad;
            float y = panel.y + pad;
            float inner = width - pad * 2f;

            GUI.Label(new Rect(x, y, inner, 30f * s), "INVENTORY",
                      HudStyle(Mathf.RoundToInt(22f * s), TextAnchor.MiddleLeft, HudCyan));
            GUI.Label(new Rect(x, y, inner, 30f * s), "PAUSED · TAB TO CLOSE",
                      HudStyle(Mathf.RoundToInt(13f * s), TextAnchor.MiddleRight, HudInk));
            y += 46f * s;

            GUI.Label(new Rect(x, y, inner, 20f * s), "BRICKS COLLECTED",
                      HudStyle(Mathf.RoundToInt(14f * s), TextAnchor.UpperLeft, HudInk));
            y += 20f * s;
            GUI.Label(new Rect(x, y, inner, 80f * s), bricksTaken.ToString("D4"),
                      HudStyle(Mathf.RoundToInt(64f * s), TextAnchor.UpperLeft, HudPink));
            y += 86f * s;

            GUI.Label(new Rect(x, y, inner, 20f * s), "BY COLOR",
                      HudStyle(Mathf.RoundToInt(14f * s), TextAnchor.UpperLeft, HudInk));
            y += 28f * s;

            // One brick-shaped swatch per palette hue, three to a row.
            Vector4[] palette = world.Palette;
            float cell = inner / 3f;
            float rowHeight = 48f * s;
            for (int i = 0; i < bricksByColor.Length; i++)
            {
                float cellX = x + (i % 3) * cell;
                float cellY = y + (i / 3) * rowHeight;
                Color hue = new Color(palette[i].x, palette[i].y, palette[i].z, 1f);
                Rect swatch = new Rect(cellX, cellY + 4f * s, 44f * s, 22f * s);
                DrawRect(swatch, new Color(hue.r, hue.g, hue.b, 0.18f));
                DrawFrame(swatch, hue, Mathf.Max(1f, Mathf.Round(2f * s)));
                GUI.Label(new Rect(cellX + 56f * s, cellY, cell - 56f * s, 30f * s),
                          bricksByColor[i].ToString("D4"),
                          HudStyle(Mathf.RoundToInt(22f * s), TextAnchor.MiddleLeft, HudInk));
            }
            y += rowHeight * 2f + 14f * s;

            DrawRect(new Rect(x, y, inner, 1f), new Color(HudInk.r, HudInk.g, HudInk.b, 0.25f));
            y += 16f * s;

            // The section under the crosshair, or failing that the last one robbed.
            BuildingPart section = targetPart ?? lastTakenPart;
            GUI.Label(new Rect(x, y, inner, 30f * s),
                      targetPart != null ? "SECTION IN SIGHT" : "LAST SECTION",
                      HudStyle(Mathf.RoundToInt(14f * s), TextAnchor.MiddleLeft, HudInk));
            GUI.Label(new Rect(x, y, inner, 30f * s),
                      section != null
                          ? section.RemovedCount + " / " + section.Removed.Length + " TAKEN"
                          : "NONE YET",
                      HudStyle(Mathf.RoundToInt(18f * s), TextAnchor.MiddleRight, HudInk));
        }

        private void DrawHint()
        {
            float margin = HudMargin;
            GUI.Label(new Rect(margin, Screen.height - 48f, 700f, 30f),
                      hunted
                          ? "WAIT UNTIL UNSEEN · BURROW INSIDE TO HIDE"
                          : "WASD MOVE · SHIFT RUN · CLICK / E TAKE BRICK · TAB INVENTORY",
                      HudStyle(10, TextAnchor.UpperLeft, HudMuted));
        }

        private void DrawBusted()
        {
            DrawRect(new Rect(0f, 0f, Screen.width, Screen.height),
                     new Color(0f, 0f, 0f, 0.55f));
            GUI.Label(new Rect(Screen.width * 0.5f - 400f,
                               Screen.height * 0.5f - 100f, 800f, 180f),
                      "BUSTED",
                      HudStyle(Mathf.Clamp(Screen.width / 10, 56, 150),
                               TextAnchor.MiddleCenter, Red));
            GUI.Label(new Rect(Screen.width * 0.5f - 300f,
                               Screen.height * 0.5f + 85f, 600f, 30f),
                      "SOMEBODY SAW. RESETTING SUSPICION…",
                      HudStyle(12, TextAnchor.MiddleCenter, HudInk));
        }

        private GUIStyle HudStyle(int fontSize, TextAnchor alignment, Color color)
        {
            // One dynamic font serves every size. Creating one per label per
            // frame leaks fonts.
            if (hudFont == null)
                hudFont = Font.CreateDynamicFontFromOSFont("Arial", 16);

            return new GUIStyle(GUI.skin.label)
            {
                font = hudFont,
                fontSize = fontSize,
                alignment = alignment,
                wordWrap = false,
                normal = { textColor = color }
            };
        }
    }
}
