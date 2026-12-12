using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using System.Collections;

[RequireComponent(typeof(RectTransform))]
public class MaterialRipple : MonoBehaviour
{
    [Header("Ripple Settings")]
    [Tooltip("涟漪扩散持续时间（秒）")]
    public float duration = 0.4f;

    [Tooltip("涟漪起始直径")]
    public float startDiameter = 0f;

    [Tooltip("涟漪颜色")]
    public Color rippleColor = new Color(1f, 1f, 1f, 0.35f);

    [Tooltip("是否覆盖整个 Rect（以点击点为圆心，半径取到最远角）")]
    public bool coverWholeRect = true;

    private RectTransform _rectTransform;

    void Awake()
    {
        _rectTransform = GetComponent<RectTransform>();
    }

    // Input System: 监听鼠标左键按下
    void Update()
    {
        var mouse = Mouse.current;
        if (mouse == null) return;

        // 按下即触发
        if (mouse.leftButton.wasPressedThisFrame)
        {
            Vector2 screenPos = mouse.position.ReadValue();
            TryPlayAtScreenPoint(screenPos, null);
        }
    }

    /// <summary>
    /// 判断屏幕点是否在本 Rect 内，若在则从该点播放涟漪。
    /// </summary>
    public void TryPlayAtScreenPoint(Vector2 screenPos, Camera cam)
    {
        // 用 RectTransformUtility 判断点是否在矩形内，同时拿到局部坐标
        if (!RectTransformUtility.RectangleContainsScreenPoint(_rectTransform, screenPos, cam))
            return;

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _rectTransform, screenPos, cam, out Vector2 localPoint))
            return;

        PlayRippleAtLocalPoint(localPoint);
    }

    /// <summary>
    /// 从 RectTransform 局部坐标点播放涟漪
    /// </summary>
    public void PlayRippleAtLocalPoint(Vector2 localPoint)
    {
        StartCoroutine(RippleRoutine(localPoint));
    }

    private IEnumerator RippleRoutine(Vector2 localPoint)
    {
        // Rect 尺寸（pivot 偏移需考虑，因为 localPoint 原点在 pivot）
        Vector2 size = _rectTransform.rect.size;
        Vector2 pivotOffset = _rectTransform.pivot * size;
        // localPoint 转成 rect 左下角为原点的坐标
        Vector2 pointFromBottomLeft = localPoint + pivotOffset;

        // 计算点击点到四个角的最大距离，作为涟漪最终半径
        Vector2[] corners = new Vector2[]
        {
            new Vector2(0, 0),
            new Vector2(size.x, 0),
            new Vector2(0, size.y),
            new Vector2(size.x, size.y)
        };

        float maxRadius = 0f;
        foreach (var c in corners)
        {
            float d = Vector2.Distance(pointFromBottomLeft, c);
            if (d > maxRadius) maxRadius = d;
        }

        float finalDiameter = coverWholeRect ? maxRadius * 2f : Mathf.Max(size.x, size.y);

        // ---- 创建涟漪 Image ----
        GameObject rippleGO = new GameObject("Ripple", typeof(RectTransform), typeof(Image));
        rippleGO.transform.SetParent(_rectTransform, false);
        rippleGO.transform.SetAsFirstSibling(); // 放在子层级最底层，不遮挡其它子 UI

        RectTransform rt = rippleGO.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        // 以点击点为中心
        rt.anchoredPosition = localPoint;
        rt.sizeDelta = new Vector2(startDiameter, startDiameter);

        Image img = rippleGO.GetComponent<Image>();
        img.color = rippleColor;
        img.raycastTarget = false; // 不阻碍 raycast
        img.sprite = GetCircleSprite();
        img.type = Image.Type.Simple;

        // ---- 动画：从小放大 + 渐隐 ----
        float t = 0f;
        Vector2 startSize = new Vector2(startDiameter, startDiameter);
        Vector2 endSize = new Vector2(finalDiameter, finalDiameter);
        Color startColor = rippleColor;
        Color endColor = new Color(rippleColor.r, rippleColor.g, rippleColor.b, 0f);

        while (t < duration)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / duration);
            // ease-out 曲线
            float eased = 1f - Mathf.Pow(1f - k, 3f);

            rt.sizeDelta = Vector2.Lerp(startSize, endSize, eased);
            img.color = Color.Lerp(startColor, endColor, eased);

            yield return null;
        }

        Destroy(rippleGO);
    }

    // ---- 缓存一张运行时生成的圆形 Sprite ----
    private static Sprite _circleSpriteCache;

    private static Sprite GetCircleSprite()
    {
        if (_circleSpriteCache != null) return _circleSpriteCache;

        int size = 128;
        Texture2D tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Vector2 center = new Vector2(size / 2f, size / 2f);
        float radius = size / 2f;

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                float alpha = Mathf.Clamp01((radius - dist) / 1.5f); // 边缘抗锯齿
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();

        _circleSpriteCache = Sprite.Create(
            tex,
            new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect
        );
        return _circleSpriteCache;
    }
}