using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 收集选项页三个勾选框的状态：桌面快捷方式、应用菜单快捷方式、加入系统 PATH。
/// </summary>
public class CheckMarkChecker : MonoBehaviour, IPageListener
{
    [Header("勾选框")]
    [Tooltip("创建桌面快捷方式")]
    public Toggle ShortToggle;
    [Tooltip("创建开始菜单 / 应用菜单快捷方式")]
    public Toggle ApplicationMenuToggle;
    [Tooltip("把程序目录加入系统 PATH")]
    public Toggle PATHToggle;

    [Header("离开选项页时记录页码")]
    public int WhenCheckToggle = 3;

    /// <summary>历史快照，保持原有字段名以兼容旧代码。</summary>
    public static bool[] CheckData = { true, true, true };

    /// <summary>
    /// Toggle 没在场景里绑定时不能一律返回 false —— 那会让快捷方式/PATH 静默失效。
    /// 未绑定就按"默认开启"处理（与 InstallOptions.Default() 一致）。
    /// </summary>
    public bool DesktopShortcut
    {
        get { return ShortToggle == null || ShortToggle.isOn; }
    }

    public bool ApplicationMenuShortcut
    {
        get { return ApplicationMenuToggle == null || ApplicationMenuToggle.isOn; }
    }

    public bool AddToPath
    {
        get { return PATHToggle == null || PATHToggle.isOn; }
    }

    public void OnPageChanged(int newPage)
    {
        if (newPage != WhenCheckToggle)
            return;

        CheckData[0] = DesktopShortcut;
        CheckData[1] = ApplicationMenuShortcut;
        CheckData[2] = AddToPath;
    }
}
