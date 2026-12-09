using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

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

            NeonCityConfig config = AssetDatabase.LoadAssetAtPath<NeonCityConfig>(ConfigPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<NeonCityConfig>();
                AssetDatabase.CreateAsset(config, ConfigPath);
            }

            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject bootstrapObject = new GameObject("NeonCity Bootstrap");
            NeonCityBootstrap bootstrap = bootstrapObject.AddComponent<NeonCityBootstrap>();

            SerializedObject serializedBootstrap = new SerializedObject(bootstrap);
            serializedBootstrap.FindProperty("config").objectReferenceValue = config;
            serializedBootstrap.FindProperty("outlineShader").objectReferenceValue =
                Shader.Find("NeonCity/OutlineBox");
            serializedBootstrap.FindProperty("groundShader").objectReferenceValue =
                Shader.Find("NeonCity/Ground");
            serializedBootstrap.FindProperty("propShader").objectReferenceValue =
                Shader.Find("NeonCity/Prop");
            serializedBootstrap.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            AddSceneToBuildSettings(ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"Neon City scene built at {ScenePath}. Press Play.");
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
                pipeline.supportsHDR = true;
                AssetDatabase.CreateAsset(pipeline, PipelinePath);
            }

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
