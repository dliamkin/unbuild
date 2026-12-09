using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NeonCity
{
    [DisallowMultipleComponent]
    public sealed class NeonCityBootstrap : MonoBehaviour
    {
        [SerializeField] private NeonCityConfig config;

        // Assigned by Tools > Neon City > Build Scene so the shaders are included
        // in player builds. Left empty, they are looked up by name instead.
        [SerializeField] private Shader outlineShader;
        [SerializeField] private Shader groundShader;
        [SerializeField] private Shader propShader;

        private Camera mainCamera;
        private NeonCityWorld world;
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

            mainCamera = CreateCamera();
            CreateVolume();
            world = gameObject.AddComponent<NeonCityWorld>();
            world.Initialize(config, outlineShader, groundShader, propShader);
            NeonCityGame game = gameObject.AddComponent<NeonCityGame>();
            game.Initialize(config, world, this, mainCamera);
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
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.allowHDR = true;
            cameraObject.AddComponent<AudioListener>();

            UniversalAdditionalCameraData cameraData =
                cameraObject.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing = true;
            cameraData.renderShadows = false;
            return camera;
        }

        private void CreateVolume()
        {
            GameObject volumeObject = new GameObject("Neon Post Process");
            volumeObject.transform.SetParent(transform);
            Volume volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            volume.profile = profile;

            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(0f);
            bloom.intensity.Override(config.Bloom);
            bloom.scatter.Override(0.7f);

            Tonemapping tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.Override(TonemappingMode.Neutral);

            Vignette vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.7f);
        }

        private void Update()
        {
            if (!PlayerControlled)
                UpdateAttractCamera(Time.deltaTime);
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
