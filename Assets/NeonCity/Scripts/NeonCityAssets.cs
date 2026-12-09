using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace NeonCity
{
    /// <summary>Unity layer numbers the city uses. No named layers are needed.</summary>
    public static class NeonLayers
    {
        /// <summary>
        /// Drawn for the player only. The street reflection skips this layer, so
        /// the ground itself, the rain, the first-person tool and screen-space
        /// effects go here.
        /// </summary>
        public const int PlayerViewOnly = 30;
    }

    /// <summary>
    /// Shaders and fonts the city is built from. Tools > Neon City > Build Scene
    /// assigns them so they are included in player builds. In the Editor anything
    /// left empty is looked up by name instead.
    /// </summary>
    [Serializable]
    public sealed class NeonCityAssets
    {
        public const string FontFolder = "Assets/NeonCity/Fonts/";

        public Shader OutlineShader;
        public Shader GroundShader;
        public Shader PropShader;
        public Shader SkyShader;
        public Shader RainShader;
        public Shader SignShader;
        public Shader DematerializeShader;
        public Shader HudCompositeShader;

        public Font OxaniumLight;
        public Font OxaniumRegular;
        public Font OxaniumMedium;
        public Font OxaniumSemiBold;
        public Font MonoRegular;
        public Font MonoMedium;

        /// <summary>Optional. A panel created at run time is used when this is empty.</summary>
        public PanelSettings HudPanel;

        public void ResolveMissing()
        {
            OutlineShader = FindShader(OutlineShader, "NeonCity/OutlineBox");
            GroundShader = FindShader(GroundShader, "NeonCity/Ground");
            PropShader = FindShader(PropShader, "NeonCity/Prop");
            SkyShader = FindShader(SkyShader, "NeonCity/Sky");
            RainShader = FindShader(RainShader, "NeonCity/Rain");
            SignShader = FindShader(SignShader, "NeonCity/Sign");
            DematerializeShader = FindShader(DematerializeShader, "NeonCity/Dematerialize");
            HudCompositeShader = FindShader(HudCompositeShader, "NeonCity/HudComposite");

            OxaniumLight = FindFont(OxaniumLight, "Oxanium-Light.ttf");
            OxaniumRegular = FindFont(OxaniumRegular, "Oxanium-Regular.ttf");
            OxaniumMedium = FindFont(OxaniumMedium, "Oxanium-Medium.ttf");
            OxaniumSemiBold = FindFont(OxaniumSemiBold, "Oxanium-SemiBold.ttf");
            MonoRegular = FindFont(MonoRegular, "JetBrainsMono-Regular.ttf");
            MonoMedium = FindFont(MonoMedium, "JetBrainsMono-Medium.ttf");
        }

        private static Shader FindShader(Shader assigned, string shaderName)
        {
            return assigned != null ? assigned : Shader.Find(shaderName);
        }

        private static Font FindFont(Font assigned, string fileName)
        {
            if (assigned != null) return assigned;
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(FontFolder + fileName);
#else
            return null;
#endif
        }
    }
}
