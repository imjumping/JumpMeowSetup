using System;
using System.Collections.Generic;
using System.IO;
using JumpMeow;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace JumpMeow.EditorTools
{
    /// <summary>
    /// 让"开着的 Unity 编辑器"也能被命令行驱动。
    ///
    /// 用法：在 Temp/jumpmeow_task.txt 里写下任务，编辑器会在下一次资源刷新时自动执行，
    /// 结果写到 Temp/jumpmeow_result.txt。
    ///
    /// 任务格式（每行一个键值对）：
    ///   task: scene              构建安装向导场景
    ///   task: player:windows     构建 Windows 安装器
    ///   task: player:linux       构建 Linux 安装器
    ///   task: package            打包安装包
    ///   source: ...  output: ...  appName: ...  version: ...  publisher: ...
    ///   appExe: ...  installPath: ...  setupMaxPages: ...  license: ...
    ///
    /// 这样就不用关掉正在开着的编辑器去跑 -executeMethod。
    /// </summary>
    [InitializeOnLoad]
    public static class JumpMeowAutoRunner
    {
        private const string TaskFile = "Temp/jumpmeow_task.txt";
        private const string ResultFile = "Temp/jumpmeow_result.txt";

        private static double lastCheck;

        static JumpMeowAutoRunner()
        {
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            // 每 2 秒看一眼任务文件，别把编辑器拖慢
            if (EditorApplication.timeSinceStartup - lastCheck < 2.0)
                return;
            lastCheck = EditorApplication.timeSinceStartup;

            string full = Path.GetFullPath(TaskFile);
            if (!File.Exists(full))
                return;

            string content;
            try
            {
                content = File.ReadAllText(full);
                File.Delete(full);
            }
            catch (Exception e)
            {
                Debug.LogError("[AutoRunner] 读取任务失败：" + e);
                return;
            }

            var args = ParseArgs(content);
            string result;
            try
            {
                result = Run(args);
            }
            catch (Exception e)
            {
                result = "FAIL: " + e;
                Debug.LogError("[AutoRunner] " + result);
            }

            try
            {
                File.WriteAllText(Path.GetFullPath(ResultFile), result);
            }
            catch { }

            Debug.Log("[AutoRunner] 任务完成：" + result);
        }

        private static Dictionary<string, string> ParseArgs(string content)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in content.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;
                int sep = line.IndexOf(':');
                if (sep <= 0)
                    continue;
                map[line.Substring(0, sep).Trim()] = line.Substring(sep + 1).Trim();
            }
            return map;
        }

        private static string Get(Dictionary<string, string> args, string key, string fallback = "")
        {
            string v;
            return args.TryGetValue(key, out v) && !string.IsNullOrEmpty(v) ? v : fallback;
        }

        private static string Run(Dictionary<string, string> args)
        {
            string task = Get(args, "task", "scene");

            if (task == "scene")
            {
                return SetupUIBuilder.BuildInternal() ? "OK: scene built" : "FAIL: scene build";
            }

            if (task == "scene:ide")
            {
                return SetupIdeBuilder.BuildInternal() ? "OK: ide scene built" : "FAIL: ide scene build";
            }

            if (task.StartsWith("player:"))
            {
                string target = task.Substring("player:".Length);
                string output = Get(args, "output", "Build/Player");
                return BuildPlayer(target, output, args);
            }

            if (task == "package")
            {
                return BuildPackage(args);
            }

            return "FAIL: unknown task '" + task + "'";
        }

        // ------------------------------------------------------------------
        // 构建播放器
        // ------------------------------------------------------------------

        private static string BuildPlayer(string target, string output, Dictionary<string, string> args)
        {
            string exeName = Get(args, "exeName");
            string scene = Get(args, "scene");
            string define = Get(args, "define");

            BuildTarget buildTarget;
            string locationPathName;

            // target 形如 windows / linux / ide:windows / ide:linux
            bool isIde = target.StartsWith("ide:");
            if (isIde)
                target = target.Substring("ide:".Length);

            if (target == "windows")
            {
                buildTarget = BuildTarget.StandaloneWindows64;
                if (string.IsNullOrEmpty(exeName))
                    exeName = isIde ? "JumpMeowIDE" : "JumpMeowSetup";
                locationPathName = Path.Combine(output, exeName + ".exe");
                if (string.IsNullOrEmpty(scene))
                    scene = isIde ? "Assets/Scenes/IDE.unity" : "Assets/Scenes/InstallerUI.unity";
                if (string.IsNullOrEmpty(define))
                    define = isIde ? "WinIDEBuild" : "WinSetupBuild";
            }
            else if (target == "linux")
            {
                buildTarget = BuildTarget.StandaloneLinux64;
                if (string.IsNullOrEmpty(exeName))
                    exeName = isIde ? "JumpMeowIDE" : "JumpMeowSetup";
                locationPathName = Path.Combine(output, exeName + ".x86_64");
                if (string.IsNullOrEmpty(scene))
                    scene = isIde ? "Assets/Scenes/IDE.unity" : "Assets/Scenes/InstallerUI.unity";
                if (string.IsNullOrEmpty(define))
                    define = isIde ? "LinuxIDEBuild" : "LinuxSetupBuild";
            }
            else
            {
                return "FAIL: unknown player target '" + target + "'";
            }

            Directory.CreateDirectory(output);

            // 切换编辑器的活动平台。
            // 这一步很关键：Addressables 的"随播放器构建"用的是活动平台，
            // 不切的话会拿上一个平台的 catalog 打进包里（本地化表就加载不了）。
            BuildTargetGroup group = BuildPipeline.GetBuildTargetGroup(buildTarget);
            if (EditorUserBuildSettings.activeBuildTarget != buildTarget)
            {
                Debug.Log($"[AutoRunner] 切换活动平台到 {buildTarget} ...");
                bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(group, buildTarget);
                if (!switched)
                    Debug.LogError("[AutoRunner] 切换活动平台失败！Addressables 可能会用错平台的 catalog。");
            }

            BuildAddressables();

            // 安装器的窗口标题就是程序名，构建前改掉
            string appName = Get(args, "appName");
            if (!string.IsNullOrEmpty(appName))
            {
                PlayerSettings.productName = appName;
                string publisher = Get(args, "publisher");
                if (!string.IsNullOrEmpty(publisher))
                    PlayerSettings.companyName = publisher;
            }

            var options = new BuildPlayerOptions
            {
                scenes = new[] { scene },
                locationPathName = locationPathName,
                target = buildTarget,
                targetGroup = BuildPipeline.GetBuildTargetGroup(buildTarget),
                options = BuildOptions.None,
                extraScriptingDefines = new[] { define },
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                return $"OK: {target} player built -> {locationPathName} " +
                       $"({summary.totalSize / 1048576.0:0.0} MB, {summary.totalTime})";
            }

            return $"FAIL: {target} build {summary.result}, {summary.totalErrors} errors";
        }

        // ------------------------------------------------------------------
        // Addressables
        // ------------------------------------------------------------------

        /// <summary>
        /// 按当前活动平台重建 Addressables 内容。
        /// 本地化字符串表是 Addressable 的，不重建就会出现
        /// "Invalid path in AssetBundleProvider" 和 "No Locale could be selected"。
        /// </summary>
        private static void BuildAddressables()
        {
            try
            {
                var settings = UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject
                    .Settings;
                if (settings == null)
                {
                    Debug.Log("[AutoRunner] 没有 Addressables 设置，跳过。");
                    return;
                }

                Debug.Log("[AutoRunner] 重建 Addressables 内容 ...");
                UnityEditor.AddressableAssets.Settings.AddressableAssetSettings.BuildPlayerContent();
                Debug.Log("[AutoRunner] Addressables 完成。");
            }
            catch (Exception e)
            {
                Debug.LogError("[AutoRunner] Addressables 构建失败：" + e);
            }
        }

        // ------------------------------------------------------------------
        // 打包
        // ------------------------------------------------------------------

        private static string BuildPackage(Dictionary<string, string> args)
        {
            string source = Get(args, "source");
            string output = Get(args, "output");
            if (string.IsNullOrEmpty(output))
                return "FAIL: package needs 'output'";

            var project = new SetupProject
            {
                appName = Get(args, "appName", "MyApp"),
                appNameEnglish = Get(args, "appNameEnglish", Get(args, "appName", "MyApp")),
                version = Get(args, "version", "1.0.0"),
                publisher = Get(args, "publisher", ""),
                defaultInstallPath = Get(args, "installPath", ""),
                appExe = Get(args, "appExe", ""),
                icon = Get(args, "icon", ""),
                sourceDir = source,
                licenseText = Get(args, "license", ""),
                setupMaxPages = 3,
            };

            string setupBin = Get(args, "setupBin");
            if (string.IsNullOrEmpty(setupBin))
                setupBin = Path.Combine(Path.GetFullPath("."), "SetupBIN");

            SetupPackageBuilder.Build(project, output,
                Directory.Exists(setupBin) ? setupBin : null);

            return "OK: package built -> " + output;
        }
    }
}
