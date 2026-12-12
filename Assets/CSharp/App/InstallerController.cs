using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// 安装向导控制器：把"页面流转"和"真正的安装"串起来。
///
/// 页面模型（页码连续，SetupMaxPages 决定是否显示许可页）：
///   1 欢迎页      原有 WelcomePage
///   2 选项页      原有 SecondPage（安装目录 + 三个勾选框）
///   3 许可页      原有 License（SetupMaxPages >= 3 时出现）
///   4 安装中      新增 InstallingPage
///   5 安装完成    新增 FinishedPage
///
/// 底部四个按钮的语义（沿用 README 里的约定）：
///   FirstButton   一般不用（向导里留空）
///   SecondButton  一般不用（完成页用来"打开安装目录"）
///   ThirdButton   上一步 / 取消安装
///   FourthButton  下一步 / 安装 / 完成
/// </summary>
public class InstallerController : MonoBehaviour
{
    public static InstallerController Instance;

    [Header("核心组件")]
    public PageManager pageManager;
    public InstallEngine engine;
    public NetworkDownloader downloader;

    [Header("选项页")]
    public FileChooser fileChooser;
    public CheckMarkChecker checkMarks;

    [Header("页面（留空则运行时按名字查找）")]
    public GameObject licensePageRoot;
    public InstallerUiRefs installingUi;
    public InstallerUiRefs finishedUi;

    [Header("自动运行（测试用）")]
    public bool autoStartInstall = false;

    // ---- 命令行参数 ----
    private bool exitWhenDone;
    private bool noShortcuts;
    private bool noLaunch;
    private string cmdInstallDir = null;
    private bool cmdUninstall = false;

    // ---- 底部按钮栏 ----
    private Button btnFirst, btnSecond, btnThird, btnFourth;
    private TMP_Text lblFirst, lblSecond, lblThird, lblFourth;
    private TextWithLangOverride ovFirst, ovSecond, ovThird, ovFourth;

    // ---- 状态 ----
    private InstallConfig config;

    /// <summary>当前解析出来的安装配置。</summary>
    public InstallConfig Config { get { return config; } }

    [SerializeField]
    private InstallOptions options = new InstallOptions();

    public string installDir = "";
    private bool installRunning;
    private bool installSucceeded;
    private string lastError = "";
    private string mainExecutable = "";

    private int contentPages;   // 2 或 3
    private int installPage;    // contentPages + 1
    private int finishedPage;   // contentPages + 2

    void Awake()
    {
        if (Instance == null)
            Instance = this;
    }

    void Start()
    {
        UiText.Initialize();

        ParseCommandLine();

        if (pageManager == null)
            pageManager = PageManager.instance;

        config = PageManager.Config;
        if (config == null)
        {
            config = InstallConfig.Load(PackageContext.ConfigPath);
            PageManager.Config = config;
        }

        BuildPageModel();
        CollectUi();
        WireButtons();
        CollectOptions();

        // 场景里的按钮默认是 AddPage / PreviousPage，这里换成向导逻辑
        pageManager.maxpages = finishedPage;

        ApplyPage(pageManager.CurrentPage);

        if (cmdUninstall)
        {
            RunUninstall();
            return;
        }

        if (autoStartInstall || cmdInstallDir != null)
            StartInstall();
    }

    /// <summary>
    /// 命令行开关（给自动化测试和无人值守安装用）：
    ///   --auto-install        跳过向导直接安装
    ///   --install-to &lt;目录&gt;  指定安装目录
    ///   --no-shortcuts        不创建快捷方式、不改 PATH
    ///   --no-launch           安装完不自动启动程序
    ///   --exit-when-done      装完退出
    ///   --uninstall           执行卸载
    /// </summary>
    private void ParseCommandLine()
    {
        string[] args;
        try
        {
            args = System.Environment.GetCommandLineArgs();
        }
        catch
        {
            return;
        }

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (string.IsNullOrEmpty(a))
                continue;

            if (a == "--auto-install")
                autoStartInstall = true;
            else if (a == "--exit-when-done")
                exitWhenDone = true;
            else if (a == "--no-shortcuts")
                noShortcuts = true;
            else if (a == "--no-launch")
                noLaunch = true;
            else if (a == "--uninstall")
                cmdUninstall = true;
            else if (a == "--install-to" && i + 1 < args.Length)
            {
                cmdInstallDir = args[++i];
            }
        }
    }

    /// <summary>执行卸载流程。</summary>
    private void RunUninstall()
    {
        string dir = cmdInstallDir;
        if (string.IsNullOrEmpty(dir))
        {
            // 没指定就找同目录下的安装记录
            dir = Path.GetDirectoryName(PackageContext.PackageRoot);
        }

        string message;
        bool ok = UninstallManager.PerformUninstall(dir, out message);
        Debug.Log("[InstallerController] " + message);

        if (exitWhenDone)
            CloseApp();
        else if (installingUi != null)
        {
            SetStatus(ok ? UiText.Get("WizardDone") : UiText.Get("WizardFailed"), message);
        }
    }

    // ==================================================================
    // 页面模型
    // ==================================================================

    private void BuildPageModel()
    {
        // SetupMaxPages: 2 = 不显示许可页；>=3 = 显示许可页。
        // 更多页留给以后自定义内容页，先夹到 3。
        contentPages = Mathf.Clamp(config != null ? config.MaxPages : 3, 2, 3);
        installPage = contentPages + 1;
        finishedPage = contentPages + 2;
    }

    private void CollectUi()
    {
        // 底部按钮栏
        // 注意：按钮挂在 Buttons/Bottom 下，而控制器在 PageManage 上，
        // 所以必须从整个场景里找，不能只在自己的子物体里找。
        GameObject first = FindInScene("FirstButton");
        GameObject second = FindInScene("SecondButton");
        GameObject third = FindInScene("ThirdButton");
        GameObject fourth = FindInScene("FourthButton");

        btnFirst = first != null ? first.GetComponent<Button>() : null;
        btnSecond = second != null ? second.GetComponent<Button>() : null;
        btnThird = third != null ? third.GetComponent<Button>() : null;
        btnFourth = fourth != null ? fourth.GetComponent<Button>() : null;

        lblFirst = FindLabel(first);
        lblSecond = FindLabel(second);
        lblThird = FindLabel(third);
        lblFourth = FindLabel(fourth);

        // 按钮文案由控制器统一管理，禁用它们自己的覆盖组件避免抢写
        ovFirst = first != null ? first.GetComponentInChildren<TextWithLangOverride>() : null;
        ovSecond = second != null ? second.GetComponentInChildren<TextWithLangOverride>() : null;
        ovThird = third != null ? third.GetComponentInChildren<TextWithLangOverride>() : null;
        ovFourth = fourth != null ? fourth.GetComponentInChildren<TextWithLangOverride>() : null;

        if (ovFirst != null) ovFirst.Suppress = true;
        if (ovSecond != null) ovSecond.Suppress = true;
        if (ovThird != null) ovThird.Suppress = true;
        if (ovFourth != null) ovFourth.Suppress = true;

        // LocalizeStringEvent 也会在语言切换时改文案，一并关掉
        DisableLocalizeEvent(first);
        DisableLocalizeEvent(second);
        DisableLocalizeEvent(third);
        DisableLocalizeEvent(fourth);

        // 语言切换后重新贴一遍当前页的按钮文案
        if (UnityEngine.Localization.Settings.LocalizationSettings.HasSettings)
        {
            UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocaleChanged +=
                OnLocaleChangedForButtons;
        }

        // 许可页
        if (licensePageRoot == null)
        {
            GameObject go = GameObject.Find("License");
            if (go != null)
                licensePageRoot = go;
        }
        if (licensePageRoot != null && contentPages < 3)
            licensePageRoot.SetActive(false);

        // 安装中 / 完成页
        if (installingUi == null)
        {
            GameObject go = GameObject.Find("InstallingPage");
            if (go != null)
                installingUi = go.GetComponent<InstallerUiRefs>();
        }
        if (finishedUi == null)
        {
            GameObject go = GameObject.Find("FinishedPage");
            if (go != null)
                finishedUi = go.GetComponent<InstallerUiRefs>();
        }

        // 安装中/完成页的页码要跟着内容页数量走
        if (installingUi != null && installingUi.pageChanger != null)
            installingUi.pageChanger.MyPage = installPage;
        if (finishedUi != null && finishedUi.pageChanger != null)
            finishedUi.pageChanger.MyPage = finishedPage;
    }

    private void WireButtons()
    {
        if (btnThird != null)
        {
            btnThird.onClick = new Button.ButtonClickedEvent();
            btnThird.onClick.AddListener(OnPrevious);
        }
        if (btnFourth != null)
        {
            btnFourth.onClick = new Button.ButtonClickedEvent();
            btnFourth.onClick.AddListener(OnNext);
        }
        if (btnSecond != null)
        {
            btnSecond.onClick = new Button.ButtonClickedEvent();
            btnSecond.onClick.AddListener(OnOpenFolder);
        }
        if (btnFirst != null)
        {
            btnFirst.onClick = new Button.ButtonClickedEvent();
            btnFirst.onClick.AddListener(OnCancel);
        }
    }

    private void CollectOptions()
    {
        if (checkMarks == null) return;
        options.createDesktopShortcut = checkMarks.DesktopShortcut;
        options.createStartMenuShortcut = checkMarks.ApplicationMenuShortcut;
        options.addToPath = checkMarks.AddToPath;

        if (noShortcuts)
        {
            options.createDesktopShortcut = false;
            options.createStartMenuShortcut = false;
            options.addToPath = false;
        }
        if (noLaunch)
            options.launchAfterInstall = false;
    }

    private static void DisableLocalizeEvent(GameObject button)
    {
        if (button == null) return;
        foreach (var ev in button.GetComponentsInChildren<UnityEngine.Localization.Components.LocalizeStringEvent>(true))
            ev.enabled = false;
    }

    private void OnLocaleChangedForButtons(UnityEngine.Localization.Locale locale)
    {
        if (pageManager != null)
            ApplyPage(pageManager.CurrentPage);
    }

    // ==================================================================
    // 按钮回调
    // ==================================================================

    /// <summary>第四个按钮：下一步 / 安装 / 完成。</summary>
    public void OnNext()
    {
        int page = pageManager.CurrentPage;

        if (page == 1)
        {
            GoTo(2);
            return;
        }

        if (page >= 2 && page < installPage)
        {
            // 最后一个内容页 -> 开始安装
            if (page == installPage - 1)
                StartInstall();
            else
                GoTo(page + 1);
            return;
        }

        if (page == finishedPage)
        {
            CloseApp();
            return;
        }
    }

    /// <summary>第三个按钮：上一步 / 取消安装。</summary>
    public void OnPrevious()
    {
        int page = pageManager.CurrentPage;

        if (page == installPage)
        {
            CancelInstall();
            return;
        }

        if (page > 1 && page < installPage)
            GoTo(page - 1);
    }

    /// <summary>第一个按钮：取消 / 退出。</summary>
    public void OnCancel()
    {
        if (installRunning)
        {
            CancelInstall();
            return;
        }

        if (pageManager.CurrentPage <= 1)
            CloseApp();
    }

    /// <summary>完成页：打开安装目录。</summary>
    public void OnOpenFolder()
    {
        if (!string.IsNullOrEmpty(installDir))
            PlatformServices.OpenPath(installDir);
    }

    /// <summary>完成页：启动刚装好的程序。</summary>
    public void OnLaunch()
    {
        if (!string.IsNullOrEmpty(mainExecutable) && File.Exists(mainExecutable))
        {
            PlatformServices.LaunchExecutable(mainExecutable, installDir);
            CloseApp();
        }
        else
        {
            Debug.LogWarning("[InstallerController] 主程序不存在：" + mainExecutable);
        }
    }

    private void GoTo(int page)
    {
        pageManager.GoToPage(page);
        ApplyPage(page);
    }

    private void CloseApp()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ==================================================================
    // 安装流程
    // ==================================================================

    private void StartInstall()
    {
        if (installRunning)
            return;

        CollectOptions();

        // 安装目录
        if (!string.IsNullOrEmpty(cmdInstallDir))
        {
            installDir = cmdInstallDir;
        }
        else if (fileChooser != null && !string.IsNullOrEmpty(fileChooser.INSTALLDIR))
        {
            installDir = fileChooser.INSTALLDIR;
        }
        else
        {
            bool fellBack;
            string appName = config != null ? config.NameLocal : "MyProgram";
            installDir = PlatformServices.ResolveInstallDir(
                config != null ? config.DefaultInstallPath : null, appName, out fellBack);
        }

        string payloadRoot = PackageContext.PayloadRoot(config);
        var manifest = PayloadManifest.LoadFrom(payloadRoot) ?? PayloadManifest.Scan(payloadRoot);

        Debug.Log($"[InstallerController] 开始安装 -> {installDir}（{manifest.files.Count} 个文件，{manifest.totalSize} 字节）");

        if (engine == null)
            engine = gameObject.GetComponent<InstallEngine>() ?? gameObject.AddComponent<InstallEngine>();
        if (downloader == null)
            downloader = gameObject.GetComponent<NetworkDownloader>() ?? gameObject.AddComponent<NetworkDownloader>();

        engine.OnProgress -= OnInstallProgress;
        engine.OnProgress += OnInstallProgress;
        engine.OnFinished -= OnInstallFinished;
        engine.OnFinished += OnInstallFinished;

        installRunning = true;
        installSucceeded = false;
        lastError = "";

        // 需要先下载的情况
        if (config != null && config.NeedDownloadFromNetwork && config.DownloadEntries.Count > 0)
        {
            downloader.OnProgress -= OnDownloadProgress;
            downloader.OnProgress += OnDownloadProgress;
            downloader.OnFinished -= OnDownloadFinished;
            downloader.OnFinished += OnDownloadFinished;
            SetStatus(UiText.Get("WizardDownloading"), "");
            downloader.Begin(config.DownloadEntries, payloadRoot);
            GoTo(installPage);
            return;
        }

        engine.Configure(config, installDir, options, manifest, payloadRoot);
        SetStatus(UiText.Get("WizardPreparing"), "");
        GoTo(installPage);
        engine.Begin();
    }

    private void CancelInstall()
    {
        if (!installRunning) return;

        if (engine != null && engine.IsRunning)
            engine.Cancel();
        if (downloader != null && downloader.IsRunning)
            downloader.Cancel();

        installRunning = false;
        SetStatus(UiText.Get("WizardCancelled"), UiText.Get("WizardCancelDetail"));
        GoTo(installPage - 1);
    }

    private void OnDownloadProgress(string url, long done, long total)
    {
        SetStatus(UiText.Get("WizardDownloading"),
            string.Format("{0} ({1:0.0} MB / {2:0.0} MB)", url, done / 1048576.0, total / 1048576.0));
        SetProgress(total > 0 ? (float)(done / (double)total) : -1f, -1);
    }

    private void OnDownloadFinished(bool success, string message)
    {
        if (!success)
        {
            installRunning = false;
            SetStatus(UiText.Get("WizardFailed"), UiText.Get("WizardFailDetail") + message);
            return;
        }

        string payloadRoot = PackageContext.PayloadRoot(config);
        var manifest = PayloadManifest.LoadFrom(payloadRoot) ?? PayloadManifest.Scan(payloadRoot);
        engine.Configure(config, installDir, options, manifest, payloadRoot);
        SetStatus(UiText.Get("WizardPreparing"), "");
        engine.Begin();
    }

    private void OnInstallProgress(InstallSnapshot s)
    {
        switch (s.stage)
        {
            case InstallStage.Preparing:
                SetStatus(UiText.Get("WizardPreparing"), "");
                break;
            case InstallStage.Copying:
                SetStatus(UiText.Get("WizardCopying"), s.currentFile);
                break;
            case InstallStage.Finalizing:
                SetStatus(UiText.Get("WizardFinalizing"), "");
                break;
        }

        SetProgress(s.Normalized, s.fileCount > 0 ? (int)(s.fileIndex * 100L / s.fileCount) : -1);
    }

    private void OnInstallFinished(InstallOutcome outcome)
    {
        installRunning = false;
        installSucceeded = outcome.succeeded;
        lastError = outcome.errorMessage ?? "";
        mainExecutable = outcome.mainExecutable ?? "";

        if (outcome.succeeded)
        {
            SetStatus(UiText.Get("WizardDone"), UiText.Get("WizardSuccessDetail"));
            SetProgress(1f, 100);

            if (finishedUi != null)
            {
                if (finishedUi.finishedTitle != null)
                    finishedUi.finishedTitle.text = UiText.Get("WizardDone");
                if (finishedUi.finishedDetail != null)
                    finishedUi.finishedDetail.text = UiText.Get("WizardSuccessDetail");
            }

            GoTo(finishedPage);

            if (options.launchAfterInstall && config != null && config.LaunchAfterInstall &&
                !noLaunch && !string.IsNullOrEmpty(mainExecutable) && File.Exists(mainExecutable))
            {
                PlatformServices.LaunchExecutable(mainExecutable, installDir);
            }

            if (exitWhenDone)
                CloseApp();
        }
        else if (outcome.cancelled)
        {
            SetStatus(UiText.Get("WizardCancelled"), UiText.Get("WizardCancelDetail"));
            if (exitWhenDone)
                CloseApp();
        }
        else
        {
            SetStatus(UiText.Get("WizardFailed"), UiText.Get("WizardFailDetail") + lastError);
            if (exitWhenDone)
                CloseApp();
        }
    }

    // ==================================================================
    // UI 刷新
    // ==================================================================

    private void ApplyPage(int page)
    {
        // 底部按钮栏按页面切换
        SetButton(btnFirst, lblFirst, page == 1 ? null : null);
        SetButton(btnSecond, lblSecond, page == finishedPage ? UiText.Get("WizardOpenFolder") : null);
        SetButton(btnThird, lblThird,
            page == installPage ? UiText.Get("WizardCancel") :
            (page > 1 && page < installPage ? UiText.Get("WizardBack") : null));
        SetButton(btnFourth, lblFourth,
            page == installPage ? null :
            page == finishedPage ? UiText.Get("WizardClose") :
            page == installPage - 1 ? UiText.Get("WizardInstall") :
            UiText.Get("WizardNext"));
    }

    private void SetButton(Button btn, TMP_Text label, string text)
    {
        if (btn == null) return;

        bool visible = !string.IsNullOrEmpty(text);
        btn.gameObject.SetActive(visible);
        btn.interactable = visible;

        if (visible && label != null)
            label.text = text;
    }

    private void SetStatus(string status, string detail)
    {
        if (installingUi == null) return;
        if (installingUi.statusText != null)
            installingUi.statusText.text = status;
        if (installingUi.detailText != null)
            installingUi.detailText.text = detail;
    }

    private void SetProgress(float normalized, int percent)
    {
        if (installingUi == null) return;

        if (installingUi.progressSlider != null)
        {
            // normalized < 0 表示总量未知 -> 用不确定态
            installingUi.progressSlider.value = normalized < 0
                ? installingUi.progressSlider.value
                : normalized;
        }

        if (installingUi.percentText != null)
        {
            if (percent >= 0)
                installingUi.percentText.text = percent + "%";
            else if (normalized >= 0)
                installingUi.percentText.text = Mathf.RoundToInt(normalized * 100f) + "%";
            else
                installingUi.percentText.text = "";
        }
    }

    // ==================================================================
    // 工具
    // ==================================================================

    private static TMP_Text FindLabel(GameObject button)
    {
        if (button == null) return null;
        TMP_Text t = button.GetComponentInChildren<TMP_Text>(true);
        return t;
    }

    /// <summary>从整个场景里按名字找物体（含未激活的）。</summary>
    private static GameObject FindInScene(string name)
    {
        var all = Resources.FindObjectsOfTypeAll<Transform>();
        foreach (var t in all)
        {
            if (t.name == name && t.gameObject.scene.IsValid())
                return t.gameObject;
        }
        return null;
    }
}
