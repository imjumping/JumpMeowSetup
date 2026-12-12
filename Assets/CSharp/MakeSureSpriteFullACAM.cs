using System.Collections;
using UnityEngine;

[RequireComponent(typeof(SpriteRenderer))]
public class MakeSureSpriteFullACAM : MonoBehaviour
{
    private Camera mainCam;
    private SpriteRenderer spriteRenderer;

    private float lastOrthoSize;
    private float lastAspect;

    void Start()
    {
        mainCam = Camera.main;
        spriteRenderer = GetComponent<SpriteRenderer>();
        StartCoroutine(FitToScreenAfter1S());
    }
    IEnumerator FitToScreenAfter1S()
    {
        yield return new WaitForSeconds(1);
        FitToScreen();
    }
    void LateUpdate()
    {
        // 检测相机大小或屏幕比例是否变化
        if (!Mathf.Approximately(mainCam.orthographicSize, lastOrthoSize) ||
            !Mathf.Approximately(mainCam.aspect, lastAspect))
        {
            FitToScreen();
        }
    }

    void FitToScreen()
    {
        lastOrthoSize = mainCam.orthographicSize;
        lastAspect = mainCam.aspect;

        // 1. 计算相机视口在世界空间的实际宽高
        float cameraHeight = mainCam.orthographicSize * 2f;
        float cameraWidth = cameraHeight * mainCam.aspect;

        // 2. 获取 Sprite 原始的世界尺寸
        Vector2 spriteSize = spriteRenderer.sprite.bounds.size;

        // 3. 计算缩放比例
        float scaleX = cameraWidth / spriteSize.x;
        float scaleY = cameraHeight / spriteSize.y;

        // 4. 直接拉伸（不考虑宽高比，完全填满屏幕）
        transform.localScale = new Vector3(scaleX, scaleY, 1f);

        // 5. 移动到相机中心，并保持自身的 Z 轴不变
        transform.position = new Vector3(
            mainCam.transform.position.x,
            mainCam.transform.position.y,
            transform.position.z
        );
    }
}