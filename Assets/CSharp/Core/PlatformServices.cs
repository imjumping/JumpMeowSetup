using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

/// <summary>
/// 平台相关的系统操作：默认安装路径、写权限探测、系统 PATH、注册表。
/// Windows 与 Linux 走完全不同的实现，但对外接口一致。
/// </summary>
public static class PlatformServices
{
    public static bool IsWindows
    {
        get
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return true;
#else
            return false;
#endif
        }
    }

    public static bool IsLinux
    {
        get
        {
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            return true;
#else
            return false;
#endif
        }
    }

    // ==================================================================
    // 安装路径
    // ==================================================================

    /// <summary>安装路径的父目录（程序名会拼在后面）。</summary>
    public static string DefaultInstallBaseDir()
    {
        if (IsWindows)
            return @"C:\Program Files";
        if (IsLinux)
            return "/opt";
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    /// <summary>没有权限时的用户级兜底目录。</summary>
    public static string FallbackInstallBaseDir()
    {
        if (IsWindows)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "Programs");
        }
        if (IsLinux)
        {
            string xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrEmpty(xdg))
                xdg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            return xdg;
        }
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    /// <summary>
    /// 把用户配置的路径解析成一个真正可用的安装目录。
    /// 如果父目录不可写，自动降级到用户级目录，并返回是否发生了降级。
    /// </summary>
    public static string ResolveInstallDir(string configuredBaseDir, string appName, out bool fellBack)
    {
        fellBack = false;

        string baseDir = string.IsNullOrEmpty(configuredBaseDir)
            ? DefaultInstallBaseDir()
            : configuredBaseDir.Trim();

        // 配置里可能直接给了完整安装目录（含程序名），这时不重复拼接
        string candidate = baseDir;
        if (!string.IsNullOrEmpty(appName) &&
            !Path.GetFileName(baseDir).Equals(appName, StringComparison.OrdinalIgnoreCase))
        {
            candidate = Path.Combine(baseDir, appName);
        }

        if (CanWriteTo(Path.GetDirectoryName(candidate)))
            return candidate;

        // 降级：用户级目录
        string fallbackBase = FallbackInstallBaseDir();
        string fallback = Path.Combine(fallbackBase, appName);
        fellBack = true;
        Debug.LogWarning($"[PlatformServices] 无权写入 {candidate}，降级到 {fallback}");
        return fallback;
    }

    /// <summary>探测目录是否可写（尝试创建并删除一个临时文件）。</summary>
    public static bool CanWriteTo(string dir)
    {
        if (string.IsNullOrEmpty(dir))
            return false;

        try
        {
            if (!Directory.Exists(dir))
            {
                // 逐级向上找到最近的已存在祖先来判断
                string probe = dir;
                while (!string.IsNullOrEmpty(probe) && !Directory.Exists(probe))
                {
                    string parent = Path.GetDirectoryName(probe);
                    if (parent == probe) break;
                    probe = parent;
                }
                if (string.IsNullOrEmpty(probe) || !Directory.Exists(probe))
                    return false;
                dir = probe;
            }

            string probeFile = Path.Combine(dir, ".jmwrite_" + Guid.NewGuid().ToString("N"));
            using (var fs = new FileStream(probeFile, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.WriteByte(0);
            }
            File.Delete(probeFile);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>当前进程是否拥有管理员/root 权限。</summary>
    public static bool IsElevated()
    {
        try
        {
            if (IsWindows)
                return IsUserAnAdmin();
            if (IsLinux)
                return geteuid() == 0;
        }
        catch { }
        return false;
    }

    // ==================================================================
    // 系统 PATH
    // ==================================================================

    /// <summary>
    /// 把目录加入系统 PATH。
    /// 返回修改前的 PATH 备份（用于卸载时还原），没改动时返回 null。
    /// </summary>
    public static string AddToSystemPath(string dir)
    {
        try
        {
            if (string.IsNullOrEmpty(dir))
                return null;

            if (IsWindows)
            {
                string current = RegistryHelper.ReadUserPath();
                if (string.IsNullOrEmpty(current))
                    current = "";

                string[] parts = current.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string p in parts)
                {
                    if (string.Equals(p.Trim().TrimEnd('\\'), dir.TrimEnd('\\'),
                            StringComparison.OrdinalIgnoreCase))
                        return null; // 已经在里面了
                }

                string updated = current.TrimEnd(';') + ";" + dir;
                if (RegistryHelper.WriteUserPath(updated))
                {
                    RegistryHelper.BroadcastEnvironmentChange();
                    return current;
                }
                return null;
            }

            if (IsLinux)
            {
                string profile = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".profile");
                string bashrc = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".bashrc");

                string backup = ReadFirstExisting(profile, bashrc);
                AppendPathLine(profile, dir);
                AppendPathLine(bashrc, dir);
                return backup;
            }

            return null;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PlatformServices] 修改 PATH 失败：" + e.Message);
            return null;
        }
    }

    /// <summary>把目录从系统 PATH 移除（卸载时调用）。</summary>
    public static void RemoveFromSystemPath(string dir)
    {
        try
        {
            if (string.IsNullOrEmpty(dir))
                return;

            if (IsWindows)
            {
                string current = RegistryHelper.ReadUserPath();
                if (string.IsNullOrEmpty(current))
                    return;
                var kept = new List<string>();
                foreach (string p in current.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!string.Equals(p.Trim().TrimEnd('\\'), dir.TrimEnd('\\'),
                            StringComparison.OrdinalIgnoreCase))
                        kept.Add(p);
                }
                if (RegistryHelper.WriteUserPath(string.Join(";", kept.ToArray())))
                    RegistryHelper.BroadcastEnvironmentChange();
                return;
            }

            if (IsLinux)
            {
                RemovePathLine(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".profile"), dir);
                RemovePathLine(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".bashrc"), dir);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PlatformServices] 还原 PATH 失败：" + e.Message);
        }
    }

    private static string ReadFirstExisting(params string[] paths)
    {
        foreach (string p in paths)
        {
            if (File.Exists(p))
                return File.ReadAllText(p);
        }
        return null;
    }

    private static void AppendPathLine(string file, string dir)
    {
        string line = "export PATH=\"$PATH:" + dir + "\"";
        if (File.Exists(file))
        {
            string content = File.ReadAllText(file);
            if (content.Contains(dir))
                return;
        }
        File.AppendAllText(file, Environment.NewLine + line + Environment.NewLine);
    }

    private static void RemovePathLine(string file, string dir)
    {
        if (!File.Exists(file))
            return;
        var lines = new List<string>(File.ReadAllLines(file));
        bool changed = false;
        var kept = new List<string>();
        foreach (string l in lines)
        {
            if (l.Contains("export PATH=") && l.Contains(dir))
            {
                changed = true;
                continue;
            }
            kept.Add(l);
        }
        if (changed)
            File.WriteAllLines(file, kept.ToArray());
    }

    // ==================================================================
    // 杂项
    // ==================================================================

    /// <summary>打开一个文件/目录（资源管理器）。</summary>
    public static void OpenPath(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path))
                return;
            if (IsWindows)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
                {
                    UseShellExecute = true,
                });
            }
            else
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("xdg-open",
                    "\"" + path + "\"")
                {
                    UseShellExecute = false,
                });
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PlatformServices] 打开路径失败：" + e.Message);
        }
    }

    /// <summary>启动一个可执行文件。</summary>
    public static void LaunchExecutable(string path, string workingDir = null)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Debug.LogWarning("[PlatformServices] 要启动的文件不存在：" + path);
                return;
            }

            // 注意：UseShellExecute = true 时 .NET 会忽略 WorkingDirectory，
            // 程序就会继承安装器自己的当前目录。这里必须用 false 才能把工作目录设对。
            var psi = new System.Diagnostics.ProcessStartInfo(path)
            {
                UseShellExecute = false,
            };
            if (!string.IsNullOrEmpty(workingDir))
                psi.WorkingDirectory = workingDir;

            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PlatformServices] 启动失败：" + e.Message);
        }
    }

    // ==================================================================
    // P/Invoke
    // ==================================================================

    [DllImport("shell32.dll")]
    private static extern bool IsUserAnAdmin();

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern int geteuid();
}
