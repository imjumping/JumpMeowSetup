using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(CanvasGroup))]
public class PageChanger : MonoBehaviour
{
    [Header("我是第几页")]
    public int MyPage = 1;

    [Header("缓动速度")]
    public float usetimespeed = 8f;

    [Header("页面间距")]
    public float pageSpacing = 800f;

    private RectTransform rt;
    private CanvasGroup canvas_Group;

    void Start()
    {
        rt = GetComponent<RectTransform>();
        canvas_Group = GetComponent<CanvasGroup>();
    }

    void Update()
    {
        // 单例判空保护
        if (PageManager.instance == null) return;

        int pages = PageManager.instance.pages;

        // 统一使用帧率无关的指数缓动系数
        float t = 1f - Mathf.Exp(-usetimespeed * Time.deltaTime);

        Vector2 targetPos;
        Vector3 targetScale;
        float targetAlpha;
        bool isActive;

        if (pages == MyPage)
        {
            targetPos = Vector2.zero;
            targetScale = Vector3.one;
            targetAlpha = 1f;
            isActive = true;
        }
        else
        {
            // pages > MyPage 时向左偏移，pages < MyPage 时向右偏移
            targetPos = new Vector2(-pageSpacing * (pages - MyPage), 0f);
            targetScale = new Vector3(0.9f, 0.9f, 1f);
            targetAlpha = 0f;
            isActive = false;
        }

        // 位置/缩放/透明度统一使用同一种帧率无关缓动
        rt.anchoredPosition += (targetPos - rt.anchoredPosition) * t;
        transform.localScale += (targetScale - transform.localScale) * t;
        canvas_Group.alpha = Mathf.Clamp01(canvas_Group.alpha + (targetAlpha - canvas_Group.alpha) * t);

        canvas_Group.interactable = isActive;
        canvas_Group.blocksRaycasts = isActive;
    }
}