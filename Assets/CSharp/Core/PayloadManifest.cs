using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>Payload 里的一个文件条目。字段名用 JsonUtility 序列化，保持简短。</summary>
[Serializable]
public class PayloadEntry
{
    /// <summary>相对于 Payload 根目录的路径，统一使用 '/'。</summary>
    public string path;
    /// <summary>字节数。</summary>
    public long size;
    /// <summary>是否为可执行文件（Windows 看扩展名，Linux 看执行位）。</summary>
    public bool executable;
}

/// <summary>
/// Payload 清单。打包时由 SetupPackageBuilder 生成，安装时用来：
/// 1) 提前知道总大小（进度条才有意义）
/// 2) 记录已安装文件（卸载时精确删除）
/// </summary>
[Serializable]
public class PayloadManifest
{
    public List<PayloadEntry> files = new List<PayloadEntry>();
    public long totalSize;
    public string appVersion = "";
    public string appName = "";

    public const string FileName = "manifest.json";

    public string ToJson()
    {
        return JsonUtility.ToJson(this, true);
    }

    public static PayloadManifest FromJson(string json)
    {
        if (string.IsNullOrEmpty(json))
            return new PayloadManifest();
        try
        {
            var m = JsonUtility.FromJson<PayloadManifest>(json);
            return m ?? new PayloadManifest();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PayloadManifest] 解析失败：" + e.Message);
            return new PayloadManifest();
        }
    }

    public static PayloadManifest LoadFrom(string payloadRoot)
    {
        string path = Path.Combine(payloadRoot, FileName);
        if (!File.Exists(path))
            return null;
        return FromJson(File.ReadAllText(path, Encoding.UTF8));
    }

    /// <summary>扫描目录生成清单（打包器和运行时兜底都用得上）。</summary>
    public static PayloadManifest Scan(string payloadRoot, string appName = "", string version = "")
    {
        var manifest = new PayloadManifest
        {
            appName = appName ?? "",
            appVersion = version ?? "",
        };

        if (!Directory.Exists(payloadRoot))
            return manifest;

        string[] all = Directory.GetFiles(payloadRoot, "*", SearchOption.AllDirectories);
        Array.Sort(all, StringComparer.Ordinal); // 保证打包结果可复现

        foreach (string file in all)
        {
            string rel = file.Substring(payloadRoot.Length).TrimStart('/', '\\');
            rel = rel.Replace('\\', '/');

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
        if (ext == ".exe" || ext == ".bat" || ext == ".cmd" || ext == ".com" || ext == ".msi" || ext == ".sh")
            return true;
        // Linux：看有没有执行位
        return UnixFileHelper.IsExecutable(path);
    }
}

/// <summary>
/// 安装记录，安装完成后写进安装目录，卸载器据此精确删除。
/// </summary>
[Serializable]
public class InstalledRecord
{
    public string installDir = "";
    public string appName = "";
    public string version = "";
    public string installedAt = "";
    public string publisher = "";

    /// <summary>安装目录内的相对路径（'/' 分隔）。</summary>
    public List<string> files = new List<string>();
    /// <summary>安装器在安装目录外创建的快捷方式绝对路径。</summary>
    public List<string> shortcuts = new List<string>();
    /// <summary>安装器改动过的 PATH（记录原值，卸载时还原）。</summary>
    public string pathBackup = "";
    public bool pathModified = false;
    /// <summary>被加入 PATH 的目录，卸载时从这里移除。</summary>
    public string pathDir = "";
    /// <summary>注册到"应用和功能"的注册表键，卸载时整棵删掉。</summary>
    public string registryKey = "";

    public const string FileName = "installed.json";

    public string ToJson()
    {
        return JsonUtility.ToJson(this, true);
    }

    public static InstalledRecord FromJson(string json)
    {
        if (string.IsNullOrEmpty(json))
            return null;
        try
        {
            return JsonUtility.FromJson<InstalledRecord>(json);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[InstalledRecord] 解析失败：" + e.Message);
            return null;
        }
    }
}

/// <summary>
/// 安装包内的路径约定。所有路径都相对于"安装包根目录"，
/// 也就是引导器把内容解压到的那个临时目录（或 Unity 播放器所在目录）。
/// </summary>
public static class PackageContext
{
    /// <summary>
    /// 安装包根目录。
    ///
    /// 注意：Unity 的 Mono 在 Windows 上会把 AppDomain.BaseDirectory 设成
    /// "xxx\JumpMeowSetup.exe\"（带结尾反斜杠的 exe 完整路径），而不是目录，
    /// 所以不能直接用它拼路径。这里统一从可执行文件本身推导。
    /// </summary>
    public static string PackageRoot
    {
        get { return ComputePackageRoot(); }
    }

    private static string cachedRoot;

    private static string ComputePackageRoot()
    {
        if (!string.IsNullOrEmpty(cachedRoot))
            return cachedRoot;

#if UNITY_EDITOR
        // 编辑器里用项目根目录，方便在 Play 模式里调
        string projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (!string.IsNullOrEmpty(projectRoot))
        {
            cachedRoot = projectRoot;
            return cachedRoot;
        }
#endif

        // 环境变量可以手动指定（测试用）
        string env = Environment.GetEnvironmentVariable("JUMP_MEOW_PACKAGE");
        if (!string.IsNullOrEmpty(env) && Directory.Exists(env))
        {
            cachedRoot = env;
            return cachedRoot;
        }

        // 从当前可执行文件反推目录
        try
        {
            string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
            if (!string.IsNullOrEmpty(exe))
            {
                string dir = Path.GetDirectoryName(exe);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    cachedRoot = dir;
                    return cachedRoot;
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PackageContext] 取可执行文件路径失败：" + e.Message);
        }

        // 兜底：把 BaseDirectory 末尾的分隔符去掉，
        // 如果最后一段看起来像文件名（带扩展名），再退一层
        string baseDir = AppDomain.CurrentDomain.BaseDirectory ?? "";
        string trimmed = baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string leaf = Path.GetFileName(trimmed);
        if (!string.IsNullOrEmpty(leaf) && leaf.IndexOf('.') > 0)
        {
            string parent = Path.GetDirectoryName(trimmed);
            if (!string.IsNullOrEmpty(parent))
                trimmed = parent;
        }

        cachedRoot = trimmed;
        return cachedRoot;
    }

    public static string ConfigPath
    {
        get { return Path.Combine(PackageRoot, InstallConfig.DefaultFileName); }
    }

    public static string TextWithLangPath
    {
        get { return Path.Combine(PackageRoot, "TextWithLang"); }
    }

    public static string PayloadRoot(InstallConfig config)
    {
        string dir = config != null ? config.PayloadDir : "Payload";
        if (string.IsNullOrEmpty(dir))
            dir = "Payload";
        return Path.Combine(PackageRoot, dir.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>原生引导器 / 卸载器在安装包里的位置。</summary>
    public static string NativeToolPath(string name)
    {
        return Path.Combine(PackageRoot, name);
    }
}
