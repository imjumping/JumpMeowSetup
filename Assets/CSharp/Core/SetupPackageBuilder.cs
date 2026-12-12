using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace JumpMeow
{
    /// <summary>可序列化的文件映射，供 IDE 项目设置使用。</summary>
    [Serializable]
    public class FileMappingRow
    {
        public string source = "";
        public string destination = "";
        public bool executable = false;
        public bool desktopShortcut = false;
        public bool menuShortcut = false;
        public bool addToPath = false;
    }

    /// <summary>一个安装包项目的全部配置。IDE 会把它存成资产。</summary>
    [Serializable]
    public class SetupProject
    {
        public string appName = "MyApp";
        public string appNameEnglish = "MyApp";
        public string version = "1.0.0";
        public string publisher = "";
        public string defaultInstallPath = "";
        public string appExe = "";
        public string icon = "";
        public string sourceDir = "";
        public string licenseText = "";
        public bool needDownloadFromNetwork = false;
        public bool launchAfterInstall = true;
        public int setupMaxPages = 3;
        public List<string> downloadUrls = new List<string>();
        public List<FileMappingRow> mappings = new List<FileMappingRow>();
    }

    /// <summary>
    /// 把一个文件夹打包成 JumpMeow 安装包。
    ///
    /// 产物结构：
    ///   &lt;输出目录&gt;/
    ///     Install.ConfigMeow      主配置
    ///     TextWithLang            文案覆盖
    ///     Payload/                待安装文件
    ///       manifest.json         文件清单
    ///       ...
    ///     (可选) Unity 安装器本体与 SetupBIN 内容
    /// </summary>
    public static class SetupPackageBuilder
    {
        public const string PayloadFolderName = "Payload";
        public const string ConfigFileName = "Install.ConfigMeow";
        public const string TextFileName = "TextWithLang";

        // ------------------------------------------------------------------
        // 主流程
        // ------------------------------------------------------------------

        /// <summary>
        /// 生成安装包。
        /// </summary>
        /// <param name="project">项目配置。</param>
        /// <param name="outputDir">输出目录。</param>
        /// <param name="setupBinDir">
        /// Unity 安装器所在目录（IDE 构建产物 SetupBIN）。为空则不复制，产物只有 Payload 与配置。
        /// </param>
        /// <returns>输出目录。</returns>
        public static string Build(SetupProject project, string outputDir, string setupBinDir = null)
        {
            if (project == null)
                throw new ArgumentNullException("project");
            if (string.IsNullOrEmpty(outputDir))
                throw new ArgumentNullException("outputDir");

            Directory.CreateDirectory(outputDir);

            // 1) 复制 Unity 安装器本体
            if (!string.IsNullOrEmpty(setupBinDir) && Directory.Exists(setupBinDir))
                CopyDirectory(setupBinDir, outputDir, true);

            // 2) 构建 Payload
            string payloadDir = Path.Combine(outputDir, PayloadFolderName);
            if (Directory.Exists(payloadDir))
                Directory.Delete(payloadDir, true);
            Directory.CreateDirectory(payloadDir);

            if (!string.IsNullOrEmpty(project.sourceDir) && Directory.Exists(project.sourceDir))
                CopyDirectory(project.sourceDir, payloadDir, false);

            var manifest = ScanPayload(payloadDir, project.appName, project.version);
            File.WriteAllText(Path.Combine(payloadDir, "manifest.json"), manifest.ToJson(),
                new UTF8Encoding(false));

            // 3) 写配置
            WriteConfig(Path.Combine(outputDir, ConfigFileName), project);

            // 4) 写文案覆盖（先留空模板，用户可自行填）
            WriteTextWithLang(Path.Combine(outputDir, TextFileName), new Dictionary<string, string[]>());

            Debug.Log($"[SetupPackageBuilder] 安装包生成完毕：{outputDir}（{manifest.files.Count} 个文件，" +
                      $"{manifest.totalSize / 1024.0 / 1024.0:0.0} MB）");
            return outputDir;
        }

        // ------------------------------------------------------------------
        // 配置
        // ------------------------------------------------------------------

        /// <summary>写 Install.ConfigMeow。</summary>
        public static void WriteConfig(string path, SetupProject project)
        {
            var sb = new StringBuilder();

            sb.AppendLine("# JumpMeow 安装包配置");
            sb.AppendLine("# 冒号后面是值；Files / Download / Codes 是块；换行即分割。");
            sb.AppendLine();

            sb.AppendLine($"name: {project.appName} | {project.appNameEnglish}");
            sb.AppendLine($"version: {project.version}");
            if (!string.IsNullOrEmpty(project.publisher))
                sb.AppendLine($"publisher: {project.publisher}");
            sb.AppendLine($"SetupMaxPages: {project.setupMaxPages}");
            sb.AppendLine($"NeedDownloadFromNetwork: {(project.needDownloadFromNetwork ? "true" : "false")}");
            sb.AppendLine($"LaunchAfterInstall: {(project.launchAfterInstall ? "true" : "false")}");
            sb.AppendLine($"PayloadDir: {PayloadFolderName}");
            if (!string.IsNullOrEmpty(project.appExe))
                sb.AppendLine($"AppExe: {project.appExe}");
            if (!string.IsNullOrEmpty(project.icon))
                sb.AppendLine($"icon: {project.icon}");
            if (!string.IsNullOrEmpty(project.defaultInstallPath))
                sb.AppendLine($"DefaultInstallPath: {project.defaultInstallPath}");

            // 文件映射
            sb.AppendLine();
            sb.AppendLine("Files");
            sb.AppendLine("{");
            foreach (FileMappingRow row in project.mappings)
            {
                if (row == null || string.IsNullOrEmpty(row.source))
                    continue;

                var flags = new List<string>();
                if (row.executable) flags.Add("exec");
                if (row.desktopShortcut) flags.Add("desktop");
                if (row.menuShortcut) flags.Add("menu");
                if (row.addToPath) flags.Add("path");

                string dest = string.IsNullOrEmpty(row.destination) ? row.source : row.destination;
                if (flags.Count > 0)
                    sb.AppendLine($"    {row.source} -> {dest} : {string.Join(" ", flags.ToArray())}");
                else
                    sb.AppendLine($"    {row.source} -> {dest}");
            }
            sb.AppendLine("}");

            // 下载清单
            if (project.needDownloadFromNetwork && project.downloadUrls != null &&
                project.downloadUrls.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Download");
                sb.AppendLine("{");
                foreach (string url in project.downloadUrls)
                {
                    if (string.IsNullOrEmpty(url))
                        continue;
                    sb.AppendLine($"    {url} -> {Path.GetFileName(new Uri(url).AbsolutePath)}");
                }
                sb.AppendLine("}");
            }

            // 原生代码（机器码）。引导器会在安装各阶段调用它们。
            sb.AppendLine();
            sb.AppendLine("Codes");
            sb.AppendLine("{");
            sb.AppendLine("}");

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        /// <summary>
        /// 写 TextWithLang。列顺序：简中 | 繁中 | 日 | 韩 | 俄（与 TextWithLangOverride 一致）。
        /// </summary>
        public static void WriteTextWithLang(string path, Dictionary<string, string[]> entries)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# JumpMeow 文案覆盖文件");
            sb.AppendLine("# 格式：Key: 简中 | 繁中 | 日 | 韩 | 俄");
            sb.AppendLine("# 没写的 key 会走 Unity 内置文案。");
            sb.AppendLine();

            if (entries != null)
            {
                foreach (var kv in entries)
                {
                    string[] v = kv.Value ?? new string[0];
                    sb.Append(kv.Key + ": ");
                    for (int i = 0; i < 5; i++)
                    {
                        if (i > 0) sb.Append(" | ");
                        sb.Append(i < v.Length ? (v[i] ?? "") : "");
                    }
                    sb.AppendLine();
                }
            }

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        /// <summary>扫描 Payload 目录，生成清单。</summary>
        public static PayloadManifest ScanPayload(string payloadDir, string appName, string version)
        {
            var manifest = new PayloadManifest
            {
                appName = appName ?? "",
                appVersion = version ?? "",
            };

            if (!Directory.Exists(payloadDir))
                return manifest;

            string[] all = Directory.GetFiles(payloadDir, "*", SearchOption.AllDirectories);
            Array.Sort(all, StringComparer.Ordinal);

            foreach (string file in all)
            {
                string rel = file.Substring(payloadDir.Length).TrimStart('/', '\\').Replace('\\', '/');
                var fi = new FileInfo(file);
                manifest.files.Add(new PayloadEntry
                {
                    path = rel,
                    size = fi.Length,
                    executable = IsExecutable(file),
                });
                manifest.totalSize += fi.Length;
            }

            return manifest;
        }

        private static bool IsExecutable(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".exe" || ext == ".bat" || ext == ".cmd" || ext == ".com" || ext == ".msi")
                return true;
            if (ext == ".sh")
                return true;
            return UnixFileHelper.IsExecutable(path);
        }

        /// <summary>
        /// 复制目录。
        /// 会跳过 Unity 的 "*_BackUpThisFolder_ButDontShipItWithYourGame" 备份目录
        /// （那是编辑器备份，不该进安装包）。
        /// </summary>
        public static void CopyDirectory(string src, string dst, bool copyEverything)
        {
            Directory.CreateDirectory(dst);

            foreach (string file in Directory.GetFiles(src))
            {
                string target = Path.Combine(dst, Path.GetFileName(file));
                File.Copy(file, target, true);
            }

            foreach (string dir in Directory.GetDirectories(src))
            {
                string name = Path.GetFileName(dir);
                if (name.EndsWith("_BackUpThisFolder_ButDontShipItWithYourGame",
                        StringComparison.OrdinalIgnoreCase))
                    continue;

                string target = Path.Combine(dst, name);
                CopyDirectory(dir, target, copyEverything);
            }
        }
    }
}
