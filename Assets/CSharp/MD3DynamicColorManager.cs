using UnityEngine;
using UnityEngine.UI;
using TMPro; 
using System.Collections;
using System.Collections.Generic;

public class MD3DynamicColorManager : MonoBehaviour
{
    [Header("背景源")]
    public GameObject backgroundObject;
    public string backgroundTag = "MainBackGround";

    [System.Serializable]
    public struct MD3ComponentTarget
    {
        public GameObject targetObject;
        public enum ColorRole
        {
            Surface,        // 容器背景（自动找子物体里的 Image）
            Primary,        // 强调背景（自动找子物体里的 Image）
            AutoText        // 自动模式（自动找子物体里的 Text/TMP）
        }
        public ColorRole role;
    }

    [Header("要染色的 UI 组件")]
    public List<MD3ComponentTarget> uiTargets = new List<MD3ComponentTarget>();

    [Header("🚫 染色排除列表（放国旗、Logo等不想被改变颜色的物体）")]
    public List<GameObject> ignoredObjects = new List<GameObject>();

    [Header("参数设置")]
    public bool isLightTheme = true; 
    [Range(0f, 1f)] public float surfaceAlpha = 0.9f; 

    private Color md3Surface, md3OnSurface, md3Primary, md3OnPrimary;

    void Start()
    {
        StartCoroutine(WaitAndApplyColors());
    }

    public void ToggleTheme()
    {
        isLightTheme = !isLightTheme;
        StartCoroutine(WaitAndApplyColors());
    }

    private IEnumerator WaitAndApplyColors()
    {
        yield return new WaitForSeconds(0.1f);

        if (backgroundObject == null)
            backgroundObject = GameObject.FindGameObjectWithTag(backgroundTag);

        if (backgroundObject == null) yield break;

        // 1. 提取背景主色
        Color baseColor = ExtractAverageColor(backgroundObject);
        Color.RGBToHSV(baseColor, out float h, out float s, out float v);
        s = Mathf.Clamp01(s * 0.3f); 

        // 2. 计算配色
        if (isLightTheme)
        {
            md3Surface = Color.HSVToRGB(h, s, 0.92f); 
            md3Surface.a = surfaceAlpha;
            md3OnSurface = new Color(0.15f, 0.15f, 0.15f, 1f); 
            md3Primary = Color.HSVToRGB(h, s * 2f, 0.45f); 
            md3OnPrimary = Color.white; 
        }
        else
        {
            md3Surface = Color.HSVToRGB(h, s, 0.15f);
            md3Surface.a = surfaceAlpha;
            md3OnSurface = new Color(0.9f, 0.9f, 0.9f, 1f); 
            md3Primary = Color.HSVToRGB(h, s * 2f, 0.80f); 
            md3OnPrimary = new Color(0.15f, 0.15f, 0.15f, 1f); 
        }

        // 3. 分发颜色
        int appliedCount = 0;
        foreach (var target in uiTargets)
        {
            if (target.targetObject == null) continue;

            Image[] images = target.targetObject.GetComponentsInChildren<Image>(true);
            Text[] texts = target.targetObject.GetComponentsInChildren<Text>(true);
            TMP_Text[] tmpTexts = target.targetObject.GetComponentsInChildren<TMP_Text>(true);

            switch (target.role)
            {
                case MD3ComponentTarget.ColorRole.Surface:
                    foreach (var img in images) 
                    { 
                        // 🌟 核心改动：如果在排除列表里，直接跳过
                        if (IsIgnored(img.gameObject)) continue; 
                        img.color = md3Surface; 
                        appliedCount++; 
                    }
                    foreach (var t in texts) { t.color = md3OnSurface; }
                    foreach (var t in tmpTexts) { t.color = md3OnSurface; }
                    break;

                case MD3ComponentTarget.ColorRole.Primary:
                    foreach (var img in images) 
                    { 
                        // 🌟 核心改动：如果在排除列表里，直接跳过
                        if (IsIgnored(img.gameObject)) continue; 
                        img.color = md3Primary; 
                        appliedCount++; 
                    }
                    foreach (var t in texts) { t.color = md3OnPrimary; }
                    foreach (var t in tmpTexts) { t.color = md3OnPrimary; }
                    break;

                case MD3ComponentTarget.ColorRole.AutoText:
                    foreach (var t in texts) { t.color = md3OnSurface; appliedCount++; }
                    foreach (var t in tmpTexts) { t.color = md3OnSurface; appliedCount++; }
                    break;
            }
        }
        Debug.Log($"<color=green>[MD3Color]</color> 切换主题，染了 {appliedCount} 个组件。");
    }

    // 检查物体是否在排除列表中
    private bool IsIgnored(GameObject obj)
    {
        if (ignoredObjects.Contains(obj)) return true;
        
        // 向上查找父级，防止国旗被套在某个被染色的父物体下
        Transform parent = obj.transform.parent;
        while (parent != null)
        {
            if (ignoredObjects.Contains(parent.gameObject)) return true;
            parent = parent.parent;
        }
        return false;
    }

    private Color ExtractAverageColor(GameObject bgObj)
    {
        Texture2D tex = null;
        SpriteRenderer sr = bgObj.GetComponent<SpriteRenderer>();
        Image img = bgObj.GetComponent<Image>();

        if (sr != null && sr.sprite != null) tex = sr.sprite.texture;
        else if (img != null && img.sprite != null) tex = img.sprite.texture;

        if (tex == null) return Color.gray;

        if (!tex.isReadable) return sr != null ? sr.color : (img != null ? img.color : Color.gray);

        int step = 10; 
        long r = 0, g = 0, b = 0, count = 0;

        for (int x = 0; x < tex.width; x += step)
        {
            for (int y = 0; y < tex.height; y += step)
            {
                Color pixel = tex.GetPixel(x, y);
                if (pixel.a > 0.1f) 
                {
                    r += (int)(pixel.r * 255);
                    g += (int)(pixel.g * 255);
                    b += (int)(pixel.b * 255);
                    count++;
                }
            }
        }

        if (count == 0) return Color.gray;
        return new Color((r / count) / 255f, (g / count) / 255f, (b / count) / 255f, 1f);
    }
}