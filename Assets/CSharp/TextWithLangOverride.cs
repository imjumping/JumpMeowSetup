using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Components;
using UnityEngine.Localization.Settings;

public class TextWithLangOverride : MonoBehaviour
{
    [Header("Text Key")]
    [Tooltip("TextWithLang 文件中的 Key")]
    public string stringValue;

    [Header("Language Priority")]
    [Tooltip("当前语言缺失时的回退顺序，可以在 Inspector 调整")]
    public List<SystemLanguage> languagePriority =
        new List<SystemLanguage>()
        {
            SystemLanguage.English,
            SystemLanguage.ChineseSimplified,
            SystemLanguage.ChineseTraditional,
            SystemLanguage.Japanese,
            SystemLanguage.Korean,
            SystemLanguage.Russian
        };

    // 自动获取的组件（不再手动拖拽）
    private TMP_Text targetText;
    private LocalizeStringEvent localizeStringEvent;

    // TextWithLang 文件中的语言列顺序
    private readonly SystemLanguage[] fileLanguages =
    {
        SystemLanguage.ChineseSimplified,
        SystemLanguage.ChineseTraditional,
        SystemLanguage.Japanese,
        SystemLanguage.Korean,
        SystemLanguage.Russian
    };

    private Dictionary<SystemLanguage, string> translations =
        new Dictionary<SystemLanguage, string>();

    private string filePath;

    private bool hasKey = false;
    private bool initialized = false;

    /// <summary>
    /// 为 true 时，本组件不再往目标文本里写字。
    /// 向导控制器需要按页面动态切换按钮文案时会打开这个开关，
    /// 由控制器统一负责刷新，避免两边抢着写同一个 Text。
    /// </summary>
    public bool Suppress { get; set; }

    /// <summary>当前生效的文案（最后一次应用的值）。</summary>
    public string CurrentText { get; private set; } = "";

    /// <summary>这个组件对应的 key。</summary>
    public string Key { get { return stringValue; } }

    private void Awake()
    {
        filePath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "TextWithLang"
        );

        // 文件不存在，禁用整个组件
        if (!File.Exists(filePath))
        {
            enabled = false;
            return;
        }

        // ===== 自动检测组件（含子物体） =====
        // TMP：优先当前物体，其次子物体
        if (targetText == null)
            targetText = GetComponent<TMP_Text>();
        if (targetText == null)
            targetText = GetComponentInChildren<TMP_Text>(true);

        // LocalizeStringEvent：优先当前物体，其次子物体
        if (localizeStringEvent == null)
            localizeStringEvent = GetComponent<LocalizeStringEvent>();
        if (localizeStringEvent == null)
            localizeStringEvent = GetComponentInChildren<LocalizeStringEvent>(true);

        LoadTranslations();

        // 如果文件中没有对应 Key
        if (!hasKey)
        {
            ApplyText(stringValue);
            DisableLocalizationEvent();
            initialized = true;
            return;
        }

        StartCoroutine(InitializeLocalization());
    }

    private void OnEnable()
    {
        LocalizationSettings.SelectedLocaleChanged += OnLocaleChanged;
    }

    private void OnDisable()
    {
        LocalizationSettings.SelectedLocaleChanged -= OnLocaleChanged;
    }

    // ==============================
    // 读取文件
    // ==============================

    private void LoadTranslations()
    {
        translations.Clear();
        hasKey = false;

        try
        {
            string[] lines = File.ReadAllLines(filePath);

            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                int separator = line.IndexOf(':');

                if (separator < 0)
                    continue;

                string key = line.Substring(0, separator).Trim();

                if (!string.Equals(
                    key,
                    stringValue,
                    StringComparison.Ordinal
                ))
                    continue;

                hasKey = true;

                string content = line.Substring(separator + 1);

                string[] values = content.Split('|');

                for (int i = 0; i < fileLanguages.Length; i++)
                {
                    if (i >= values.Length)
                        continue;

                    string value = values[i].Trim();

                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        translations[fileLanguages[i]] = value;
                    }
                }

                break;
            }
        }
        catch (Exception e)
        {
            Debug.LogError(
                "[TextWithLangOverride] 文件读取失败: " + e.Message
            );
        }
    }

    // ==============================
    // Localization 初始化
    // ==============================

    private IEnumerator InitializeLocalization()
    {
        yield return LocalizationSettings.InitializationOperation;

        DisableLocalizationEvent();

        initialized = true;

        ApplyLocalizedText();
    }

    // ==============================
    // 语言切换监听
    // ==============================

    private void OnLocaleChanged(Locale locale)
    {
        if (!initialized || !hasKey)
            return;

        ApplyLocalizedText();
    }

    // ==============================
    // 应用语言
    // ==============================

    private void ApplyLocalizedText()
    {
        SystemLanguage currentLanguage = SystemLanguage.Unknown;

        Locale locale = LocalizationSettings.SelectedLocale;

        if (locale != null)
        {
            currentLanguage = GetSystemLanguage(
                locale.Identifier.Code
            );
        }

        // 1. 优先当前 Localization 语言
        if (translations.TryGetValue(
            currentLanguage,
            out string localizedText))
        {
            ApplyText(localizedText);
            return;
        }

        // 2. 按照 Inspector 优先级回退
        foreach (SystemLanguage language in languagePriority)
        {
            if (translations.TryGetValue(
                language,
                out localizedText))
            {
                ApplyText(localizedText);
                return;
            }
        }

        // 3. 所有语言都没有内容
        ApplyText(stringValue);
    }

    // ==============================
    // Locale Code 转 SystemLanguage
    // ==============================

    private SystemLanguage GetSystemLanguage(string localeCode)
    {
        if (string.IsNullOrEmpty(localeCode))
            return SystemLanguage.Unknown;

        string code = localeCode.ToLowerInvariant();

        if (code.StartsWith("zh"))
        {
            if (code.Contains("hant") ||
                code.Contains("tw") ||
                code.Contains("hk") ||
                code.Contains("mo"))
            {
                return SystemLanguage.ChineseTraditional;
            }

            return SystemLanguage.ChineseSimplified;
        }

        if (code.StartsWith("ja"))
            return SystemLanguage.Japanese;

        if (code.StartsWith("ko"))
            return SystemLanguage.Korean;

        if (code.StartsWith("ru"))
            return SystemLanguage.Russian;

        if (code.StartsWith("en"))
            return SystemLanguage.English;

        return SystemLanguage.Unknown;
    }

    // ==============================
    // 设置 TMP 文本
    // ==============================

    private void ApplyText(string value)
    {
        CurrentText = value ?? "";
        if (Suppress)
            return;

        if (targetText != null)
        {
            targetText.text = value;
        }
    }

    /// <summary>
    /// 按当前语言算出这个 key 对应的文案，但不写进目标文本。
    /// 供向导控制器在动态切换按钮文案时取"底稿"。
    /// </summary>
    public string GetTextForCurrentLanguage()
    {
        SystemLanguage current = SystemLanguage.Unknown;
        Locale locale = LocalizationSettings.SelectedLocale;
        if (locale != null)
            current = GetSystemLanguage(locale.Identifier.Code);

        string text;
        if (current != SystemLanguage.Unknown && translations.TryGetValue(current, out text))
            return text;

        foreach (SystemLanguage language in languagePriority)
        {
            if (translations.TryGetValue(language, out text))
                return text;
        }

        return stringValue;
    }

    // ==============================
    // 禁用 Localization Event
    // ==============================

    private void DisableLocalizationEvent()
    {
        if (localizeStringEvent != null)
        {
            localizeStringEvent.enabled = false;
        }
    }
}