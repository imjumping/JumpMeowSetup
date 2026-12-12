using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

/// <summary>
/// 向导内置文案。
///
/// 两级来源：
/// 1) 内置表（下面这份），保证任何情况下都有正确文案，不依赖异步资源加载。
/// 2) 安装包里的 TextWithLang 文件，如果存在同名 key 则覆盖内置值。
///    文件列顺序与 TextWithLangOverride 保持一致：简中 | 繁中 | 日 | 韩 | 俄。
///
/// 这样用户既能拿到开箱即用的多语言界面，又能用 TextWithLang 微调措辞。
/// </summary>
public static class UiText
{
    public const string SharedTableName = "Shared Table";

    // ---- 内置文案表 ----
    private static readonly Dictionary<string, string[]> Builtin = new Dictionary<string, string[]>
    {
        // 顺序固定为：简中, 繁中, 英文, 日, 韩, 俄
        { "WizardNext",        new[] { "下一步", "下一步", "Next", "次へ", "다음", "Далее" } },
        { "WizardBack",        new[] { "上一步", "上一步", "Back", "戻る", "이전", "Назад" } },
        { "WizardInstall",     new[] { "安装", "安裝", "Install", "インストール", "설치", "Установить" } },
        { "WizardCancel",      new[] { "取消", "取消", "Cancel", "キャンセル", "취소", "Отмена" } },
        { "WizardClose",       new[] { "关闭", "關閉", "Close", "閉じる", "닫기", "Закрыть" } },
        { "WizardLaunch",      new[] { "启动程序", "啟動程式", "Launch", "起動", "실행", "Запустить" } },
        { "WizardOpenFolder",  new[] { "打开安装目录", "開啟安裝目錄", "Open folder", "フォルダを開く", "폴더 열기", "Открыть папку" } },
        { "WizardFinish",      new[] { "完成", "完成", "Finish", "完了", "완료", "Готово" } },

        { "WizardPreparing",   new[] { "正在准备...", "正在準備...", "Preparing...", "準備中...", "준비 중...", "Подготовка..." } },
        { "WizardDownloading", new[] { "正在下载...", "正在下載...", "Downloading...", "ダウンロード中...", "다운로드 중...", "Загрузка..." } },
        { "WizardCopying",     new[] { "正在安装文件...", "正在安裝檔案...", "Installing files...", "ファイルをインストール中...", "파일 설치 중...", "Установка файлов..." } },
        { "WizardFinalizing",  new[] { "正在收尾...", "正在收尾...", "Finalizing...", "仕上げ中...", "마무리 중...", "Завершение..." } },
        { "WizardDone",        new[] { "安装完成", "安裝完成", "Installation complete", "インストール完了", "설치 완료", "Установка завершена" } },
        { "WizardFailed",      new[] { "安装失败", "安裝失敗", "Installation failed", "インストール失敗", "설치 실패", "Ошибка установки" } },
        { "WizardCancelled",   new[] { "已取消安装", "已取消安裝", "Installation cancelled", "インストール中止", "설치 취소됨", "Установка отменена" } },

        { "WizardInstallingTo", new[] { "正在安装到", "正在安裝到", "Installing to", "インストール先", "설치 위치", "Установка в" } },
        { "WizardSuccessDetail", new[] { "程序已经安装完成，可以现在启动。", "程式已經安裝完成，可以現在啟動。", "The application has been installed. You can launch it now.", "インストールが完了しました。今すぐ起動できます。", "설치가 완료되었습니다. 지금 실행할 수 있습니다.", "Приложение установлено. Можно запустить его прямо сейчас." } },
        { "WizardFailDetail",  new[] { "出错了：", "出錯了：", "Something went wrong: ", "エラーが発生しました: ", "문제가 발생했습니다: ", "Произошла ошибка: " } },
        { "WizardCancelDetail", new[] { "安装已取消，已清理未完成的文件。", "安裝已取消，已清理未完成的檔案。", "Installation cancelled. Partial files were cleaned up.", "インストールを中止しました。未完了のファイルを削除しました。", "설치가 취소되었습니다. 미완성 파일이 정리되었습니다.", "Установка отменена, недоконченные файлы удалены." } },
        { "WizardNoPermission", new[] { "没有写入权限，已自动安装到用户目录。", "沒有寫入權限，已自動安裝到使用者目錄。", "No write permission; installing into your user directory instead.", "書き込み権限がないため、ユーザーディレクトリにインストールします。", "쓰기 권한이 없어 사용자 디렉터리에 설치합니다.", "Нет прав на запись, установка в пользовательский каталог." } },
    };

    // 当前语言在 Builtin 里的下标
    private static int builtinIndex = 0;

    // TextWithLang 文件里的覆盖值：key -> string[]
    private static readonly Dictionary<string, string[]> overrides =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

    private static bool loaded = false;

    /// <summary>当前语言代码，例如 zh-Hans / en。</summary>
    public static string CurrentLocaleCode
    {
        get
        {
            if (LocalizationSettings.HasSettings && LocalizationSettings.SelectedLocale != null)
                return LocalizationSettings.SelectedLocale.Identifier.Code;
            return "zh-Hans";
        }
    }

    private static int IndexForLocale(string code)
    {
        string c = (code ?? "").ToLowerInvariant();
        if (c.StartsWith("zh"))
        {
            if (c.Contains("hant") || c.Contains("tw") || c.Contains("hk") || c.Contains("mo"))
                return 1;
            return 0;
        }
        if (c.StartsWith("en")) return 2;
        if (c.StartsWith("ja")) return 3;
        if (c.StartsWith("ko")) return 4;
        if (c.StartsWith("ru")) return 5;
        return 0;
    }

    /// <summary>初始化：读取 TextWithLang 覆盖，并跟随语言切换。</summary>
    public static void Initialize()
    {
        LoadOverrides();
        loaded = true;

        builtinIndex = IndexForLocale(CurrentLocaleCode);

        if (LocalizationSettings.HasSettings)
            LocalizationSettings.SelectedLocaleChanged += OnLocaleChanged;
    }

    private static void OnLocaleChanged(Locale locale)
    {
        builtinIndex = IndexForLocale(locale != null ? locale.Identifier.Code : "zh-Hans");
    }

    /// <summary>读取 TextWithLang 文件里的覆盖值。</summary>
    private static void LoadOverrides()
    {
        overrides.Clear();
        try
        {
            string path = PackageContext.TextWithLangPath;
            if (!File.Exists(path))
                return;

            foreach (string rawLine in File.ReadAllLines(path))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;

                int sep = line.IndexOf(':');
                if (sep <= 0)
                    continue;

                string key = line.Substring(0, sep).Trim();
                string[] values = line.Substring(sep + 1).Split('|');

                // 文件列顺序：简中, 繁中, 日, 韩, 俄 —— 英文不在文件里，占位为 null
                var arr = new string[6];
                for (int i = 0; i < 5; i++)
                    arr[i] = i < values.Length ? values[i].Trim() : null;
                arr[2] = null; // 英文

                overrides[key] = arr;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[UiText] 读取 TextWithLang 失败：" + e.Message);
        }
    }

    /// <summary>取文案。找不到 key 时返回 key 本身，方便排查。</summary>
    public static string Get(string key)
    {
        if (string.IsNullOrEmpty(key))
            return "";

        if (!loaded)
            Initialize();

        string[] arr;
        if (overrides.TryGetValue(key, out arr))
        {
            int idx = builtinIndex;
            if (idx == 2)
            {
                // 文件里没有英文列，英文退回内置
                idx = -1;
            }
            else if (idx > 2)
            {
                // 日/韩/俄 在文件里的下标要往前挪一格（文件没有英文列）
                idx = idx - 1;
            }

            if (idx >= 0 && idx < arr.Length && !string.IsNullOrEmpty(arr[idx]))
                return arr[idx];
        }

        string[] builtin;
        if (Builtin.TryGetValue(key, out builtin))
        {
            int idx = Mathf.Clamp(builtinIndex, 0, builtin.Length - 1);
            return builtin[idx];
        }

        return key;
    }

    /// <summary>带格式化的取文案。</summary>
    public static string Format(string key, params object[] args)
    {
        string template = Get(key);
        try
        {
            return string.Format(template, args);
        }
        catch
        {
            return template;
        }
    }
}
