using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace UTTT.EditorTools {

    /// <summary>
    /// Rebuilds the one scene and the UI settings from code, and makes the WebGL build.
    /// Everything visual is created at runtime by GameApp, so the scene only holds a camera and
    /// the app object; regenerating it is safe.
    ///   Unity -batchmode -executeMethod UTTT.EditorTools.ProjectSetup.Setup
    ///   Unity -batchmode -executeMethod UTTT.EditorTools.ProjectSetup.BuildWebGL
    /// </summary>
    public static class ProjectSetup {

        private const string Root = "Assets/_Project";
        private const string ScenePath = Root + "/Main.unity";
        private const string ThemePath = Root + "/UI/RuntimeTheme.tss";
        private const string PanelPath = Root + "/UI/PanelSettings.asset";
        private const string BuildDir = "Builds/WebGL";

        [MenuItem("UTTT/Rebuild scene and UI settings")]
        public static void Setup() {
            if (!File.Exists(ThemePath)) {
                File.WriteAllText(ThemePath, "@import url(\"unity-theme://default\");\nVisualElement {}\n");
                AssetDatabase.ImportAsset(ThemePath);
            }

            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if (panel == null) {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, PanelPath);
            }
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1000, 1000);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            panel.clearColor = true;
            panel.colorClearValue = new Color32(16, 18, 27, 255);
            EditorUtility.SetDirty(panel);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var cameraGo = new GameObject("Main Camera");
            var camera = cameraGo.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(16, 18, 27, 255);
            camera.orthographic = true;
            cameraGo.tag = "MainCamera";

            var app = new GameObject("GameApp");
            var document = app.AddComponent<UIDocument>();
            document.panelSettings = panel;
            var gameApp = app.AddComponent<GameApp>();
            var so = new SerializedObject(gameApp);
            so.FindProperty("styleSheet").objectReferenceValue = AssetDatabase.LoadAssetAtPath<StyleSheet>(Root + "/UI/Game.uss");
            so.FindProperty("crossTexture").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Cross.png");
            so.FindProperty("circleTexture").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Circle.png");
            so.FindProperty("placeSfx").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/PlacingObject.wav");
            so.FindProperty("winSfx").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/Win.wav");
            so.FindProperty("loseSfx").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/Lose.mp3");
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            ConfigurePlayer();
            AssetDatabase.SaveAssets();
            Debug.Log("[UTTT] Setup done: " + ScenePath);
        }

        private static void ConfigurePlayer() {
            PlayerSettings.companyName = "Nikolas Raposo";
            PlayerSettings.productName = "Ultimate Tic-Tac-Toe Online";
            PlayerSettings.runInBackground = true;
            PlayerSettings.WebGL.template = "PROJECT:Responsive";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            // Lets the build run from any static host, even one that doesn't send Content-Encoding: br.
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.nameFilesAsHashes = false;
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Low);
            PlayerSettings.stripEngineCode = true;
        }

        [MenuItem("UTTT/Build WebGL")]
        public static void BuildWebGL() {
            ConfigurePlayer();
            var options = new BuildPlayerOptions {
                scenes = new[] { ScenePath },
                locationPathName = BuildDir,
                target = BuildTarget.WebGL,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[UTTT] WebGL build {report.summary.result}: {report.summary.totalSize / (1024f * 1024f):0.0} MB, {report.summary.totalErrors} errors");
            if (Application.isBatchMode && report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }
    }
}
