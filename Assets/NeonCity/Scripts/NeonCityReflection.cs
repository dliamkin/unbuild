using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NeonCity
{
    /// <summary>
    /// Renders the city mirrored in the street for the ground shader to sample.
    /// Publishes _NeonReflTex, _NeonReflVP and _NeonReflStrength, plus the street
    /// layout the ground shader draws its zones from.
    /// </summary>
    /// <remarks>
    /// The mirror image comes from an ordinary second camera placed at the main
    /// camera's position mirrored in the street plane. Nothing exists below the
    /// street and the street itself is on a layer this camera skips, so it sees
    /// exactly what each point of the street reflects. No mirrored matrices or
    /// inverted culling are involved: the ground shader projects the point it
    /// shades with _NeonReflVP and reads the texture there.
    /// </remarks>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(950)]
    public sealed class NeonCityReflection : MonoBehaviour
    {
        // Height of the mirror plane: the street.
        private const float PlaneHeight = 0f;

        // Extra field of view around the player's, so that reflections bent by
        // ripples and spread by roughness still land inside the texture.
        private const float FieldOfViewMargin = 10f;

        // The mirrored eye is always at least the player's eye height away from
        // anything above the street, so the near plane can sit well out.
        private const float NearPlane = 0.3f;

        // The haze has closed in long before this, and a short far plane keeps
        // the second pass cheap.
        private const float FarPlane = 1000f;

        private const int MinTargetSize = 32;
        private const int MaxTargetSize = 4096;

        // NeonCityWorld builds this many blocks either side of the origin.
        private const float FallbackBlocksPerSide = 5f;

        private static readonly int ReflTexId = Shader.PropertyToID("_NeonReflTex");
        private static readonly int ReflVPId = Shader.PropertyToID("_NeonReflVP");
        private static readonly int ReflStrengthId = Shader.PropertyToID("_NeonReflStrength");
        private static readonly int ReflInfoId = Shader.PropertyToID("_NeonReflInfo");
        private static readonly int BlockPitchId = Shader.PropertyToID("_BlockPitch");
        private static readonly int CityLimitId = Shader.PropertyToID("_CityLimit");

        private NeonCityConfig config;
        private Camera mainCamera;
        private Camera reflectionCamera;
        private RenderTexture target;
        private float cityLimit;
        private bool subscribed;

        // The size the player's view is drawn at. That is the screen, unless
        // something points the main camera at a texture of another size (a
        // screenshot at another resolution, say), which is only known once it
        // has been rendered that way.
        private Vector2Int viewSize;
        private Vector2Int screenSize;

        /// <summary>The mirrored view, or null while reflections are off.</summary>
        public RenderTexture Target => target;

        public void Initialize(NeonCityConfig cityConfig, Camera camera)
        {
            config = cityConfig;
            mainCamera = camera;
            cityLimit = MeasureCityLimit();

            if (!subscribed)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
                RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
                subscribed = true;
            }

            UploadStreetLayout();
            SwitchOff();
        }

        private void OnDisable()
        {
            SwitchOff();
        }

        private void OnDestroy()
        {
            if (subscribed)
            {
                RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
                RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
                subscribed = false;
            }

            SwitchOff();
        }

        private void LateUpdate()
        {
            if (config == null) return;

            UploadStreetLayout();

            bool wanted = config.Reflections && config.ReflectionStrength > 0f &&
                          mainCamera != null && mainCamera.isActiveAndEnabled;
            if (!wanted)
            {
                SwitchOff();
                return;
            }

            Vector2Int size = new Vector2Int(mainCamera.pixelWidth, mainCamera.pixelHeight);
            if (size != screenSize)
            {
                // A resized window takes effect at once.
                screenSize = size;
                viewSize = size;
            }

            EnsureCamera();
            if (!EnsureTarget())
            {
                SwitchOff();
                return;
            }

            SyncPose();
            Shader.SetGlobalTexture(ReflTexId, target);
            Shader.SetGlobalFloat(ReflStrengthId, config.ReflectionStrength);
        }

        // ---- Street layout ---------------------------------------------------

        /// <summary>
        /// Half the width of the square the streets cover: the outermost
        /// building wall, rounded out to the centre line of the ring road.
        /// </summary>
        private float MeasureCityLimit()
        {
            float pitch = Mathf.Max(config.BlockPitch, 1f);
            float extent = 0f;
            NeonCityWorld world = GetComponent<NeonCityWorld>();
            if (world != null && world.Parts != null)
            {
                foreach (BuildingPart part in world.Parts)
                {
                    Vector3 max = part.Min + part.Size;
                    extent = Mathf.Max(extent, Mathf.Abs(part.Min.x), Mathf.Abs(part.Min.z));
                    extent = Mathf.Max(extent, Mathf.Abs(max.x), Mathf.Abs(max.z));
                }
            }
            return extent > 0f
                ? Mathf.Ceil(extent / pitch) * pitch
                : FallbackBlocksPerSide * pitch;
        }

        private void UploadStreetLayout()
        {
            Shader.SetGlobalFloat(BlockPitchId, config.BlockPitch);
            Shader.SetGlobalFloat(CityLimitId, cityLimit);
        }

        // ---- Mirrored camera -------------------------------------------------

        private void EnsureCamera()
        {
            if (reflectionCamera != null) return;

            GameObject cameraObject = new GameObject("Neon Reflection Camera");
            cameraObject.transform.SetParent(transform, false);
            // Deliberately untagged: Camera.main must keep meaning the player's camera.
            reflectionCamera = cameraObject.AddComponent<Camera>();
            reflectionCamera.clearFlags = CameraClearFlags.Skybox;
            reflectionCamera.backgroundColor = Color.black;
            reflectionCamera.cullingMask = ~(1 << NeonLayers.PlayerViewOnly);
            reflectionCamera.allowHDR = true;
            reflectionCamera.allowMSAA = false;
            reflectionCamera.useOcclusionCulling = false;
            reflectionCamera.nearClipPlane = NearPlane;
            reflectionCamera.farClipPlane = FarPlane;
            // URP renders cameras in order of the whole part of their depth, so
            // this one is finished before the player's camera starts.
            reflectionCamera.depth = Mathf.Floor(mainCamera.depth) - 10f;

            UniversalAdditionalCameraData cameraData =
                cameraObject.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderType = CameraRenderType.Base;
            cameraData.renderPostProcessing = false;
            cameraData.renderShadows = false;
            cameraData.requiresDepthOption = CameraOverrideOption.Off;
            cameraData.requiresColorOption = CameraOverrideOption.Off;
            cameraData.antialiasing = AntialiasingMode.None;
            cameraData.dithering = false;
            cameraData.stopNaN = false;
        }

        /// <summary>
        /// Creates the texture, or replaces it when the window or the scale
        /// setting has changed. Returns false if no texture could be made.
        /// </summary>
        private bool EnsureTarget()
        {
            float scale = Mathf.Clamp(config.ReflectionScale, 0.1f, 1f);
            int width = Mathf.Clamp(Mathf.RoundToInt(viewSize.x * scale),
                                    MinTargetSize, MaxTargetSize);
            int height = Mathf.Clamp(Mathf.RoundToInt(viewSize.y * scale),
                                     MinTargetSize, MaxTargetSize);

            if (target != null && target.width == width && target.height == height)
            {
                if (!target.IsCreated()) target.Create();
                if (reflectionCamera.targetTexture != target) reflectionCamera.targetTexture = target;
                return true;
            }

            ReleaseTarget();

            // Half floats rather than a packed 32-bit format: the image is mostly
            // a dark haze gradient, which bands visibly at 5 to 6 bits of mantissa.
            GraphicsFormat colorFormat = GraphicsFormat.R16G16B16A16_SFloat;
            if (!SystemInfo.IsFormatSupported(colorFormat, GraphicsFormatUsage.Render))
                colorFormat = SystemInfo.GetGraphicsFormat(DefaultFormat.HDR);

            RenderTextureDescriptor descriptor = new RenderTextureDescriptor(width, height)
            {
                graphicsFormat = colorFormat,
                depthStencilFormat = GraphicsFormat.D32_SFloat_S8_UInt,
                msaaSamples = 1,
                // The ground shader blurs rough reflections by reading lower mips.
                useMipMap = true,
                autoGenerateMips = false,
                sRGB = false
            };
            target = new RenderTexture(descriptor)
            {
                name = "Neon Street Reflection",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 0
            };
            if (!target.Create())
            {
                ReleaseTarget();
                return false;
            }

            reflectionCamera.targetTexture = target;
            return true;
        }

        private void ReleaseTarget()
        {
            if (target == null) return;
            if (reflectionCamera != null && reflectionCamera.targetTexture == target)
                reflectionCamera.targetTexture = null;
            target.Release();
            Destroy(target);
            target = null;
        }

        /// <summary>
        /// No camera and no texture: the ground falls back to the sky colour
        /// and the glow map.
        /// </summary>
        private void SwitchOff()
        {
            // The camera goes first: without a target it would draw to the screen.
            if (reflectionCamera != null)
            {
                reflectionCamera.enabled = false;
                reflectionCamera.targetTexture = null;
                Destroy(reflectionCamera.gameObject);
                reflectionCamera = null;
            }
            ReleaseTarget();
            Shader.SetGlobalTexture(ReflTexId, Texture2D.blackTexture);
            Shader.SetGlobalMatrix(ReflVPId, Matrix4x4.identity);
            Shader.SetGlobalFloat(ReflStrengthId, 0f);
            Shader.SetGlobalVector(ReflInfoId, Vector4.zero);
        }

        /// <summary>
        /// Places the mirrored camera from the main camera's current pose and
        /// publishes its view-projection matrix.
        /// </summary>
        private void SyncPose()
        {
            Transform main = mainCamera.transform;
            Vector3 position = main.position;
            Vector3 forward = main.forward;
            Vector3 up = main.up;

            // Mirroring a pose flips its handedness, which a rotation cannot
            // express. Negating the mirrored up vector gives a proper rotation
            // that looks along the mirrored direction; the image is merely upside
            // down, and the shader never notices because it projects through
            // this camera's own matrix.
            float height = Mathf.Max(position.y - PlaneHeight, 0.01f);
            reflectionCamera.transform.SetPositionAndRotation(
                new Vector3(position.x, PlaneHeight - height, position.z),
                Quaternion.LookRotation(new Vector3(forward.x, -forward.y, forward.z),
                                        new Vector3(-up.x, up.y, -up.z)));
            reflectionCamera.fieldOfView =
                Mathf.Min(mainCamera.fieldOfView + FieldOfViewMargin, 150f);
            reflectionCamera.aspect = viewSize.y > 0 ? (float)viewSize.x / viewSize.y : mainCamera.aspect;

            Matrix4x4 viewProjection =
                GL.GetGPUProjectionMatrix(reflectionCamera.projectionMatrix, false) *
                reflectionCamera.worldToCameraMatrix;
            Shader.SetGlobalMatrix(ReflVPId, viewProjection);

            // For the shader to turn an angle of blur into a mip level: how many
            // texels one unit of view-space slope covers, and the last mip worth
            // reading (the smallest few are a handful of blocky texels).
            float texelsPerSlope = target.height /
                (2f * Mathf.Tan(0.5f * Mathf.Deg2Rad * reflectionCamera.fieldOfView));
            Shader.SetGlobalVector(ReflInfoId, new Vector4(
                texelsPerSlope, Mathf.Max(target.mipmapCount - 3, 0), 0f, 0f));
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            // Taken again at the last moment, in case something moved the main
            // camera after this component's LateUpdate. URP reads the camera's
            // transform only after this callback.
            if (camera == reflectionCamera && target != null && mainCamera != null)
                SyncPose();
            else if (camera == mainCamera)
                viewSize = new Vector2Int(camera.pixelWidth, camera.pixelHeight);
        }

        private void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            // The pipeline has submitted the mirrored view by now, and the main
            // camera has not started yet.
            if (camera == reflectionCamera && target != null)
                target.GenerateMips();
        }
    }
}
