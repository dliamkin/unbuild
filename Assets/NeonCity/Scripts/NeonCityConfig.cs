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

        [Header("Player")]
        [Range(0.1f, 15f)] public float WalkSpeed = 4.6f;
        [Range(1f, 20f)] public float RunSpeed = 8f;
        [Range(0.0001f, 0.01f)] public float LookSensitivity = 0.0023f;
        [Range(1f, 12f)] public float TakeReach = 5.5f;
        [Range(0.05f, 1f)] public float TakeCooldown = 0.22f;

        [Header("Display")]
        public bool ShowTool = true;
        public bool ShowHud = true;
        public PaletteMode Palette = PaletteMode.Spectrum;
    }

    public enum PaletteMode
    {
        Spectrum,
        MagentaHaze,
        Acid
    }
}
