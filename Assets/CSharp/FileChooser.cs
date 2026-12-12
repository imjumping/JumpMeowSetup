using UnityEngine;
using SFB;
using TMPro;
using System.IO;

/// <summary>
/// 安装目录选择器。
///
/// 目录约定：
/// - Install.ConfigMeow 里的 DefaultInstallPath 如果已经以程序名结尾，就当作完整安装目录；
/// - 否则把它当作父目录，程序名自动拼在后面。
/// - 没有写权限时会自动降级到用户级目录（Windows: %LOCALAPPDATA%\Programs，Linux: ~/.local/share）。
/// </summary>
[RequireComponent(typeof(TextMeshProUGUI))]
public class FileChooser : MonoBehaviour
{
    private TextMeshProUGUI fileshower;

    /// <summary>父目录。</summary>
    private string BASEINSTALLDIR;

    /// <summary>最终安装目录（父目录 + 程序名）。</summary>
    public string INSTALLDIR { get; private set; }

    /// <summary>目录发生变化时通知外部。</summary>
    public System.Action<string> OnInstallDirChanged;

    /// <summary>是否因为权限不足而降级过。</summary>
    public bool FellBackToUserDir { get; private set; }

    void Start()
    {
        fileshower = GetComponent<TextMeshProUGUI>();

        // 1. 确定父目录
        string configPath = PageManager.GetConfigValue("DefaultInstallPath");
        if (!string.IsNullOrEmpty(configPath))
        {
            BASEINSTALLDIR = configPath.Trim();
        }
        else
        {
            BASEINSTALLDIR = PlatformServices.DefaultInstallBaseDir();
        }

        // 2. 统一计算最终目录，并显示
        RebuildInstallDir();
    }

    /// <summary>打开系统目录选择器。</summary>
    public void choosefiletoinstalldir()
    {
        string startDir = string.IsNullOrEmpty(BASEINSTALLDIR)
            ? PlatformServices.DefaultInstallBaseDir()
            : BASEINSTALLDIR;

        // StartInParentFolder 要求目录确实存在，否则原生插件可能报错
        if (!Directory.Exists(startDir))
        {
            try { Directory.CreateDirectory(startDir); } catch { }
        }

        string[] paths = StandaloneFileBrowser.OpenFolderPanel(
            "Install Files To...", startDir, false);

        if (paths != null && paths.Length > 0 && !string.IsNullOrEmpty(paths[0]))
        {
            string selectedFolder = paths[0];
            Debug.Log("选择的安装目录：" + selectedFolder);

            // 用户选的是"要装到哪"，当父目录用，程序名再拼上
            BASEINSTALLDIR = selectedFolder;
            RebuildInstallDir();
        }
        else
        {
            Debug.Log("用户取消了选择");
        }
    }

    /// <summary>统一计算最终安装目录。</summary>
    private void RebuildInstallDir()
    {
        InstallConfig config = PageManager.Config;
        string appName = config != null ? config.NameLocal : null;
        if (string.IsNullOrEmpty(appName))
            appName = "MyProgram";

        bool fellBack;
        INSTALLDIR = PlatformServices.ResolveInstallDir(BASEINSTALLDIR, appName, out fellBack);
        FellBackToUserDir = fellBack;

        if (fileshower != null)
            fileshower.text = INSTALLDIR;

        if (OnInstallDirChanged != null)
            OnInstallDirChanged(INSTALLDIR);
    }
}
