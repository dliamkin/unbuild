using UnityEngine;

namespace NeonCity
{
    [CreateAssetMenu(menuName = "Neon City/Configuration", fileName = "NeonCityConfig")]
    public sealed class NeonCityConfig : ScriptableObject
    {
        [Header("Glow")]
        [Range(6f, 30f)] public float GlowRange = 16f;
        [Range(0f, 0.5f)] public float DistantFloor = 0.14f;
        [Range(0f, 2.5f)] public float Bloom = 1f;
        [Tooltip("Brightness of every neon line. Lines above 1 pick up bloom.")]
        [Range(0.5f, 4f)] public float NeonGain = 1.6f;

        [Header("World")]
        public float BlockPitch = 60f;
        public float StreetWidth = 16f;
        public float BlockSize = 44f;
        public float BrickWidth = 2f;
        public float BrickHeight = 1f;
        public float BrickDepth = 1f;
        public float EyeHeight = 1.7f;

        [Header("Rendering")]
        [Range(0.001f, 0.1f)] public float LineWidth = 0.02f;
        [Range(0.5f, 2f)] public float PixelMin = 0.8f;
        [Range(1f, 4f)] public float PixelMax = 2f;
        [Range(6f, 8f)] public float BeltSpacing = 8f;

        [Header("Surfaces")]
        [Tooltip("How strongly walls, street and props pick up light. 0 gives the original pure black look.")]
        [Range(0f, 2f)] public float SurfaceLight = 1f;
        [Tooltip("Brightness of the lit glass bricks that read as windows.")]
        [Range(0f, 3f)] public float WindowGlow = 1f;
        [Tooltip("What shows where a brick was taken: the frame at street level, rooms above it. Off leaves the back of a hole dark.")]
        public bool Interiors = true;
        [Tooltip("Coloured light from signs, strobes and the take effect on nearby surfaces.")]
        public bool LocalLights = true;
        [Range(20f, 150f)] public float LightViewDistance = 70f;

        [Header("Atmosphere")]
        public bool Rain = true;
        [Range(0f, 1f)] public float RainIntensity = 0.7f;
        [Tooltip("0 is dry asphalt, 1 is soaked with standing puddles.")]
        [Range(0f, 1f)] public float Wetness = 1f;
        [Range(0f, 3f)] public float FogDensity = 1f;
        [Range(0f, 3f)] public float SkyGlow = 1f;

        [Header("Reflections")]
        public bool Reflections = true;
        [Tooltip("Resolution of the street reflection relative to the screen.")]
        [Range(0.25f, 1f)] public float ReflectionScale = 0.5f;
        [Range(0f, 2f)] public float ReflectionStrength = 1f;

        [Header("City dressing")]
        public bool Signs = true;
        [Range(0f, 2f)] public float SignDensity = 1f;
        [Range(0f, 3f)] public float SignBrightness = 1f;
        public bool Beacons = true;
        public bool Traffic = true;

        [Header("Take effect")]
        public bool TakeEffect = true;
        [Range(0.2f, 1.2f)] public float TakeEffectDuration = 0.55f;

        [Header("Post-processing")]
        [Range(0f, 1f)] public float FilmGrain = 0.18f;
        [Range(0f, 1f)] public float ChromaticAberration = 0.06f;
        [Range(0f, 1f)] public float Vignette = 0.26f;
        public bool AntiAliasing = true;

        [Header("Player")]
        [Range(0.1f, 15f)] public float WalkSpeed = 4.6f;
        [Range(1f, 20f)] public float RunSpeed = 8f;
        [Tooltip("How high Space lifts the view, in metres. 0 turns jumping off.")]
        [Range(0f, 2f)] public float JumpHeight = 1f;
        [Range(0.0001f, 0.01f)] public float LookSensitivity = 0.0023f;
        [Range(1f, 12f)] public float TakeReach = 5.5f;
        [Range(0.05f, 1f)] public float TakeCooldown = 0.22f;
        [Tooltip("Metres a second up and down the ladder. Shift is half as fast again.")]
        [Range(0.5f, 8f)] public float ClimbSpeed = 2.4f;

        [Header("Economy")]
        [Tooltip("Bricks the bag holds. A full bag has to be sold before the next take.")]
        [Range(1, 500)] public int BagCapacity = 24;
        [Tooltip("Credits a kiosk pays for a brick of each palette colour, the most common colour first.")]
        public int[] BrickValues = { 1, 1, 2, 3, 4, 6 };
        [Tooltip("Bricks from higher up pay more: every full band of this many metres adds a brick's value once more. 0 turns that off.")]
        [Range(0f, 50f)] public float HeightBand = 10f;
        [Tooltip("A bust costs the bricks in the bag. Credits are kept.")]
        public bool BustTakesBag = true;
        [Tooltip("One kiosk stands in every square of this many blocks a side.")]
        [Range(1, 5)] public int KioskSpacing = 3;

        [Header("Upgrades")]
        [Tooltip("Bag sizes a kiosk sells, smallest first, and what each costs. Bag Capacity is what the game starts with.")]
        public NeonUpgradeStep[] BagUpgrades =
        {
            new NeonUpgradeStep(32f, 60), new NeonUpgradeStep(48f, 150), new NeonUpgradeStep(64f, 320),
            new NeonUpgradeStep(96f, 700), new NeonUpgradeStep(128f, 1500), new NeonUpgradeStep(192f, 3200),
            new NeonUpgradeStep(256f, 7000)
        };
        [Tooltip("Seconds between takes after each scanner upgrade. Take Cooldown is what the game starts with.")]
        public NeonUpgradeStep[] ScannerUpgrades =
        {
            new NeonUpgradeStep(0.19f, 80), new NeonUpgradeStep(0.16f, 220), new NeonUpgradeStep(0.13f, 600),
            new NeonUpgradeStep(0.11f, 1600), new NeonUpgradeStep(0.09f, 4200)
        };
        [Tooltip("Reach in metres after each upgrade. Take Reach is what the game starts with.")]
        public NeonUpgradeStep[] ReachUpgrades =
        {
            new NeonUpgradeStep(6.5f, 100), new NeonUpgradeStep(7.5f, 280), new NeonUpgradeStep(8.5f, 750),
            new NeonUpgradeStep(10f, 2000), new NeonUpgradeStep(12f, 5000)
        };
        [Tooltip("Suspicion an unseen take raises after each silencer upgrade. Take Suspicion is what the game starts with.")]
        public NeonUpgradeStep[] SilencerUpgrades =
        {
            new NeonUpgradeStep(1.6f, 120), new NeonUpgradeStep(1.3f, 320), new NeonUpgradeStep(1f, 850),
            new NeonUpgradeStep(0.8f, 2200), new NeonUpgradeStep(0.6f, 5500)
        };
        [Tooltip("How high each ladder a kiosk sells goes, in metres, and what it costs. The game starts without one.")]
        public NeonUpgradeStep[] LadderUpgrades =
        {
            new NeonUpgradeStep(4f, 150), new NeonUpgradeStep(7f, 400), new NeonUpgradeStep(11f, 1000),
            new NeonUpgradeStep(16f, 2500), new NeonUpgradeStep(22f, 6000), new NeonUpgradeStep(30f, 14000)
        };

        [Header("Saving")]
        [Tooltip("Keep credits, the bag and every taken brick from one session to the next. Off, a session starts from nothing and leaves the saved game alone.")]
        public bool SaveProgress = true;

        [Header("Patrol")]
        [Tooltip("Suspicion a take raises when nobody sees it.")]
        [Range(0f, 10f)] public float TakeSuspicion = 2f;
        [Tooltip("How fast officers run, as a multiple of the player's run speed.")]
        [Range(0.8f, 1.5f)] public float OfficerSpeed = 1.1f;
        [Tooltip("Seconds the patrol can still follow your trail after losing sight of you.")]
        [Range(0f, 20f)] public float TrailMemory = 8f;
        [Tooltip("Dumpsters in the alleys to hide in.")]
        public bool Dumpsters = true;

        [Header("Display")]
        public bool ShowTool = true;
        public bool ShowHud = true;
        [Tooltip("How much the HUD blooms. 0 draws it flat.")]
        [Range(0f, 3f)] public float HudGlow = 1f;
        [Tooltip("Size of the HUD. 1 fits a 1080p screen and follows the screen height.")]
        [Range(0.75f, 1.5f)] public float HudScale = 1f;
        [Tooltip("Seconds an item you can afford takes to turn once in a kiosk's shop.")]
        [Range(0.5f, 6f)] public float ShopSpinTime = 1.6f;
        public PaletteMode Palette = PaletteMode.Spectrum;
    }

    /// <summary>One level of an upgrade: what it gives and what it costs.</summary>
    [System.Serializable]
    public struct NeonUpgradeStep
    {
        public float Value;
        public int Price;

        public NeonUpgradeStep(float value, int price)
        {
            Value = value;
            Price = price;
        }
    }

    public enum PaletteMode
    {
        Spectrum,
        MagentaHaze,
        Acid
    }
}
