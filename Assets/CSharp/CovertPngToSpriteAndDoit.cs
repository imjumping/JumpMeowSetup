using UnityEngine;
using System.IO;

[RequireComponent(typeof(SpriteRenderer))]
public class CovertPngToSpriteAndDoit : MonoBehaviour
{
    [Header("外部图片文件名（可执行文件(exe or appimage)同级运行目录）")]
    public string externalFileName = "Background.png";

    [Header("回退精灵，直接把SampBG拖到这里")]
    public Sprite fallbackSprite;

    private SpriteRenderer _spriteRenderer;
    private Sprite _runtimeExternalSprite;

    void Start()
    {
        _spriteRenderer = GetComponent<SpriteRenderer>();
        LoadSprite();
    }

    void OnDestroy()
    {
        if (_runtimeExternalSprite != null)
        {
            Destroy(_runtimeExternalSprite.texture);
            Destroy(_runtimeExternalSprite);
        }
    }

    void LoadSprite()
    {
        string runDir = Path.Combine(Application.dataPath, "..");
        string fullPath = Path.Combine(runDir, externalFileName);

        if (File.Exists(fullPath))
        {
            byte[] bytes = File.ReadAllBytes(fullPath);
            Texture2D tex = new Texture2D(2, 2);
            tex.LoadImage(bytes);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            _runtimeExternalSprite = Sprite.Create(
                tex,
                new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect
            );
            _spriteRenderer.sprite = _runtimeExternalSprite;
            Debug.Log($"成功加载外部图片:{fullPath}");
        }
        else
        {
            if (fallbackSprite != null)
            {
                _spriteRenderer.sprite = fallbackSprite;
                Debug.LogWarning("外部图片不存在，使用拖拽的回退Sprite");
            }
            else
            {
                Debug.LogError("外部图片不存在，并且没有赋值回退Sprite！");
            }
        }
    }
}
