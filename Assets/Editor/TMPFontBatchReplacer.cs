using UnityEngine;
using UnityEditor;
using TMPro;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

public class TMPFontBatchReplacer : EditorWindow
{
    private TMP_FontAsset targetFont;
    private string resultMessage = "";
    private MessageType resultType = MessageType.None;

    // MD3 配色（深色主题）
    private static readonly Color BgColor      = new Color(0.11f, 0.11f, 0.12f); // #1C1B1F
    private static readonly Color SurfaceColor = new Color(0.15f, 0.15f, 0.17f); // #262529
    private static readonly Color OnSurface    = new Color(0.91f, 0.87f, 0.94f); // #E8DEF8
    private static readonly Color OnSurfaceVar = new Color(0.78f, 0.75f, 0.80f); // #CAC4D0
    private static readonly Color Primary      = new Color(0.82f, 0.73f, 0.95f); // #D0BCFF
    private static readonly Color OnPrimary    = new Color(0.22f, 0.18f, 0.27f); // #381E72

    private GUIStyle cardStyle;
    private GUIStyle titleStyle;
    private GUIStyle hintStyle;
    private GUIStyle buttonStyle;
    private bool stylesReady = false;

    [MenuItem("Tools/TextMeshPro 字体批量替换")]
    public static void ShowWindow()
    {
        var window = GetWindow<TMPFontBatchReplacer>("TMP 字体替换");
        window.minSize = new Vector2(400, 300);
        window.maxSize = new Vector2(600, 360);
    }

    private void InitStyles()
    {
        if (stylesReady) return;

        // 卡片背景（圆角通过纹理实现较复杂，这里用纯色块 + 边距模拟）
        cardStyle = new GUIStyle(GUI.skin.box)
        {
            padding = new RectOffset(16, 16, 16, 16),
            margin = new RectOffset(0, 0, 0, 12)
        };
        cardStyle.normal.background = MakeRoundedTexture(1, 1, SurfaceColor);

        titleStyle = new GUIStyle(EditorStyles.boldLabel)
        {
            fontSize = 20,
            alignment = TextAnchor.MiddleLeft,
            normal = { textColor = OnSurface }
        };

        hintStyle = new GUIStyle(EditorStyles.label)
        {
            fontSize = 12,
            wordWrap = true,
            normal = { textColor = OnSurfaceVar }
        };

        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            fixedHeight = 40,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = OnPrimary, background = MakeRoundedTexture(4, 4, Primary) },
            hover = { textColor = OnPrimary, background = MakeRoundedTexture(4, 4, new Color(0.88f, 0.80f, 0.98f)) },
            active = { textColor = OnPrimary, background = MakeRoundedTexture(4, 4, new Color(0.76f, 0.66f, 0.90f)) }
        };

        stylesReady = true;
    }

    // 生成纯色纹理（用于模拟 MD3 色块）
    private Texture2D MakeRoundedTexture(int w, int h, Color color)
    {
        var tex = new Texture2D(w, h);
        var colors = new Color[w * h];
        for (int i = 0; i < colors.Length; i++) colors[i] = color;
        tex.SetPixels(colors);
        tex.Apply();
        tex.hideFlags = HideFlags.HideAndDontSave;
        return tex;
    }

    private void OnGUI()
    {
        InitStyles();

        // 根背景
        EditorGUI.DrawRect(new Rect(0, 0, position.width, position.height), BgColor);

        GUILayout.Space(20);
        GUILayout.BeginHorizontal();
        GUILayout.Space(20);
        GUILayout.BeginVertical();

        // 标题
        GUILayout.Label("字体批量替换", titleStyle);
        GUILayout.Space(16);

        // 卡片
        GUILayout.BeginVertical(cardStyle);

        GUILayout.Label("目标字体资源", EditorStyles.boldLabel);
        targetFont = (TMP_FontAsset)EditorGUILayout.ObjectField(
            targetFont, typeof(TMP_FontAsset), false);
        GUILayout.Space(8);

        GUILayout.Label(
            "将替换当前打开场景中所有 TextMeshPro 与 TextMeshProUGUI 的字体。",
            hintStyle);
        GUILayout.Space(16);

        if (GUILayout.Button("执行批量替换", buttonStyle))
        {
            ExecuteReplace();
        }

        GUILayout.EndVertical();

        // 结果提示
        if (!string.IsNullOrEmpty(resultMessage))
        {
            EditorGUILayout.HelpBox(resultMessage, resultType);
        }

        GUILayout.EndVertical();
        GUILayout.Space(20);
        GUILayout.EndHorizontal();
    }

    private void ExecuteReplace()
    {
        if (targetFont == null)
        {
            resultMessage = "请先指定一个 TMP_FontAsset 作为目标字体。";
            resultType = MessageType.Warning;
            return;
        }

        var scene = SceneManager.GetActiveScene();
        if (!scene.isLoaded)
        {
            resultMessage = "没有打开的场景。";
            resultType = MessageType.Error;
            return;
        }

        int replacedCount = 0;

        // 替换 TextMeshPro (3D)
        var tmp3DObjects = Object.FindObjectsOfType<TextMeshPro>(true);
        foreach (var tmp in tmp3DObjects)
        {
            if (tmp.font == targetFont) continue;
            Undo.RecordObject(tmp, "批量替换 TMP 字体");
            tmp.font = targetFont;
            EditorUtility.SetDirty(tmp);
            replacedCount++;
        }

        // 替换 TextMeshProUGUI (UGUI)
        var tmpUIObjects = Object.FindObjectsOfType<TextMeshProUGUI>(true);
        foreach (var tmp in tmpUIObjects)
        {
            if (tmp.font == targetFont) continue;
            Undo.RecordObject(tmp, "批量替换 TMP UGUI 字体");
            tmp.font = targetFont;
            EditorUtility.SetDirty(tmp);
            replacedCount++;
        }

        if (replacedCount > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            resultMessage = $"完成。共替换 {replacedCount} 个文本组件的字体。";
            resultType = MessageType.Info;
        }
        else
        {
            resultMessage = "没有需要替换的组件（字体已相同或场景中无 TMP 文本）。";
            resultType = MessageType.Info;
        }

        SceneView.RepaintAll();
        Repaint();
    }
}