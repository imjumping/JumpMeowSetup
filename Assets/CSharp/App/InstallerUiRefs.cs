using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// 安装中 / 安装完成两个页面的 UI 引用。由 SetupUIBuilder 在编辑场景时自动填好，
/// 运行时直接读，不用按名字到处找。
/// </summary>
public class InstallerUiRefs : MonoBehaviour
{
    /// <summary>页面定位器（决定这一页在第几屏）。</summary>
    public PageChanger pageChanger;

    [Header("安装中页面")]
    /// <summary>大字状态，例如"正在安装文件..."。</summary>
    public TMP_Text statusText;
    /// <summary>小字详情，例如当前文件名、速度。</summary>
    public TMP_Text detailText;
    /// <summary>百分比文本。</summary>
    public TMP_Text percentText;
    /// <summary>进度条。</summary>
    public Slider progressSlider;

    [Header("完成页面")]
    /// <summary>完成页标题。</summary>
    public TMP_Text finishedTitle;
    /// <summary>完成页详情。</summary>
    public TMP_Text finishedDetail;
}
