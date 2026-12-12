using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace JumpMeow.EditorTools
{
    /// <summary>
    /// 生成 IDE 场景（Assets/Scenes/IDE.unity）。
    ///
    /// IDE 用 UI Toolkit，场景里其实很空：一个 PanelRenderer + 一个 JumpMeowIdeApp，
    /// 并实例化 Camera 预制体用于屏幕渲染。
    /// 界面全部由代码在运行时搭出来（见 JumpMeowIdeApp），这样改版式不用动场景。
    ///
    /// 用法：菜单 JumpMeow -> 重建 IDE 场景
    /// </summary>
    public static class SetupIdeBuilder
    {
        public const string ScenePath = "Assets/Scenes/IDE.unity";
        public const string PanelSettingsPath = "Assets/IDEAssets/PanelSettings.asset";
        public const string CameraPrefabPath = "Assets/IDEAssets/Camera.prefab";
        public const string ThemePath = "Assets/IDETheme.tss";
        public const string BackgroundPath = "Assets/Resources/IDE/Background.png";

        [MenuItem("JumpMeow/重建 IDE 场景")]
        public static void Build()
        {
            bool ok = BuildInternal();
            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
            else if (!ok)
                EditorUtility.DisplayDialog("JumpMeow", "IDE 场景构建失败，详见 Console。", "好");
        }

        public static bool BuildInternal()
        {
            try
            {
                PanelSettings panel = LoadOrCreatePanelSettings();
                if (panel == null)
                {
                    Debug.LogError("[SetupIdeBuilder] PanelSettings 建不出来。");
                    return false;
                }

                GameObject cameraPrefab = LoadOrCreateCameraPrefab();
                if (cameraPrefab == null)
                {
                    Debug.LogError("[SetupIdeBuilder] Camera 预制体建不出来。");
                    return false;
                }

                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                {
                    Debug.LogError("[SetupIdeBuilder] 打不开场景：" + ScenePath);
                    return false;
                }

                // 清掉旧对象
                foreach (GameObject root in UnityEngine.SceneManagement.SceneManager
                             .GetActiveScene().GetRootGameObjects())
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }

                // 根对象
                // 注意：UIDocument 在 Unity 6000.7 起已废弃，新项目要用 PanelRenderer。
                var rootGo = new GameObject("JumpMeowIDE");
                var renderer = rootGo.AddComponent<PanelRenderer>();
                renderer.panelSettings = panel;

                var app = rootGo.AddComponent<JumpMeow.Ide.JumpMeowIdeApp>();
                app.panelRenderer = renderer;

                var cameraInstance = PrefabUtility.InstantiatePrefab(cameraPrefab, scene) as GameObject;
                if (cameraInstance == null)
                {
                    Debug.LogError("[SetupIdeBuilder] Camera 预制体实例化失败。");
                    return false;
                }

                var bg = AssetDatabase.LoadAssetAtPath<Texture2D>(BackgroundPath);
                if (bg != null)
                    app.background = bg;

                EditorUtility.SetDirty(app);
                EditorUtility.SetDirty(renderer);

                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene))
                {
                    Debug.LogError("[SetupIdeBuilder] 保存场景失败。");
                    return false;
                }

                Debug.Log("[SetupIdeBuilder] IDE 场景构建完成：" + ScenePath);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[SetupIdeBuilder] 构建异常：" + e);
                return false;
            }
        }

        private static PanelSettings LoadOrCreatePanelSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (settings == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(PanelSettingsPath)));

                settings = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(settings, PanelSettingsPath);
                AssetDatabase.SaveAssets();
            }

            // 主题
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if (theme != null)
            {
                settings.themeStyleSheet = theme;
            }
            else
            {
                Debug.LogWarning("[SetupIdeBuilder] 找不到 " + ThemePath + "，界面会没有主题样式。");
            }

            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1280, 800);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0.5f;
            settings.sortingOrder = 10;
            settings.renderMode = PanelRenderMode.ScreenSpaceOverlay;
            settings.targetTexture = null;

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            return settings;
        }

        private static GameObject LoadOrCreateCameraPrefab()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CameraPrefabPath);
            if (prefab != null)
                return prefab;

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(CameraPrefabPath)));

            var cameraGo = new GameObject("Camera");
            cameraGo.AddComponent<Camera>();
            cameraGo.AddComponent<AudioListener>();
            cameraGo.AddComponent<UniversalAdditionalCameraData>();

            try
            {
                prefab = PrefabUtility.SaveAsPrefabAsset(
                    cameraGo,
                    CameraPrefabPath,
                    out bool success
                );
                if (!success || prefab == null)
                {
                    Debug.LogError("[SetupIdeBuilder] 保存 Camera 预制体失败：" + CameraPrefabPath);
                    return null;
                }

                AssetDatabase.SaveAssets();
                return prefab;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraGo);
            }
        }
    }
}
