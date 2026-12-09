using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace NeonCity.Editor
{
    public static class NeonCitySceneBuilder
    {
        private const string RootFolder = "Assets/NeonCity";
        private const string SettingsFolder = RootFolder + "/Settings";
        private const string ScenesFolder = RootFolder + "/Scenes";
        private const string ScenePath = ScenesFolder + "/NeonCity.unity";
        private const string ConfigPath = RootFolder + "/NeonCityConfig.asset";
        private const string PipelinePath = SettingsFolder + "/NeonCityURP.asset";
        private const string RendererPath = SettingsFolder + "/NeonCityURP_Renderer.asset";
        private const string HudPanelPath = RootFolder + "/UI/NeonHudPanel.asset";
        private const string HudThemePath = RootFolder + "/UI/NeonHudTheme.tss";
        private const string PostProcessDataPath =
            "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";

        [MenuItem("Tools/Neon City/Build Scene")]
        public static void BuildScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("Neon City: stop Play mode before running Build Scene.");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            EnsureFolder("Assets", "NeonCity");
            EnsureFolder(RootFolder, "Settings");
            EnsureFolder(RootFolder, "Scenes");

            ConfigureRendering();

            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Loaded only now: creating a scene unloads every asset that nothing
            // refers to, which would leave the bootstrap without its settings.
            NeonCityConfig config = AssetDatabase.LoadAssetAtPath<NeonCityConfig>(ConfigPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<NeonCityConfig>();
                AssetDatabase.CreateAsset(config, ConfigPath);
            }

            GameObject bootstrapObject = new GameObject("NeonCity Bootstrap");
            NeonCityBootstrap bootstrap = bootstrapObject.AddComponent<NeonCityBootstrap>();

            SerializedObject serializedBootstrap = new SerializedObject(bootstrap);
            serializedBootstrap.FindProperty("config").objectReferenceValue = config;
            SerializedProperty assets = serializedBootstrap.FindProperty("assets");
            AssignShader(assets, "OutlineShader", "NeonCity/OutlineBox");
            AssignShader(assets, "GroundShader", "NeonCity/Ground");
            AssignShader(assets, "PropShader", "NeonCity/Prop");
            AssignShader(assets, "SkyShader", "NeonCity/Sky");
            AssignShader(assets, "RainShader", "NeonCity/Rain");
            AssignShader(assets, "SignShader", "NeonCity/Sign");
            AssignShader(assets, "DematerializeShader", "NeonCity/Dematerialize");
            AssignShader(assets, "HudCompositeShader", "NeonCity/HudComposite");
            AssignFont(assets, "OxaniumLight", "Oxanium-Light.ttf");
            AssignFont(assets, "OxaniumRegular", "Oxanium-Regular.ttf");
            AssignFont(assets, "OxaniumMedium", "Oxanium-Medium.ttf");
            AssignFont(assets, "OxaniumSemiBold", "Oxanium-SemiBold.ttf");
            AssignFont(assets, "MonoRegular", "JetBrainsMono-Regular.ttf");
            AssignFont(assets, "MonoMedium", "JetBrainsMono-Medium.ttf");
            assets.FindPropertyRelative("HudPanel").objectReferenceValue = EnsureHudPanel();
            serializedBootstrap.ApplyModifiedPropertiesWithoutUndo();

            // Writes any settings added since the asset was created.
            EditorUtility.SetDirty(config);

            EditorSceneManager.SaveScene(scene, ScenePath);
            AddSceneToBuildSettings(ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"Neon City scene built at {ScenePath}. Press Play.");
        }

        private static void AssignShader(SerializedProperty assets, string field, string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
                Debug.LogWarning($"Neon City: shader '{shaderName}' was not found.");
            assets.FindPropertyRelative(field).objectReferenceValue = shader;
        }

        private static void AssignFont(SerializedProperty assets, string field, string fileName)
        {
            Font font = AssetDatabase.LoadAssetAtPath<Font>(NeonCityAssets.FontFolder + fileName);
            if (font == null)
                Debug.LogWarning($"Neon City: font '{fileName}' was not found. The HUD will " +
                                 "fall back to a system font.");
            assets.FindPropertyRelative(field).objectReferenceValue = font;
        }

        /// <summary>
        /// A panel asset for the HUD. Having one in the build makes Unity
        /// include the UI Toolkit shaders and text resources the HUD needs.
        /// </summary>
        private static PanelSettings EnsureHudPanel()
        {
            EnsureFolder(RootFolder, "UI");
            if (!File.Exists(HudThemePath))
            {
                File.WriteAllText(HudThemePath, "@import url(\"unity-theme://default\");\n");
                AssetDatabase.ImportAsset(HudThemePath);
            }

            PanelSettings panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(HudPanelPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, HudPanelPath);
            }
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(HudThemePath);
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1920, 1080);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 1f;
            panel.clearColor = true;
            panel.colorClearValue = Color.clear;
            EditorUtility.SetDirty(panel);
            return panel;
        }

        /// <summary>
        /// Creates a URP asset with a saved renderer and makes it the active
        /// pipeline. The design is authored in linear HDR, so the project colour
        /// space is switched to Linear too.
        /// </summary>
        private static void ConfigureRendering()
        {
            UniversalRenderPipelineAsset pipeline =
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (pipeline == null)
            {
                // The renderer has to be an asset of its own. A renderer that only
                // lives in memory is lost on the next domain reload, leaving the
                // pipeline with nothing to draw with.
                UniversalRendererData rendererData =
                    AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
                if (rendererData == null)
                {
                    rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                    rendererData.postProcessData =
                        AssetDatabase.LoadAssetAtPath<PostProcessData>(PostProcessDataPath);
                    AssetDatabase.CreateAsset(rendererData, RendererPath);
                    ResourceReloader.ReloadAllNullIn(
                        rendererData, UniversalRenderPipelineAsset.packagePath);
                    EditorUtility.SetDirty(rendererData);
                }

                pipeline = UniversalRenderPipelineAsset.Create(rendererData);
                AssetDatabase.CreateAsset(pipeline, PipelinePath);
            }

            // Neon far above 1.0 needs HDR grading, and the dark haze gradients
            // band in the default 32-bit HDR buffer.
            pipeline.supportsHDR = true;
            pipeline.colorGradingMode = ColorGradingMode.HighDynamicRange;
            pipeline.hdrColorBufferPrecision = HDRColorBufferPrecision._64Bits;
            pipeline.msaaSampleCount = 1;
            EditorUtility.SetDirty(pipeline);

            GraphicsSettings.defaultRenderPipeline = pipeline;
            // A per-quality pipeline would override the default one.
            QualitySettings.renderPipeline = null;

            if (PlayerSettings.colorSpace != ColorSpace.Linear)
                PlayerSettings.colorSpace = ColorSpace.Linear;
        }

        private static void AddSceneToBuildSettings(string scenePath)
        {
            List<EditorBuildSettingsScene> scenes =
                new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            foreach (EditorBuildSettingsScene existing in scenes)
            {
                if (existing.path == scenePath) return;
            }
            scenes.Insert(0, new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name))
                AssetDatabase.CreateFolder(parent, name);
        }
    }
}
