using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using AtlasPopulationMode = UnityEngine.TextCore.Text.AtlasPopulationMode;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;
using GlyphRenderMode = UnityEngine.TextCore.LowLevel.GlyphRenderMode;

namespace NeonCity
{
    /// <summary>
    /// All 2D: the heads-up display, the title screen, the inventory and the
    /// busted screen. Built from code with UI Toolkit, drawn into a transparent
    /// texture and put into the game camera on both sides of post-processing
    /// (see NeonHudComposite.shader).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NeonCityHud : MonoBehaviour
    {
        // ---- Layout, in panel units. One unit is one pixel on a 1080p screen.
        private const float ReferenceHeight = 1080f;
        private const float NarrowestPanel = 1280f;   // the layout is comfortable from this many units across
        private const float SmallestScale = 0.8f;     // below this the small labels stop being readable
        private const float TightestWidth = 1040f;    // with less room than this the blocks run into each other
        private const float TightestHeight = 480f;
        private const float Margin = 32f;
        private const float PlateWidth = 272f;
        private const float PlateHeight = 118f;
        private const float PlateChamfer = 6f;
        private const float DigitCell = 26f;          // one Oxanium digit at 44

        // ---- Motion, in seconds.
        private const float CountUpTime = 0.25f;
        private const float StateFadeTime = 0.3f;
        private const float ScrambleTime = 0.09f;
        private const float SegmentStagger = 0.02f;
        private const float SegmentFlashTime = 0.2f;
        private const float RollTime = 0.18f;
        private const float RollDelay = 0.38f;        // a take reaches the tool this long after the click,
        private const float RollDelayReference = 0.55f; // when the effect lasts this long
        private const float ChipHoldTime = 0.5f;
        private const float ChipFadeTime = 0.8f;
        private const float PillTweenTime = 0.15f;
        private const float PillFlashTime = 0.3f;
        private const float BootTime = 0.45f;
        private const float GlitchTime = 0.12f;
        private const float BustedGlitchTime = 0.15f;
        private const float SlamTime = 0.12f;
        private const float InventoryOpenTime = 0.12f;
        private const float HintFullTime = 20f;
        private const float BustedDuration = 2.6f;    // the game's busted timer
        private const float AlarmEaseTime = 0.4f;
        private const float BagPlateGap = 8f;
        private const float BagPlateHeight = 90f;
        private const float BagFlashTime = 0.35f;
        private const float CreditsCountTime = 0.5f;

        // ---- Composite.
        private const float GlowGain = 0.7f;          // times config.HudGlow
        private const float GlowRadius = 5f;          // panel units
        private const float GlowMip = 2f;             // at a panel scale of 1
        private const int TextureMips = 5;
        private const float CrosshairKeepOut = 64f;   // panel units around the screen centre without glow
        private const float AlarmPeak = 0.35f;

        private static readonly int HudTexId = Shader.PropertyToID("_HudTex");
        private static readonly int HudTexSizeId = Shader.PropertyToID("_HudTexSize");
        private static readonly int HudScaleBiasId = Shader.PropertyToID("_HudScaleBias");
        private static readonly int HudGlowId = Shader.PropertyToID("_HudGlow");
        private static readonly int HudEdgeId = Shader.PropertyToID("_HudEdge");
        private static readonly int HudChromaId = Shader.PropertyToID("_HudChroma");

        // Display colours from the design handoff.
        private static readonly Color Ink = new Color32(0xE6, 0xF4, 0xFF, 0xFF);
        private static readonly Color Muted = new Color32(0xA9, 0xC4, 0xD6, 0xFF);
        private static readonly Color Cyan = new Color32(0x19, 0xE6, 0xFF, 0xFF);
        private static readonly Color Pink = new Color32(0xFF, 0x2B, 0xD6, 0xFF);
        private static readonly Color Amber = new Color32(0xFF, 0xD2, 0x3F, 0xFF);
        private static readonly Color Red = new Color32(0xFF, 0x3B, 0x5C, 0xFF);
        private static readonly Color Yellow = new Color32(0xFF, 0xE9, 0x3B, 0xFF);
        private static readonly Color PlateColor = new Color32(4, 6, 12, 0xFF);
        private static readonly Color PanelColor = new Color32(5, 8, 15, 0xFF);
        private static readonly Color PlateEdge = WithAlpha(Ink, LightAlpha(0.2f));

        private const string StatusUnnoticed = "UNNOTICED";
        private const string StatusOff = "SOMETHING IS OFF";
        private const string StatusRumors = "RUMORS SPREADING";
        private const string StatusReported = "REPORTED";
        private const string HuntInbound = "PATROL INBOUND";
        private const string HuntTracking = "ON YOUR TRAIL";
        private const string HuntSpotted = "SPOTTED";
        private const string HuntSearching = "SEARCHING";
        private const string SubInbound = "GET OFF THE STREET";
        private const string SubTracking = "BREAK AWAY OR HIDE";
        private const string SubHidden = "KEEP STILL";
        private const string SubSpotted = "BREAK LINE OF SIGHT";
        private const string SubFound = "THEY SAW YOU CLIMB IN";
        private const string LabelTake = "TAKE";
        private const string LabelHide = "HIDE";
        private const string LabelFull = "BAG FULL";
        private const string LabelClosed = "CLOSED · PATROL ABOUT";
        private const string LabelEmpty = "NOTHING TO SELL";
        private const string HintCalm = "WASD MOVE · SHIFT RUN · CLICK / E TAKE BRICK · TAB INVENTORY";
        private const string HintHunted = "CARS KEEP TO THE STREET · E AT A DUMPSTER TO HIDE";
        private const string HintHidden = "E CLIMB OUT · MOUSE LOOK";
        private const string HintFull = "BAG FULL · SELL IT AT A KIOSK IN THE ALLEYS";
        private const string HintKiosk = "CLICK / E SELL THE BAG · 1 TO 4 BUY AN UPGRADE";
        private const string ShopFootPlain = "PRESS ITS NUMBER TO BUY";
        private const string BustedPlain = "SOMEBODY SAW. RESETTING SUSPICION…";
        private const string StartFresh = "CLICK TO PLAY";
        private const string StartSaved = "CLICK TO CONTINUE";
        private const string WipeHolding = "KEEP HOLDING TO WIPE THE SAVED GAME";
        private const string WipeDone = "SAVED GAME WIPED · STARTING FROM NOTHING";
        private const string PausedPlain = "PAUSED · TAB TO CLOSE";
        private const string PausedSaved = "PAUSED · GAME SAVED · TAB TO CLOSE";
        private const string PausedUnsaved = "PAUSED · NOT SAVED · TAB TO CLOSE";

        // Every text that changes while playing comes from a table, so a
        // running game never builds strings.
        private static readonly string[] Digits = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
        private static readonly string[] PercentText = Table(101, "", "D3", "");
        private static readonly string[] LockText = Table(101, "LOCK ", "D3", "");
        private static readonly string[] DeltaText = Table(41, "+", "D2", "");
        private static readonly string[] StayHiddenText = Table(13, "STAY OUT OF SIGHT · ", "D0", "s");
        private static readonly string[] WatcherText = Table(49, "EYES ON YOU · ", "D0", "");
        private static readonly string[] StatusText =
            { StatusUnnoticed, StatusOff, StatusRumors, StatusReported };
        private static readonly string[][] StatusScramble = ScrambleTable(StatusText);
        // In the order of NeonHuntState, without None.
        private static readonly string[] HuntText =
            { HuntInbound, HuntTracking, HuntSpotted, HuntSearching };
        private static readonly string[] HintText = { HintCalm, HintHunted, HintHidden, HintFull, HintKiosk };

        // In the order of NeonUpgrade.
        private static readonly string[] UpgradeNames = { "BAG", "SCANNER", "REACH", "SILENCER" };
        private static readonly string[] UpgradeUnits = { " BRICKS", " S", " M", " %" };
        private static readonly string[][] HuntScramble = ScrambleTable(HuntText);

        private NeonCityConfig config;
        private NeonCityWorld world;
        private NeonCityGame game;
        private Camera mainCamera;
        private UniversalAdditionalCameraData cameraData;

        // Rendering.
        private RenderTexture hudTexture;
        private PanelSettings panelSettings;
        private UIDocument document;
        private VisualElement root;
        private Material compositeMaterial;
        private CompositePass backingPass;
        private CompositePass litPass;
        private float panelScale = 1f;
        private float appliedHudScale = -1f;
        private Vector2Int standingSize;   // size of the camera's own target
        private Vector2Int wantedSize;     // size the texture should have
        private bool repaintLookupDone;
        private MethodInfo applySettingsMethod;
        private MethodInfo repaintMethod;
        private MethodInfo renderMethod;
        private bool shown = true;

        // Fonts.
        private readonly List<FontAsset> fontAssets = new List<FontAsset>();
        private FontAsset monoRegular;
        private FontAsset monoMedium;
        private FontAsset oxLight;
        private FontAsset oxRegular;
        private FontAsset oxMedium;
        private FontAsset oxSemiBold;
        private FontAsset oxTitle;
        private FontAsset fallbackFont;
        private Font builtinFont;

        // Custom-drawn elements; their pixel snapping has to be redone after a move.
        private readonly List<VisualElement> drawn = new List<VisualElement>();
        private readonly List<VisualElement> hairlines = new List<VisualElement>();

        // Game state as last shown.
        private bool initialised;
        private NeonGameMode lastMode = NeonGameMode.Attract;
        private float playStart = -1000f;
        private bool bootDone = true;
        private uint randomState = 0x2F6E2B1u;

        // Title screen.
        private VisualElement titleLayer;
        private Fader titleFade;
        private GlitchTitle logo;
        private Plate startButton;
        private Label startLabel;
        private float nextGlitch = 3f;
        private float glitchEnd = -1f;

        // The saved game on the title screen: nothing, a summary, the hold
        // that wipes it, and the note that it is gone.
        private const int SaveNone = 0;
        private const int SaveFound = 1;
        private const int SaveWiping = 2;
        private const int SaveWiped = 3;
        private const float WipeBarWidth = 96f;
        private const float WipeNoteTime = 3f;

        private VisualElement saveRow;
        private Fader saveFade;
        private Label saveLine;
        private VisualElement wipeTrack;
        private VisualElement wipeBar;
        private int saveState = -1;
        private int saveBricks = -1;
        private int saveCredits = -1;
        private float shownWipe = -1f;
        private int titleRepaints;

        // Playing.
        private VisualElement playLayer;
        private Fader playFade;
        private Plate suspicionPlate;
        private Fader suspicionFade;
        private Marker suspicionMarker;
        private Label suspicionValue;
        private Label suspicionUnit;
        private Label suspicionStatus;
        private Label suspicionChip;
        private Fader chipFade;
        private SegmentBar suspicionBar;
        private float countFrom;
        private float countTo = -1f;
        private float countStart;
        private int shownPercent = -1;
        private int stateIndex = -1;
        private Color stateColor = Cyan;
        private Color stateFrom = Cyan;
        private Color stateTo = Cyan;
        private float stateStart = -1000f;
        private bool stateSettled;
        private int statusIndex = -1;
        private float statusStart = -1000f;
        private int statusFrame = -1;
        private float chipStart = -1000f;

        private Plate bricksPlate;
        private Fader bricksFade;
        private readonly RollDigit[] brickDigits = new RollDigit[4];
        private Label integrityValue;
        private int shownBricks = -1;
        private readonly float[] arrivals = new float[16];
        private int arrivalHead;
        private int arrivalCount;

        private Plate bagPlate;
        private Fader bagFade;
        private Label bagValue;
        private SegmentBar bagBar;
        private Label creditsValue;
        private Label creditsChip;
        private Fader creditsChipFade;
        private int shownBag = -1;
        private int shownCapacity = -1;
        private Color bagTint = Pink;
        private float bagFlash = -1f;
        private int shownCredits = -1;
        private int creditsFrom;
        private int creditsTo = -1;
        private float creditsStart = -1000f;
        private float shownSale = -1000f;

        private Plate pill;
        private Fader pillFade;
        private Dot pillDot;
        private Label pillText;
        private int shownWatchers = -1;
        private float pillWidth;
        private float pillFrom;
        private float pillTo;
        private float pillStart = -1000f;
        private bool pillSettled;

        private Plate huntPlate;
        private Fader huntFade;
        private Label huntTitle;
        private Label huntSub;
        private Label lockLabel;
        private SegmentBar lockBar;
        private VisualElement lockRow;
        private float huntShow;
        private int huntTitleIndex = -1;
        private float huntTitleStart = -1000f;
        private int huntTitleFrame = -1;
        private int shownExit = -1;
        private NeonHuntState shownHuntState;
        private bool shownFound;
        private bool shownHidden;
        private int shownLock = -1;
        private float shownLockPulse = -1f;

        private Crosshair crosshair;
        private Fader crosshairFade;
        private Label takeLabel;
        private Fader takeFade;
        private float crosshairGap = 9f;
        private Color takeTint = Color.white;
        private string sellLabel = "SELL";
        private int sellWorth = -1;

        // The board of the kiosk under the crosshair: what it sells.
        private const float ShopWidth = 372f;
        private const float ShopHead = 34f;
        private const float ShopRowHeight = 30f;
        private const float ShopOpenTime = 0.12f;
        private const float ShopFlashTime = 0.5f;
        private const float ShopShortTime = 2f;
        private const int ShopAffordable = 0;
        private const int ShopTooDear = 1;
        private const int ShopSoldOut = 2;

        private Plate shopPlate;
        private Fader shopFade;
        private float shopShow;
        private Label shopFoot;
        private int shopShort = -1;
        private readonly Plate[] shopRows = new Plate[NeonCityGame.UpgradeCount];
        private readonly Label[] shopNames = new Label[NeonCityGame.UpgradeCount];
        private readonly Label[] shopEffects = new Label[NeonCityGame.UpgradeCount];
        private readonly Label[] shopPrices = new Label[NeonCityGame.UpgradeCount];
        private readonly int[] shopLevels = { -1, -1, -1, -1 };
        private readonly int[] shopStates = { -1, -1, -1, -1 };
        private readonly float[] shopFlashes = new float[NeonCityGame.UpgradeCount];

        private Plate hintPlate;
        private Fader hintFade;
        private Label hintText;
        private int shownHint = -1;
        private float hintStart;

        // Inventory.
        private VisualElement inventoryLayer;
        private Fader inventoryFade;
        private Label inventoryCount;
        private Label inventoryRoom;
        private Label inventoryCredits;
        private Label inventoryWorth;
        private readonly Label[] colorCounts = new Label[6];
        private readonly Label[] colorPrices = new Label[6];
        private readonly Plate[] colorSwatches = new Plate[6];
        private Label sectionLabel;
        private Label sectionValue;
        private Label pausedLabel;
        private Label inventoryUpgrades;
        private bool inventoryShown;
        private float inventoryShow;

        // Busted.
        private VisualElement bustedLayer;
        private Fader bustedFade;
        private GlitchTitle bustedTitle;
        private Label bustedSub;
        private VisualElement bustedBar;
        private float bustedStart = -1000f;
        private float bustedShow;
        private bool bustedGlitching;
        private float shownDrain = -1f;

        // Alarm at the screen edges.
        private float alert;
        private float alarmLevel;
        private float alarmAlternate;
        private Vector4 alarmUniform;

        public void Initialize(NeonCityConfig cityConfig, NeonCityWorld cityWorld,
                               NeonCityGame cityGame, Camera camera, NeonCityAssets assets)
        {
            config = cityConfig;
            world = cityWorld;
            game = cityGame;
            mainCamera = camera;
            cameraData = camera.GetComponent<UniversalAdditionalCameraData>();

            if (assets.HudCompositeShader != null)
            {
                compositeMaterial = new Material(assets.HudCompositeShader)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                // Shader passes 0 and 1 darken and light the scene, pass 2 is the crisp layer.
                backingPass = new CompositePass(compositeMaterial, 0, 2,
                                                RenderPassEvent.BeforeRenderingPostProcessing);
                litPass = new CompositePass(compositeMaterial, 2, 1,
                                            RenderPassEvent.AfterRenderingPostProcessing);
            }
            else
            {
                Debug.LogWarning("Neon City: the HUD composite shader is missing, so the HUD is not drawn.");
            }

            CreateFonts(assets);

            // A copy, so the asset itself never points at a run-time texture.
            panelSettings = assets.HudPanel != null
                ? Instantiate(assets.HudPanel)
                : ScriptableObject.CreateInstance<PanelSettings>();
            panelSettings.name = "Neon HUD Panel";
            panelSettings.hideFlags = HideFlags.HideAndDontSave;
            panelSettings.scaleMode = PanelScaleMode.ConstantPixelSize;
            panelSettings.clearColor = true;
            panelSettings.colorClearValue = Color.clear;
            panelSettings.clearDepthStencil = true;
            // The game reads the mouse itself. NaN tells the panel the pointer is never over it.
            panelSettings.SetScreenToPanelSpaceFunction(
                screenPosition => new Vector2(float.NaN, float.NaN));

            standingSize = new Vector2Int(camera.pixelWidth, camera.pixelHeight);
            wantedSize = standingSize;
            ResizeTarget(wantedSize);

            GameObject documentObject = new GameObject("Neon HUD");
            documentObject.transform.SetParent(transform, false);
            document = documentObject.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            root = document.rootVisualElement;
            BuildTree();

            game.BrickTaken += OnBrickTaken;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            initialised = true;
            Refresh(true);
        }

        /// <summary>0 calm, 0.35 hunted, 0.8 spotted, 1 busted.</summary>
        public void SetAlert(float level)
        {
            alert = Mathf.Clamp01(level);
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            if (game != null) game.BrickTaken -= OnBrickTaken;

            // The panel has to let go of the texture before it is released.
            if (panelSettings != null) panelSettings.targetTexture = null;
            if (hudTexture != null)
            {
                hudTexture.Release();
                Destroy(hudTexture);
            }
            if (document != null) Destroy(document.gameObject);
            Destroy(panelSettings);
            Destroy(compositeMaterial);
            // A font asset made at run time owns its atlas textures and its material.
            foreach (FontAsset asset in fontAssets)
            {
                if (asset == null) continue;
                Texture2D[] atlases = asset.atlasTextures;
                if (atlases != null)
                {
                    foreach (Texture2D atlas in atlases)
                        Destroy(atlas);
                }
                Destroy(asset.material);
                Destroy(asset);
            }
            fontAssets.Clear();
        }

        private void LateUpdate()
        {
            if (!initialised) return;

            bool show = config.ShowHud;
            if (show != shown)
            {
                shown = show;
                root.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (!show) return;

            // Follow the window. A render into some other target (a screenshot
            // at another resolution, say) is noticed when it happens, and its
            // size is kept until the window changes again.
            Vector2Int size = new Vector2Int(mainCamera.pixelWidth, mainCamera.pixelHeight);
            if (size != standingSize)
            {
                standingSize = size;
                wantedSize = size;
            }
            if (wantedSize.x != hudTexture.width || wantedSize.y != hudTexture.height ||
                !Mathf.Approximately(config.HudScale, appliedHudScale))
            {
                ResizeTarget(wantedSize);
                Relayout();
            }

            Refresh(false);
        }

        // ---- Fonts -------------------------------------------------------

        private void CreateFonts(NeonCityAssets assets)
        {
            // Sampling size and padding set how far an outline or shadow can
            // reach: size on screen * padding / sampling size.
            monoRegular = CreateFont(assets.MonoRegular, 48, 12, 1024);
            monoMedium = CreateFont(assets.MonoMedium, 48, 12, 1024);
            oxLight = CreateFont(assets.OxaniumLight, 80, 16, 1024);
            oxRegular = CreateFont(assets.OxaniumRegular, 48, 12, 1024);
            oxMedium = CreateFont(assets.OxaniumMedium, 48, 12, 1024);
            oxSemiBold = CreateFont(assets.OxaniumSemiBold, 64, 16, 1024);
            // The logotype is a hairline outline at up to 176 units, so it gets its own sharper atlas.
            oxTitle = CreateFont(assets.OxaniumLight, 160, 16, 1024);

            bool missing = monoRegular == null || monoMedium == null || oxLight == null ||
                           oxRegular == null || oxMedium == null || oxSemiBold == null || oxTitle == null;
            if (!missing) return;

            Debug.LogWarning("Neon City: HUD fonts are missing, falling back to a system font. " +
                             "Run Tools > Neon City > Build Scene to assign them.");
            string[] families = { "Consolas", "Segoe UI", "Arial", "Menlo", "Helvetica", "DejaVu Sans" };
            foreach (string family in families)
            {
                try
                {
                    fallbackFont = FontAsset.CreateFontAsset(family, "Regular", 64);
                }
                catch (Exception)
                {
                    fallbackFont = null;
                }
                if (fallbackFont != null) break;
            }
            if (fallbackFont != null)
            {
                fallbackFont.hideFlags = HideFlags.HideAndDontSave;
                fontAssets.Add(fallbackFont);
            }
            else
            {
                builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
        }

        private FontAsset CreateFont(Font source, int samplingSize, int padding, int atlasSize)
        {
            if (source == null) return null;
            FontAsset asset;
            try
            {
                asset = FontAsset.CreateFontAsset(source, samplingSize, padding, GlyphRenderMode.SDFAA,
                                                  atlasSize, atlasSize, AtlasPopulationMode.Dynamic, true);
            }
            catch (Exception)
            {
                asset = null;
            }
            if (asset == null) return null;

            asset.name = source.name + " HUD " + samplingSize;
            asset.hideFlags = HideFlags.HideAndDontSave;
            fontAssets.Add(asset);
            return asset;
        }

        // ---- Render target and panel -------------------------------------

        private void ResizeTarget(Vector2Int size)
        {
            size.x = Mathf.Max(size.x, 16);
            size.y = Mathf.Max(size.y, 16);
            if (hudTexture == null || hudTexture.width != size.x || hudTexture.height != size.y)
            {
                panelSettings.targetTexture = null;
                if (hudTexture != null)
                {
                    hudTexture.Release();
                    Destroy(hudTexture);
                }

                // sRGB, because the panel writes display colours; a stencil for clipping;
                // mips for the glow.
                hudTexture = new RenderTexture(size.x, size.y, GraphicsFormat.R8G8B8A8_SRGB,
                                               GraphicsFormat.D24_UNorm_S8_UInt, TextureMips)
                {
                    name = "Neon HUD",
                    hideFlags = HideFlags.HideAndDontSave,
                    useMipMap = true,
                    autoGenerateMips = false,
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                hudTexture.Create();
                panelSettings.targetTexture = hudTexture;
            }

            // Scale with the screen height, but keep the small labels readable on
            // a small screen. Whatever the window and the setting, the blocks
            // must still fit beside each other; that limit comes last.
            float fit = Mathf.Min(size.y / ReferenceHeight, size.x / NarrowestPanel);
            appliedHudScale = config.HudScale;
            float scale = Mathf.Max(fit, SmallestScale) * Mathf.Clamp(appliedHudScale, 0.5f, 2f);
            panelScale = Mathf.Min(scale, Mathf.Min(size.x / TightestWidth, size.y / TightestHeight));
            panelSettings.scale = panelScale;
        }

        /// <summary>
        /// Lays the panel out and draws it into its texture immediately instead
        /// of at the end of the frame. Unity has no public call for this, so it
        /// can fail; the caller then lives with a scaled interface for a frame.
        /// </summary>
        private bool TryRepaintNow()
        {
            IPanel panel = root != null ? root.panel : null;
            if (panel == null) return false;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            if (!repaintLookupDone)
            {
                repaintLookupDone = true;
                applySettingsMethod = typeof(PanelSettings).GetMethod(
                    "ApplyPanelSettings", flags, null, Type.EmptyTypes, null);
                repaintMethod = panel.GetType().GetMethod("Repaint", flags, null, Type.EmptyTypes, null);
                renderMethod = panel.GetType().GetMethod("Render", flags, null, Type.EmptyTypes, null);
            }
            if (applySettingsMethod == null || repaintMethod == null || renderMethod == null)
                return false;

            RenderTexture active = RenderTexture.active;
            try
            {
                applySettingsMethod.Invoke(panelSettings, null);
                repaintMethod.Invoke(panel, null);
                renderMethod.Invoke(panel, null);
                return true;
            }
            catch (Exception)
            {
                repaintMethod = null;
                return false;
            }
            finally
            {
                RenderTexture.active = active;
            }
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera != mainCamera || compositeMaterial == null || !initialised || !config.ShowHud)
                return;

            if (camera.pixelWidth != hudTexture.width || camera.pixelHeight != hudTexture.height)
            {
                // Something renders the game into a target of another size.
                // Redraw the interface for it now if possible; otherwise this
                // one frame stretches the old texture and the next one is exact.
                Vector2Int previous = new Vector2Int(hudTexture.width, hudTexture.height);
                wantedSize = new Vector2Int(camera.pixelWidth, camera.pixelHeight);
                ResizeTarget(wantedSize);
                Relayout();
                if (!TryRepaintNow())
                {
                    ResizeTarget(previous);
                    Relayout();
                }
            }

            bool glow = config.HudGlow > 0f;
            if (glow) hudTexture.GenerateMips();

            bool aiming = game.Mode == NeonGameMode.Play && !game.InventoryOpen;
            compositeMaterial.SetTexture(HudTexId, hudTexture);
            compositeMaterial.SetVector(HudTexSizeId, new Vector4(
                hudTexture.width, hudTexture.height, 1f / hudTexture.width, 1f / hudTexture.height));
            // The blur is sized in panel units, so it reads a coarser mip on a bigger panel.
            float mip = Mathf.Clamp(GlowMip + Mathf.Log(panelScale, 2f), 1f, TextureMips - 1f);
            compositeMaterial.SetVector(HudGlowId, new Vector4(
                glow ? GlowGain * config.HudGlow : 0f, GlowRadius * panelScale, mip,
                aiming ? CrosshairKeepOut * panelScale : 0f));
            compositeMaterial.SetVector(HudEdgeId, alarmUniform);

            ScriptableRenderer renderer = cameraData.scriptableRenderer;
            renderer.EnqueuePass(backingPass);
            renderer.EnqueuePass(litPass);
        }

        // ---- Building the tree -------------------------------------------

        private float PanelWidth => hudTexture.width / panelScale;

        private void BuildTree()
        {
            root.Clear();
            Stretch(root);
            root.pickingMode = PickingMode.Ignore;
            root.style.color = Ink;
            if (builtinFont != null)
                root.style.unityFontDefinition = FontDefinition.FromFont(builtinFont);

            BuildTitle();
            BuildPlay();
            BuildBusted();
            BuildInventory();
            Relayout();
        }

        /// <summary>Everything that depends on the size of the panel.</summary>
        private void Relayout()
        {
            if (logo == null) return;
            float tenth = PanelWidth * 0.1f;
            logo.SetSize(Mathf.Clamp(tenth, 56f, 176f));
            bustedTitle.SetSize(Mathf.Clamp(tenth, 56f, 150f));

            // The layout rounds to device pixels, and a rule thinner than one
            // of them can round away to nothing.
            float thin = Mathf.Max(1f, Mathf.Round(panelScale)) / panelScale;
            foreach (VisualElement hairline in hairlines)
                hairline.style.height = thin;
            RepaintDrawn();
        }

        private void RepaintDrawn()
        {
            foreach (VisualElement element in drawn)
                element.MarkDirtyRepaint();
        }

        private void BuildTitle()
        {
            titleLayer = Layer(root);
            titleFade = new Fader(titleLayer);

            GradientScrim scrim = Track(new GradientScrim { BottomAlpha = 0.6f });
            scrim.style.position = Position.Absolute;
            scrim.style.left = 0f;
            scrim.style.right = 0f;
            scrim.style.bottom = 0f;
            scrim.style.height = Length.Percent(45f);
            titleLayer.Add(scrim);

            VisualElement column = Box(titleLayer);
            column.style.position = Position.Absolute;
            column.style.left = Margin;
            column.style.bottom = Margin + 8f;
            column.style.flexDirection = FlexDirection.Column;
            column.style.alignItems = Align.FlexStart;

            Label eyebrow = Text(column, monoMedium, 11f, Cyan, 3.3f, "WORKING TITLE · FIRST-PERSON CONCEPT");
            eyebrow.style.marginLeft = 3f;

            logo = new GlitchTitle(this, column, Pink, WithAlpha(Cyan, 0.7f), "UNBUILD");
            logo.Container.style.marginTop = 18f;
            logo.Container.style.marginBottom = 20f;

            Label tagline = Text(column, oxRegular, 16f, Ink, 0.4f,
                                 "The city is finished. Take it apart, brick by brick, before anyone notices.");
            tagline.style.marginLeft = 3f;

            VisualElement row = Box(column);
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginTop = 22f;
            row.style.marginLeft = 3f;

            startButton = Track(new Plate
            {
                Under = WithAlpha(PlateColor, DarkAlpha(0.55f)),
                Fill = WithAlpha(Yellow, LightAlpha(0.1f)), Border = Yellow, BorderWidth = 1f,
                Chamfer = PlateChamfer, Corners = Plate.TopLeft | Plate.BottomRight
            });
            startButton.style.paddingLeft = 18f;
            startButton.style.paddingRight = 18f;
            startButton.style.paddingTop = 11f;
            startButton.style.paddingBottom = 9f;
            row.Add(startButton);
            startLabel = Text(startButton, oxSemiBold, 14f, Yellow, 3.4f, StartFresh);

            Label controls = Text(row, monoRegular, 11f, Muted, 1.1f, HintCalm);
            controls.style.marginLeft = 20f;

            // Only there when a saved game was loaded, so a first start looks
            // as it always did.
            saveRow = Box(column);
            saveRow.style.flexDirection = FlexDirection.Row;
            saveRow.style.alignItems = Align.Center;
            saveRow.style.marginTop = 14f;
            saveRow.style.marginLeft = 3f;
            saveRow.style.display = DisplayStyle.None;
            saveFade = new Fader(saveRow);
            saveLine = Text(saveRow, monoRegular, 11f, Muted, 1.1f, "");

            wipeTrack = Box(saveRow);
            wipeTrack.style.marginLeft = 14f;
            wipeTrack.style.width = WipeBarWidth;
            wipeTrack.style.height = 3f;
            wipeTrack.style.backgroundColor = WithAlpha(Ink, LightAlpha(0.16f));
            wipeBar = Box(wipeTrack);
            wipeBar.style.position = Position.Absolute;
            wipeBar.style.left = 0f;
            wipeBar.style.top = 0f;
            wipeBar.style.bottom = 0f;
            wipeBar.style.width = 0f;
            wipeBar.style.backgroundColor = Red;
        }

        private void BuildPlay()
        {
            playLayer = Layer(root);
            playFade = new Fader(playLayer);
            BuildSuspicion();
            BuildBricks();
            BuildBag();
            BuildTopCentre();
            BuildHint();
            BuildCrosshair();
            BuildShop();
        }

        private void BuildSuspicion()
        {
            suspicionPlate = Track(new Plate
            {
                Fill = WithAlpha(PlateColor, DarkAlpha(0.55f)), Chamfer = PlateChamfer,
                Border = PlateEdge, BorderWidth = 1f,
                Corners = Plate.BottomRight, Rail = Cyan, RailWidth = 2f
            });
            suspicionPlate.usageHints = UsageHints.DynamicTransform;
            Place(suspicionPlate, Margin, Margin, PlateWidth, PlateHeight);
            playLayer.Add(suspicionPlate);
            suspicionFade = new Fader(suspicionPlate);

            suspicionMarker = Track(new Marker { Tint = Cyan });
            Place(suspicionMarker, 16f, 14f, 7f, 7f);
            suspicionPlate.Add(suspicionMarker);

            Label label = Text(suspicionPlate, monoMedium, 11f, Muted, 3.3f, "SUSPICION");
            Place(label, 31f, 10f);

            suspicionValue = Text(suspicionPlate, oxLight, 44f, Cyan, 0f, "000");
            Place(suspicionValue, 14f, 30f);
            suspicionUnit = Text(suspicionPlate, oxRegular, 16f, Cyan, 0f, "%");
            Place(suspicionUnit, 95f, 52f);

            suspicionChip = Text(suspicionPlate, monoMedium, 11f, Muted, 1.1f, "+00");
            suspicionChip.style.position = Position.Absolute;
            suspicionChip.style.right = 16f;
            suspicionChip.style.top = 10f;
            chipFade = new Fader(suspicionChip);
            chipFade.Set(0f);

            suspicionBar = Track(new SegmentBar
            {
                SegmentWidth = 9f, SegmentHeight = 4f, Gap = 3f, Notches = true,
                Lit = Cyan, Unlit = WithAlpha(Ink, LightAlpha(0.16f))
            });
            Place(suspicionBar, 16f, 76f, 246f, 10f);
            suspicionPlate.Add(suspicionBar);

            suspicionStatus = Text(suspicionPlate, oxSemiBold, 13f, Cyan, 3.12f, StatusUnnoticed);
            Place(suspicionStatus, 16f, 92f);
        }

        private void BuildBricks()
        {
            bricksPlate = Track(new Plate
            {
                Fill = WithAlpha(PlateColor, DarkAlpha(0.55f)), Chamfer = PlateChamfer,
                Border = PlateEdge, BorderWidth = 1f,
                Corners = Plate.BottomLeft, Rail = Pink, RailWidth = 2f, RailOnRight = true
            });
            bricksPlate.usageHints = UsageHints.DynamicTransform;
            bricksPlate.style.position = Position.Absolute;
            bricksPlate.style.right = Margin;
            bricksPlate.style.top = Margin;
            bricksPlate.style.width = PlateWidth;
            bricksPlate.style.height = PlateHeight;
            playLayer.Add(bricksPlate);
            bricksFade = new Fader(bricksPlate);

            Label label = Text(bricksPlate, monoMedium, 11f, Muted, 3.3f, "BRICKS TAKEN");
            label.style.position = Position.Absolute;
            label.style.right = 16f;
            label.style.top = 10f;

            // The counter is a window onto four digit columns that roll.
            VisualElement window = Box(bricksPlate);
            window.style.position = Position.Absolute;
            window.style.right = 14f;
            window.style.top = 30f;
            window.style.width = DigitCell * 4f;
            window.style.height = 44f;
            window.style.overflow = Overflow.Hidden;
            for (int i = 0; i < brickDigits.Length; i++)
                brickDigits[i] = new RollDigit(this, window, i * DigitCell);

            Hairline(bricksPlate, 16f, 80f, PlateWidth - 32f, WithAlpha(Ink, LightAlpha(0.16f)));

            Label integrityLabel = Text(bricksPlate, monoMedium, 11f, Muted, 2.2f, "CITY INTEGRITY");
            Place(integrityLabel, 16f, 91f);

            integrityValue = Text(bricksPlate, oxMedium, 18f, Ink, 0f, "100.0000%");
            integrityValue.style.position = Position.Absolute;
            integrityValue.style.right = 15f;
            integrityValue.style.top = 88f;
        }

        /// <summary>What is being carried and what has been banked, under the brick counter.</summary>
        private void BuildBag()
        {
            bagPlate = Track(new Plate
            {
                Under = WithAlpha(PlateColor, DarkAlpha(0.55f)), Chamfer = PlateChamfer,
                Border = PlateEdge, BorderWidth = 1f,
                Corners = Plate.BottomLeft, Rail = Pink, RailWidth = 2f, RailOnRight = true
            });
            bagPlate.usageHints = UsageHints.DynamicTransform;
            bagPlate.style.position = Position.Absolute;
            bagPlate.style.right = Margin;
            bagPlate.style.top = Margin + PlateHeight + BagPlateGap;
            bagPlate.style.width = PlateWidth;
            bagPlate.style.height = BagPlateHeight;
            playLayer.Add(bagPlate);
            bagFade = new Fader(bagPlate);

            Label label = Text(bagPlate, monoMedium, 11f, Muted, 3.3f, "BAG");
            Place(label, 16f, 11f);

            bagValue = Text(bagPlate, oxMedium, 18f, Ink, 0.5f, "0 / 0");
            bagValue.style.position = Position.Absolute;
            bagValue.style.right = 15f;
            bagValue.style.top = 7f;

            bagBar = Track(new SegmentBar
            {
                SegmentWidth = 9f, SegmentHeight = 4f, Gap = 3f,
                Lit = Pink, Unlit = WithAlpha(Ink, LightAlpha(0.16f))
            });
            Place(bagBar, 16f, 34f, 240f, 6f);
            bagPlate.Add(bagBar);

            Hairline(bagPlate, 16f, 49f, PlateWidth - 32f, WithAlpha(Ink, LightAlpha(0.16f)));

            Label creditsLabel = Text(bagPlate, monoMedium, 11f, Muted, 3.3f, "CREDITS");
            Place(creditsLabel, 16f, 62f);

            creditsValue = Text(bagPlate, oxMedium, 18f, Yellow, 0.5f, "0");
            creditsValue.style.position = Position.Absolute;
            creditsValue.style.right = 15f;
            creditsValue.style.top = 58f;

            creditsChip = Text(bagPlate, monoMedium, 11f, Yellow, 1.1f, "+0");
            Place(creditsChip, 112f, 62f);
            creditsChipFade = new Fader(creditsChip);
            creditsChipFade.Set(0f);
        }

        private void BuildTopCentre()
        {
            VisualElement column = Box(playLayer);
            column.style.position = Position.Absolute;
            column.style.left = 0f;
            column.style.right = 0f;
            column.style.top = Margin;
            column.style.flexDirection = FlexDirection.Column;
            column.style.alignItems = Align.Center;

            pill = Track(new Plate
            {
                Under = WithAlpha(PlateColor, DarkAlpha(0.55f)),
                Border = Cyan, BorderWidth = 1f, Chamfer = 5f, Corners = Plate.AllCorners
            });
            pill.usageHints = UsageHints.DynamicTransform;
            pill.style.height = 28f;
            pill.style.width = 120f;
            pill.style.overflow = Overflow.Hidden;
            column.Add(pill);
            pillFade = new Fader(pill);

            pillDot = Track(new Dot { Tint = Cyan });
            Place(pillDot, 14f, 11f, 6f, 6f);
            pill.Add(pillDot);
            pillText = Text(pill, oxSemiBold, 12f, Cyan, 3.12f, "UNSEEN");
            Place(pillText, 29f, 8f);

            huntPlate = Track(new Plate
            {
                Fill = WithAlpha(PlateColor, DarkAlpha(0.75f)), Chamfer = PlateChamfer,
                Corners = Plate.BottomLeft | Plate.BottomRight, Border = WithAlpha(Red, 0.55f), BorderWidth = 1f
            });
            huntPlate.style.marginTop = 10f;
            huntPlate.style.width = 400f;
            huntPlate.style.height = 82f;
            column.Add(huntPlate);
            huntFade = new Fader(huntPlate);
            huntFade.Set(0f);

            huntTitle = Text(huntPlate, oxSemiBold, 24f, Red, 4.8f, HuntInbound);
            Place(huntTitle, 0f, 10f, 400f, float.NaN);
            huntTitle.style.unityTextAlign = TextAnchor.UpperCenter;

            huntSub = Text(huntPlate, monoRegular, 11f, Ink, 1.65f, "");
            Place(huntSub, 0f, 39f, 400f, float.NaN);
            huntSub.style.unityTextAlign = TextAnchor.UpperCenter;

            lockRow = Box(huntPlate);
            lockRow.usageHints = UsageHints.DynamicColor;
            Place(lockRow, 0f, 58f, 400f, 16f);
            lockRow.style.flexDirection = FlexDirection.Row;
            lockRow.style.justifyContent = Justify.Center;
            lockRow.style.alignItems = Align.Center;

            lockBar = Track(new SegmentBar
            {
                SegmentWidth = 9f, SegmentHeight = 4f, Gap = 2f, Brackets = true,
                Lit = Red, Unlit = WithAlpha(Ink, LightAlpha(0.16f))
            });
            lockBar.style.width = 20f * 9f + 19f * 2f + 2f + 16f;
            lockBar.style.height = 12f;
            lockRow.Add(lockBar);

            lockLabel = Text(lockRow, monoMedium, 11f, Ink, 1.1f, LockText[0]);
            lockLabel.style.marginLeft = 10f;
            lockLabel.style.width = 62f;
        }

        private void BuildHint()
        {
            hintPlate = Track(new Plate
            {
                Fill = WithAlpha(PlateColor, DarkAlpha(0.55f)), Chamfer = PlateChamfer,
                Border = PlateEdge, BorderWidth = 1f,
                Corners = Plate.TopRight
            });
            hintPlate.style.position = Position.Absolute;
            hintPlate.style.left = Margin;
            hintPlate.style.bottom = Margin;
            hintPlate.style.paddingLeft = 12f;
            hintPlate.style.paddingRight = 12f;
            hintPlate.style.paddingTop = 6f;
            hintPlate.style.paddingBottom = 6f;
            playLayer.Add(hintPlate);
            hintFade = new Fader(hintPlate);
            hintText = Text(hintPlate, monoRegular, 11f, Muted, 1.1f, HintCalm);
        }

        private void BuildCrosshair()
        {
            VisualElement centre = Layer(playLayer);
            centre.style.justifyContent = Justify.Center;
            centre.style.alignItems = Align.Center;

            crosshair = Track(new Crosshair { Tint = WithAlpha(Ink, LightAlpha(0.7f)) });
            crosshair.style.width = 64f;
            crosshair.style.height = 64f;
            centre.Add(crosshair);
            crosshairFade = new Fader(crosshair);

            takeLabel = Text(centre, oxSemiBold, 12f, Color.white, 3.6f, LabelTake);
            takeLabel.style.position = Position.Absolute;
            takeLabel.style.left = Length.Percent(50f);
            takeLabel.style.top = Length.Percent(50f);
            takeLabel.style.width = 320f;
            takeLabel.style.marginLeft = -160f;
            takeLabel.style.marginTop = 25f;
            takeLabel.style.unityTextAlign = TextAnchor.UpperCenter;
            takeFade = new Fader(takeLabel);
            takeFade.Set(0f);
        }

        /// <summary>What the kiosk under the crosshair sells, on a board to the right of it.</summary>
        private void BuildShop()
        {
            int count = NeonCityGame.UpgradeCount;
            float foot = ShopHead + ShopRowHeight * count;
            float height = foot + 34f;

            VisualElement centre = Layer(playLayer);
            shopPlate = Track(new Plate
            {
                Under = WithAlpha(PlateColor, DarkAlpha(0.7f)), Chamfer = PlateChamfer,
                Border = PlateEdge, BorderWidth = 1f,
                Corners = Plate.TopRight, Rail = Yellow, RailWidth = 2f
            });
            shopPlate.style.position = Position.Absolute;
            shopPlate.style.left = Length.Percent(50f);
            shopPlate.style.top = Length.Percent(50f);
            shopPlate.style.marginLeft = 120f;
            shopPlate.style.marginTop = -height * 0.5f;
            shopPlate.style.width = ShopWidth;
            shopPlate.style.height = height;
            centre.Add(shopPlate);
            shopFade = new Fader(shopPlate);
            shopFade.Set(0f);

            Label title = Text(shopPlate, monoMedium, 11f, Muted, 3.3f, "KIOSK · UPGRADES");
            Place(title, 16f, 11f);
            Hairline(shopPlate, 16f, 30f, ShopWidth - 32f, WithAlpha(Ink, LightAlpha(0.16f)));

            for (int i = 0; i < count; i++)
            {
                // The row is a plate so that it can flash.
                Plate row = Track(new Plate());
                Place(row, 6f, ShopHead + i * ShopRowHeight, ShopWidth - 12f, ShopRowHeight);
                shopPlate.Add(row);
                shopRows[i] = row;

                Plate key = Track(new Plate { Border = WithAlpha(Ink, LightAlpha(0.5f)), BorderWidth = 1f });
                Place(key, 10f, 6f, 18f, 18f);
                row.Add(key);
                Label digit = Text(key, monoMedium, 11f, Ink, 0f, Digits[i + 1]);
                Place(digit, 0f, 2f, 18f, float.NaN);
                digit.style.unityTextAlign = TextAnchor.UpperCenter;

                shopNames[i] = Text(row, monoMedium, 11f, Ink, 2.2f, UpgradeNames[i]);
                Place(shopNames[i], 38f, 8f);
                shopEffects[i] = Text(row, monoRegular, 11f, Muted, 0.6f, "");
                Place(shopEffects[i], 134f, 8f);
                shopPrices[i] = Text(row, oxMedium, 16f, Yellow, 0.5f, "");
                shopPrices[i].style.position = Position.Absolute;
                shopPrices[i].style.right = 10f;
                shopPrices[i].style.top = 5f;
            }

            Hairline(shopPlate, 16f, foot + 4f, ShopWidth - 32f, WithAlpha(Ink, LightAlpha(0.16f)));
            shopFoot = Text(shopPlate, monoRegular, 10f, Muted, 1.1f, ShopFootPlain);
            Place(shopFoot, 16f, foot + 13f);
        }

        private void BuildBusted()
        {
            bustedLayer = Layer(root);
            bustedLayer.style.backgroundColor = new Color(0f, 0f, 0f, DarkAlpha(0.55f));
            bustedLayer.style.justifyContent = Justify.Center;
            bustedLayer.style.alignItems = Align.Center;
            bustedFade = new Fader(bustedLayer);
            bustedFade.Set(0f);

            bustedTitle = new GlitchTitle(this, bustedLayer, Red, WithAlpha(Ink, 0.6f), "BUSTED");

            bustedSub = Text(bustedLayer, monoRegular, 12f, Ink, 1.8f, BustedPlain);
            bustedSub.style.marginTop = 26f;

            VisualElement track = Box(bustedLayer);
            track.style.marginTop = 18f;
            track.style.width = 220f;
            track.style.height = 3f;
            track.style.backgroundColor = WithAlpha(Ink, LightAlpha(0.16f));
            bustedBar = Box(track);
            bustedBar.style.position = Position.Absolute;
            bustedBar.style.left = 0f;
            bustedBar.style.top = 0f;
            bustedBar.style.bottom = 0f;
            bustedBar.style.width = 220f;
            bustedBar.style.backgroundColor = Red;
        }

        private void BuildInventory()
        {
            const float width = 560f;
            const float height = 452f;
            const float pad = 28f;

            inventoryLayer = Layer(root);
            inventoryLayer.style.backgroundColor = new Color(0f, 0f, 0f, DarkAlpha(0.7f));
            inventoryLayer.style.justifyContent = Justify.Center;
            inventoryLayer.style.alignItems = Align.Center;
            inventoryFade = new Fader(inventoryLayer);
            inventoryFade.Set(0f);

            Plate panel = Track(new Plate
            {
                Fill = WithAlpha(PanelColor, DarkAlpha(0.96f)), Border = Cyan, BorderWidth = 1.5f,
                Chamfer = 12f, Corners = Plate.TopLeft | Plate.BottomRight
            });
            panel.style.width = width;
            panel.style.height = height;
            inventoryLayer.Add(panel);

            Scanlines lines = Track(new Scanlines { Tint = WithAlpha(Ink, LightAlpha(0.07f)) });
            Place(lines, 2f, 2f, width - 4f, height - 4f);
            panel.Add(lines);

            Label title = Text(panel, oxSemiBold, 22f, Cyan, 4.4f, "INVENTORY");
            Place(title, pad, 24f);
            pausedLabel = Text(panel, monoRegular, 11f, Muted, 1.65f, PausedPlain);
            pausedLabel.style.position = Position.Absolute;
            pausedLabel.style.right = pad;
            pausedLabel.style.top = 30f;

            Hairline(panel, pad, 60f, width - pad * 2f, WithAlpha(Ink, LightAlpha(0.25f)));

            Label carried = Text(panel, monoMedium, 11f, Muted, 3.3f, "IN THE BAG");
            Place(carried, pad, 78f);
            inventoryCount = Text(panel, oxLight, 64f, Pink, 0f, "0000");
            Place(inventoryCount, pad - 3f, 94f);
            inventoryRoom = Text(panel, oxMedium, 18f, Muted, 0.9f, "OF 0");
            Place(inventoryRoom, pad + 166f, 130f);

            Label banked = Text(panel, monoMedium, 11f, Muted, 3.3f, "CREDITS");
            banked.style.position = Position.Absolute;
            banked.style.right = pad;
            banked.style.top = 78f;
            inventoryCredits = Text(panel, oxLight, 64f, Yellow, 0f, "0");
            inventoryCredits.style.position = Position.Absolute;
            inventoryCredits.style.right = pad - 3f;
            inventoryCredits.style.top = 94f;

            Label byColor = Text(panel, monoMedium, 11f, Muted, 3.3f, "BY COLOR");
            Place(byColor, pad, 174f);

            // One brick-shaped swatch per palette hue, three to a row.
            float cell = (width - pad * 2f) / 3f;
            for (int i = 0; i < colorCounts.Length; i++)
            {
                float x = pad + (i % 3) * cell;
                float y = 198f + (i / 3) * 46f;
                Plate swatch = Track(new Plate { BorderWidth = 2f });
                Place(swatch, x, y, 44f, 22f);
                panel.Add(swatch);
                colorSwatches[i] = swatch;

                Label index = Text(swatch, monoMedium, 10f, Ink, 0.5f, "C" + (i + 1));
                Place(index, 0f, 4f, 44f, float.NaN);
                index.style.unityTextAlign = TextAnchor.UpperCenter;

                colorCounts[i] = Text(panel, oxMedium, 22f, Ink, 0.5f, "0000");
                Place(colorCounts[i], x + 56f, y);

                // What a kiosk pays for one brick of this colour from street level.
                colorPrices[i] = Text(panel, monoMedium, 10f, Muted, 0.5f, "× 0 CR");
                Place(colorPrices[i], x + 118f, y + 8f);
            }

            Hairline(panel, pad, 304f, width - pad * 2f, WithAlpha(Ink, LightAlpha(0.25f)));

            Label worthLabel = Text(panel, monoMedium, 11f, Muted, 3.3f, "A KIOSK PAYS");
            Place(worthLabel, pad, 325f);
            inventoryWorth = Text(panel, oxMedium, 18f, Yellow, 0.9f, "0 CR");
            inventoryWorth.style.position = Position.Absolute;
            inventoryWorth.style.right = pad;
            inventoryWorth.style.top = 322f;

            sectionLabel = Text(panel, monoMedium, 11f, Muted, 3.3f, "LAST SECTION");
            Place(sectionLabel, pad, 359f);
            sectionValue = Text(panel, oxMedium, 18f, Ink, 0.9f, "NONE YET");
            sectionValue.style.position = Position.Absolute;
            sectionValue.style.right = pad;
            sectionValue.style.top = 356f;

            Label upgradesLabel = Text(panel, monoMedium, 11f, Muted, 3.3f, "UPGRADES");
            Place(upgradesLabel, pad, 393f);
            inventoryUpgrades = Text(panel, monoMedium, 11f, Ink, 1.1f, "");
            inventoryUpgrades.style.position = Position.Absolute;
            inventoryUpgrades.style.right = pad;
            inventoryUpgrades.style.top = 393f;
        }

        // ---- Per-frame update --------------------------------------------

        private void Refresh(bool snap)
        {
            float now = Time.time;
            float deltaTime = snap ? 0f : Time.deltaTime;
            NeonGameMode mode = game.Mode;

            if (mode != lastMode || snap)
            {
                if (mode == NeonGameMode.Play && lastMode == NeonGameMode.Attract && !snap)
                {
                    playStart = now;
                    bootDone = false;
                    hintStart = now;
                }
                if (mode == NeonGameMode.Busted)
                {
                    bustedStart = now;
                    int lost = game.LastBustLoss;
                    bustedSub.text = lost <= 0 ? BustedPlain
                        : lost == 1 ? "THEY TOOK THE BAG · 1 BRICK LOST"
                        : "THEY TOOK THE BAG · " + lost + " BRICKS LOST";
                }
                lastMode = mode;
            }

            RefreshTitle(now, mode);
            RefreshPlay(now, deltaTime, mode, snap);
            RefreshBusted(now, deltaTime, mode, snap);
            RefreshInventory(deltaTime, mode, snap);
            RefreshAlarm(now, deltaTime, snap);
        }

        private void RefreshTitle(float now, NeonGameMode mode)
        {
            bool attract = mode == NeonGameMode.Attract;
            titleFade.Set(attract ? 1f : 1f - Mathf.Clamp01((now - playStart) / 0.25f));
            if (!attract)
            {
                if (glitchEnd >= 0f)
                {
                    logo.SetGlitch(false, 0f, 0f, 0f, 0f, 0f);
                    glitchEnd = -1f;
                }
                return;
            }

            // The border of the start prompt breathes at 0.8 Hz.
            float pulse = 0.8f + 0.2f * Mathf.Sin(now * (2f * Mathf.PI * 0.8f));
            startButton.SetBorder(WithAlpha(Yellow, pulse));
            RefreshSavedGame(now);

            if (glitchEnd >= 0f)
            {
                if (now >= glitchEnd)
                {
                    logo.SetGlitch(false, 0f, 0f, 0f, 0f, 0f);
                    glitchEnd = -1f;
                    nextGlitch = now + 4f + 3f * NextRandom();
                }
            }
            else if (now >= nextGlitch)
            {
                float first = 0.12f + 0.3f * NextRandom();
                float second = first + 0.16f + 0.3f * NextRandom();
                float shift = NextRandom() < 0.5f ? 6f : -6f;
                logo.SetGlitch(true, first, second, shift, -shift * 0.67f, shift > 0f ? -2f : 2f);
                glitchEnd = now + GlitchTime;
            }
        }

        /// <summary>
        /// Under the start prompt: what the saved game holds and how to start
        /// over instead, the hold that wipes it, and a note once it is gone.
        /// </summary>
        private void RefreshSavedGame(float now)
        {
            bool saved = game.HasProgress;
            float wipe = game.WipeProgress;
            float sinceWipe = now - game.LastWipeTime;
            int state = saved ? (wipe > 0f ? SaveWiping : SaveFound)
                : sinceWipe < WipeNoteTime ? SaveWiped
                : SaveNone;

            if (state != saveState ||
                (saved && (game.BricksTaken != saveBricks || game.Credits != saveCredits)))
            {
                saveState = state;
                saveBricks = game.BricksTaken;
                saveCredits = game.Credits;

                startLabel.text = saved ? StartSaved : StartFresh;
                saveRow.style.display = state == SaveNone ? DisplayStyle.None : DisplayStyle.Flex;
                wipeTrack.style.display = state == SaveWiping ? DisplayStyle.Flex : DisplayStyle.None;
                saveLine.style.color = state == SaveWiping ? Red : state == SaveWiped ? Amber : Muted;
                saveLine.text = state == SaveWiping ? WipeHolding
                    : state == SaveWiped ? WipeDone
                    : state == SaveFound
                        ? "SAVED GAME · " + saveBricks + (saveBricks == 1 ? " BRICK" : " BRICKS") +
                          " TAKEN · " + saveCredits + " CR" +
                          (game.HuntWaiting ? " · A PATROL IS OUT" : "") +
                          " · HOLD DEL TO START OVER"
                        : "";

                // The start prompt changed size and the block above the row
                // moved: redraw once the layout has settled.
                titleRepaints = 2;
            }

            saveFade.Set(state == SaveWiped ? (WipeNoteTime - sinceWipe) / 0.4f : 1f);

            if (state == SaveWiping)
            {
                float width = Mathf.Round(WipeBarWidth * wipe * panelScale) / panelScale;
                if (!Mathf.Approximately(width, shownWipe))
                {
                    shownWipe = width;
                    wipeBar.style.width = width;
                }
            }

            if (titleRepaints > 0)
            {
                titleRepaints--;
                RepaintDrawn();
            }
        }

        private void RefreshPlay(float now, float deltaTime, NeonGameMode mode, bool snap)
        {
            bool playing = mode != NeonGameMode.Attract;
            playFade.Set(!playing ? 0f : mode == NeonGameMode.Busted ? 0.3f : 1f);
            if (!playing) return;

            RefreshBoot(now);
            RefreshSuspicion(now, snap);
            RefreshBricks(now, snap);
            RefreshBag(now, snap);
            RefreshPill(now, snap);
            RefreshHunt(now, deltaTime, snap);
            RefreshCrosshair(now, deltaTime, mode, snap);
            RefreshShop(now, deltaTime, mode, snap);
            RefreshHint(now, snap);
        }

        /// <summary>The blocks switch on one after another when the game starts.</summary>
        private void RefreshBoot(float now)
        {
            if (bootDone) return;
            float t = now - playStart;
            float left = Mathf.SmoothStep(0f, 1f, t / 0.22f);
            float centre = Mathf.SmoothStep(0f, 1f, (t - 0.08f) / 0.22f);
            float right = Mathf.SmoothStep(0f, 1f, (t - 0.16f) / 0.22f);
            float bottom = Mathf.SmoothStep(0f, 1f, (t - 0.23f) / 0.22f);

            suspicionFade.Set(left);
            suspicionPlate.style.translate = new Translate(-16f * (1f - left), 0f);
            pillFade.Set(centre);
            bricksFade.Set(right);
            bricksPlate.style.translate = new Translate(16f * (1f - right), 0f);
            bagFade.Set(right);
            bagPlate.style.translate = new Translate(16f * (1f - right), 0f);
            hintFade.Set(bottom * HintOpacity(now));
            crosshairFade.Set(centre);

            if (t >= BootTime)
            {
                bootDone = true;
                RepaintDrawn();
            }
        }

        private void RefreshSuspicion(float now, bool snap)
        {
            float suspicion = Mathf.Clamp(game.Suspicion, 0f, 100f);
            bool hunted = game.Hunted;

            // Colour and marker shape by state.
            int state = hunted ? 2 : suspicion >= 60f ? 1 : 0;
            if (state != stateIndex)
            {
                stateIndex = state;
                stateFrom = stateColor;
                stateTo = state == 2 ? Red : state == 1 ? Amber : Cyan;
                stateStart = snap ? -1000f : now;
                stateSettled = false;
                suspicionMarker.SetShape(state);
            }
            if (!stateSettled)
            {
                float t = Mathf.Clamp01((now - stateStart) / StateFadeTime);
                stateColor = Color.Lerp(stateFrom, stateTo, t);
                stateSettled = t >= 1f;
                suspicionValue.style.color = stateColor;
                suspicionUnit.style.color = stateColor;
                suspicionMarker.SetTint(stateColor);
                suspicionPlate.SetRail(stateColor);
                suspicionBar.SetLit(stateColor);
                // Red is too dark for small text, so the status word turns white instead.
                suspicionStatus.style.color = Color.Lerp(stateColor, Ink, state == 2 ? t : 0f);
            }

            // The number counts up to its new value.
            if (!Mathf.Approximately(suspicion, countTo))
            {
                countFrom = snap || countTo < 0f ? suspicion : CountValue(now);
                countTo = suspicion;
                countStart = now;
                suspicionBar.SetCount(Mathf.Clamp(Mathf.CeilToInt(suspicion / 5f), 0, 20), now, !snap);
            }
            int percent = Mathf.Clamp(Mathf.RoundToInt(CountValue(now)), 0, 100);
            if (percent != shownPercent)
            {
                shownPercent = percent;
                suspicionValue.text = PercentText[percent];
            }
            suspicionBar.Tick(now);

            // Status word, scrambled for a moment when it changes.
            int status = hunted ? 3 : suspicion >= 60f ? 2 : suspicion >= 20f ? 1 : 0;
            if (status != statusIndex)
            {
                statusIndex = status;
                statusStart = snap ? -1000f : now;
                statusFrame = -2;
            }
            int frame = ScrambleFrame(now - statusStart);
            if (frame != statusFrame)
            {
                statusFrame = frame;
                suspicionStatus.text = frame < 0 ? StatusText[status] : StatusScramble[status][frame];
            }

            // The size of the last jump fades out next to the label.
            float chipAge = now - chipStart;
            chipFade.Set(1f - Mathf.Clamp01((chipAge - ChipHoldTime) / ChipFadeTime));
        }

        private float CountValue(float now)
        {
            float t = Mathf.Clamp01((now - countStart) / CountUpTime);
            return Mathf.Lerp(countFrom, countTo, t * (2f - t));
        }

        /// <summary>Which scrambled spelling to show, or -1 for the real word.</summary>
        private static int ScrambleFrame(float age)
        {
            if (age < 0f || age >= ScrambleTime) return -1;
            return Mathf.Min(2, (int)(age / (ScrambleTime / 3f)));
        }

        private void OnBrickTaken(NeonTakeEvent take)
        {
            float now = Time.time;

            // The counter waits for the brick to arrive in the tool.
            float delay = config.TakeEffect
                ? RollDelay * game.TakeEffectDuration / RollDelayReference
                : 0f;
            if (arrivalCount == arrivals.Length)
            {
                arrivalHead = (arrivalHead + 1) % arrivals.Length;
                arrivalCount--;
            }
            arrivals[(arrivalHead + arrivalCount) % arrivals.Length] = now + delay;
            arrivalCount++;

            int delta = Mathf.RoundToInt(take.SuspicionDelta);
            if (delta > 0 && suspicionChip != null)
            {
                suspicionChip.text = DeltaText[Mathf.Min(delta, DeltaText.Length - 1)];
                suspicionChip.style.color = take.Witnesses > 0 ? Amber : Muted;
                chipStart = now;
            }
        }

        private void RefreshBricks(float now, bool snap)
        {
            while (arrivalCount > 0 && arrivals[arrivalHead] <= now)
            {
                arrivalHead = (arrivalHead + 1) % arrivals.Length;
                arrivalCount--;
            }

            int delivered = Mathf.Max(0, game.BricksTaken - arrivalCount);
            if (delivered != shownBricks)
            {
                // Only a single step forward rolls; anything else is a reset.
                bool roll = !snap && delivered == shownBricks + 1;
                shownBricks = delivered;
                int value = delivered % 10000;
                brickDigits[0].Set(value / 1000, now, roll);
                brickDigits[1].Set(value / 100 % 10, now, roll);
                brickDigits[2].Set(value / 10 % 10, now, roll);
                brickDigits[3].Set(value % 10, now, roll);

                int total = Mathf.Max(world.TotalBricks, 1);
                float integrity = 100f * (1f - delivered / (float)total);
                integrityValue.text = integrity.ToString("F4") + "%";
            }
            foreach (RollDigit digit in brickDigits)
                digit.Tick(now);
        }

        private void RefreshBag(float now, bool snap)
        {
            // Like the counter above, the bag waits for bricks still on their way to the tool.
            int capacity = game.BagCapacity;
            int carried = Mathf.Clamp(game.BagCount - arrivalCount, 0, capacity);
            if (carried != shownBag || capacity != shownCapacity)
            {
                shownBag = carried;
                shownCapacity = capacity;
                bool full = carried >= capacity;
                bagValue.text = carried + " / " + capacity;
                // Every segment is lit only when nothing more fits.
                int segments = full ? 20 : Mathf.Min(19, Mathf.CeilToInt(20f * carried / capacity));
                bagBar.SetCount(segments, now, !snap);

                Color tint = full ? Amber : Pink;
                if (tint != bagTint)
                {
                    bagTint = tint;
                    bagBar.SetLit(tint);
                    bagPlate.SetRail(tint);
                    bagValue.style.color = full ? Amber : Ink;
                }
            }
            bagBar.Tick(now);

            // The plate flashes when the full bag refuses a brick, and on a sale.
            float sale = game.LastSaleTime;
            float refused = 1f - Mathf.Clamp01((now - game.LastRefusalTime) / BagFlashTime);
            float sold = 1f - Mathf.Clamp01((now - sale) / BagFlashTime);
            float flash = Mathf.Max(refused, sold);
            if (!Mathf.Approximately(flash, bagFlash))
            {
                bagFlash = flash;
                bagPlate.SetFill(WithAlpha(sold >= refused ? Yellow : Amber, LightAlpha(0.3f * flash)));
            }

            // Credits count up to their new value.
            int credits = game.Credits;
            if (credits != creditsTo)
            {
                creditsFrom = snap || creditsTo < 0 ? credits : shownCredits;
                creditsTo = credits;
                creditsStart = now;
            }
            float t = Mathf.Clamp01((now - creditsStart) / CreditsCountTime);
            int value = Mathf.RoundToInt(Mathf.Lerp(creditsFrom, creditsTo, t * (2f - t)));
            if (value != shownCredits)
            {
                shownCredits = value;
                creditsValue.text = value.ToString();
            }

            // What the last sale brought fades out next to the label.
            if (sale != shownSale)
            {
                shownSale = sale;
                creditsChip.text = "+" + game.LastSaleCredits;
            }
            creditsChipFade.Set(1f - Mathf.Clamp01((now - sale - 2f * ChipHoldTime) / ChipFadeTime));
        }

        private void RefreshPill(float now, bool snap)
        {
            int watchers = Mathf.Max(0, game.EyesOnPlayer);
            if (watchers != shownWatchers)
            {
                bool wasWatched = shownWatchers > 0;
                bool watched = watchers > 0;
                shownWatchers = watchers;
                string text = watched ? WatcherText[Mathf.Min(watchers, WatcherText.Length - 1)] : "UNSEEN";
                pillText.text = text;

                // Measured when the panel can; otherwise about 11 units a letter at this size and tracking.
                Vector2 measured = pillText.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined,
                                                            0f, VisualElement.MeasureMode.Undefined);
                float textWidth = float.IsNaN(measured.x) || measured.x < 1f
                    ? text.Length * 11f
                    : measured.x;
                pillFrom = snap || pillWidth <= 0f ? -1f : pillWidth;
                pillTo = Mathf.Ceil(29f + textWidth + 14f);
                pillStart = now;
                pillSettled = false;
                if (pillFrom < 0f)
                {
                    pillFrom = pillTo;
                    pillStart = -1000f;
                }
                if (watched != wasWatched || snap)
                {
                    Color tint = watched ? Amber : Cyan;
                    pillText.style.color = tint;
                    pillDot.SetTint(tint, watched);
                    pill.SetBorder(tint);
                }
            }

            if (!pillSettled)
            {
                float age = now - pillStart;
                float t = Mathf.Clamp01(age / PillTweenTime);
                pillWidth = Mathf.Round(Mathf.Lerp(pillFrom, pillTo, t * (2f - t)));
                pill.style.width = pillWidth;

                // The fill flashes when somebody starts watching, then settles.
                float fill = 0f;
                if (shownWatchers > 0)
                    fill = Mathf.Lerp(LightAlpha(0.35f), LightAlpha(0.12f), Mathf.Clamp01(age / PillFlashTime));
                pill.SetFill(WithAlpha(Amber, fill));
                pillSettled = age >= Mathf.Max(PillTweenTime, PillFlashTime);
            }
        }

        private void RefreshHunt(float now, float deltaTime, bool snap)
        {
            bool hunted = game.Hunted;
            huntShow = snap ? (hunted ? 1f : 0f)
                            : Mathf.MoveTowards(huntShow, hunted ? 1f : 0f, deltaTime / 0.2f);
            huntFade.Set(huntShow);
            if (!hunted)
            {
                huntTitleIndex = -1;
                return;
            }

            NeonHuntState state = game.HuntState;
            int title = Mathf.Clamp((int)state - 1, 0, HuntText.Length - 1);
            if (title != huntTitleIndex)
            {
                huntTitleIndex = title;
                huntTitleStart = snap ? -1000f : now;
                huntTitleFrame = -2;
            }
            int frame = ScrambleFrame(now - huntTitleStart);
            if (frame != huntTitleFrame)
            {
                huntTitleFrame = frame;
                huntTitle.text = frame < 0 ? HuntText[title] : HuntScramble[title][frame];
            }

            // The countdown only shows while it runs.
            bool searching = state == NeonHuntState.Searching;
            bool found = game.HideCompromised;
            bool hidden = game.Hidden;
            int exit = searching
                ? Mathf.Clamp(Mathf.CeilToInt(game.HuntExitTimer), 0, StayHiddenText.Length - 1)
                : -1;
            if (exit != shownExit || state != shownHuntState || found != shownFound ||
                hidden != shownHidden || frame != -1)
            {
                shownExit = exit;
                shownHuntState = state;
                shownFound = found;
                shownHidden = hidden;
                string sub = searching ? StayHiddenText[exit]
                    : found ? SubFound
                    : state == NeonHuntState.Spotted ? SubSpotted
                    : hidden ? SubHidden
                    : state == NeonHuntState.Tracking ? SubTracking
                    : SubInbound;
                if (!ReferenceEquals(huntSub.text, sub)) huntSub.text = sub;
            }

            float lockMeter = Mathf.Clamp01(game.LockMeter);
            int lockPercent = Mathf.RoundToInt(lockMeter * 100f);
            if (lockPercent != shownLock)
            {
                shownLock = lockPercent;
                lockLabel.text = LockText[lockPercent];
                lockBar.SetCount(Mathf.CeilToInt(lockMeter * 20f - 0.001f), now, false);
            }

            // Close to a lock the meter blinks at 2 Hz.
            float pulse = lockMeter > 0.75f ? 0.8f + 0.2f * Mathf.Sin(now * (2f * Mathf.PI * 2f)) : 1f;
            if (Mathf.Abs(pulse - shownLockPulse) > 0.004f)
            {
                shownLockPulse = pulse;
                lockRow.style.opacity = pulse;
            }
        }

        private void RefreshCrosshair(float now, float deltaTime, NeonGameMode mode, bool snap)
        {
            // No crosshair inside a dumpster: there is nothing to aim at.
            bool aiming = mode == NeonGameMode.Play && !game.InventoryOpen && !game.Hidden;
            if (bootDone) crosshairFade.Set(aiming ? 1f : 0f);

            bool canTake = aiming && game.TargetPart != null;
            bool canHide = aiming && game.AimingAtDumpster;
            bool atKiosk = aiming && game.AimingAtKiosk;
            bool full = canTake && game.BagFull;
            bool canSell = atKiosk && game.KioskOpen && game.BagCount > 0;
            // Whether a click would do anything. The label also says why not.
            bool canAct = (canTake && !full) || canHide || canSell;
            bool labelled = canTake || canHide || atKiosk;
            if (labelled)
            {
                string label = canHide ? LabelHide
                    : canSell ? SellLabel()
                    : atKiosk ? (game.KioskOpen ? LabelEmpty : LabelClosed)
                    : full ? LabelFull
                    : LabelTake;
                if (!ReferenceEquals(takeLabel.text, label)) takeLabel.text = label;

                Color tint = canAct ? Color.white : Amber;
                if (tint != takeTint)
                {
                    takeTint = tint;
                    takeLabel.style.color = tint;
                }
            }
            float sinceTake = now - game.LastTakeTime;
            float coolDown = game.TakeCooldown;
            bool ready = sinceTake >= coolDown;

            // The ticks close in on a brick, jump apart on a take and return
            // exactly when the tool is ready again.
            float rest = canAct ? 6f : 9f;
            float gap;
            if (!ready && sinceTake >= 0f)
            {
                gap = Mathf.Lerp(14f, rest, sinceTake / coolDown);
            }
            else
            {
                gap = snap ? rest : Mathf.MoveTowards(crosshairGap, rest, deltaTime * (3f / 0.06f));
            }
            crosshairGap = gap;
            crosshair.Set(gap, canAct ? Color.white : WithAlpha(Ink, LightAlpha(0.7f)));
            takeFade.Set(!labelled ? 0f : canTake && !full && !canHide && !ready ? 0.45f : 1f);
        }

        /// <summary>
        /// The board of an open kiosk under the crosshair. Each row is one
        /// upgrade: what it is now, what the next level makes it, and the
        /// price. A row flashes yellow when it is bought and red when the
        /// credits do not cover it.
        /// </summary>
        private void RefreshShop(float now, float deltaTime, NeonGameMode mode, bool snap)
        {
            bool show = mode == NeonGameMode.Play && !game.InventoryOpen && !game.Hidden &&
                        game.AimingAtKiosk && game.KioskOpen;
            shopShow = snap ? (show ? 1f : 0f)
                            : Mathf.MoveTowards(shopShow, show ? 1f : 0f, deltaTime / ShopOpenTime);
            shopFade.Set(shopShow);
            if (shopShow <= 0f) return;

            int credits = game.Credits;
            for (int i = 0; i < shopRows.Length; i++)
            {
                NeonUpgrade upgrade = (NeonUpgrade)i;
                int level = game.UpgradeLevel(upgrade);
                int price = game.UpgradePrice(upgrade);
                if (level != shopLevels[i])
                {
                    shopLevels[i] = level;
                    string current = UpgradeText(upgrade, game.UpgradeValue(upgrade));
                    shopEffects[i].text = price < 0
                        ? current + UpgradeUnits[i]
                        : current + " > " + UpgradeText(upgrade, game.UpgradeValueAt(upgrade, level + 1)) +
                          UpgradeUnits[i];
                    shopPrices[i].text = price < 0 ? "MAX" : price + " CR";
                }

                int state = price < 0 ? ShopSoldOut : credits >= price ? ShopAffordable : ShopTooDear;
                if (state != shopStates[i])
                {
                    shopStates[i] = state;
                    shopNames[i].style.color = state == ShopAffordable ? Ink : Muted;
                    shopPrices[i].style.color = state == ShopAffordable ? Yellow
                        : state == ShopSoldOut ? Cyan
                        : WithAlpha(Muted, 0.7f);
                }

                float bought = game.LastPurchase == upgrade
                    ? 1f - Mathf.Clamp01((now - game.LastPurchaseTime) / ShopFlashTime) : 0f;
                float declined = game.LastDecline == upgrade
                    ? 1f - Mathf.Clamp01((now - game.LastDeclineTime) / ShopFlashTime) : 0f;
                float flash = Mathf.Max(bought, declined);
                if (!Mathf.Approximately(flash, shopFlashes[i]))
                {
                    shopFlashes[i] = flash;
                    shopRows[i].SetFill(WithAlpha(bought >= declined ? Yellow : Red, LightAlpha(0.4f * flash)));
                }
            }

            // After a purchase the credits did not cover, the foot of the
            // board says how much is missing.
            int missing = now - game.LastDeclineTime < ShopShortTime
                ? Mathf.Max(0, game.UpgradePrice(game.LastDecline) - credits)
                : 0;
            if (missing != shopShort)
            {
                shopShort = missing;
                shopFoot.text = missing > 0 ? missing + " CR SHORT" : ShopFootPlain;
                shopFoot.style.color = missing > 0 ? Amber : Muted;
            }
        }

        /// <summary>An upgrade's value as the board and the inventory write it.</summary>
        private static string UpgradeText(NeonUpgrade upgrade, float value)
        {
            System.Globalization.CultureInfo plain = System.Globalization.CultureInfo.InvariantCulture;
            switch (upgrade)
            {
                case NeonUpgrade.Bag: return Mathf.RoundToInt(value).ToString(plain);
                case NeonUpgrade.Scanner: return value.ToString("0.00", plain);
                case NeonUpgrade.Reach: return value.ToString("0.0", plain);
                default: return "+" + value.ToString("0.0", plain);
            }
        }

        /// <summary>The prompt at a kiosk, with what the bag would fetch.</summary>
        private string SellLabel()
        {
            int worth = game.BagWorth;
            if (worth != sellWorth)
            {
                sellWorth = worth;
                sellLabel = "SELL · " + worth + " CR";
            }
            return sellLabel;
        }

        private float HintOpacity(float now)
        {
            return Mathf.Lerp(0.8f, 0.35f, Mathf.SmoothStep(0f, 1f, (now - hintStart - HintFullTime) / 1.5f));
        }

        private void RefreshHint(float now, bool snap)
        {
            int hint = game.Hidden ? 2
                : game.Hunted ? 1
                : game.AimingAtKiosk ? 4
                : game.BagFull ? 3
                : 0;
            if (hint != shownHint || snap)
            {
                shownHint = hint;
                hintText.text = HintText[hint];
                hintStart = now;
                hintPlate.MarkDirtyRepaint();
            }
            if (bootDone) hintFade.Set(HintOpacity(now));
        }

        private void RefreshBusted(float now, float deltaTime, NeonGameMode mode, bool snap)
        {
            bool busted = mode == NeonGameMode.Busted;
            bustedShow = snap ? (busted ? 1f : 0f)
                              : Mathf.MoveTowards(bustedShow, busted ? 1f : 0f, deltaTime / (busted ? SlamTime : 0.2f));
            bustedFade.Set(bustedShow);
            if (!busted)
            {
                if (bustedGlitching)
                {
                    bustedGlitching = false;
                    bustedTitle.SetGlitch(false, 0f, 0f, 0f, 0f, 0f);
                }
                return;
            }

            // The word slams in slightly oversized, then tears once.
            float age = now - bustedStart;
            float slam = 1f + 0.15f * (1f - Mathf.SmoothStep(0f, 1f, age / SlamTime));
            bustedTitle.SetScale(slam);
            bool glitch = age >= SlamTime && age < SlamTime + BustedGlitchTime;
            if (glitch != bustedGlitching)
            {
                bustedGlitching = glitch;
                bustedTitle.SetGlitch(glitch, 0.3f, 0.62f, 6f, -4f, -2f);
            }

            float drain = Mathf.Round(220f * Mathf.Clamp01(1f - age / BustedDuration) * panelScale) / panelScale;
            if (!Mathf.Approximately(drain, shownDrain))
            {
                shownDrain = drain;
                bustedBar.style.width = drain;
            }
        }

        private void RefreshInventory(float deltaTime, NeonGameMode mode, bool snap)
        {
            bool open = game.InventoryOpen && mode != NeonGameMode.Attract;
            if (open && !inventoryShown)
                FillInventory();
            inventoryShown = open;

            inventoryShow = snap ? (open ? 1f : 0f)
                                 : Mathf.MoveTowards(inventoryShow, open ? 1f : 0f, deltaTime / InventoryOpenTime);
            inventoryFade.Set(inventoryShow);
        }

        private void FillInventory()
        {
            inventoryCount.text = game.BagCount.ToString("D4");
            inventoryRoom.text = "OF " + game.BagCapacity;
            inventoryCredits.text = game.Credits.ToString();
            inventoryWorth.text = game.BagWorth + " CR";

            // Opening the inventory saves, so this is true by the time it is read.
            pausedLabel.text = game.Saving ? PausedSaved
                : game.SaveBroken ? PausedUnsaved
                : PausedPlain;
            pausedLabel.style.color = game.SaveBroken ? Amber : Muted;

            var upgrades = new System.Text.StringBuilder();
            for (int i = 0; i < UpgradeNames.Length; i++)
            {
                NeonUpgrade upgrade = (NeonUpgrade)i;
                if (i > 0) upgrades.Append(" · ");
                upgrades.Append(UpgradeNames[i]).Append(' ')
                        .Append(UpgradeText(upgrade, game.UpgradeValue(upgrade)))
                        .Append(UpgradeUnits[i]);
            }
            inventoryUpgrades.text = upgrades.ToString();

            Vector4[] palette = world.Palette;
            IReadOnlyList<int> byColor = game.BagByColor;
            for (int i = 0; i < colorCounts.Length; i++)
            {
                colorCounts[i].text = (i < byColor.Count ? byColor[i] : 0).ToString("D4");
                colorPrices[i].text = "× " + game.BrickValue(i, 0f) + " CR";
                if (palette == null || i >= palette.Length) continue;

                // The palette is linear; the panel wants display colours.
                Color hue = new Color(palette[i].x, palette[i].y, palette[i].z, 1f).gamma;
                colorSwatches[i].SetBorder(hue);
                colorSwatches[i].SetFill(WithAlpha(hue, LightAlpha(0.3f)));
            }

            // The section under the crosshair, or failing that the last one robbed.
            BuildingPart section = game.TargetPart ?? game.LastTakenPart;
            sectionLabel.text = game.TargetPart != null ? "SECTION IN SIGHT" : "LAST SECTION";
            sectionValue.text = section != null && section.Removed != null
                ? section.RemovedCount + " / " + section.Removed.Length + " TAKEN"
                : "NONE YET";
        }

        /// <summary>
        /// Strength of the red and blue glow at the screen edges. Hunted, it
        /// breathes red at 0.5 Hz. Spotted, red on the left and blue on the
        /// right take turns at half the rate of the patrol strobes and in step
        /// with them, so the two never add up to a fast flicker.
        /// </summary>
        private void RefreshAlarm(float now, float deltaTime, bool snap)
        {
            float target = alert;
            bool spotted = alert >= 0.6f;
            if (spotted && game.Mode == NeonGameMode.Play)
                target = Mathf.Min(1f, target * Mathf.Lerp(0.7f, 1.25f, Mathf.Clamp01(game.LockMeter)));

            float step = snap ? 10f : deltaTime / AlarmEaseTime;
            alarmLevel = Mathf.MoveTowards(alarmLevel, target, step);
            alarmAlternate = Mathf.MoveTowards(alarmAlternate, spotted ? 1f : 0f, step);
            if (alarmLevel <= 0f)
            {
                alarmUniform = Vector4.zero;
                return;
            }

            float peak = AlarmPeak * Mathf.Pow(alarmLevel, 1.2f);
            float breathe = 0.7f + 0.3f * Mathf.Sin(now * (2f * Mathf.PI * 0.5f));
            float swing = Mathf.Sin(now * 6f);
            alarmUniform = new Vector4(
                peak * alarmAlternate * (0.5f + 0.5f * swing),
                peak * alarmAlternate * (0.5f - 0.5f * swing),
                peak * (1f - alarmAlternate) * breathe,
                0f);
        }

        // ---- Small helpers -----------------------------------------------

        private float NextRandom()
        {
            randomState ^= randomState << 13;
            randomState ^= randomState >> 17;
            randomState ^= randomState << 5;
            return (randomState & 0xFFFFFF) / (float)0x1000000;
        }

        private static string[] Table(int count, string prefix, string format, string suffix)
        {
            string[] table = new string[count];
            for (int i = 0; i < count; i++)
                table[i] = prefix + i.ToString(format) + suffix;
            return table;
        }

        /// <summary>Three scrambled spellings of each word, same length, spaces kept.</summary>
        private static string[][] ScrambleTable(string[] words)
        {
            const string glyphs = "/\\#_<>=+-:";
            uint state = 0x1234ABCDu;
            string[][] table = new string[words.Length][];
            for (int w = 0; w < words.Length; w++)
            {
                table[w] = new string[3];
                for (int f = 0; f < 3; f++)
                {
                    char[] letters = words[w].ToCharArray();
                    for (int i = 0; i < letters.Length; i++)
                    {
                        state = state * 1664525u + 1013904223u;
                        // Later frames keep more of the real word.
                        bool keep = letters[i] == ' ' || (state >> 24) % 3u < (uint)f;
                        if (!keep) letters[i] = glyphs[(int)((state >> 16) % (uint)glyphs.Length)];
                    }
                    table[w][f] = new string(letters);
                }
            }
            return table;
        }

        /// <summary>
        /// The panel blends in linear light, the design was drawn with display
        /// values. These turn a design alpha into the one that looks the same:
        /// one for dark layers over the scene, one for light layers over dark.
        /// </summary>
        private static float DarkAlpha(float alpha)
        {
            return 1f - Mathf.Pow(1f - alpha, 2.2f);
        }

        private static float LightAlpha(float alpha)
        {
            return Mathf.Pow(alpha, 2.2f);
        }

        private static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        private T Track<T>(T element) where T : VisualElement
        {
            drawn.Add(element);
            return element;
        }

        private static void Stretch(VisualElement element)
        {
            element.style.position = Position.Absolute;
            element.style.left = 0f;
            element.style.top = 0f;
            element.style.right = 0f;
            element.style.bottom = 0f;
        }

        private static VisualElement Layer(VisualElement parent)
        {
            VisualElement layer = Box(parent);
            Stretch(layer);
            return layer;
        }

        private static VisualElement Box(VisualElement parent)
        {
            VisualElement box = new VisualElement { pickingMode = PickingMode.Ignore };
            parent.Add(box);
            return box;
        }

        /// <summary>A thin horizontal rule. Relayout gives it a whole number of device pixels.</summary>
        private void Hairline(VisualElement parent, float left, float top, float width, Color color)
        {
            VisualElement rule = Box(parent);
            Place(rule, left, top, width, 1f);
            rule.style.backgroundColor = color;
            hairlines.Add(rule);
        }

        private static void Place(VisualElement element, float left, float top,
                                  float width = float.NaN, float height = float.NaN)
        {
            element.style.position = Position.Absolute;
            element.style.left = left;
            element.style.top = top;
            if (!float.IsNaN(width)) element.style.width = width;
            if (!float.IsNaN(height)) element.style.height = height;
        }

        /// <summary>
        /// A line of text that no theme can restyle: every property the look
        /// depends on is set inline.
        /// </summary>
        private Label Text(VisualElement parent, FontAsset font, float size, Color color,
                           float tracking, string text)
        {
            Label label = new Label
            {
                pickingMode = PickingMode.Ignore,
                focusable = false,
                enableRichText = false,
                text = text
            };
            label.ClearClassList();
            IStyle style = label.style;
            style.marginLeft = 0f;
            style.marginRight = 0f;
            style.marginTop = 0f;
            style.marginBottom = 0f;
            style.paddingLeft = 0f;
            style.paddingRight = 0f;
            style.paddingTop = 0f;
            style.paddingBottom = 0f;
            style.fontSize = size;
            style.color = color;
            style.letterSpacing = tracking;
            // Tracked-out capitals need a wider gap between words to stay apart.
            style.wordSpacing = tracking * 1.5f;
            style.whiteSpace = WhiteSpace.NoWrap;
            style.unityFontStyleAndWeight = FontStyle.Normal;
            style.unityTextAlign = TextAnchor.UpperLeft;
            // A one-pixel dark edge keeps text readable over bright neon.
            style.textShadow = new TextShadow
            {
                offset = new Vector2(0f, 1f),
                blurRadius = 1.5f,
                color = new Color(0f, 0f, 0f, DarkAlpha(0.8f))
            };

            FontAsset use = font != null ? font : fallbackFont;
            if (use != null) style.unityFontDefinition = FontDefinition.FromSDFFont(use);
            parent.Add(label);
            return label;
        }

        // ---- Composite pass ----------------------------------------------

        /// <summary>Draws consecutive passes of the composite shader over the whole camera target.</summary>
        private sealed class CompositePass : ScriptableRenderPass
        {
            private sealed class PassData
            {
                public Material Material;
                public int FirstPass;
                public int PassCount;
                public MaterialPropertyBlock Block;
            }

            // URP's chromatic aberration moves blue by this much of the screen at full intensity.
            private const float UrpChromaScale = 0.05f;

            private readonly Material material;
            private readonly int firstPass;
            private readonly int passCount;
            private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

            public CompositePass(Material compositeMaterial, int first, int count, RenderPassEvent passEvent)
            {
                material = compositeMaterial;
                firstPass = first;
                passCount = count;
                renderPassEvent = passEvent;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                UniversalCameraData camera = frameData.Get<UniversalCameraData>();

                // Render textures are stored upside down on some platforms, the back buffer is not.
                bool flip = SystemInfo.graphicsUVStartsAtTop && resources.isActiveTargetBackBuffer &&
                            camera.targetTexture == null;
                block.SetVector(HudScaleBiasId, flip ? new Vector4(1f, -1f, 0f, 1f)
                                                     : new Vector4(1f, 1f, 0f, 0f));

                // How far the post-processing after this pass will pull the colour
                // channels apart; the shader draws backing and glow the other way round.
                float chroma = 0f;
                if (camera.postProcessEnabled && renderPassEvent < RenderPassEvent.AfterRenderingPostProcessing)
                {
                    ChromaticAberration aberration =
                        VolumeManager.instance.stack.GetComponent<ChromaticAberration>();
                    if (aberration != null && aberration.IsActive())
                        chroma = aberration.intensity.value * UrpChromaScale;
                }
                block.SetVector(HudChromaId, new Vector4(chroma, 0f, 0f, 0f));

                using (IRasterRenderGraphBuilder builder =
                           renderGraph.AddRasterRenderPass(passName, out PassData data))
                {
                    data.Material = material;
                    data.FirstPass = firstPass;
                    data.PassCount = passCount;
                    data.Block = block;
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.Write);
                    builder.SetRenderFunc(static (PassData pass, RasterGraphContext context) =>
                    {
                        for (int i = 0; i < pass.PassCount; i++)
                        {
                            context.cmd.DrawProcedural(Matrix4x4.identity, pass.Material, pass.FirstPass + i,
                                                       MeshTopology.Triangles, 3, 1, pass.Block);
                        }
                    });
                }
            }
        }

        // ---- Animated values ---------------------------------------------

        /// <summary>Opacity of an element, written only when it changes. Fully faded elements leave the layout.</summary>
        private sealed class Fader
        {
            private readonly VisualElement element;
            private float value = -1f;

            public Fader(VisualElement target)
            {
                element = target;
            }

            public void Set(float opacity)
            {
                opacity = Mathf.Clamp01(opacity);
                if (Mathf.Abs(opacity - value) < 0.004f && (opacity > 0f) == (value > 0f) &&
                    (opacity < 1f) == (value < 1f))
                {
                    return;
                }

                bool wasVisible = value > 0f;
                bool first = value < 0f;
                value = opacity;
                element.style.opacity = opacity;
                if (first || wasVisible != opacity > 0f)
                    element.style.visibility = opacity > 0f ? Visibility.Visible : Visibility.Hidden;
            }
        }

        /// <summary>One digit of the brick counter. A new digit rolls in from below.</summary>
        private sealed class RollDigit
        {
            private const float Travel = 40f;

            private readonly Label current;
            private readonly Label next;
            private int digit = -1;
            private float start = -1000f;
            private bool rolling;

            public RollDigit(NeonCityHud hud, VisualElement window, float left)
            {
                current = Create(hud, window, left);
                next = Create(hud, window, left);
                next.style.visibility = Visibility.Hidden;
            }

            private static Label Create(NeonCityHud hud, VisualElement window, float left)
            {
                Label label = hud.Text(window, hud.oxLight, 44f, Pink, 0f, "0");
                label.usageHints = UsageHints.DynamicTransform;
                Place(label, left, 0f, DigitCell, 44f);
                label.style.unityTextAlign = TextAnchor.UpperCenter;
                return label;
            }

            public void Set(int value, float now, bool roll)
            {
                if (value == digit) return;
                if (rolling) Finish();
                digit = value;

                if (!roll)
                {
                    current.text = Digits[value];
                    return;
                }
                next.text = Digits[value];
                next.style.visibility = Visibility.Visible;
                next.style.translate = new Translate(0f, Travel);
                start = now;
                rolling = true;
            }

            public void Tick(float now)
            {
                if (!rolling) return;
                float t = Mathf.Clamp01((now - start) / RollTime);
                if (t >= 1f)
                {
                    Finish();
                    return;
                }
                float eased = 1f - (1f - t) * (1f - t);
                current.style.translate = new Translate(0f, -Travel * eased);
                next.style.translate = new Translate(0f, Travel * (1f - eased));
            }

            private void Finish()
            {
                rolling = false;
                current.text = next.text;
                current.style.translate = new Translate(0f, 0f);
                next.style.visibility = Visibility.Hidden;
            }
        }

        /// <summary>
        /// An outlined word that can tear: two horizontal slices jump sideways
        /// and a ghost in a second colour appears beside it.
        /// </summary>
        private sealed class GlitchTitle
        {
            private const float OutlineWidth = 1.5f;
            // Oxanium: where the capitals start and where the baseline sits, in ems from the top of the line.
            private const float CapTop = 0.10f;
            private const float Baseline = 0.79f;

            public readonly VisualElement Container;
            private readonly Label main;
            private readonly Label ghost;
            private readonly VisualElement[] bands = new VisualElement[5];
            private readonly Label[] bandText = new Label[5];
            private float size;
            private float capTop;
            private float scale = 1f;
            private bool glitching;

            public GlitchTitle(NeonCityHud hud, VisualElement parent, Color color, Color ghostColor, string text)
            {
                Container = Box(parent);
                Container.usageHints = UsageHints.DynamicTransform;

                ghost = Hollow(hud, Container, ghostColor, text);
                ghost.style.position = Position.Absolute;
                ghost.style.left = 0f;
                ghost.style.top = 0f;
                ghost.style.visibility = Visibility.Hidden;

                main = Hollow(hud, Container, color, text);

                for (int i = 0; i < bands.Length; i++)
                {
                    bands[i] = Box(Container);
                    bands[i].style.position = Position.Absolute;
                    bands[i].style.left = -16f;
                    bands[i].style.right = -16f;
                    bands[i].style.overflow = Overflow.Hidden;
                    bands[i].style.visibility = Visibility.Hidden;
                    bandText[i] = Hollow(hud, bands[i], color, text);
                    bandText[i].style.position = Position.Absolute;
                    bandText[i].style.left = 16f;
                }
            }

            private static Label Hollow(NeonCityHud hud, VisualElement parent, Color color, string text)
            {
                // An invisible face with a visible outline. A face alpha of zero would skip the text.
                Label label = hud.Text(parent, hud.oxTitle, 100f, WithAlpha(color, 1f / 255f), 0f, text);
                label.style.unityTextOutlineWidth = OutlineWidth;
                label.style.unityTextOutlineColor = color;
                label.style.textShadow = new TextShadow { color = Color.clear };
                return label;
            }

            public void SetSize(float fontSize)
            {
                if (Mathf.Approximately(fontSize, size)) return;
                size = fontSize;
                ghost.style.fontSize = fontSize;
                foreach (Label label in bandText)
                    label.style.fontSize = fontSize;

                // Only capitals are set, so the block is laid out by them: the
                // room the line box leaves above and below is pulled back in.
                capTop = Mathf.Round(fontSize * CapTop);
                main.style.fontSize = fontSize;
                main.style.marginTop = -capTop;
                main.style.marginBottom = -Mathf.Round(fontSize * (1f - Baseline));
                ghost.style.top = -capTop;
            }

            public void SetScale(float value)
            {
                if (Mathf.Approximately(value, scale)) return;
                scale = value;
                Container.style.scale = new Scale(new Vector2(value, value));
            }

            /// <summary>
            /// first and second are the tops of the two slices as fractions of
            /// the height; each slice is a tenth of it.
            /// </summary>
            public void SetGlitch(bool on, float first, float second, float firstShift, float secondShift,
                                  float ghostShift)
            {
                if (on == glitching) return;
                glitching = on;
                main.style.visibility = on ? Visibility.Hidden : Visibility.Visible;
                ghost.style.visibility = on ? Visibility.Visible : Visibility.Hidden;
                foreach (VisualElement band in bands)
                    band.style.visibility = on ? Visibility.Visible : Visibility.Hidden;
                if (!on) return;

                ghost.style.translate = new Translate(ghostShift, 0f);
                float slice = 0.1f * size;
                float a = Mathf.Round(first * size);
                float b = Mathf.Round(Mathf.Min(second, Baseline - 0.11f) * size);
                SetBand(0, 0f, a, 0f);
                SetBand(1, a, a + slice, firstShift);
                SetBand(2, a + slice, b, 0f);
                SetBand(3, b, b + slice, secondShift);
                SetBand(4, b + slice, size, 0f);
            }

            private void SetBand(int index, float top, float bottom, float shift)
            {
                bands[index].style.top = top - capTop;
                bands[index].style.height = Mathf.Max(0f, bottom - top);
                bandText[index].style.top = -top;
                bandText[index].style.translate = new Translate(shift, 0f);
            }
        }

        // ---- Drawn shapes ------------------------------------------------

        /// <summary>
        /// Solid shapes with exact edges. Coordinates are snapped to device
        /// pixels, so horizontal and vertical edges are hard, and every edge
        /// carries a one-pixel coverage ramp, so slanted ones are smooth.
        /// </summary>
        private static class Shapes
        {
            public const int MaxPoints = 12;
            public static readonly Vector2[] Points = new Vector2[MaxPoints];
            private static readonly Vector2[] Inner = new Vector2[MaxPoints];
            private static readonly Vector2[] Outer = new Vector2[MaxPoints];

            /// <summary>Device pixels per panel unit for an element.</summary>
            public static float PixelsPerUnit(VisualElement element)
            {
                float pixels = element.scaledPixelsPerPoint;
                return pixels > 0.01f ? pixels : 1f;
            }

            /// <summary>Offset that moves the element's local origin onto a device pixel corner.</summary>
            public static Vector2 PixelOrigin(VisualElement element, float pixels)
            {
                Vector2 world = element.worldBound.position * pixels;
                return new Vector2(Mathf.Round(world.x) - world.x, Mathf.Round(world.y) - world.y) / pixels;
            }

            /// <summary>A length in panel units that covers a whole number of device pixels, at least one.</summary>
            public static float Snap(float units, float pixels)
            {
                return Mathf.Max(1f, Mathf.Round(units * pixels)) / pixels;
            }

            /// <summary>The same, but zero stays zero.</summary>
            public static float SnapOrZero(float units, float pixels)
            {
                return Mathf.Round(units * pixels) / pixels;
            }

            /// <summary>Moves every corner of a convex clockwise polygon inward by a distance.</summary>
            private static void Inset(Vector2[] source, int count, float distance, Vector2[] result)
            {
                for (int i = 0; i < count; i++)
                {
                    Vector2 previous = source[(i + count - 1) % count];
                    Vector2 current = source[i];
                    Vector2 next = source[(i + 1) % count];
                    Vector2 a = (current - previous).normalized;
                    Vector2 b = (next - current).normalized;
                    // Inward normals of a clockwise polygon with Y pointing down.
                    Vector2 normalA = new Vector2(-a.y, a.x);
                    Vector2 normalB = new Vector2(-b.y, b.x);
                    float scale = distance / Mathf.Max(0.25f, 1f + Vector2.Dot(normalA, normalB));
                    result[i] = current + (normalA + normalB) * scale;
                }
            }

            /// <summary>Fills the convex clockwise polygon in Points.</summary>
            public static void Fill(MeshGenerationContext context, int count, Color color, float pixels)
            {
                if (color.a <= 0f || count < 3) return;
                float half = 0.5f / pixels;
                Inset(Points, count, half, Inner);
                Inset(Points, count, -half, Outer);

                Color32 solid = color;
                Color32 clear = new Color32(solid.r, solid.g, solid.b, 0);
                MeshWriteData mesh = context.Allocate(count * 2, (count - 2) * 3 + count * 6);
                for (int i = 0; i < count; i++)
                    mesh.SetNextVertex(new Vertex { position = Position(Inner[i]), tint = solid });
                for (int i = 0; i < count; i++)
                    mesh.SetNextVertex(new Vertex { position = Position(Outer[i]), tint = clear });

                for (int i = 1; i < count - 1; i++)
                {
                    mesh.SetNextIndex(0);
                    mesh.SetNextIndex((ushort)i);
                    mesh.SetNextIndex((ushort)(i + 1));
                }
                Strip(mesh, 0, count, count);
            }

            /// <summary>Strokes the outline of the polygon in Points, on its inside.</summary>
            public static void Stroke(MeshGenerationContext context, int count, float width, Color color,
                                      float pixels)
            {
                if (color.a <= 0f || count < 3 || width <= 0f) return;
                float half = 0.5f / pixels;
                Color32 solid = color;
                Color32 clear = new Color32(solid.r, solid.g, solid.b, 0);

                // Four loops from outside to inside: clear, solid, solid, clear.
                MeshWriteData mesh = context.Allocate(count * 4, count * 18);
                Inset(Points, count, -half, Outer);
                for (int i = 0; i < count; i++)
                    mesh.SetNextVertex(new Vertex { position = Position(Outer[i]), tint = clear });
                Inset(Points, count, half, Inner);
                for (int i = 0; i < count; i++)
                    mesh.SetNextVertex(new Vertex { position = Position(Inner[i]), tint = solid });
                Inset(Points, count, width - half, Inner);
                for (int i = 0; i < count; i++)
                    mesh.SetNextVertex(new Vertex { position = Position(Inner[i]), tint = solid });
                Inset(Points, count, width + half, Inner);
                for (int i = 0; i < count; i++)
                    mesh.SetNextVertex(new Vertex { position = Position(Inner[i]), tint = clear });

                Strip(mesh, count, 0, count);
                Strip(mesh, count * 2, count, count);
                Strip(mesh, count * 3, count * 2, count);
            }

            /// <summary>Axis-aligned rectangle with hard edges. Expects snapped coordinates.</summary>
            public static void Rect(MeshGenerationContext context, float x, float y, float width, float height,
                                    Color color)
            {
                if (color.a <= 0f || width <= 0f || height <= 0f) return;
                Color32 tint = color;
                MeshWriteData mesh = context.Allocate(4, 6);
                mesh.SetNextVertex(new Vertex { position = new Vector3(x, y, Vertex.nearZ), tint = tint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x + width, y, Vertex.nearZ), tint = tint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x + width, y + height, Vertex.nearZ), tint = tint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x, y + height, Vertex.nearZ), tint = tint });
                mesh.SetNextIndex(0);
                mesh.SetNextIndex(1);
                mesh.SetNextIndex(2);
                mesh.SetNextIndex(0);
                mesh.SetNextIndex(2);
                mesh.SetNextIndex(3);
            }

            private static Vector3 Position(Vector2 point)
            {
                return new Vector3(point.x, point.y, Vertex.nearZ);
            }

            /// <summary>Joins two closed loops of equal length with quads.</summary>
            private static void Strip(MeshWriteData mesh, int inner, int outer, int count)
            {
                for (int i = 0; i < count; i++)
                {
                    int next = (i + 1) % count;
                    mesh.SetNextIndex((ushort)(outer + i));
                    mesh.SetNextIndex((ushort)(outer + next));
                    mesh.SetNextIndex((ushort)(inner + next));
                    mesh.SetNextIndex((ushort)(outer + i));
                    mesh.SetNextIndex((ushort)(inner + next));
                    mesh.SetNextIndex((ushort)(inner + i));
                }
            }
        }

        /// <summary>A backing plate with cut corners, an optional outline and an optional rail on one side.</summary>
        private sealed class Plate : VisualElement
        {
            public const int TopLeft = 1;
            public const int TopRight = 2;
            public const int BottomRight = 4;
            public const int BottomLeft = 8;
            public const int AllCorners = 15;

            public Color Under;     // a dark plate beneath a tinted fill
            public Color Fill;
            public Color Border;
            public float BorderWidth;
            public float Chamfer;
            public int Corners;
            public Color Rail;
            public float RailWidth;
            public bool RailOnRight;

            public Plate()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            public void SetFill(Color color)
            {
                if (color == Fill) return;
                Fill = color;
                MarkDirtyRepaint();
            }

            public void SetBorder(Color color)
            {
                if (color == Border) return;
                Border = color;
                MarkDirtyRepaint();
            }

            public void SetRail(Color color)
            {
                if (color == Rail) return;
                Rail = color;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                Rect box = layout;
                if (box.width < 1f || box.height < 1f) return;

                float pixels = Shapes.PixelsPerUnit(this);
                Vector2 origin = Shapes.PixelOrigin(this, pixels);
                float left = origin.x;
                float top = origin.y;
                float right = left + Shapes.Snap(box.width, pixels);
                float bottom = top + Shapes.Snap(box.height, pixels);
                float cut = Shapes.SnapOrZero(Chamfer, pixels);

                int count = 0;
                Vector2[] points = Shapes.Points;
                if ((Corners & TopLeft) != 0)
                {
                    points[count++] = new Vector2(left, top + cut);
                    points[count++] = new Vector2(left + cut, top);
                }
                else
                {
                    points[count++] = new Vector2(left, top);
                }
                if ((Corners & TopRight) != 0)
                {
                    points[count++] = new Vector2(right - cut, top);
                    points[count++] = new Vector2(right, top + cut);
                }
                else
                {
                    points[count++] = new Vector2(right, top);
                }
                if ((Corners & BottomRight) != 0)
                {
                    points[count++] = new Vector2(right, bottom - cut);
                    points[count++] = new Vector2(right - cut, bottom);
                }
                else
                {
                    points[count++] = new Vector2(right, bottom);
                }
                if ((Corners & BottomLeft) != 0)
                {
                    points[count++] = new Vector2(left + cut, bottom);
                    points[count++] = new Vector2(left, bottom - cut);
                }
                else
                {
                    points[count++] = new Vector2(left, bottom);
                }

                Shapes.Fill(context, count, Under, pixels);
                Shapes.Fill(context, count, Fill, pixels);
                if (BorderWidth > 0f)
                    Shapes.Stroke(context, count, Shapes.Snap(BorderWidth, pixels), Border, pixels);

                if (RailWidth > 0f && Rail.a > 0f)
                {
                    float width = Shapes.Snap(RailWidth, pixels);
                    bool cutTop = (Corners & (RailOnRight ? TopRight : TopLeft)) != 0;
                    bool cutBottom = (Corners & (RailOnRight ? BottomRight : BottomLeft)) != 0;
                    float railTop = top + (cutTop ? cut : 0f);
                    float railBottom = bottom - (cutBottom ? cut : 0f);
                    Shapes.Rect(context, RailOnRight ? right - width : left, railTop, width,
                                railBottom - railTop, Rail);
                }
            }
        }

        /// <summary>
        /// A meter of twenty slanted segments. Segments that come on flash
        /// white first, one after another.
        /// </summary>
        private sealed class SegmentBar : VisualElement
        {
            private const int Count = 20;
            private const float Slant = 0.364f;   // tan 20 degrees

            public float SegmentWidth;
            public float SegmentHeight;
            public float Gap;
            public bool Notches;    // marks under the 20 % and 60 % thresholds
            public bool Brackets;
            public Color Lit;
            public Color Unlit;

            private readonly float[] litAt = new float[Count];
            private int count;
            private float time;
            private float animateUntil = -1000f;

            public SegmentBar()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            public void SetLit(Color color)
            {
                if (color == Lit) return;
                Lit = color;
                MarkDirtyRepaint();
            }

            public void SetCount(int value, float now, bool animate)
            {
                value = Mathf.Clamp(value, 0, Count);
                if (value == count) return;
                for (int i = count; i < value; i++)
                    litAt[i] = animate ? now + (i - count) * SegmentStagger : -1000f;
                if (animate && value > count)
                    animateUntil = now + (value - count) * SegmentStagger + SegmentFlashTime;
                count = value;
                time = now;
                MarkDirtyRepaint();
            }

            public void Tick(float now)
            {
                if (time > animateUntil) return;
                time = now;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                float pixels = Shapes.PixelsPerUnit(this);
                Vector2 origin = Shapes.PixelOrigin(this, pixels);
                float width = Shapes.Snap(SegmentWidth, pixels);
                float height = Shapes.Snap(SegmentHeight, pixels);
                float pitch = width + Shapes.Snap(Gap, pixels);
                float slant = height * Slant;
                float line = Shapes.Snap(1f, pixels);
                float inset = Brackets ? Shapes.Snap(8f, pixels) : 0f;
                float left = origin.x + inset;
                float top = origin.y + (Brackets ? Shapes.Snap(4f, pixels) : 0f);
                Vector2[] points = Shapes.Points;

                for (int i = 0; i < Count; i++)
                {
                    Color color = Unlit;
                    if (i < count && time >= litAt[i])
                    {
                        float flash = 1f - Mathf.Clamp01((time - litAt[i]) / SegmentFlashTime);
                        color = Color.Lerp(Lit, Color.white, flash);
                    }
                    float x = left + i * pitch;
                    points[0] = new Vector2(x + slant, top);
                    points[1] = new Vector2(x + width + slant, top);
                    points[2] = new Vector2(x + width, top + height);
                    points[3] = new Vector2(x, top + height);
                    Shapes.Fill(context, 4, color, pixels);
                }

                if (Notches)
                {
                    float gap = pitch - width;
                    float notchTop = top + height + Shapes.Snap(2f, pixels);
                    float notchHeight = Shapes.Snap(3f, pixels);
                    Color notch = new Color(Unlit.r, Unlit.g, Unlit.b, Mathf.Min(1f, Unlit.a * 6f));
                    Shapes.Rect(context, left + 4f * pitch - Mathf.Round((gap + line) * 0.5f * pixels) / pixels,
                                notchTop, line, notchHeight, notch);
                    Shapes.Rect(context, left + 12f * pitch - Mathf.Round((gap + line) * 0.5f * pixels) / pixels,
                                notchTop, line, notchHeight, notch);
                }

                if (Brackets)
                {
                    float right = left + Count * pitch - (pitch - width) + slant;
                    float reach = Shapes.Snap(3f, pixels);
                    float bracketTop = origin.y;
                    float bracketBottom = top + height + Shapes.Snap(4f, pixels);
                    float bracketLeft = origin.x;
                    float bracketRight = right + inset - line;
                    Color color = new Color(Unlit.r, Unlit.g, Unlit.b, Mathf.Min(1f, Unlit.a * 14f));
                    Shapes.Rect(context, bracketLeft, bracketTop, line, bracketBottom - bracketTop, color);
                    Shapes.Rect(context, bracketLeft + line, bracketTop, reach, line, color);
                    Shapes.Rect(context, bracketLeft + line, bracketBottom - line, reach, line, color);
                    Shapes.Rect(context, bracketRight, bracketTop, line, bracketBottom - bracketTop, color);
                    Shapes.Rect(context, bracketRight - reach, bracketTop, reach, line, color);
                    Shapes.Rect(context, bracketRight - reach, bracketBottom - line, reach, line, color);
                }
            }
        }

        /// <summary>
        /// The small sign next to the suspicion label. Its shape says the same
        /// as the colour: square calm, triangle rumours, diamond reported.
        /// </summary>
        private sealed class Marker : VisualElement
        {
            public Color Tint;
            private int shape;

            public Marker()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            public void SetShape(int value)
            {
                if (value == shape) return;
                shape = value;
                MarkDirtyRepaint();
            }

            public void SetTint(Color color)
            {
                if (color == Tint) return;
                Tint = color;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                float pixels = Shapes.PixelsPerUnit(this);
                Vector2 origin = Shapes.PixelOrigin(this, pixels);
                float size = Shapes.Snap(layout.width, pixels);
                float line = Shapes.Snap(1f, pixels);
                float half = size * 0.5f;
                Vector2[] points = Shapes.Points;

                if (shape == 0)
                {
                    points[0] = origin;
                    points[1] = origin + new Vector2(size, 0f);
                    points[2] = origin + new Vector2(size, size);
                    points[3] = origin + new Vector2(0f, size);
                    Shapes.Stroke(context, 4, line, Tint, pixels);
                }
                else if (shape == 1)
                {
                    points[0] = origin + new Vector2(half, 0f);
                    points[1] = origin + new Vector2(size + line, size);
                    points[2] = origin + new Vector2(-line, size);
                    Shapes.Stroke(context, 3, line * 1.25f, Tint, pixels);
                }
                else
                {
                    points[0] = origin + new Vector2(half, -line);
                    points[1] = origin + new Vector2(size + line, half);
                    points[2] = origin + new Vector2(half, size + line);
                    points[3] = origin + new Vector2(-line, half);
                    Shapes.Stroke(context, 4, line * 1.25f, Tint, pixels);
                }
            }
        }

        /// <summary>The dot in the watcher pill: a ring while unseen, solid while watched.</summary>
        private sealed class Dot : VisualElement
        {
            public Color Tint;
            private bool solid;

            public Dot()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            public void SetTint(Color color, bool filled)
            {
                if (color == Tint && filled == solid) return;
                Tint = color;
                solid = filled;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                float pixels = Shapes.PixelsPerUnit(this);
                Vector2 origin = Shapes.PixelOrigin(this, pixels);
                float size = Shapes.Snap(layout.width, pixels);
                float corner = size * 0.29f;
                Vector2[] points = Shapes.Points;
                points[0] = origin + new Vector2(corner, 0f);
                points[1] = origin + new Vector2(size - corner, 0f);
                points[2] = origin + new Vector2(size, corner);
                points[3] = origin + new Vector2(size, size - corner);
                points[4] = origin + new Vector2(size - corner, size);
                points[5] = origin + new Vector2(corner, size);
                points[6] = origin + new Vector2(0f, size - corner);
                points[7] = origin + new Vector2(0f, corner);
                if (solid)
                    Shapes.Fill(context, 8, Tint, pixels);
                else
                    Shapes.Stroke(context, 8, Shapes.Snap(1f, pixels), Tint, pixels);
            }
        }

        /// <summary>A centre dot and four ticks, each with a dark edge so it shows on any background.</summary>
        private sealed class Crosshair : VisualElement
        {
            public Color Tint;
            private float gap = 9f;

            public Crosshair()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            public void Set(float tickGap, Color color)
            {
                if (Mathf.Abs(tickGap - gap) < 0.01f && color == Tint) return;
                gap = tickGap;
                Tint = color;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                float pixels = Shapes.PixelsPerUnit(this);
                Vector2 origin = Shapes.PixelOrigin(this, pixels);
                float line = Shapes.Snap(1f, pixels);
                float dot = Shapes.Snap(3f, pixels);
                float length = Shapes.Snap(9f, pixels);
                // The dot sits on whole pixels; the ticks line up with its middle.
                float dotLeft = origin.x + Mathf.Round((layout.width - dot) * 0.5f * pixels) / pixels;
                float dotTop = origin.y + Mathf.Round((layout.height - dot) * 0.5f * pixels) / pixels;
                float lineLeft = dotLeft + Mathf.Round((dot - line) * 0.5f * pixels) / pixels;
                float lineTop = dotTop + Mathf.Round((dot - line) * 0.5f * pixels) / pixels;
                float centreX = dotLeft + dot * 0.5f;
                float centreY = dotTop + dot * 0.5f;

                Color halo = new Color(0f, 0f, 0f, DarkAlpha(0.6f) * Tint.a / Mathf.Max(Tint.a, 0.45f));
                for (int pass = 0; pass < 2; pass++)
                {
                    float grow = pass == 0 ? 1f / pixels : 0f;
                    Color color = pass == 0 ? halo : Tint;
                    Bar(context, dotLeft, dotTop, dot, dot, grow, color, pixels);
                    Bar(context, centreX - gap - length, lineTop, length, line, grow, color, pixels);
                    Bar(context, centreX + gap, lineTop, length, line, grow, color, pixels);
                    Bar(context, lineLeft, centreY - gap - length, line, length, grow, color, pixels);
                    Bar(context, lineLeft, centreY + gap, line, length, grow, color, pixels);
                }
            }

            private static void Bar(MeshGenerationContext context, float x, float y, float width, float height,
                                    float grow, Color color, float pixels)
            {
                Vector2[] points = Shapes.Points;
                points[0] = new Vector2(x - grow, y - grow);
                points[1] = new Vector2(x + width + grow, y - grow);
                points[2] = new Vector2(x + width + grow, y + height + grow);
                points[3] = new Vector2(x - grow, y + height + grow);
                Shapes.Fill(context, 4, color, pixels);
            }
        }

        /// <summary>
        /// Black that fades evenly from nothing at the top to BottomAlpha, a
        /// design alpha, at the bottom.
        /// </summary>
        private sealed class GradientScrim : VisualElement
        {
            public float BottomAlpha;

            public GradientScrim()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                Rect box = layout;
                if (box.width < 1f || box.height < 1f) return;

                // An even ramp on the display is a curve in the linear light the
                // panel blends in, so it takes several rows of vertices to follow it.
                const int rows = 9;
                MeshWriteData mesh = context.Allocate(rows * 2, (rows - 1) * 6);
                for (int i = 0; i < rows; i++)
                {
                    float t = i / (float)(rows - 1);
                    Color32 tint = new Color(0f, 0f, 0f, DarkAlpha(BottomAlpha * t));
                    float y = box.height * t;
                    mesh.SetNextVertex(new Vertex { position = new Vector3(0f, y, Vertex.nearZ), tint = tint });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(box.width, y, Vertex.nearZ), tint = tint });
                }
                for (int i = 0; i < rows - 1; i++)
                {
                    int a = i * 2;
                    mesh.SetNextIndex((ushort)a);
                    mesh.SetNextIndex((ushort)(a + 1));
                    mesh.SetNextIndex((ushort)(a + 3));
                    mesh.SetNextIndex((ushort)a);
                    mesh.SetNextIndex((ushort)(a + 3));
                    mesh.SetNextIndex((ushort)(a + 2));
                }
            }
        }

        /// <summary>Faint horizontal lines, one device pixel every third row.</summary>
        private sealed class Scanlines : VisualElement
        {
            public Color Tint;

            public Scanlines()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                Rect box = layout;
                float pixels = Shapes.PixelsPerUnit(this);
                Vector2 origin = Shapes.PixelOrigin(this, pixels);
                float line = 1f / pixels;
                float pitch = Mathf.Max(3f, Mathf.Round(3f * pixels)) / pixels;
                int count = Mathf.Min(Mathf.FloorToInt(box.height / pitch), 2000);
                if (count <= 0 || box.width < 1f || Tint.a <= 0f) return;

                Color32 tint = Tint;
                float right = origin.x + Shapes.Snap(box.width, pixels);
                MeshWriteData mesh = context.Allocate(count * 4, count * 6);
                for (int i = 0; i < count; i++)
                {
                    float y = origin.y + i * pitch;
                    mesh.SetNextVertex(new Vertex { position = new Vector3(origin.x, y, Vertex.nearZ), tint = tint });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(right, y, Vertex.nearZ), tint = tint });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(right, y + line, Vertex.nearZ), tint = tint });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(origin.x, y + line, Vertex.nearZ), tint = tint });
                    int a = i * 4;
                    mesh.SetNextIndex((ushort)a);
                    mesh.SetNextIndex((ushort)(a + 1));
                    mesh.SetNextIndex((ushort)(a + 2));
                    mesh.SetNextIndex((ushort)a);
                    mesh.SetNextIndex((ushort)(a + 2));
                    mesh.SetNextIndex((ushort)(a + 3));
                }
            }
        }
    }
}
