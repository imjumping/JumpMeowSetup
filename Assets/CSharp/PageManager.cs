using UnityEngine;
using System.IO;
using System;
using System.Collections.Generic;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization;
using TMPro;

/// <summary>
/// 页面管理：读取安装包配置、维护当前页码、驱动底部按钮栏。
///
/// 页码分配（内置页面）：
///   1 欢迎页    WelcomePage
///   2 选项页    SecondPage（安装目录 + 快捷方式选项）
///   3 许可页    License
///   4 安装中    InstallingPage
///   5 安装完成  FinishedPage
///
/// 内容页数量由 Install.ConfigMeow 里的 SetupMaxPages 决定（2 = 不显示许可页）。
/// 安装中/完成页的页码会在运行时按需修正，保证页码永远连续。
/// </summary>
public class PageManager : MonoBehaviour
{
    public static PageManager instance;
    public static event Action OnConfigLoaded;
    public static bool IsLoaded { get; private set; }

    /// <summary>解析后的安装配置。</summary>
    public static InstallConfig Config { get; set; }

    void Awake()
    {
        if (instance == null)
        {
            instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        // 配置必须在 Awake 里读，不能拖到 Start：
        // Unity 保证所有 Awake 先于所有 Start，而 FileChooser / InstallerController
        // 都在 Start 里读配置，晚一步就会拿到空配置。
        ResolveConfigMeowContent();
    }

    [Header("UI 绑定")]
    [Tooltip("请把界面上的语言下拉框(TMP_Dropdown)拖到这里")]
    public TMP_Dropdown languageDropdown;

    [Header("应用信息 UI 绑定")]
    [Tooltip("显示应用名称的文本 (TextMeshPro)")]
    public TextMeshProUGUI appNameText;
    [Tooltip("显示版本号的文本 (TextMeshPro)")]
    public TextMeshProUGUI versionText;

    public int pages;
    [Header("最大页数")]
    [Tooltip("如果是正式从ide编译出来的，这里改无效。")]
    public int maxpages;

    // 解析后的键值对，保留给旧代码用（SliderForPages / FileChooser 都在用）
    public static List<string[]> configEntries = new List<string[]>();

    public static string GetConfigValue(string key)
    {
        if (Config != null)
        {
            string v;
            if (Config.Raw.TryGetValue(key, out v))
                return v;
            return null;
        }

        foreach (var entry in configEntries)
        {
            if (entry[0] == key)
                return entry[1];
        }
        return null;
    }

    void Start()
    {
        pages = 1;
        InitializeLanguageDropdown();
    }

    private void OnDestroy()
    {
        if (LocalizationSettings.HasSettings)
        {
            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChangedExternally;
        }
    }

    private void ResolveConfigMeowContent()
    {
        string configPath = PackageContext.ConfigPath;

        Config = InstallConfig.Load(configPath);

        // 同步到旧的 configEntries，保证老代码不受影响
        configEntries.Clear();
        foreach (var kv in Config.Raw)
            configEntries.Add(new string[] { kv.Key, kv.Value });

        maxpages = Mathf.Clamp(Config.MaxPages, 1, 32);

        UpdateAppInfoUI();

        IsLoaded = true;
        OnConfigLoaded?.Invoke();
    }

    #region 应用名称与版本号

    private void UpdateAppNameText()
    {
        if (appNameText == null) return;

        string displayName = Config != null ? Config.NameLocal : null;
        if (string.IsNullOrEmpty(displayName))
        {
            appNameText.text = "Unknown App";
            return;
        }

        if (LocalizationSettings.HasSettings && LocalizationSettings.SelectedLocale != null)
        {
            string code = LocalizationSettings.SelectedLocale.Identifier.Code;
            if (code.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                displayName = Config.NameEnglish;
        }

        appNameText.text = displayName;
    }

    private void UpdateAppInfoUI()
    {
        if (versionText != null)
        {
            string version = Config != null ? Config.Version : null;
            versionText.text = string.IsNullOrEmpty(version) ? "Version: Unknown" : $"Version: {version}";
        }
        UpdateAppNameText();
    }

    #endregion

    #region 语言下拉框动态切换逻辑

    private readonly Dictionary<int, string> langCodeMap = new Dictionary<int, string>
    {
        { 0, "zh-Hans" }, // 中文 (简)
        { 1, "zh-TW" },   // 中文 (繁)
        { 2, "en" },      // English
        { 3, "ja" },      // 日本語
        { 4, "ru-RU" },   // Русский
        { 5, "ko-KR" }    // 한국어
    };

    private void InitializeLanguageDropdown()
    {
        if (languageDropdown == null) return;

        languageDropdown.onValueChanged.RemoveListener(OnLanguageDropdownChanged);
        languageDropdown.onValueChanged.AddListener(OnLanguageDropdownChanged);

        if (LocalizationSettings.HasSettings)
        {
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChangedExternally;
            StartCoroutine(SyncDropdownWithCurrentLanguage());
        }
    }

    private System.Collections.IEnumerator SyncDropdownWithCurrentLanguage()
    {
        yield return LocalizationSettings.InitializationOperation;

        if (LocalizationSettings.SelectedLocale != null)
        {
            SyncDropdownIndex(LocalizationSettings.SelectedLocale);
        }
    }

    private void OnSelectedLocaleChangedExternally(Locale locale)
    {
        if (locale != null)
        {
            SyncDropdownIndex(locale);
            UpdateAppNameText();
        }
    }

    private void SyncDropdownIndex(Locale currentLocale)
    {
        if (languageDropdown == null || currentLocale == null) return;

        string currentCode = currentLocale.Identifier.Code;
        int targetIndex = -1;

        foreach (var kvp in langCodeMap)
        {
            if (currentCode.Equals(kvp.Value, StringComparison.OrdinalIgnoreCase) ||
                currentCode.StartsWith(kvp.Value, StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.StartsWith(currentCode, StringComparison.OrdinalIgnoreCase))
            {
                targetIndex = kvp.Key;
                break;
            }
        }

        if (targetIndex != -1 && languageDropdown.value != targetIndex)
        {
            languageDropdown.SetValueWithoutNotify(targetIndex);
            languageDropdown.RefreshShownValue();
        }
    }

    private void OnLanguageDropdownChanged(int index)
    {
        if (langCodeMap.TryGetValue(index, out string targetLangCode))
        {
            SetLanguage(targetLangCode);
        }
    }

    private void SetLanguage(string langCode)
    {
        if (!LocalizationSettings.HasSettings) return;

        var locales = LocalizationSettings.AvailableLocales.Locales;
        foreach (var locale in locales)
        {
            if (locale.Identifier.Code.Equals(langCode, StringComparison.OrdinalIgnoreCase) ||
                locale.Identifier.Code.StartsWith(langCode, StringComparison.OrdinalIgnoreCase))
            {
                if (LocalizationSettings.SelectedLocale != locale)
                {
                    LocalizationSettings.SelectedLocale = locale;
                }
                return;
            }
        }
        Debug.LogWarning($"[PageManager] 未在 Localization 中找到语言代码为 '{langCode}' 的语言！");
    }

    #endregion

    #region 页面跳转

    public void ForwardAdd(int adds)
    {
        if (pages + adds < maxpages)
            pages += adds;
        else
            Debug.Log("超出页数限制，无法增加UI页数");
    }

    /// <summary>页码 +1 并广播。到底了就不动。</summary>
    public void AddPage()
    {
        if (pages < maxpages)
        {
            pages += 1;
            NotifyPageChanged();
        }
    }

    public void PreviousPage()
    {
        if (pages > 1)
        {
            pages -= 1;
            NotifyPageChanged();
        }
    }

    /// <summary>直接跳到某一页（会做边界检查）。</summary>
    public bool GoToPage(int target)
    {
        if (target < 1 || target > maxpages)
        {
            Debug.LogWarning($"[PageManager] 页码 {target} 超出范围 1~{maxpages}");
            return false;
        }

        if (pages == target)
            return true;

        pages = target;
        NotifyPageChanged();
        return true;
    }

    public int CurrentPage { get { return pages; } }

    private readonly List<IPageListener> listeners = new List<IPageListener>();

    private void NotifyPageChanged()
    {
        foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
        {
            if (mb is IPageListener listener)
                listener.OnPageChanged(pages);
        }
    }

    #endregion
}
