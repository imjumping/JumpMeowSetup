using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

namespace JumpMeow.EditorTools
{
    /// <summary>
    /// InstallerUI 场景的构建器。
    ///
    /// 场景原本只有欢迎页/选项页/许可页三页，安装向导缺了"正在安装"和"安装完成"两页。
    /// 与其手改 YAML，不如让 Unity 自己生成——所以写了这个编辑器脚本，
    /// 通过 -executeMethod 可以在命令行里跑，场景随时可以重新生成。
    ///
    /// 用法：
    ///   Unity -batchmode -quit -projectPath . -executeMethod JumpMeow.EditorTools.SetupUIBuilder.Build
    /// </summary>
    public static class SetupUIBuilder
    {
        public const string ScenePath = "Assets/Scenes/InstallerUI.unity";

        [MenuItem("JumpMeow/重建安装向导场景")]
        public static void Build()
        {
            bool ok = BuildInternal();
            if (Application.isBatchMode)
            {
                if (!ok)
                    EditorApplication.Exit(1);
                else
                    EditorApplication.Exit(0);
            }
            else if (!ok)
            {
                EditorUtility.DisplayDialog("JumpMeow", "构建失败，详见 Console。", "好");
            }
        }

        public static bool BuildInternal()
        {
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("[SetupUIBuilder] 打不开场景：" + ScenePath);
                return false;
            }

            try
            {
                GameObject secondPage = FindRoot("SecondPage");
                if (secondPage == null)
                {
                    Debug.LogError("[SetupUIBuilder] 场景里找不到 SecondPage，无法参照其样式。");
                    return false;
                }

                GameObject welcomePage = FindRoot("WelcomePage");
                GameObject licensePage = FindRoot("License");
                GameObject buttonsRoot = FindRoot("Buttons");
                GameObject pageManage = FindRoot("PageManage");

                // ---- 安装中页面 ----
                GameObject installingPage = BuildInstallingPage(secondPage);
                GameObject finishedPage = BuildFinishedPage(secondPage);

                // ---- 控制器 ----
                InstallerController controller = pageManage.GetComponent<InstallerController>();
                if (controller == null)
                    controller = pageManage.AddComponent<InstallerController>();

                controller.pageManager = pageManage.GetComponent<PageManager>();
                controller.engine = pageManage.GetComponent<InstallEngine>() ?? pageManage.AddComponent<InstallEngine>();
                controller.downloader = pageManage.GetComponent<NetworkDownloader>() ?? pageManage.AddComponent<NetworkDownloader>();
                controller.fileChooser = FindComponentInScene<FileChooser>();
                controller.checkMarks = pageManage.GetComponent<CheckMarkChecker>();
                controller.licensePageRoot = licensePage;
                controller.installingUi = installingPage.GetComponent<InstallerUiRefs>();
                controller.finishedUi = finishedPage.GetComponent<InstallerUiRefs>();

                EditorUtility.SetDirty(controller);
                EditorUtility.SetDirty(pageManage);

                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene))
                {
                    Debug.LogError("[SetupUIBuilder] 保存场景失败。");
                    return false;
                }

                Debug.Log("[SetupUIBuilder] 安装向导场景构建完成：" +
                          "新增 InstallingPage / FinishedPage，并挂上 InstallerController。");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[SetupUIBuilder] 构建异常：" + e);
                return false;
            }
        }

        // ------------------------------------------------------------------
        // 页面构建
        // ------------------------------------------------------------------

        private static GameObject BuildInstallingPage(GameObject secondPage)
        {
            GameObject existing = FindRoot("InstallingPage");
            if (existing != null)
                UnityEngine.Object.DestroyImmediate(existing);

            GameObject root = ClonePageShell(secondPage, "InstallingPage");
            GameObject panel = root.transform.Find("Panel").gameObject;

            var pageChanger = panel.GetComponent<PageChanger>();
            if (pageChanger == null)
                pageChanger = panel.AddComponent<PageChanger>();
            pageChanger.MyPage = 4;

            // 标题（复用 SecondPage 里的 OptionTitle 样式）
            TMP_Text status = CloneTmp(secondPage, panel, "StatusText", "正在安装...",
                new Vector2(0f, 120f), new Vector2(760f, 60f), 30);

            TMP_Text detail = CloneTmp(secondPage, panel, "DetailText", "",
                new Vector2(0f, 60f), new Vector2(760f, 40f), 18);

            // 进度条（直接克隆底部已有的 JinDutiao 滑杆，样式天然一致）
            Slider slider = CloneSlider(panel, "ProgressSlider");

            TMP_Text percent = CloneTmp(secondPage, panel, "PercentText", "0%",
                new Vector2(0f, -10f), new Vector2(200f, 34f), 18);

            var refs = root.AddComponent<InstallerUiRefs>();
            refs.pageChanger = pageChanger;
            refs.statusText = status;
            refs.detailText = detail;
            refs.percentText = percent;
            refs.progressSlider = slider;

            EditorUtility.SetDirty(refs);
            return root;
        }

        private static GameObject BuildFinishedPage(GameObject secondPage)
        {
            GameObject existing = FindRoot("FinishedPage");
            if (existing != null)
                UnityEngine.Object.DestroyImmediate(existing);

            GameObject root = ClonePageShell(secondPage, "FinishedPage");
            GameObject panel = root.transform.Find("Panel").gameObject;

            var layout = panel.GetComponent<VerticalLayoutGroup>();
            if (layout != null)
                UnityEngine.Object.DestroyImmediate(layout);

            var pageChanger = panel.GetComponent<PageChanger>();
            if (pageChanger == null)
                pageChanger = panel.AddComponent<PageChanger>();
            pageChanger.MyPage = 5;

            TMP_Text title = CloneTmp(secondPage, panel, "FinishedTitle", "安装完成",
                new Vector2(0f, 100f), new Vector2(760f, 60f), 30);

            TMP_Text detail = CloneTmp(secondPage, panel, "FinishedDetail", "",
                new Vector2(0f, 30f), new Vector2(760f, 80f), 18);

            var refs = root.AddComponent<InstallerUiRefs>();
            refs.pageChanger = pageChanger;
            refs.finishedTitle = title;
            refs.finishedDetail = detail;

            EditorUtility.SetDirty(refs);
            return root;
        }

        /// <summary>
        /// 克隆现有页面的外壳（Canvas / CanvasScaler / GraphicRaycaster），
        /// 但 Panel 重新造一个干净的：只继承背景图和布局，
        /// 不把选项页那些控件（安装目录、勾选框）也复制进来。
        /// </summary>
        private static GameObject ClonePageShell(GameObject source, string name)
        {
            GameObject root = UnityEngine.Object.Instantiate(source);
            root.name = name;

            // 根上的 PageChanger 之类不需要的组件清掉
            var pc = root.GetComponent<PageChanger>();
            if (pc != null)
                UnityEngine.Object.DestroyImmediate(pc);

            // 源页面里的 Panel 当模板
            Transform srcPanelT = source.transform.Find("Panel");
            GameObject srcPanel = srcPanelT != null ? srcPanelT.gameObject : null;

            // 克隆出来的旧 Panel 连同里面那一堆控件一起删掉
            Transform oldPanel = root.transform.Find("Panel");
            if (oldPanel != null)
                UnityEngine.Object.DestroyImmediate(oldPanel.gameObject);

            // 造一个新的 Panel
            var panelGo = new GameObject("Panel", typeof(RectTransform));
            panelGo.transform.SetParent(root.transform, false);

            if (srcPanel != null)
            {
                var srcRt = (RectTransform)srcPanel.transform;
                var rt = (RectTransform)panelGo.transform;
                rt.anchorMin = srcRt.anchorMin;
                rt.anchorMax = srcRt.anchorMax;
                rt.pivot = srcRt.pivot;
                rt.anchoredPosition = srcRt.anchoredPosition;
                rt.sizeDelta = srcRt.sizeDelta;
                rt.localRotation = srcRt.localRotation;
                rt.localScale = srcRt.localScale;

                var srcImg = srcPanel.GetComponent<Image>();
                if (srcImg != null)
                {
                    var img = panelGo.AddComponent<Image>();
                    img.sprite = srcImg.sprite;
                    img.color = srcImg.color;
                    img.material = srcImg.material;
                    img.raycastTarget = srcImg.raycastTarget;
                    img.type = srcImg.type;
                }
            }

            panelGo.AddComponent<CanvasGroup>();

            return root;
        }

        /// <summary>克隆一个已有的 TMP 文本，保持字体、字号、颜色。</summary>
        private static TMP_Text CloneTmp(GameObject sourcePage, GameObject parent, string name,
            string text, Vector2 anchoredPos, Vector2 size, float fontSize)
        {
            TMP_Text proto = null;
            foreach (TMP_Text t in sourcePage.GetComponentsInChildren<TMP_Text>(true))
            {
                proto = t;
                break;
            }

            GameObject go;
            if (proto != null)
            {
                go = UnityEngine.Object.Instantiate(proto.gameObject, parent.transform);
            }
            else
            {
                go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer),
                    typeof(TextMeshProUGUI));
                go.transform.SetParent(parent.transform, false);
            }

            go.name = name;

            // 这些组件会跟控制器抢着写文本，克隆出来就删掉
            var lse = go.GetComponent<LocalizeStringEvent>();
            if (lse != null)
                UnityEngine.Object.DestroyImmediate(lse);
            var ov = go.GetComponent<TextWithLangOverride>();
            if (ov != null)
                UnityEngine.Object.DestroyImmediate(ov);

            var tmp = go.GetComponent<TMP_Text>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;

            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            return tmp;
        }

        /// <summary>克隆底部已有的 JinDutiao 滑杆作为进度条。</summary>
        private static Slider CloneSlider(GameObject parent, string name)
        {
            Slider proto = null;
            foreach (Slider s in UnityEngine.Object.FindObjectsByType<Slider>(FindObjectsSortMode.None))
            {
                if (s.gameObject.name == "JinDutiao")
                {
                    proto = s;
                    break;
                }
            }
            if (proto == null)
            {
                foreach (Slider s in UnityEngine.Object.FindObjectsByType<Slider>(FindObjectsSortMode.None))
                {
                    proto = s;
                    break;
                }
            }

            GameObject go;
            if (proto != null)
            {
                go = UnityEngine.Object.Instantiate(proto.gameObject, parent.transform);
                go.name = name;
            }
            else
            {
                go = new GameObject(name, typeof(RectTransform));
                go.transform.SetParent(parent.transform, false);
                go.AddComponent<Slider>();
            }

            var slider = go.GetComponent<Slider>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = 0f;
            slider.direction = Slider.Direction.LeftToRight;
            slider.interactable = false;

            // 克隆过来的 SliderForPages 会抢着改 value/maxValue，删掉
            var pages = go.GetComponent<SliderForPages>();
            if (pages != null)
                UnityEngine.Object.DestroyImmediate(pages);

            // 原型是"页码指示器"，填充方式是径向的，改成横向填充才像进度条
            var fill = go.transform.Find("Fill Area/Fill");
            if (fill != null)
            {
                var fillImg = fill.GetComponent<Image>();
                if (fillImg != null)
                {
                    fillImg.type = Image.Type.Filled;
                    fillImg.fillMethod = Image.FillMethod.Horizontal;
                    fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
                    fillImg.fillAmount = 0f;
                }
            }

            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, 20f);
            rt.sizeDelta = new Vector2(560f, 16f);

            return slider;
        }

        // ------------------------------------------------------------------
        // 查找工具
        // ------------------------------------------------------------------

        private static GameObject FindRoot(string name)
        {
            GameObject[] roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene()
                .GetRootGameObjects();
            foreach (GameObject go in roots)
            {
                if (go.name == name)
                    return go;
            }
            return null;
        }

        private static T FindComponentInScene<T>() where T : Component
        {
            foreach (T c in UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None))
                return c;
            return null;
        }
    }
}
