using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

/// <summary>
/// 快捷方式创建。
/// Windows: 优先调用原生插件 JumpMeowShortcut.dll（IShellLinkW + IPersistFile）生成真正的 .lnk，
///          因为 Mono 禁用了 COM 后期绑定（"Unmanaged activation is not supported"），
///          C# 侧的 WScript.Shell 会失败。插件缺失/失败时依次退回 WScript.Shell COM、.url。
/// Linux:   生成 .desktop 文件并注册到 ~/.local/share/applications。
/// </summary>
public static class ShortcutManager
{
    public enum ShortcutKind
    {
        Desktop,
        StartMenu,
    }

    /// <summary>
    /// 创建快捷方式，返回创建出来的文件路径；失败返回 null。
    /// </summary>
    public static string Create(string targetExe, string workingDir, string iconPath,
        string description, ShortcutKind kind)
    {
        try
        {
            if (string.IsNullOrEmpty(targetExe) || !File.Exists(targetExe))
            {
                Debug.LogWarning("[ShortcutManager] 目标不存在，跳过快捷方式：" + targetExe);
                return null;
            }

            return PlatformServices.IsWindows
                ? CreateWindows(targetExe, workingDir, iconPath, description, kind)
                : CreateLinux(targetExe, workingDir, iconPath, description, kind);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ShortcutManager] 创建快捷方式失败：" + e.Message);
            return null;
        }
    }

    // ==================================================================
    // Windows
    // ==================================================================

    private static string CreateWindows(string targetExe, string workingDir, string iconPath,
        string description, ShortcutKind kind)
    {
        string folder = kind == ShortcutKind.Desktop
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);

        if (string.IsNullOrEmpty(folder))
            folder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        // CommonPrograms 可能因为权限问题不可写，退回到用户级 Programs
        try
        {
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, ".jmwrite_" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch
        {
            folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Windows", "Start Menu", "Programs");
            Directory.CreateDirectory(folder);
        }

        string name = Path.GetFileNameWithoutExtension(targetExe) + ".lnk";
        string lnkPath = Path.Combine(folder, name);

        // 1) 优先走原生插件：这是唯一能在 Mono 下生成真 .lnk 的路径
        if (TryCreateLnkViaNative(lnkPath, targetExe, workingDir, iconPath, description))
            return lnkPath;

        // 2) 插件不在（或失败）时试 WScript.Shell COM，作为次级兜底
        if (TryCreateLnkViaCom(lnkPath, targetExe, workingDir, iconPath, description))
            return lnkPath;

        // 3) 都不行退回 .url，注意返回的必须是真实写出来的那个文件路径
        string urlPath = TryCreateUrlShortcut(lnkPath, targetExe, iconPath, description);
        return urlPath;
    }

    /// <summary>
    /// 通过原生插件 JumpMeowShortcut.dll 创建真正的 .lnk。
    /// 插件缺失或返回失败时静默返回 false，交给上层兜底。
    /// </summary>
    private static bool TryCreateLnkViaNative(string lnkPath, string targetExe, string workingDir,
        string iconPath, string description)
    {
        try
        {
            int rc = JM_CreateShortcutW(lnkPath, targetExe, workingDir ?? "", iconPath ?? "",
                description ?? "");
            if (rc == 0 && File.Exists(lnkPath))
                return true;

            uint err = JM_GetLastError();
            Debug.LogWarning($"[ShortcutManager] 原生插件创建 .lnk 失败：rc={rc}, err=0x{err:X8}");
            return false;
        }
        catch (DllNotFoundException)
        {
            // Windows x86 构建或插件没打进来时静默降级
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ShortcutManager] 原生插件调用异常：" + e.Message);
            return false;
        }
    }

    /// <summary>用 WScript.Shell 后期绑定创建 .lnk。</summary>
    private static bool TryCreateLnkViaCom(string lnkPath, string targetExe, string workingDir,
        string iconPath, string description)
    {
        try
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
                return false;

            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut",
                BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });

            if (shortcut == null)
                return false;

            Type scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut,
                new object[] { targetExe });
            if (!string.IsNullOrEmpty(workingDir))
            {
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut,
                    new object[] { workingDir });
            }
            if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
            {
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut,
                    new object[] { iconPath + ",0" });
            }
            if (!string.IsNullOrEmpty(description))
            {
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut,
                    new object[] { description });
            }
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);

            return File.Exists(lnkPath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ShortcutManager] COM 创建 .lnk 失败，改用 .url 兜底：" + e.Message);
            return false;
        }
    }

    /// <summary>
    /// COM 不可用时的兜底：写一个 InternetShortcut 格式的文件，Windows 同样会当作快捷方式。
    /// 返回真实写出来的文件路径（.url），失败返回 null。
    /// </summary>
    private static string TryCreateUrlShortcut(string lnkPath, string targetExe, string iconPath,
        string description)
    {
        try
        {
            string urlPath = Path.ChangeExtension(lnkPath, ".url");
            var sb = new StringBuilder();
            sb.AppendLine("[InternetShortcut]");
            sb.AppendLine("URL=" + new Uri(targetExe).AbsoluteUri);
            sb.AppendLine("IconIndex=0");
            if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
                sb.AppendLine("IconFile=" + iconPath);
            if (!string.IsNullOrEmpty(description))
                sb.AppendLine("Comment=" + description);
            File.WriteAllText(urlPath, sb.ToString(), Encoding.UTF8);
            return urlPath;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ShortcutManager] .url 兜底也失败：" + e.Message);
            return null;
        }
    }

    // ==================================================================
    // 原生插件 P/Invoke (Windows)
    // ==================================================================

    private const string NativeDll = "JumpMeowShortcut";

    [DllImport(NativeDll, EntryPoint = "JM_CreateShortcutW", CharSet = CharSet.Unicode,
        CallingConvention = CallingConvention.StdCall)]
    private static extern int JM_CreateShortcutW(string lnkPath, string targetExe,
        string workingDir, string iconPath, string description);

    [DllImport(NativeDll, EntryPoint = "JM_GetLastError",
        CallingConvention = CallingConvention.StdCall)]
    private static extern uint JM_GetLastError();

    // ==================================================================
    // Linux
    // ==================================================================

    private static string CreateLinux(string targetExe, string workingDir, string iconPath,
        string description, ShortcutKind kind)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string desktopDir = Path.Combine(home, "Desktop");
        string appsDir = Path.Combine(home, ".local", "share", "applications");

        string folder = kind == ShortcutKind.Desktop ? desktopDir : appsDir;
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ShortcutManager] 创建目录失败：" + e.Message);
            return null;
        }

        string baseName = Path.GetFileNameWithoutExtension(targetExe);
        string path = Path.Combine(folder, baseName + ".desktop");

        var sb = new StringBuilder();
        sb.AppendLine("[Desktop Entry]");
        sb.AppendLine("Type=Application");
        sb.AppendLine("Name=" + baseName);
        sb.AppendLine("Exec=\"" + targetExe + "\"");
        if (!string.IsNullOrEmpty(workingDir))
            sb.AppendLine("Path=\"" + workingDir + "\"");
        if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
            sb.AppendLine("Icon=\"" + iconPath + "\"");
        else
            sb.AppendLine("Icon=application-x-executable");
        sb.AppendLine("Terminal=false");
        sb.AppendLine("Categories=Utility;");
        if (!string.IsNullOrEmpty(description))
            sb.AppendLine("Comment=" + description);
        sb.AppendLine("StartupNotify=true");

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);

        // 赋予可执行权限
        TryChmod(path, 0x755);

        // 刷新桌面数据库（有就刷，没有就算了）
        TryUpdateDesktopDatabase();

        return path;
    }

    private static void TryChmod(string path, int mode)
    {
        try
        {
            // Windows 上没有 chmod，忽略
            UnixFileHelper.MakeExecutable(path);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ShortcutManager] chmod 失败：" + e.Message);
        }
    }

    private static void TryUpdateDesktopDatabase()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("update-desktop-database",
                "\"" + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".local", "share", "applications") + "\"");
            psi.UseShellExecute = false;
            psi.RedirectStandardError = true;
            psi.RedirectStandardOutput = true;
            var p = System.Diagnostics.Process.Start(psi);
            if (p != null)
            {
                p.WaitForExit(2000);
                if (!p.HasExited)
                    p.Kill();
            }
        }
        catch
        {
            // 没装 update-desktop-database 很正常，忽略
        }
    }

    /// <summary>删除快捷方式。</summary>
    public static bool Remove(string shortcutPath)
    {
        try
        {
            if (string.IsNullOrEmpty(shortcutPath) || !File.Exists(shortcutPath))
                return false;
            File.Delete(shortcutPath);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[ShortcutManager] 删除快捷方式失败：" + e.Message);
            return false;
        }
    }
}
