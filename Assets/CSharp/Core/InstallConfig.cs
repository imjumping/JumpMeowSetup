using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// Install.ConfigMeow 的解析器。
///
/// 文件格式（大小写不敏感，键名推荐使用下面这些）：
///   name: 程序名字 | English Name
///   version: 1.0.0
///   publisher: 某某公司
///   SetupMaxPages: 5
///   DefaultInstallPath: C:\Program Files
///   PayloadDir: Payload
///   NeedDownloadFromNetwork: false
///   Icon: icon.png
///   AppExe: MyApp.exe
///   UninstallName: 卸载 MyApp
///
/// 块（Block）格式：
///   Files
///   {
///       Program Files/MyApp.exe -> MyApp.exe : exec
///       Data -> Data
///   }
///   Download
///   {
///       https://example.com/payload.zip -> payload.zip
///   }
///   Codes
///   {
///       native/hello.bin
///   }
///
/// 注释：以 // 开头或前面有空格的 // 之后的内容会被忽略（这样 https:// 不会被误伤）。
/// 换行即分割，不使用分号。
/// </summary>
public sealed class InstallConfig
{
    public const string DefaultFileName = "Install.ConfigMeow";

    // ---- 顶层键值（全部小写存储）----
    private readonly Dictionary<string, string> raw =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    // ---- 块内容 ----
    private readonly List<string> fileLines = new List<string>();
    private readonly List<string> downloadLines = new List<string>();
    private readonly List<string> codeLines = new List<string>();

    public IReadOnlyDictionary<string, string> Raw => raw;
    public IReadOnlyList<string> Codes => codeLines;
    public IReadOnlyList<string> DownloadLines => downloadLines;

    // ------------------------------------------------------------------
    // 强类型访问器
    // ------------------------------------------------------------------

    /// <summary>本地化名称（第一个是主语言，第二个是英文）。</summary>
    public string NameLocal { get; private set; } = "Unknown App";
    public string NameEnglish { get; private set; } = "Unknown App";

    public string Version => Get("version", "0.0.0");
    public string Publisher => Get("publisher", "");
    public int MaxPages => GetInt("SetupMaxPages", 5);
    public string DefaultInstallPath => Get("DefaultInstallPath", "");
    public string PayloadDir => Get("PayloadDir", "Payload");
    public bool NeedDownloadFromNetwork => GetBool("NeedDownloadFromNetwork", false);
    public string Icon => Get("icon", "");
    /// <summary>主程序相对安装目录的路径，用于安装完成后启动、创建快捷方式。</summary>
    public string AppExe => Get("AppExe", "");
    public string UninstallName => Get("UninstallName", "");
    public bool LaunchAfterInstall => GetBool("LaunchAfterInstall", true);

    /// <summary>Files 块解析出来的映射表。空表示整包安装到安装目录根。</summary>
    public List<FileMapping> Mappings { get; } = new List<FileMapping>();

    // ------------------------------------------------------------------
    // 载入
    // ------------------------------------------------------------------

    /// <summary>从安装包根目录读取 Install.ConfigMeow。文件不存在时返回一个空配置，不会抛异常。</summary>
    public static InstallConfig LoadFromPackage(string packageRoot)
    {
        string path = Path.Combine(packageRoot, DefaultFileName);
        return Load(path);
    }

    public static InstallConfig Load(string path)
    {
        var cfg = new InstallConfig();
        if (!File.Exists(path))
        {
            UnityEngine.Debug.LogWarning($"[InstallConfig] 未找到配置文件：{path}");
            cfg.ApplyNames();
            return cfg;
        }

        string[] lines = File.ReadAllLines(path);
        cfg.Parse(lines);
        cfg.ApplyNames();
        return cfg;
    }

    private void Parse(string[] lines)
    {
        string pendingBlock = null;
        string activeBlock = null;

        foreach (string rawLine in lines)
        {
            string line = StripComment(rawLine).Trim();

            if (activeBlock != null)
            {
                if (line == "}")
                {
                    activeBlock = null;
                    pendingBlock = null;
                    continue;
                }
                if (line.Length == 0)
                    continue;
                switch (activeBlock)
                {
                    case "files": fileLines.Add(line); break;
                    case "download": downloadLines.Add(line); break;
                    case "codes": codeLines.Add(line); break;
                    default: break;
                }
                continue;
            }

            if (line.Length == 0)
                continue;

            if (line == "{")
            {
                activeBlock = (pendingBlock ?? "unknown").ToLowerInvariant();
                pendingBlock = null;
                continue;
            }
            if (line == "}")
                continue;

            int colon = line.IndexOf(':');
            if (colon > 0 && line.IndexOf('{') < 0)
            {
                string key = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).Trim();
                if (key.Length > 0)
                    raw[key] = value;
                continue;
            }

            // 没有冒号 -> 认为是块标题（例如 Files / Download / Codes）
            pendingBlock = line;
        }

        ParseMappings();
    }

    private void ParseMappings()
    {
        Mappings.Clear();
        foreach (string line in fileLines)
        {
            var m = FileMapping.Parse(line);
            if (m != null)
                Mappings.Add(m);
        }
    }

    /// <summary>去掉行尾注释。只在 // 位于行首或前面是空白时才算注释，避免误伤 https:// 与 UNC 路径。</summary>
    internal static string StripComment(string line)
    {
        if (string.IsNullOrEmpty(line))
            return line;

        int idx = 0;
        while (true)
        {
            idx = line.IndexOf("//", idx, StringComparison.Ordinal);
            if (idx < 0)
                return line;
            if (idx == 0 || line[idx - 1] == ' ' || line[idx - 1] == '\t')
                return line.Substring(0, idx);
            idx += 2;
        }
    }

    private void ApplyNames()
    {
        string rawName = Get("name", "");
        if (string.IsNullOrEmpty(rawName))
        {
            NameLocal = "Unknown App";
            NameEnglish = "Unknown App";
            return;
        }

        string[] parts = rawName.Split('|');
        NameLocal = parts[0].Trim();
        NameEnglish = parts.Length > 1 && parts[1].Trim().Length > 0
            ? parts[1].Trim()
            : NameLocal;
    }

    // ------------------------------------------------------------------
    // 取值助手
    // ------------------------------------------------------------------

    public string Get(string key, string fallback = null)
    {
        string v;
        if (raw.TryGetValue(key, out v) && !string.IsNullOrEmpty(v))
            return v;
        return fallback;
    }

    public int GetInt(string key, int fallback)
    {
        int v;
        string s = Get(key, null);
        if (s != null && int.TryParse(s, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out v))
            return v;
        return fallback;
    }

    public bool GetBool(string key, bool fallback)
    {
        string s = Get(key, null);
        if (s == null)
            return fallback;
        s = s.Trim();
        if (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1" ||
            s.Equals("yes", StringComparison.OrdinalIgnoreCase))
            return true;
        if (s.Equals("false", StringComparison.OrdinalIgnoreCase) || s == "0" ||
            s.Equals("no", StringComparison.OrdinalIgnoreCase))
            return false;
        return fallback;
    }

    /// <summary>下载清单：URL -&gt; 相对安装包根目录的保存文件名。</summary>
    public List<DownloadEntry> DownloadEntries
    {
        get
        {
            var list = new List<DownloadEntry>();
            foreach (string line in downloadLines)
            {
                var e = DownloadEntry.Parse(line);
                if (e != null)
                    list.Add(e);
            }
            return list;
        }
    }
}

/// <summary>Files 块中的一条映射：源（相对于 Payload）-&gt; 目标（相对于安装目录）。</summary>
public sealed class FileMapping
{
    public string Source = "";
    public string Destination = "";
    public bool Executable;
    public bool DesktopShortcut;
    public bool MenuShortcut;
    public bool AddToPath;

    public static FileMapping Parse(string line)
    {
        if (string.IsNullOrEmpty(line))
            return null;

        string src = line, dest = null, flags = null;

        int arrow = line.IndexOf("->", StringComparison.Ordinal);
        if (arrow >= 0)
        {
            src = line.Substring(0, arrow).Trim();
            string rest = line.Substring(arrow + 2).Trim();

            int flagSep = rest.IndexOf(':');
            if (flagSep >= 0)
            {
                dest = rest.Substring(0, flagSep).Trim();
                flags = rest.Substring(flagSep + 1).Trim();
            }
            else
            {
                dest = rest;
            }
        }

        if (src.Length == 0)
            return null;

        // 源没写目标时，目标 = 源的最后一段
        if (string.IsNullOrEmpty(dest))
        {
            int slash = src.LastIndexOfAny(new[] { '/', '\\' });
            dest = slash >= 0 ? src.Substring(slash + 1) : src;
        }

        var m = new FileMapping
        {
            Source = Normalize(src),
            Destination = Normalize(dest),
        };

        if (!string.IsNullOrEmpty(flags))
        {
            foreach (string f in flags.Split(new[] { ' ', ',', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (f.Trim().ToLowerInvariant())
                {
                    case "exec": case "executable": m.Executable = true; break;
                    case "desktop": m.DesktopShortcut = true; break;
                    case "menu": case "startmenu": m.MenuShortcut = true; break;
                    case "path": m.AddToPath = true; break;
                }
            }
        }

        return m;
    }

    internal static string Normalize(string p)
    {
        return p.Replace('\\', '/').Trim();
    }
}

/// <summary>Download 块中的一条：URL -&gt; 保存到安装包根目录的文件名。</summary>
public sealed class DownloadEntry
{
    public string Url = "";
    public string Target = "";

    public static DownloadEntry Parse(string line)
    {
        if (string.IsNullOrEmpty(line))
            return null;
        int arrow = line.IndexOf("->", StringComparison.Ordinal);
        if (arrow < 0)
            return null;
        string url = line.Substring(0, arrow).Trim();
        string target = line.Substring(arrow + 2).Trim();
        if (url.Length == 0)
            return null;
        if (target.Length == 0)
        {
            int slash = url.LastIndexOf('/');
            target = slash >= 0 ? url.Substring(slash + 1) : url;
        }
        return new DownloadEntry { Url = url, Target = target };
    }
}
