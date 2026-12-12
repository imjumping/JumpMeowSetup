using System;
using System.Collections.Generic;
using System.IO;
using JumpMeow;
using UnityEditor;
using UnityEngine;

namespace JumpMeow.EditorTools
{
    /// <summary>
    /// 安装包生成器（Unity 编辑器里的图形界面）。
    ///
    /// 选一个文件夹 -> 填几项信息 -> 生成一个可以直接双击安装的安装包。
    /// 产物结构见 SetupPackageBuilder。
    /// </summary>
    public class JumpMeowPackageWindow : EditorWindow
    {
        private SetupProject project = new SetupProject();
        private Vector2 scroll;
        private string log = "";
        private bool showAdvanced;

        private const string SetupBinDir = "SetupBIN";

        [MenuItem("JumpMeow/安装包生成器 %#p")]
        public static void Open()
        {
            var w = GetWindow<JumpMeowPackageWindow>("JumpMeow 安装包");
            w.minSize = new Vector2(480, 460);
            w.Show();
        }

        private void OnEnable()
        {
            if (project == null)
                project = new SetupProject();

            if (string.IsNullOrEmpty(project.sourceDir))
            {
                string last = EditorPrefs.GetString("JumpMeow.LastSourceDir", "");
                if (!string.IsNullOrEmpty(last) && Directory.Exists(last))
                    project.sourceDir = last;
            }
        }

        private void AppendLog(string line)
        {
            log += line + "\n";
            Repaint();
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUILayout.LabelField("JumpMeow 安装包生成器", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "选一个要安装的文件夹，填好程序信息，然后点“生成安装包”。\n" +
                "生成的目录里就是完整的安装包（含 Unity 安装器本体、Payload 和配置）。",
                MessageType.Info);

            // ---- 源目录 ----
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("要安装的文件", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            project.sourceDir = EditorGUILayout.TextField(project.sourceDir);
            if (GUILayout.Button("选择…", GUILayout.Width(70)))
            {
                string picked = EditorUtility.OpenFolderPanel("选择要打包的文件夹", project.sourceDir, "");
                if (!string.IsNullOrEmpty(picked))
                {
                    project.sourceDir = picked;
                    EditorPrefs.SetString("JumpMeow.LastSourceDir", picked);
                }
            }
            EditorGUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(project.sourceDir) && Directory.Exists(project.sourceDir))
            {
                string[] files = Directory.GetFiles(project.sourceDir, "*", SearchOption.AllDirectories);
                long bytes = 0;
                foreach (string f in files)
                {
                    try { bytes += new FileInfo(f).Length; } catch { }
                }
                EditorGUILayout.LabelField(
                    string.Format("  {0} 个文件，{1:0.0} MB", files.Length, bytes / 1048576.0),
                    EditorStyles.miniLabel);
            }

            // ---- 程序信息 ----
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("程序信息", EditorStyles.boldLabel);
            project.appName = EditorGUILayout.TextField("程序名", project.appName);
            project.appNameEnglish = EditorGUILayout.TextField("程序名（英文）", project.appNameEnglish);
            project.version = EditorGUILayout.TextField("版本号", project.version);
            project.publisher = EditorGUILayout.TextField("发布者", project.publisher);
            project.appExe = EditorGUILayout.TextField("主程序（相对安装目录）", project.appExe);
            project.defaultInstallPath = EditorGUILayout.TextField("默认安装目录", project.defaultInstallPath);

            EditorGUILayout.Space(4);
            showAdvanced = EditorGUILayout.Foldout(showAdvanced, "高级", true);
            if (showAdvanced)
            {
                project.icon = EditorGUILayout.TextField("图标文件", project.icon);
                project.setupMaxPages = EditorGUILayout.IntSlider("内容页数", project.setupMaxPages, 2, 3);
                project.launchAfterInstall = EditorGUILayout.Toggle("安装后自动启动", project.launchAfterInstall);
                project.needDownloadFromNetwork = EditorGUILayout.Toggle(
                    "需要联网下载", project.needDownloadFromNetwork);
                if (project.needDownloadFromNetwork)
                {
                    EditorGUILayout.LabelField("下载地址（每行一个）", EditorStyles.miniLabel);
                    for (int i = 0; i < project.downloadUrls.Count; i++)
                    {
                        project.downloadUrls[i] = EditorGUILayout.TextField(project.downloadUrls[i]);
                    }
                    if (GUILayout.Button("+ 添加一行"))
                        project.downloadUrls.Add("");
                }
            }

            // ---- 输出 ----
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("输出", EditorStyles.boldLabel);
            string outDir = EditorGUILayout.TextField("输出目录", LastOutputDir());
            if (GUILayout.Button("生成安装包"))
            {
                Build(outDir);
            }

            if (!string.IsNullOrEmpty(log))
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("日志", EditorStyles.boldLabel);
                EditorGUILayout.TextArea(log, GUILayout.Height(120));
            }

            EditorGUILayout.EndScrollView();
        }

        private static string LastOutputDir()
        {
            string d = EditorPrefs.GetString("JumpMeow.LastOutputDir", "");
            if (string.IsNullOrEmpty(d))
                d = Path.Combine(Directory.GetCurrentDirectory(), "Build", "Package");
            return d;
        }

        private void Build(string outputDir)
        {
            if (string.IsNullOrEmpty(project.sourceDir) || !Directory.Exists(project.sourceDir))
            {
                AppendLog("[错误] 先选一个要打包的文件夹。");
                return;
            }
            if (string.IsNullOrEmpty(project.appName))
            {
                AppendLog("[错误] 程序名不能为空。");
                return;
            }

            try
            {
                // Unity 安装器本体放在 SetupBIN 里（README 约定的位置）
                string setupBin = Path.Combine(Directory.GetCurrentDirectory(), SetupBinDir);
                string bin = Directory.Exists(setupBin) ? setupBin : null;

                if (bin == null)
                    AppendLog("[提示] 没找到 SetupBIN 目录，产物里只有 Payload 和配置。");

                SetupPackageBuilder.Build(project, outputDir, bin);
                EditorPrefs.SetString("JumpMeow.LastOutputDir", outputDir);
                AppendLog("[完成] 安装包已生成：" + outputDir);
            }
            catch (Exception e)
            {
                AppendLog("[错误] " + e.Message);
                Debug.LogException(e);
            }
        }
    }
}
