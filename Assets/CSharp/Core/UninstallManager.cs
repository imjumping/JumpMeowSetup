using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 卸载器：安装时在安装目录里放一个卸载器，并登记到系统的"应用列表"里。
///
/// 两种卸载器形态：
/// 1) 原生卸载器（首选）：安装包里带的那个小 C 程序，随安装复制到安装目录。
///    它读取 uninstall.txt 精确删除文件，然后自删。
/// 2) 脚本兜底：没有原生卸载器时生成 Uninstall.cmd / uninstall.sh。
///
/// 两种形态都读同一份 uninstall.txt，格式是极简的行式文本，方便 C 端解析。
/// </summary>
public static class UninstallManager
{
    public const string ManifestFileName = "uninstall.txt";
    public const string NativeUninstallerNames = "Uninstaller.exe,uninstaller.exe,uninstaller,Uninstall.exe";

    // 不带 BOM 的 UTF-8：原生卸载器（C）按行解析，BOM 会变成第一行的杂字符
    private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

    // ------------------------------------------------------------------
    // 安装阶段
    // ------------------------------------------------------------------

    /// <summary>把安装记录写进安装目录。</summary>
    public static void WriteRecord(string installDir, InstalledRecord record)
    {
        try
        {
            string path = Path.Combine(installDir, InstalledRecord.FileName);
            File.WriteAllText(path, record.ToJson(), Utf8NoBom);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[UninstallManager] 写安装记录失败：" + e.Message);
        }
    }

    /// <summary>在安装目录中安装卸载器并登记到系统。</summary>
    public static void InstallUninstaller(string installDir, InstallConfig config, InstalledRecord record)
    {
        try
        {
            string uninstallerPath = PlaceUninstaller(installDir, config);

            // 先登记到系统，再写清单：
            // 登记过程中产生的快捷方式 / 注册表项要能进清单，卸载时才删得掉。
            if (PlatformServices.IsWindows)
                RegisterInAddRemovePrograms(installDir, config, uninstallerPath, record);
            else if (PlatformServices.IsLinux)
                RegisterLinuxDesktopEntry(installDir, config, uninstallerPath, record);

            // 写清单（原生卸载器与脚本共用）
            WriteManifest(installDir, record);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[UninstallManager] 安装卸载器失败：" + e.Message);
        }
    }

    /// <summary>把卸载器放到安装目录，返回卸载器的绝对路径（失败返回 null）。</summary>
    private static string PlaceUninstaller(string installDir, InstallConfig config)
    {
        // 1) 优先用安装包里自带的原生卸载器
        string native = FindNativeUninstaller();
        if (!string.IsNullOrEmpty(native))
        {
            string targetName = PlatformServices.IsWindows ? "Uninstall.exe" : "uninstall";
            string target = Path.Combine(installDir, targetName);
            try
            {
                File.Copy(native, target, true);
                // Linux 上要给执行权限
                if (PlatformServices.IsLinux)
                    UnixFileHelper.MakeExecutable(target);
                return target;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[UninstallManager] 复制原生卸载器失败，改用脚本：" + e.Message);
            }
        }

        // 2) 兜底：生成脚本
        return WriteFallbackScript(installDir, config);
    }

    private static string FindNativeUninstaller()
    {
        string root = PackageContext.PackageRoot;
        string[] names = NativeUninstallerNames.Split(',');
        string[] dirs = { root, Path.Combine(root, "SetupBIN"), Path.Combine(root, "Native") };

        foreach (string dir in dirs)
        {
            foreach (string n in names)
            {
                string p = Path.Combine(dir, n);
                if (File.Exists(p))
                    return p;
            }
        }
        return null;
    }

    private static string WriteFallbackScript(string installDir, InstallConfig config)
    {
        try
        {
            if (PlatformServices.IsWindows)
            {
                string path = Path.Combine(installDir, "Uninstall.cmd");
                var sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine("setlocal");
                sb.AppendLine("set \"DIR=%~dp0\"");
                sb.AppendLine("set \"MANIFEST=%~dp0" + ManifestFileName + "\"");
                sb.AppendLine("echo 正在卸载 " + (config != null ? config.NameLocal : "") + " ...");
                sb.AppendLine("if exist \"%MANIFEST%\" (");
                sb.AppendLine("  for /f \"usebackq tokens=*\" %%f in (\"%MANIFEST%\") do call :handle \"%%f\"");
                sb.AppendLine(")");
                // 目录里剩下的东西（运行期生成的临时文件、空目录）也清掉
                sb.AppendLine("del /f /q \"%DIR%*.*\" >nul 2>nul");
                sb.AppendLine("for /d %%d in (\"%DIR%*\") do rd /s /q \"%%d\" >nul 2>nul");
                sb.AppendLine("echo 卸载完成。");
                sb.AppendLine("timeout /t 2 >nul");
                sb.AppendLine("start \"\" /b cmd /c \"timeout /t 2 >nul & del /f /q \\\"" + path + "\\\"\"");
                sb.AppendLine("exit /b 0");
                sb.AppendLine(":handle");
                sb.AppendLine("set \"line=%~1\"");
                sb.AppendLine("set \"verb=%line:~0,4%\"");
                sb.AppendLine("set \"arg=%line:~5%\"");
                sb.AppendLine("if /i \"%verb%\"==\"file\" del /f /q \"%arg%\" >nul 2>nul");
                sb.AppendLine("if /i \"%verb%\"==\"shortcut\" del /f /q \"%arg%\" >nul 2>nul");
                sb.AppendLine("goto :eof");
                File.WriteAllText(path, sb.ToString(), Utf8NoBom);
                return path;
            }

            string shPath = Path.Combine(installDir, "uninstall.sh");
            var sh = new StringBuilder();
            sh.AppendLine("#!/bin/sh");
            sh.AppendLine("# 自己的绝对路径（$0 可能是相对的，后面要 cd 走）");
            sh.AppendLine("SELF=\"$(cd \"$(dirname \"$0\")\" && pwd)/$(basename \"$0\")\"");
            sh.AppendLine("MANIFEST=\"" + Path.Combine(installDir, ManifestFileName) + "\"");
            sh.AppendLine("DIR=\"" + installDir.Replace("\"", "\\\"") + "\"");
            sh.AppendLine("echo \"正在卸载 ...\"");
            sh.AppendLine("while IFS= read -r line; do");
            sh.AppendLine("  case \"$line\" in");
            sh.AppendLine("    file\\ *) rm -f \"${line#file }\" ;;");
            sh.AppendLine("    shortcut\\ *) rm -f \"${line#shortcut }\" ;;");
            // path 行是要从系统 PATH 里撤掉的目录，不是文件，别删
            sh.AppendLine("  esac");
            sh.AppendLine("done < \"$MANIFEST\"");
            sh.AppendLine("rm -f \"$MANIFEST\"");
            // 目录里剩下的东西（运行期生成的临时文件、空目录）也清掉
            sh.AppendLine("if [ -d \"$DIR\" ]; then");
            sh.AppendLine("  find \"$DIR\" -mindepth 1 -not -name \"$(basename \"$SELF\")\" -delete 2>/dev/null");
            sh.AppendLine("fi");
            // 先离开这个目录，否则删不掉自己、也删不掉所在目录
            sh.AppendLine("cd / || exit 0");
            sh.AppendLine("rm -f \"$SELF\"");
            sh.AppendLine("rmdir \"$DIR\" 2>/dev/null");
            sh.AppendLine("echo \"卸载完成。\"");
            // 必须不带 BOM：#!/bin/sh 前有 BOM 会导致 "No such file or directory"
            File.WriteAllText(shPath, sh.ToString(), Utf8NoBom);
            UnixFileHelper.MakeExecutable(shPath);
            return shPath;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[UninstallManager] 生成卸载脚本失败：" + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 写卸载清单。格式是行式文本，C 端一行一条就能解析：
    ///   file &lt;安装目录内绝对路径&gt;
    ///   shortcut &lt;快捷方式绝对路径&gt;
    ///   path &lt;需要从系统 PATH 移除的目录&gt;
    /// </summary>
    public static void WriteManifest(string installDir, InstalledRecord record)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# JumpMeow uninstall manifest v1");

        // 路径统一成当前平台的分隔符，原生卸载器直接拿去用
        string root = NormalizeDir(installDir);
        char sep = Path.DirectorySeparatorChar;

        foreach (string rel in record.files)
        {
            string abs = Path.Combine(root, rel.Replace('/', sep).Replace('\\', sep));
            sb.AppendLine("file " + abs);
        }

        // 安装记录本身也要删掉
        sb.AppendLine("file " + Path.Combine(root, InstalledRecord.FileName));

        foreach (string sc in record.shortcuts)
            sb.AppendLine("shortcut " + sc);

        if (record.pathModified && !string.IsNullOrEmpty(record.pathDir))
            sb.AppendLine("path " + NormalizeDir(record.pathDir));

        if (!string.IsNullOrEmpty(record.registryKey))
            sb.AppendLine("regkey " + record.registryKey);

        sb.AppendLine("dir " + root);

        File.WriteAllText(Path.Combine(installDir, ManifestFileName), sb.ToString(), Utf8NoBom);
    }

    /// <summary>把目录路径统一成分隔符一致的形式。</summary>
    private static string NormalizeDir(string path)
    {
        if (string.IsNullOrEmpty(path))
            return path;

        char sep = Path.DirectorySeparatorChar;
        string p = path.Replace('/', sep).Replace('\\', sep);
        if (p.Length > 1)
            p = p.TrimEnd(sep);
        return p;
    }

    // ------------------------------------------------------------------
    // 系统登记
    // ------------------------------------------------------------------

    private const string UninstallRegistryRoot =
        "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall";

    private static void RegisterInAddRemovePrograms(string installDir, InstallConfig config,
        string uninstallerPath, InstalledRecord record)
    {
        try
        {
            if (string.IsNullOrEmpty(uninstallerPath))
                return;

            string key = UninstallRegistryRoot + "\\" + SanitizeRegistryKey(config.NameLocal);

            RegistryHelper.SetStringValue(key, "DisplayName", config.NameLocal);
            RegistryHelper.SetStringValue(key, "DisplayVersion", config.Version);
            if (!string.IsNullOrEmpty(config.Publisher))
                RegistryHelper.SetStringValue(key, "Publisher", config.Publisher);
            RegistryHelper.SetStringValue(key, "InstallLocation", installDir);
            RegistryHelper.SetStringValue(key, "UninstallString", "\"" + uninstallerPath + "\"");
            RegistryHelper.SetStringValue(key, "QuietUninstallString", "\"" + uninstallerPath + "\" /silent");
            RegistryHelper.SetStringValue(key, "DisplayIcon", ResolveIcon(config));
            RegistryHelper.SetStringValue(key, "NoModify", "1");
            RegistryHelper.SetStringValue(key, "NoRepair", "1");
            RegistryHelper.SetStringValue(key, "SystemComponent", "0");

            // 记进清单，原生卸载器要靠它删掉"应用和功能"里的条目
            if (record != null)
                record.registryKey = key;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[UninstallManager] 写注册表失败：" + e.Message);
        }
    }

    private static string ResolveIcon(InstallConfig config)
        {
        if (config == null || string.IsNullOrEmpty(config.Icon))
            return "";
        string p = Path.Combine(PackageContext.PackageRoot, config.Icon);
        return File.Exists(p) ? p : "";
    }

    private static string SanitizeRegistryKey(string name)
    {
        if (string.IsNullOrEmpty(name))
            return "JumpMeowApp";
        var sb = new StringBuilder();
        char[] invalid = Path.GetInvalidFileNameChars();
        foreach (char c in name)
        {
            bool bad = false;
            foreach (char ic in invalid)
            {
                if (c == ic) { bad = true; break; }
            }
            sb.Append(bad ? '_' : c);
        }
        return sb.ToString();
    }

    private static void RegisterLinuxDesktopEntry(string installDir, InstallConfig config,
        string uninstallerPath, InstalledRecord record)
    {
        try
        {
            if (string.IsNullOrEmpty(uninstallerPath))
                return;

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appsDir = Path.Combine(home, ".local", "share", "applications");
            Directory.CreateDirectory(appsDir);

            string path = Path.Combine(appsDir,
                SanitizeRegistryKey(config.NameLocal) + "-uninstall.desktop");

            var sb = new StringBuilder();
            sb.AppendLine("[Desktop Entry]");
            sb.AppendLine("Type=Application");
            sb.AppendLine("Name=卸载 " + config.NameLocal);
            sb.AppendLine("Exec=\"" + uninstallerPath + "\"");
            sb.AppendLine("Icon=application-x-executable");
            sb.AppendLine("Terminal=false");
            sb.AppendLine("Categories=Utility;");
            sb.AppendLine("NoDisplay=false");

            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
            UnixFileHelper.MakeExecutable(path);

            // 这个入口本身也要在卸载时删掉
            if (record != null)
                record.shortcuts.Add(path);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[UninstallManager] 写 Linux 卸载入口失败：" + e.Message);
        }
    }

    // ------------------------------------------------------------------
    // 卸载阶段
    // ------------------------------------------------------------------

    /// <summary>
    /// 执行卸载。返回 (成功, 说明)。
    /// 供 Unity 端的卸载界面以及原生卸载器共用同一套逻辑。
    /// </summary>
    public static bool PerformUninstall(string installDir, out string message)
    {
        var errors = new List<string>();

        try
        {
            string recordPath = Path.Combine(installDir, InstalledRecord.FileName);
            var record = InstalledRecord.FromJson(File.Exists(recordPath)
                ? File.ReadAllText(recordPath, Encoding.UTF8) : null);

            if (record != null)
            {
                // 先删快捷方式
                foreach (string sc in record.shortcuts)
                {
                    try
                    {
                        if (File.Exists(sc))
                            File.Delete(sc);
                    }
                    catch (Exception) { errors.Add("删除快捷方式失败：" + sc); }
                }

                // 再删文件
                foreach (string rel in record.files)
                {
                    try
                    {
                        string abs = Path.Combine(installDir,
                            rel.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(abs))
                            File.Delete(abs);
                    }
                    catch (Exception) { errors.Add("删除文件失败：" + rel); }
                }

                // 还原 PATH
                if (record.pathModified && !string.IsNullOrEmpty(record.pathDir))
                    PlatformServices.RemoveFromSystemPath(record.pathDir);

                // 移除系统登记
                if (PlatformServices.IsWindows)
                {
                    RegistryHelper.DeleteKeyTree(UninstallRegistryRoot + "\\" +
                        SanitizeRegistryKey(record.appName));
                }
                else if (PlatformServices.IsLinux)
                {
                    // 应用菜单里的卸载入口
                    string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    string entry = Path.Combine(home, ".local", "share", "applications",
                        SanitizeRegistryKey(record.appName) + "-uninstall.desktop");
                    try
                    {
                        if (File.Exists(entry))
                            File.Delete(entry);
                    }
                    catch { }
                }
            }

            // 兜底：扫描安装目录，把没记录到的文件也删掉
            DeleteLeftovers(installDir, errors);

            message = errors.Count == 0
                ? "卸载完成。"
                : "卸载完成，但有 " + errors.Count + " 项没能清理干净：" + string.Join("；", errors);
            return errors.Count == 0;
        }
        catch (Exception e)
        {
            message = "卸载失败：" + e.Message;
            Debug.LogError("[UninstallManager] " + message);
            return false;
        }
    }

    /// <summary>删除安装目录里剩下的东西（卸载器自身除外）。</summary>
    private static void DeleteLeftovers(string installDir, List<string> errors)
    {
        try
        {
            if (!Directory.Exists(installDir))
                return;

            foreach (string file in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                // 卸载器自身正在运行，删不掉，交给原生卸载器自删
                if (name == "Uninstall.exe" || name == "uninstall" || name == "uninstall.sh")
                    continue;
                try
                {
                    File.Delete(file);
                }
                catch (Exception) { errors.Add("删除文件失败：" + file); }
            }

            foreach (string dir in Directory.GetDirectories(installDir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    if (Directory.GetFileSystemEntries(dir).Length == 0)
                        Directory.Delete(dir);
                }
                catch { }
            }
        }
        catch (Exception e)
        {
            errors.Add("清理安装目录失败：" + e.Message);
        }
    }
}
