using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NeonCity
{
    [DisallowMultipleComponent]
    public sealed class NeonCityBootstrap : MonoBehaviour
    {
        [SerializeField] private NeonCityConfig config;

        // Assigned by Tools > Neon City > Build Scene so the shaders and fonts
        // are included in player builds. Left empty, they are looked up instead.
        [SerializeField] private NeonCityAssets assets = new NeonCityAssets();

        private Camera mainCamera;
        private NeonCityWorld world;
        private NeonCityGame game;
        private NeonCityAtmosphere atmosphere;
        private NeonCityHud hud;
        private float attractTime;
        private float attractDistance;
        private float attractYaw = 90f;

        public bool PlayerControlled { get; set; }

        private void Start()
        {
            if (config == null)
                config = ScriptableObject.CreateInstance<NeonCityConfig>();

            if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset))
            {
                Debug.LogError("Neon City needs the Universal Render Pipeline, but no URP " +
                               "asset is active. Run Tools > Neon City > Build Scene once " +
                               "in the Editor, then press Play.");
            }

            if (assets == null) assets = new NeonCityAssets();
            assets.ResolveMissing();

            mainCamera = CreateCamera();

            NeonCityLights lights = gameObject.AddComponent<NeonCityLights>();
            lights.Initialize(config);

            world = gameObject.AddComponent<NeonCityWorld>();
            world.Initialize(config, assets.OutlineShader, assets.GroundShader, assets.PropShader);

            atmosphere = gameObject.AddComponent<NeonCityAtmosphere>();
            atmosphere.Initialize(config, world, mainCamera, assets);

            NeonCityReflection reflection = gameObject.AddComponent<NeonCityReflection>();
            reflection.Initialize(config, mainCamera);

            NeonCitySigns signs = gameObject.AddComponent<NeonCitySigns>();
            signs.Initialize(config, world, lights, atmosphere, mainCamera, assets.SignShader);

            game = gameObject.AddComponent<NeonCityGame>();
            game.Initialize(config, world, signs, this, lights, mainCamera);

            NeonCityDematerializer dematerializer = gameObject.AddComponent<NeonCityDematerializer>();
            dematerializer.Initialize(config, world, lights, game, mainCamera,
                                      assets.DematerializeShader);

            hud = gameObject.AddComponent<NeonCityHud>();
            hud.Initialize(config, world, game, mainCamera, assets);

            UpdateAttractCamera(0f);
        }

        private Camera CreateCamera()
        {
            // Any other camera in the scene would draw over this one.
            foreach (Camera other in Camera.allCameras)
            {
                Debug.LogWarning($"Neon City: disabling extra camera '{other.name}'.", other);
                other.gameObject.SetActive(false);
            }

            GameObject cameraObject = new GameObject("Neon Camera");
            cameraObject.transform.SetParent(transform);
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 68f;
            camera.nearClipPlane = 0.12f;
            camera.farClipPlane = 1600f;
            camera.backgroundColor = Color.black;
            // The sky material is assigned by NeonCityAtmosphere.
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            cameraObject.AddComponent<AudioListener>();

            UniversalAdditionalCameraData cameraData =
                cameraObject.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing = true;
            cameraData.renderShadows = false;
            cameraData.dithering = true;
            cameraData.stopNaN = true;
            // The lines are anti-aliased in the shaders. SMAA cleans up the
            // silhouettes of the lit surfaces without smearing the lines.
            cameraData.antialiasing = config.AntiAliasing
                ? AntialiasingMode.SubpixelMorphologicalAntiAliasing
                : AntialiasingMode.None;
            cameraData.antialiasingQuality = AntialiasingQuality.High;
            return camera;
        }

        private void Update()
        {
            if (!PlayerControlled)
                UpdateAttractCamera(Time.deltaTime);

            // Screen-edge alarm strengths from the design: hunted, spotted, busted.
            float alert = 0f;
            if (game.Mode == NeonGameMode.Busted) alert = 1f;
            else if (game.Hunted) alert = game.Spotted ? 0.8f : 0.35f;
            atmosphere.SetAlert(alert);
            hud.SetAlert(alert);
        }

        /// <summary>
        /// Walks a 50 m square loop from (5, 5) at 2.2 m/s, facing the direction
        /// of travel with a slow sway.
        /// </summary>
        private void UpdateAttractCamera(float deltaTime)
        {
            attractTime += deltaTime;
            attractDistance = (attractDistance + 2.2f * deltaTime) % 200f;

            Vector3 position;
            float travelYaw;
            if (attractDistance < 50f)
            {
                position = new Vector3(5f + attractDistance, 0f, 5f);
                travelYaw = 90f;
            }
            else if (attractDistance < 100f)
            {
                position = new Vector3(55f, 0f, 5f + attractDistance - 50f);
                travelYaw = 0f;
            }
            else if (attractDistance < 150f)
            {
                position = new Vector3(55f - (attractDistance - 100f), 0f, 55f);
                travelYaw = -90f;
            }
            else
            {
                position = new Vector3(5f, 0f, 55f - (attractDistance - 150f));
                travelYaw = 180f;
            }

            // Ease round the corners instead of snapping.
            attractYaw += Mathf.DeltaAngle(attractYaw, travelYaw) *
                          Mathf.Min(1f, deltaTime * 1.6f);

            position.y = config.EyeHeight + Mathf.Sin(attractTime * 3.5f) * 0.035f;
            float swayYaw = Mathf.Rad2Deg * 0.45f * Mathf.Sin(0.31f * attractTime);
            float pitch = Mathf.Rad2Deg * (0.1f + 0.07f * Mathf.Sin(0.23f * attractTime));
            mainCamera.transform.SetPositionAndRotation(
                position,
                Quaternion.Euler(-pitch, attractYaw + swayYaw, 0f));
        }
    }
}
