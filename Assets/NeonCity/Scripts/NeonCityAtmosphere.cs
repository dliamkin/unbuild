using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NeonCity
{
    /// <summary>
    /// Owns everything between the camera and the city: sky, haze, weather and
    /// the post-processing stack. Uploads the atmosphere globals declared in
    /// NeonCommon.hlsl every frame.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NeonCityAtmosphere : MonoBehaviour
    {
        /// <summary>Half the width of the square the glow map covers, in metres.</summary>
        public const float GlowMapExtent = 320f;

        // ---- Haze --------------------------------------------------------
        // Fog density per metre at street level and how fast it thins with
        // height (1 / metres). Rain roughly doubles the haze.
        private const float FogDensityRain = 0.0085f;
        private const float FogDensityClear = 0.0028f;
        private const float FogFalloffRain = 0.022f;
        private const float FogFalloffClear = 0.016f;
        // Emitters are attenuated with this fraction of the optical depth, so
        // lines and signs reach further through the haze than lit surfaces.
        private const float FogNeonReach = 0.6f;
        private const float FogClearDistance = 6f;

        // Luminance of the haze at the horizon toward each pole, with SkyGlow 1.
        private const float HazeLumaA = 0.080f;
        private const float HazeLumaB = 0.080f;
        // The grade leans cool, so the cool pole needs less saturation to match.
        private const float HazeSaturationA = 0.65f;
        private const float HazeSaturationB = 0.52f;
        // The dark of the overcast straight up, before the poles tint it.
        private static readonly Vector3 ZenithBase = new Vector3(0.0120f, 0.0095f, 0.0102f);
        private const float HazeClearScale = 0.88f;
        private const float HorizonFalloff = 5f;

        // The glow of the viewer's own district in the haze around them.
        private const float LocalGlowScale = 0.025f;
        private const float LocalGlowLumaCap = 0.05f;
        private const float LocalGlowSmoothTime = 1.5f;
        private const int GlowCells = 32;

        // Seconds the weather takes to change when Rain is switched.
        private const float WeatherChangeTime = 2.5f;

        // ---- Clouds ------------------------------------------------------
        private const float CloudCoverRain = 0.38f;
        private const float CloudCoverClear = 0.425f;
        private const float CloudCoverSoftness = 0.26f;
        private const float CloudOpacity = 0.9f;
        // Drift of the deck and of the scud under it, in noise tiles per second.
        private static readonly Vector2 CloudDeckDrift = new Vector2(0.0011f, 0.00045f);
        private static readonly Vector2 CloudScudDrift = new Vector2(0.0052f, 0.0024f);

        // ---- Rain --------------------------------------------------------
        private const int RainNearCount = 3000;
        private const int RainFarCount = 10000;
        private static readonly Vector3 RainNearBox = new Vector3(10f, 10f, 10f);
        private static readonly Vector3 RainFarBox = new Vector3(36f, 20f, 36f);
        private const float RainNearGain = 0.55f;
        private const float RainFarGain = 0.42f;
        private const float RainNearWidth = 0.006f;
        private const float RainFarWidth = 0.012f;
        private const float RainMinPixels = 2.4f;
        private const float RainMinSpeed = 8f;
        private const float RainMaxSpeed = 11f;
        // The shutter time that sets the length of a streak.
        private const float RainExposure = 1f / 32f;
        // Fall phases repeat with this period; see the rain shader.
        private const double RainCycle = 120.0;
        // The volumes sit ahead of the camera by this fraction of their width,
        // which puts most of the drops in view.
        private const float RainLead = 0.3f;
        private static readonly Vector2 RainWind = new Vector2(1.6f, 0.7f);
        // Metres per tile of the noise that gathers the rain into sheets.
        private const double RainSheetSize = 160.0;
        private const float CameraJumpDistance = 2f;
        private const float CameraMaxSpeed = 14f;

        // ---- Lightning ---------------------------------------------------
        private const float LightningFirst = 8f;
        private const float LightningMinGap = 12f;
        private const float LightningMaxGap = 28f;
        // A strike is two soft swells this far apart: about 2 Hz, well under
        // the 3 Hz comfort limit for flashing.
        private const float LightningEcho = 0.5f;
        private const float LightningRise = 0.10f;
        private const float LightningDecay = 0.20f;
        private static readonly Vector3 LightningColor = new Vector3(0.62f, 0.66f, 0.9f) * 0.26f;

        // ---- Grade -------------------------------------------------------
        private const float BloomIntensity = 0.85f;
        private const float BloomScatterRain = 0.74f;
        private const float BloomScatterClear = 0.62f;
        private const float DirtIntensityRain = 1.2f;
        private const float DirtIntensityClear = 0.4f;
        private const float AlertSmoothTime = 0.13f;

        private static readonly int FogId = Shader.PropertyToID("_NeonFog");
        private static readonly int SkyZenithId = Shader.PropertyToID("_NeonSkyZenith");
        private static readonly int SkyHorizonAId = Shader.PropertyToID("_NeonSkyHorizonA");
        private static readonly int SkyHorizonBId = Shader.PropertyToID("_NeonSkyHorizonB");
        private static readonly int SkyAxisId = Shader.PropertyToID("_NeonSkyAxis");
        private static readonly int SkyLocalGlowId = Shader.PropertyToID("_NeonSkyLocalGlow");
        private static readonly int AmbientSkyId = Shader.PropertyToID("_NeonAmbientSky");
        private static readonly int AmbientGroundId = Shader.PropertyToID("_NeonAmbientGround");
        private static readonly int WetnessId = Shader.PropertyToID("_NeonWetness");
        private static readonly int RainId = Shader.PropertyToID("_NeonRain");
        private static readonly int LightningId = Shader.PropertyToID("_NeonLightning");
        private static readonly int TimeId = Shader.PropertyToID("_NeonTime");
        private static readonly int NoiseTexId = Shader.PropertyToID("_NeonNoiseTex");
        private static readonly int GlowMapId = Shader.PropertyToID("_NeonGlowMap");
        private static readonly int GlowMapSTId = Shader.PropertyToID("_NeonGlowMapST");

        private static readonly int CloudCoverId = Shader.PropertyToID("_NeonCloudCover");
        private static readonly int CloudDriftId = Shader.PropertyToID("_NeonCloudDrift");
        private static readonly int LightningDirId = Shader.PropertyToID("_NeonLightningDir");
        private static readonly int LightningColorId = Shader.PropertyToID("_NeonLightningColor");
        private static readonly int StarsId = Shader.PropertyToID("_NeonStars");

        private static readonly int RainBoxId = Shader.PropertyToID("_RainBox");
        private static readonly int RainCenterId = Shader.PropertyToID("_RainCenter");
        private static readonly int RainDriftId = Shader.PropertyToID("_RainDrift");
        private static readonly int RainFallId = Shader.PropertyToID("_RainFall");
        private static readonly int RainShapeId = Shader.PropertyToID("_RainShape");
        private static readonly int RainWindId = Shader.PropertyToID("_RainWind");
        private static readonly int RainCameraVelocityId = Shader.PropertyToID("_RainCameraVelocity");
        private static readonly int RainSheetId = Shader.PropertyToID("_RainSheet");

        // How often each palette hue is used for a building (NeonCityWorld.PickColor).
        private static readonly float[] HueWeights = { 0.26f, 0.22f, 0.18f, 0.14f, 0.12f, 0.08f };

        private NeonCityConfig config;
        private NeonCityWorld world;
        private Camera mainCamera;

        private Texture2D noiseTexture;
        private Texture2D defaultGlowMap;
        private Texture2D dirtTexture;
        private Texture glowMap;
        private Material skyMaterial;
        private Material rainMaterial;
        private MaterialPropertyBlock rainNearProperties;
        private MaterialPropertyBlock rainFarProperties;

        // A coarse copy of the glow map for reading the light around the viewer.
        private readonly Vector3[] glowCells = new Vector3[GlowCells * GlowCells];
        private readonly Vector3[] defaultGlowCells = new Vector3[GlowCells * GlowCells];
        private Vector3 localGlow;
        private bool localGlowValid;

        private float weather;
        private Vector3 lastCameraPosition;
        private Vector3 cameraVelocity;
        private bool cameraTracked;

        private int strikeIndex;
        private float strikeTime = float.NegativeInfinity;
        private float nextStrikeTime = LightningFirst;
        private Vector2 strikeAzimuth = Vector2.right;
        private float strikeElevation = 0.3f;
        private float strikeStrength;

        private GameObject volumeObject;
        private GameObject alertObject;
        private VolumeProfile profile;
        private VolumeProfile alertProfile;
        private Volume alertVolume;
        private Bloom bloom;
        private SplitToning splitToning;
        private ChromaticAberration aberration;
        private FilmGrain grain;
        private Vignette vignette;
        private ChromaticAberration alertAberration;
        private FilmGrain alertGrain;
        private Vignette alertVignette;
        private float alert;
        private float alertLevel;
        private float alertVelocity;

        /// <summary>The two colour poles of the haze, derived from the palette. Linear RGB, max channel 1.</summary>
        public Vector3 PoleA { get; private set; }
        public Vector3 PoleB { get; private set; }

        public void Initialize(NeonCityConfig cityConfig, NeonCityWorld cityWorld,
                               Camera camera, NeonCityAssets assets)
        {
            config = cityConfig;
            world = cityWorld;
            mainCamera = camera;
            weather = config.Rain ? 1f : 0f;

            noiseTexture = CreateNoiseTexture();
            ComputePoles();
            defaultGlowMap = CreateDefaultGlowMap();
            if (glowMap == null)
            {
                glowMap = defaultGlowMap;
                System.Array.Copy(defaultGlowCells, glowCells, glowCells.Length);
            }

            if (assets.SkyShader != null)
            {
                skyMaterial = new Material(assets.SkyShader) { hideFlags = HideFlags.HideAndDontSave };
                RenderSettings.skybox = skyMaterial;
            }
            RenderSettings.fog = false;

            if (assets.RainShader != null && assets.RainShader.isSupported)
            {
                rainMaterial = new Material(assets.RainShader) { hideFlags = HideFlags.HideAndDontSave };
                rainNearProperties = new MaterialPropertyBlock();
                rainFarProperties = new MaterialPropertyBlock();
            }

            dirtTexture = CreateDirtTexture();
            CreateVolumes();
            UpdateFrame(0f);
        }

        /// <summary>
        /// Replaces the stand-in glow map with the real one. The texture must be
        /// readable and cover the same square (GlowMapExtent on each side).
        /// </summary>
        public void SetGlowMap(Texture2D glowMap)
        {
            if (glowMap == null) return;
            this.glowMap = glowMap;
            // Without CPU access the viewer's district glow keeps its last source.
            if (glowMap.isReadable)
                BuildGlowCells(glowMap.GetPixels(0), glowMap.width, glowMap.height, glowCells);
        }

        /// <summary>0 calm, 0.35 hunted, 0.8 spotted, 1 busted.</summary>
        public void SetAlert(float level)
        {
            alert = Mathf.Clamp01(level);
        }

        private void OnDestroy()
        {
            if (skyMaterial != null && RenderSettings.skybox == skyMaterial)
                RenderSettings.skybox = null;

            Destroy(volumeObject);
            Destroy(alertObject);
            DestroyProfile(profile);
            DestroyProfile(alertProfile);
            Destroy(noiseTexture);
            Destroy(defaultGlowMap);
            Destroy(dirtTexture);
            Destroy(skyMaterial);
            Destroy(rainMaterial);
        }

        private static void DestroyProfile(VolumeProfile volumeProfile)
        {
            if (volumeProfile == null) return;
            // A profile does not destroy the overrides it holds.
            for (int i = 0; i < volumeProfile.components.Count; i++)
                Destroy(volumeProfile.components[i]);
            Destroy(volumeProfile);
        }

        private void LateUpdate()
        {
            if (config == null) return;
            UpdateFrame(Time.deltaTime);
        }

        private void UpdateFrame(float deltaTime)
        {
            float target = config.Rain ? 1f : 0f;
            weather = Mathf.MoveTowards(weather, target, deltaTime / WeatherChangeTime);
            // Ease both ends of the change.
            float rain = weather * weather * (3f - 2f * weather);

            Vector3 cameraPosition = mainCamera != null ? mainCamera.transform.position : Vector3.zero;
            Vector3 cameraForward = mainCamera != null ? mainCamera.transform.forward : Vector3.forward;
            TrackCamera(cameraPosition, deltaTime);

            ComputePoles();
            UpdateLocalGlow(cameraPosition, rain, deltaTime);
            float lightning = UpdateLightning(Time.time, rain);
            UploadGlobals(rain, lightning);
            UpdateSky(rain);
            UpdateGrade(rain, deltaTime);
            DrawRain(cameraPosition, cameraForward, rain);
        }

        // ---- Globals -----------------------------------------------------

        private static Vector3 Hue(Vector4 color)
        {
            return new Vector3(color.x, color.y, color.z);
        }

        private static float Luma(Vector3 color)
        {
            return 0.2126f * color.x + 0.7152f * color.y + 0.0722f * color.z;
        }

        /// <summary>0 below edge0, 1 above edge1, eased in between.</summary>
        private static float Smooth(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static Vector3 NormalizeMax(Vector3 color)
        {
            float max = Mathf.Max(color.x, Mathf.Max(color.y, color.z));
            return max > 1e-5f ? color / max : Vector3.one;
        }

        private static Vector3 Soften(Vector3 color, float saturation)
        {
            float luma = Luma(color);
            return Vector3.Lerp(new Vector3(luma, luma, luma), color, saturation);
        }

        /// <summary>
        /// A pole as a haze colour of the given luminance, so a green palette
        /// does not light the sky several times brighter than a blue one.
        /// </summary>
        private static Vector3 HazeColor(Vector3 pole, float luma, float saturation)
        {
            return Soften(pole, saturation) * (luma / Mathf.Clamp(Luma(pole), 0.3f, 1f));
        }

        /// <summary>
        /// Two haze colours from the hues the city uses most. Mixing all six
        /// gives a lavender grey, so the palette is split into two poles.
        /// </summary>
        private void ComputePoles()
        {
            if (world == null)
            {
                PoleA = new Vector3(1f, 0.25f, 0.8f);
                PoleB = new Vector3(0.2f, 0.6f, 1f);
                return;
            }

            Vector4[] palette = world.Palette;
            PoleA = NormalizeMax(Hue(palette[0]) * HueWeights[0] + Hue(palette[1]) * HueWeights[1]);
            PoleB = NormalizeMax(Hue(palette[2]) * HueWeights[2] + Hue(palette[3]) * HueWeights[3]);
        }

        private void UploadGlobals(float rain, float lightning)
        {
            float glow = Mathf.Max(config.SkyGlow, 0f);
            float haze = glow * Mathf.Lerp(HazeClearScale, 1f, rain);

            float density = Mathf.Lerp(FogDensityClear, FogDensityRain, rain) *
                            Mathf.Max(config.FogDensity, 0f);
            float falloff = Mathf.Lerp(FogFalloffClear, FogFalloffRain, rain);
            Shader.SetGlobalVector(FogId, new Vector4(density, falloff, FogNeonReach, FogClearDistance));

            Vector3 zenith = (ZenithBase + PoleA * 0.0015f + PoleB * 0.0025f) * haze;
            Shader.SetGlobalVector(SkyZenithId, zenith);
            Shader.SetGlobalVector(SkyHorizonAId, HazeColor(PoleA, HazeLumaA, HazeSaturationA) * haze);
            Shader.SetGlobalVector(SkyHorizonBId, HazeColor(PoleB, HazeLumaB, HazeSaturationB) * haze);
            Shader.SetGlobalVector(SkyAxisId, new Vector4(0.91f, 0.41f, HorizonFalloff, 0f));
            Shader.SetGlobalVector(SkyLocalGlowId, localGlow);

            // The overcast and the street are the only fill light. Some of it
            // stays when the sky glow is turned down so surfaces never go black.
            float fill = 0.6f * (0.35f + 0.65f * glow);
            Vector3 ambientSky = Vector3.Lerp(new Vector3(0.30f, 0.34f, 0.55f), PoleB, 0.25f) * fill;
            Vector3 ambientGround = Vector3.Lerp(new Vector3(0.22f, 0.10f, 0.20f), PoleA, 0.30f) * fill;
            Shader.SetGlobalVector(AmbientSkyId, ambientSky);
            Shader.SetGlobalVector(AmbientGroundId, ambientGround);

            // A dry night keeps at most a little damp on the street.
            float wet = Mathf.Lerp(Mathf.Min(config.Wetness, 0.15f), config.Wetness, rain);
            Shader.SetGlobalFloat(WetnessId, wet);
            Shader.SetGlobalFloat(RainId, rain * Mathf.Clamp01(config.RainIntensity));
            Shader.SetGlobalFloat(LightningId, lightning);
            Shader.SetGlobalFloat(TimeId, Time.time);

            if (glowMap == null) glowMap = defaultGlowMap;
            Shader.SetGlobalTexture(NoiseTexId, noiseTexture);
            Shader.SetGlobalTexture(GlowMapId, glowMap);
            Shader.SetGlobalVector(GlowMapSTId, new Vector4(
                0.5f / GlowMapExtent, 0.5f / GlowMapExtent, 0.5f, 0.5f));
        }

        /// <summary>
        /// The glow of the district around the viewer, low-passed so that
        /// crossing a street does not flicker the sky.
        /// </summary>
        private void UpdateLocalGlow(Vector3 cameraPosition, float rain, float deltaTime)
        {
            float u = (cameraPosition.x / GlowMapExtent * 0.5f + 0.5f) * GlowCells - 0.5f;
            float v = (cameraPosition.z / GlowMapExtent * 0.5f + 0.5f) * GlowCells - 0.5f;
            u = Mathf.Clamp(u, 0f, GlowCells - 1f);
            v = Mathf.Clamp(v, 0f, GlowCells - 1f);
            int x0 = Mathf.Min((int)u, GlowCells - 2);
            int y0 = Mathf.Min((int)v, GlowCells - 2);
            float tx = u - x0;
            float ty = v - y0;
            Vector3 low = Vector3.Lerp(glowCells[y0 * GlowCells + x0],
                                       glowCells[y0 * GlowCells + x0 + 1], tx);
            Vector3 high = Vector3.Lerp(glowCells[(y0 + 1) * GlowCells + x0],
                                        glowCells[(y0 + 1) * GlowCells + x0 + 1], tx);
            Vector3 target = Vector3.Lerp(low, high, ty) *
                             (LocalGlowScale * Mathf.Max(config.SkyGlow, 0f) *
                              Mathf.Lerp(HazeClearScale, 1f, rain));

            float luma = Luma(target);
            if (luma > LocalGlowLumaCap) target *= LocalGlowLumaCap / luma;

            if (!localGlowValid)
            {
                localGlow = target;
                localGlowValid = true;
                return;
            }
            localGlow = Vector3.Lerp(localGlow, target, 1f - Mathf.Exp(-deltaTime / LocalGlowSmoothTime));
        }

        // ---- Sky ---------------------------------------------------------

        private void UpdateSky(float rain)
        {
            if (skyMaterial == null) return;

            float cover = Mathf.Lerp(CloudCoverClear, CloudCoverRain, rain);
            skyMaterial.SetVector(CloudCoverId, new Vector4(
                cover, cover + CloudCoverSoftness, CloudOpacity, 1f));

            // Wrapped per tile in double precision so the deck drifts as evenly
            // after an hour as in the first minute.
            double time = Time.timeAsDouble;
            skyMaterial.SetVector(CloudDriftId, new Vector4(
                Wrap01(time * CloudDeckDrift.x), Wrap01(time * CloudDeckDrift.y),
                Wrap01(time * CloudScudDrift.x), Wrap01(time * CloudScudDrift.y)));

            // With the sky glow turned off the sky stays black: no flash, no stars.
            float glow = Mathf.Clamp01(config.SkyGlow);
            skyMaterial.SetVector(LightningDirId, new Vector4(
                strikeAzimuth.x, strikeAzimuth.y, strikeElevation, 0f));
            skyMaterial.SetVector(LightningColorId, LightningColor * (strikeStrength * glow));
            // Rain cloud hides the stars; they come out as the weather clears.
            skyMaterial.SetFloat(StarsId, (1f - rain) * glow);
        }

        private static float Wrap01(double value)
        {
            return (float)(value - System.Math.Floor(value));
        }

        // ---- Lightning ---------------------------------------------------

        private static float Hash01(int index, int salt)
        {
            uint x = (uint)index * 0x9E3779B9u + (uint)salt * 0x85EBCA6Bu;
            x ^= x >> 16; x *= 0x7FEB352Du;
            x ^= x >> 15; x *= 0x846CA68Bu;
            x ^= x >> 16;
            return (x & 0xFFFFFFu) / 16777216f;
        }

        private static float LightningSwell(float t)
        {
            if (t <= 0f) return 0f;
            float rise = Mathf.Clamp01(t / LightningRise);
            return rise * rise * (3f - 2f * rise) *
                   Mathf.Exp(-Mathf.Max(t - LightningRise, 0f) / LightningDecay);
        }

        /// <summary>
        /// Sheet lightning on a fixed schedule: strike n always comes at the
        /// same time, from the same side of the sky, in every run.
        /// </summary>
        private float UpdateLightning(float now, float rain)
        {
            while (now >= nextStrikeTime)
            {
                strikeTime = nextStrikeTime;
                float angle = Hash01(strikeIndex, 1) * Mathf.PI * 2f;
                strikeAzimuth = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                strikeElevation = 0.22f + 0.25f * Hash01(strikeIndex, 2);
                strikeStrength = 0.6f + 0.4f * Hash01(strikeIndex, 3);
                nextStrikeTime += Mathf.Lerp(LightningMinGap, LightningMaxGap, Hash01(strikeIndex, 4));
                strikeIndex++;
            }

            // Only a rainy night has a storm in it.
            float age = now - strikeTime;
            float flash = LightningSwell(age) + 0.6f * LightningSwell(age - LightningEcho);
            return Mathf.Clamp01(flash) * rain;
        }

        // ---- Rain --------------------------------------------------------

        private void TrackCamera(Vector3 position, float deltaTime)
        {
            if (!cameraTracked || deltaTime <= 1e-5f)
            {
                lastCameraPosition = position;
                cameraTracked = true;
                return;
            }

            Vector3 step = position - lastCameraPosition;
            lastCameraPosition = position;
            // A jump is a teleport, not a movement: do not smear the rain across it.
            Vector3 velocity = step.sqrMagnitude > CameraJumpDistance * CameraJumpDistance
                ? Vector3.zero
                : Vector3.ClampMagnitude(step / deltaTime, CameraMaxSpeed);
            cameraVelocity = Vector3.Lerp(cameraVelocity, velocity, 1f - Mathf.Exp(-deltaTime / 0.08f));
        }

        private void DrawRain(Vector3 cameraPosition, Vector3 cameraForward, float rain)
        {
            if (rainMaterial == null) return;
            float amount = rain * Mathf.Clamp01(config.RainIntensity);
            if (amount <= 0.001f) return;

            // The wind gusts slowly. Its integral is closed-form, so the drift
            // depends on the clock alone and not on the frame rate.
            double time = Time.timeAsDouble;
            float gust = 1f + 0.35f * Mathf.Sin(0.21f * (float)(time % (2.0 * System.Math.PI / 0.21))) +
                         0.2f * Mathf.Sin(0.53f * (float)(time % (2.0 * System.Math.PI / 0.53)) + 1.3f);
            double carried = time - 0.35 / 0.21 * System.Math.Cos(0.21 * time) -
                             0.2 / 0.53 * System.Math.Cos(0.53 * time + 1.3);
            Vector2 wind = RainWind * gust;
            float phase = (float)(time % RainCycle / RainCycle);

            rainMaterial.SetVector(RainWindId, new Vector4(wind.x, 0f, wind.y, 0f));
            rainMaterial.SetVector(RainCameraVelocityId, cameraVelocity);
            // Sheets of heavier rain travel at twice the wind speed.
            rainMaterial.SetVector(RainSheetId, new Vector4(
                Wrap01(carried * RainWind.x * 2.0 / RainSheetSize),
                Wrap01(carried * RainWind.y * 2.0 / RainSheetSize), 0f, 0f));

            DrawRainLayer(rainNearProperties, RainNearBox, RainNearCount, RainNearGain, RainNearWidth,
                          0.6f, 2.5f, 0f, cameraPosition, cameraForward, amount, carried, phase);
            DrawRainLayer(rainFarProperties, RainFarBox, RainFarCount, RainFarGain, RainFarWidth,
                          2.5f, 7f, 40000f, cameraPosition, cameraForward, amount, carried, phase);
        }

        private void DrawRainLayer(MaterialPropertyBlock properties, Vector3 box, int maxCount,
                                   float gain, float width, float fadeStart, float fadeEnd, float seed,
                                   Vector3 cameraPosition, Vector3 cameraForward,
                                   float amount, double carried, float phase)
        {
            int count = Mathf.RoundToInt(maxCount * amount);
            if (count <= 0) return;

            Vector3 center = cameraPosition + cameraForward * (box.x * RainLead);
            // Keep the bottom of the volume in the street rather than under it.
            center.y = Mathf.Max(center.y, box.y * 0.5f - 0.5f);

            float cycle = (float)RainCycle;
            float slowest = Mathf.Round(RainMinSpeed * cycle / box.y);
            float steps = Mathf.Round((RainMaxSpeed - RainMinSpeed) * cycle / box.y) + 1f;

            properties.SetVector(RainBoxId, new Vector4(box.x, box.y, box.z, seed));
            properties.SetVector(RainCenterId, new Vector4(center.x, center.y, center.z, gain));
            properties.SetVector(RainDriftId, new Vector4(
                (float)(carried * RainWind.x % box.x), 0f,
                (float)(carried * RainWind.y % box.z), phase));
            properties.SetVector(RainFallId, new Vector4(slowest, steps, box.y / cycle, RainExposure));
            properties.SetVector(RainShapeId, new Vector4(width, RainMinPixels, fadeStart, fadeEnd));

            RenderParams renderParams = new RenderParams(rainMaterial)
            {
                layer = NeonLayers.PlayerViewOnly,
                worldBounds = new Bounds(center, box + new Vector3(4f, 4f, 4f)),
                matProps = properties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderPrimitives(renderParams, MeshTopology.Triangles, 6, count);
        }

        // ---- Generated textures ------------------------------------------

        /// <summary>
        /// 256 x 256 tileable value noise: R is four octaves of fBm in 0..1
        /// (16 cells per tile at the base octave), G and B its gradient scaled
        /// to roughly -1..1.
        /// </summary>
        private static Texture2D CreateNoiseTexture()
        {
            const int size = 256;
            const int baseCells = 16;
            const int octaves = 4;

            System.Random random = new System.Random(7919);
            float[][] lattices = new float[octaves][];
            for (int o = 0; o < octaves; o++)
            {
                int cells = baseCells << o;
                lattices[o] = new float[cells * cells];
                for (int i = 0; i < lattices[o].Length; i++)
                    lattices[o][i] = (float)random.NextDouble();
            }

            float[] value = new float[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float sum = 0f;
                    float amplitude = 0.5f;
                    float total = 0f;
                    for (int o = 0; o < octaves; o++)
                    {
                        int cells = baseCells << o;
                        float fx = (x + 0.5f) / size * cells;
                        float fy = (y + 0.5f) / size * cells;
                        int x0 = Mathf.FloorToInt(fx);
                        int y0 = Mathf.FloorToInt(fy);
                        float tx = fx - x0;
                        float ty = fy - y0;
                        tx = tx * tx * (3f - 2f * tx);
                        ty = ty * ty * (3f - 2f * ty);
                        int x1 = (x0 + 1) % cells;
                        int y1 = (y0 + 1) % cells;
                        x0 %= cells;
                        y0 %= cells;
                        float[] lattice = lattices[o];
                        float a = Mathf.Lerp(lattice[y0 * cells + x0], lattice[y0 * cells + x1], tx);
                        float b = Mathf.Lerp(lattice[y1 * cells + x0], lattice[y1 * cells + x1], tx);
                        sum += Mathf.Lerp(a, b, ty) * amplitude;
                        total += amplitude;
                        amplitude *= 0.5f;
                    }
                    value[y * size + x] = sum / total;
                }
            }

            // Stretch to the full 0..1 range, then take the gradient by central differences.
            float min = float.MaxValue;
            float max = float.MinValue;
            foreach (float v in value)
            {
                min = Mathf.Min(min, v);
                max = Mathf.Max(max, v);
            }
            for (int i = 0; i < value.Length; i++)
                value[i] = (value[i] - min) / (max - min);

            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = value[y * size + (x + 1) % size] - value[y * size + (x + size - 1) % size];
                    float dy = value[((y + 1) % size) * size + x] - value[((y + size - 1) % size) * size + x];
                    pixels[y * size + x] = new Color(value[y * size + x], dx * 8f, dy * 8f, 1f);
                }
            }

            Texture2D texture = new Texture2D(size, size, GraphicsFormat.R16G16B16A16_SFloat,
                                              TextureCreationFlags.MipChain)
            {
                name = "Neon Noise",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };
            texture.SetPixels(pixels);
            texture.Apply(true, true);
            return texture;
        }

        /// <summary>
        /// Stand-in street light until the signs publish the real glow map:
        /// soft patches of the two pole colours along the street grid.
        /// </summary>
        private Texture2D CreateDefaultGlowMap()
        {
            const int size = 128;
            float pitch = config.BlockPitch;
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float worldX = ((x + 0.5f) / size * 2f - 1f) * GlowMapExtent;
                    float worldZ = ((y + 0.5f) / size * 2f - 1f) * GlowMapExtent;
                    float streetX = Mathf.Abs(Mathf.Repeat(worldX / pitch + 0.5f, 1f) - 0.5f) * pitch;
                    float streetZ = Mathf.Abs(Mathf.Repeat(worldZ / pitch + 0.5f, 1f) - 0.5f) * pitch;
                    float street = Mathf.Exp(-Mathf.Min(streetX, streetZ) / 9f);
                    float inCity = 1f - Smooth(290f, 320f,
                        Mathf.Max(Mathf.Abs(worldX), Mathf.Abs(worldZ)));
                    float mix = Mathf.PerlinNoise(worldX / 140f + 31.7f, worldZ / 140f + 11.3f);
                    float level = 0.25f + 0.75f * Mathf.PerlinNoise(worldX / 45f + 3.1f, worldZ / 45f + 7.9f);
                    Vector3 hue = Vector3.Lerp(PoleA, PoleB, Smooth(0.35f, 0.65f, mix));
                    Vector3 c = hue * (0.5f * street * inCity * level);
                    pixels[y * size + x] = new Color(c.x, c.y, c.z, 1f);
                }
            }
            BuildGlowCells(pixels, size, size, defaultGlowCells);

            Texture2D texture = new Texture2D(size, size, GraphicsFormat.R16G16B16A16_SFloat,
                                              TextureCreationFlags.None)
            {
                name = "Neon Default Glow Map",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>Box-filters a glow map down to GlowCells x GlowCells.</summary>
        private static void BuildGlowCells(Color[] pixels, int width, int height, Vector3[] cells)
        {
            for (int cy = 0; cy < GlowCells; cy++)
            {
                int y0 = cy * height / GlowCells;
                int y1 = Mathf.Max((cy + 1) * height / GlowCells, y0 + 1);
                for (int cx = 0; cx < GlowCells; cx++)
                {
                    int x0 = cx * width / GlowCells;
                    int x1 = Mathf.Max((cx + 1) * width / GlowCells, x0 + 1);
                    Vector3 sum = Vector3.zero;
                    for (int y = y0; y < y1; y++)
                    {
                        for (int x = x0; x < x1; x++)
                        {
                            Color c = pixels[Mathf.Min(y, height - 1) * width + Mathf.Min(x, width - 1)];
                            sum += new Vector3(c.r, c.g, c.b);
                        }
                    }
                    cells[cy * GlowCells + cx] = sum / ((y1 - y0) * (x1 - x0));
                }
            }
        }

        /// <summary>
        /// What the bloom picks up on a wet lens: soft out-of-focus droplets and
        /// a few faint vertical smears where water has run down the glass.
        /// </summary>
        private static Texture2D CreateDirtTexture()
        {
            const int width = 512;
            const int height = 288;
            const int droplets = 60;
            const int smears = 14;

            System.Random random = new System.Random(4099);
            float[] value = new float[width * height];

            for (int i = 0; i < droplets; i++)
            {
                float cx = (float)random.NextDouble() * width;
                float cy = (float)random.NextDouble() * height;
                float radius = Mathf.Lerp(6f, 22f, Mathf.Pow((float)random.NextDouble(), 1.6f));
                float level = Mathf.Lerp(0.10f, 0.34f, (float)random.NextDouble());
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - radius));
                int x1 = Mathf.Min(width - 1, Mathf.CeilToInt(cx + radius));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - radius));
                int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(cy + radius));
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / radius;
                        if (d >= 1f) continue;
                        // A flat disc with a soft edge and a slightly brighter rim.
                        float disc = 1f - Smooth(0.72f, 1f, d);
                        float rim = Smooth(0.45f, 0.85f, d) * 0.45f;
                        value[y * width + x] += level * disc * (0.75f + rim);
                    }
                }
            }

            for (int i = 0; i < smears; i++)
            {
                float cx = (float)random.NextDouble() * width;
                float top = (float)random.NextDouble() * height;
                float length = Mathf.Lerp(40f, 150f, (float)random.NextDouble());
                float spread = Mathf.Lerp(1.2f, 3.2f, (float)random.NextDouble());
                float level = Mathf.Lerp(0.04f, 0.10f, (float)random.NextDouble());
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - spread * 3f));
                int x1 = Mathf.Min(width - 1, Mathf.CeilToInt(cx + spread * 3f));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(top - length));
                int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(top));
                for (int y = y0; y <= y1; y++)
                {
                    float along = (top - y) / length;
                    float taper = Mathf.Sin(Mathf.Clamp01(along) * Mathf.PI);
                    for (int x = x0; x <= x1; x++)
                    {
                        float across = (x - cx) / spread;
                        value[y * width + x] += level * taper * Mathf.Exp(-across * across);
                    }
                }
            }

            Color32[] pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++)
            {
                byte v = (byte)Mathf.RoundToInt(Mathf.Clamp01(value[i]) * 255f);
                // Very slightly cool, like light through water.
                pixels[i] = new Color32((byte)(v * 0.92f), (byte)(v * 0.97f), v, 255);
            }

            Texture2D texture = new Texture2D(width, height, GraphicsFormat.R8G8B8A8_UNorm,
                                              TextureCreationFlags.None)
            {
                name = "Neon Lens Dirt",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        // ---- Post-processing ---------------------------------------------

        private static VolumeProfile CreateProfile(Transform parent, string objectName, float priority,
                                                   out GameObject volumeObject, out Volume volume)
        {
            volumeObject = new GameObject(objectName);
            volumeObject.transform.SetParent(parent);
            volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = priority;
            VolumeProfile volumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            volumeProfile.hideFlags = HideFlags.HideAndDontSave;
            volume.profile = volumeProfile;
            return volumeProfile;
        }

        private void CreateVolumes()
        {
            profile = CreateProfile(transform, "Neon Post Process", 0f, out volumeObject, out _);

            // Only the neon is brighter than 1, so only the neon blooms.
            bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1f);
            bloom.intensity.Override(BloomIntensity * config.Bloom);
            bloom.scatter.Override(BloomScatterRain);
            bloom.tint.Override(new Color(0.95f, 0.97f, 1f));
            bloom.clamp.Override(20f);
            bloom.highQualityFiltering.Override(true);
            bloom.filter.Override(BloomFilterMode.Gaussian);
            bloom.downscale.Override(BloomDownscaleMode.Half);
            bloom.maxIterations.Override(6);
            bloom.dirtTexture.Override(dirtTexture);
            bloom.dirtIntensity.Override(DirtIntensityRain);

            // ACES rolls hot cores off to white while the halo keeps its hue.
            Tonemapping tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.Override(TonemappingMode.ACES);

            // ACES darkens the mid-tones and mutes colour; this gives both back.
            ColorAdjustments color = profile.Add<ColorAdjustments>(true);
            color.postExposure.Override(0.45f);
            color.contrast.Override(12f);
            color.saturation.Override(14f);

            WhiteBalance balance = profile.Add<WhiteBalance>(true);
            balance.temperature.Override(-6f);
            balance.tint.Override(3f);

            splitToning = profile.Add<SplitToning>(true);
            splitToning.shadows.Override(Color.gray);
            splitToning.highlights.Override(Color.gray);
            splitToning.balance.Override(-20f);

            aberration = profile.Add<ChromaticAberration>(true);
            aberration.intensity.Override(config.ChromaticAberration);

            grain = profile.Add<FilmGrain>(true);
            grain.type.Override(FilmGrainLookup.Thin2);
            grain.intensity.Override(config.FilmGrain);
            grain.response.Override(0.8f);

            vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(config.Vignette);
            vignette.smoothness.Override(0.4f);
            vignette.color.Override(new Color(0f, 0.01f, 0.03f));

            // The hunted grade: harder, colder mid-tones and red closing in from
            // the corners. Its weight follows the alert level.
            alertProfile = CreateProfile(transform, "Neon Alert Grade", 1f, out alertObject, out alertVolume);
            alertVolume.weight = 0f;
            alertVolume.enabled = false;

            ColorAdjustments alertColor = alertProfile.Add<ColorAdjustments>(true);
            alertColor.postExposure.Override(0.40f);
            alertColor.contrast.Override(22f);
            alertColor.saturation.Override(4f);
            alertColor.colorFilter.Override(new Color(1f, 0.94f, 0.93f));

            SplitToning alertToning = alertProfile.Add<SplitToning>(true);
            alertToning.shadows.Override(new Color(0.56f, 0.47f, 0.48f));
            alertToning.highlights.Override(new Color(0.48f, 0.50f, 0.54f));
            alertToning.balance.Override(-10f);

            alertAberration = alertProfile.Add<ChromaticAberration>(true);
            alertAberration.intensity.Override(config.ChromaticAberration * 3f);

            alertGrain = alertProfile.Add<FilmGrain>(true);
            alertGrain.type.Override(FilmGrainLookup.Thin2);
            alertGrain.intensity.Override(config.FilmGrain * 1.65f);
            alertGrain.response.Override(0.8f);

            alertVignette = alertProfile.Add<Vignette>(true);
            alertVignette.intensity.Override(config.Vignette * 1.4f);
            alertVignette.smoothness.Override(0.45f);
            alertVignette.color.Override(new Color(0.30f, 0f, 0.02f));
        }

        private static Color ToneColor(Vector3 pole, float amount)
        {
            float luma = Luma(pole);
            return new Color(0.5f + (pole.x - luma) * amount,
                             0.5f + (pole.y - luma) * amount,
                             0.5f + (pole.z - luma) * amount, 1f);
        }

        /// <summary>Follows the settings, the weather and the alert level.</summary>
        private void UpdateGrade(float rain, float deltaTime)
        {
            bloom.intensity.value = BloomIntensity * config.Bloom;
            bloom.scatter.value = Mathf.Lerp(BloomScatterClear, BloomScatterRain, rain);
            bloom.dirtIntensity.value = Mathf.Lerp(DirtIntensityClear, DirtIntensityRain, rain);
            // One more level at high resolutions keeps the halo the same size on screen.
            bloom.maxIterations.value = Screen.height >= 1440 ? 7 : 6;

            // Shadows lean to the cool pole and highlights to the warm one.
            splitToning.shadows.value = ToneColor(PoleB, 0.14f);
            splitToning.highlights.value = ToneColor(PoleA, 0.10f);

            aberration.intensity.value = config.ChromaticAberration;
            grain.intensity.value = config.FilmGrain;
            vignette.intensity.value = config.Vignette;

            // Scaled from the settings, so an effect that is switched off stays off.
            alertAberration.intensity.value = Mathf.Min(config.ChromaticAberration * 3f, 1f);
            alertGrain.intensity.value = Mathf.Min(config.FilmGrain * 1.65f, 1f);
            alertVignette.intensity.value = Mathf.Min(config.Vignette * 1.4f, 1f);

            alertLevel = deltaTime > 0f
                ? Mathf.SmoothDamp(alertLevel, alert, ref alertVelocity, AlertSmoothTime,
                                   Mathf.Infinity, deltaTime)
                : alertLevel;
            // Being hunted already carries most of the grade; being caught adds the rest.
            float weight = 1f - Mathf.Pow(1f - Mathf.Clamp01(alertLevel), 2.2f);
            alertVolume.weight = weight;
            alertVolume.enabled = weight > 0.002f;
        }
    }
}
