#if WinIDEBuild || LinuxIDEBuild || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

#if WinIDEBuild || LinuxIDEBuild || UNITY_EDITOR
using SFB;
#endif

namespace JumpMeow.Ide
{
    /// <summary>
    /// JumpMeow IDE —— 把一个文件夹打包成安装包。
    ///
    /// 界面用 UI Toolkit + Material Design 3 深色高对比配色，运行时用代码搭，
    /// 不需要在场景里摆 GameObject。分四个标签页：
    ///   项目 / 本地化 / 外观 / 打包
    /// </summary>
    public class JumpMeowIdeApp : MonoBehaviour
    {
        [Header("界面")]
        public PanelRenderer panelRenderer;

        [Header("背景图")]
        public Texture2D background;

        [Header("引导器源码（相对路径）")]
        public string bootstrapperSource = "Bootstrapper/bootstrapper.c";

        // ---- 状态 ----
        private string sourceDir = "";
        private string outputDir = "";
        private string appName = "MyApp";
        private string appNameEnglish = "MyApp";
        private string version = "1.0.0";
        private string publisher = "";
        private string appExe = "";
        private string defaultInstallPath = "";
        private int setupMaxPages = 3;

        // ---- 命令行模式 ----
        private string cliSourceDir = null;
        private string cliOutputDir = null;
        private bool cliSingleFile = false;
        private bool cliQuitWhenDone = false;

        // ---- 本地化编辑 ----
        // 列顺序固定：简中 | 繁中 | 日 | 韩 | 俄（与 TextWithLangOverride 一致）
        private static readonly string[] LangColumns = { "简体中文", "繁體中文", "日本語", "한국어", "Русский" };
        private readonly List<LocRow> locRows = new List<LocRow>();

        [Serializable]
        private sealed class LocRow
        {
            public string key = "";
            public string[] values = new string[5];
        }

        void Start()
        {
            ParseCommandLine();
        }

        private void ParseCommandLine()
        {
            string[] args;
            try
            {
                args = System.Environment.GetCommandLineArgs();
            }
            catch
            {
                return;
            }

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.IsNullOrEmpty(a))
                    continue;

                if (a == "--pack" && i + 1 < args.Length)
                    cliSourceDir = args[++i];
                else if (a == "--out" && i + 1 < args.Length)
                    cliOutputDir = args[++i];
                else if (a == "--single")
                    cliSingleFile = true;
                else if (a == "--quit-when-done")
                    cliQuitWhenDone = true;
                else if (a == "--name" && i + 1 < args.Length)
                    appName = args[++i];
                else if (a == "--version" && i + 1 < args.Length)
                    version = args[++i];
                else if (a == "--app-exe" && i + 1 < args.Length)
                    appExe = args[++i];
            }
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ---- UI 控件 ----
        private TextField fieldAppName;
        private TextField fieldAppNameEn;
        private TextField fieldVersion;
        private TextField fieldPublisher;
        private TextField fieldAppExe;
        private TextField fieldInstallPath;
        private Label labelSource;
        private Label labelOutput;
        private TextField fieldConfig;
        private ScrollView logView;
        private Label logLabel;
        private Button buttonBuild;

        // 标签页
        private VisualElement[] pages;
        private Button[] tabButtons;
        private int activePage = 0;

        // 本地化编辑器
        private VisualElement locRowsHost;
        private Label locCountLabel;
        private Label localizationPathLabel;

        // 外观
        private VisualElement bgLayer;
        private Label backgroundLabel;
        private Label accentLabel;

        // ==================================================================
        // MD3 深色高对比配色
        // ==================================================================
        private static Color Hex(string s)
        {
            Color c;
            return ColorUtility.TryParseHtmlString(s, out c) ? c : Color.white;
        }

        private static readonly Color C_Bg = Hex("#10131A");          // surface (最底)
        private static readonly Color C_Surface = Hex("#191D26");     // surface
        private static readonly Color C_Surface2 = Hex("#222734");    // surface container
        private static readonly Color C_Surface3 = Hex("#2C3242");    // surface container high
        private static readonly Color C_Outline = Hex("#5B6478");     // outline
        private static readonly Color C_Primary = Hex("#B9C4FF");     // primary
        private static readonly Color C_OnPrimary = Hex("#12234B");   // on primary
        private static readonly Color C_PrimaryBox = Hex("#364A86");  // primary container
        private static readonly Color C_OnText = Hex("#F2F4FC");      // on surface (高对比文字)
        private static readonly Color C_OnMuted = Hex("#B6BECE");     // on surface variant
        private static readonly Color C_Tertiary = Hex("#FFB4C8");    // tertiary accent
        private static readonly Color C_Error = Hex("#FFB4AB");       // error

        void OnEnable()
        {
            // UIDocument 在 Unity 6000.7 已废弃，运行时 UI 改用 PanelRenderer。
            if (panelRenderer == null)
                panelRenderer = GetComponent<PanelRenderer>();

            if (panelRenderer != null)
            {
                panelRenderer.RegisterUIReloadCallback(OnUiReloaded);
                return;
            }

            var document = GetComponent<UIDocument>();
            if (document != null)
            {
                BuildUi(document.rootVisualElement);
                AfterUiReady();
                return;
            }

            Debug.LogError("[IDE] 场景里既没有 PanelRenderer 也没有 UIDocument，IDE 起不来。");
        }

        void OnDisable()
        {
            if (panelRenderer != null)
                panelRenderer.UnregisterUIReloadCallback(OnUiReloaded);
        }

        private void OnUiReloaded(PanelRenderer renderer, VisualElement rootElement, int version)
        {
            Debug.Log("[IDE] PanelRenderer UI 重载回调，版本 " + version);
            if (rootElement == null)
                return;
            BuildUi(rootElement);
            AfterUiReady();
        }

        private void AfterUiReady()
        {
            if (string.IsNullOrEmpty(outputDir))
            {
                outputDir = Path.Combine(AppDirectory(), "SetupOutput");
                if (labelOutput != null)
                    labelOutput.text = outputDir;
            }

            LoadDefaultLocRows();
            Log("JumpMeow IDE 就绪。选一个要打包的文件夹，然后点“生成安装包”。");

            if (cliSourceDir != null)
            {
                sourceDir = cliSourceDir;
                if (labelSource != null) labelSource.text = sourceDir;
                if (cliOutputDir != null)
                {
                    outputDir = cliOutputDir;
                    if (labelOutput != null) labelOutput.text = outputDir;
                }
                if (fieldAppName != null) fieldAppName.value = appName;
                if (fieldAppNameEn != null) fieldAppNameEn.value = appNameEnglish;
                if (fieldVersion != null) fieldVersion.value = version;
                if (fieldAppExe != null) fieldAppExe.value = appExe;

                BuildPackage();
                if (cliSingleFile) BuildSingleFile();
                if (cliQuitWhenDone) Quit();
            }
        }

        // ==================================================================
        // 界面
        // ==================================================================

        private void BuildUi(VisualElement root)
        {
            root.style.flexGrow = 1;
            root.style.backgroundColor = C_Bg;

            // ---- 背景层（可换图） ----
            bgLayer = new VisualElement();
            bgLayer.style.position = Position.Absolute;
            bgLayer.style.left = 0;
            bgLayer.style.top = 0;
            bgLayer.style.right = 0;
            bgLayer.style.bottom = 0;
            bgLayer.style.backgroundColor = C_Bg;
            bgLayer.pickingMode = PickingMode.Ignore;
            root.Add(bgLayer);

            // 背景图 + 深色蒙版：换任何图都保证文字对比度
            var scrim = new VisualElement();
            scrim.style.position = Position.Absolute;
            scrim.style.left = 0;
            scrim.style.top = 0;
            scrim.style.right = 0;
            scrim.style.bottom = 0;
            scrim.style.backgroundColor = new Color(0.06f, 0.075f, 0.10f, 0.82f);
            scrim.pickingMode = PickingMode.Ignore;
            root.Add(scrim);

            ApplyBackgroundTexture();

            // ---- 主体 ----
            var shell = new VisualElement();
            shell.style.flexGrow = 1;
            shell.style.paddingLeft = 26;
            shell.style.paddingRight = 26;
            shell.style.paddingTop = 20;
            shell.style.paddingBottom = 20;
            root.Add(shell);

            // 顶栏
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.marginBottom = 18;
            shell.Add(header);

            var logo = new Label("JM");
            logo.style.width = 46;
            logo.style.height = 46;
            logo.style.backgroundColor = C_Primary;
            logo.style.color = C_OnPrimary;
            logo.style.fontSize = 20;
            logo.style.unityFontStyleAndWeight = FontStyle.Bold;
            logo.style.unityTextAlign = TextAnchor.MiddleCenter;
            logo.style.borderTopLeftRadius = 14;
            logo.style.borderTopRightRadius = 14;
            logo.style.borderBottomLeftRadius = 14;
            logo.style.borderBottomRightRadius = 14;
            logo.style.marginRight = 14;
            header.Add(logo);

            var titles = new VisualElement();
            titles.style.flexGrow = 1;
            header.Add(titles);
            var title = new Label("JumpMeow IDE");
            title.style.fontSize = 26;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = C_OnText;
            titles.Add(title);
            var sub = new Label("安装包工作台 · Material Design 3");
            sub.style.fontSize = 12;
            sub.style.color = C_OnMuted;
            sub.style.marginTop = 2;
            titles.Add(sub);

            var versionChip = new Label("v 1.0");
            versionChip.style.backgroundColor = C_PrimaryBox;
            versionChip.style.color = C_OnText;
            versionChip.style.fontSize = 12;
            versionChip.style.paddingLeft = 12;
            versionChip.style.paddingRight = 12;
            versionChip.style.paddingTop = 5;
            versionChip.style.paddingBottom = 5;
            versionChip.style.borderTopLeftRadius = 999;
            versionChip.style.borderTopRightRadius = 999;
            versionChip.style.borderBottomLeftRadius = 999;
            versionChip.style.borderBottomRightRadius = 999;
            header.Add(versionChip);

            // 标签栏
            var tabBar = new VisualElement();
            tabBar.style.flexDirection = FlexDirection.Row;
            tabBar.style.marginBottom = 14;
            tabBar.style.borderBottomWidth = 1;
            tabBar.style.borderBottomColor = C_Outline;
            shell.Add(tabBar);

            string[] tabNames = { "项目", "本地化", "外观", "打包" };
            tabButtons = new Button[tabNames.Length];
            for (int i = 0; i < tabNames.Length; i++)
            {
                int idx = i;
                var b = new Button(() => SwitchPage(idx)) { text = tabNames[i] };
                StyleTabButton(b, false);
                tabButtons[i] = b;
                tabBar.Add(b);
            }

            // 页面容器
            var pageHost = new VisualElement();
            pageHost.style.flexGrow = 1;
            shell.Add(pageHost);

            pages = new VisualElement[4];
            pages[0] = BuildProjectPage();
            pages[1] = BuildLocalizationPage();
            pages[2] = BuildAppearancePage();
            pages[3] = BuildBuildPage();
            foreach (VisualElement p in pages)
            {
                p.style.flexGrow = 1;
                pageHost.Add(p);
            }

            SwitchPage(0);
            FillConfigFromFields();
        }

        private void StyleTabButton(Button b, bool active)
        {
            b.style.height = 38;
            b.style.paddingLeft = 20;
            b.style.paddingRight = 20;
            b.style.marginRight = 6;
            b.style.fontSize = 14;
            b.style.unityFontStyleAndWeight = active ? FontStyle.Bold : FontStyle.Normal;
            b.style.backgroundColor = active ? C_PrimaryBox : Color.clear;
            b.style.color = active ? C_OnText : C_OnMuted;
            b.style.borderTopLeftRadius = 12;
            b.style.borderTopRightRadius = 12;
            b.style.borderBottomLeftRadius = 0;
            b.style.borderBottomRightRadius = 0;
            b.style.borderBottomWidth = active ? 3 : 0;
            b.style.borderBottomColor = C_Primary;
            b.style.borderLeftWidth = 0;
            b.style.borderRightWidth = 0;
            b.style.borderTopWidth = 0;
        }

        private void SwitchPage(int idx)
        {
            activePage = idx;
            for (int i = 0; i < pages.Length; i++)
                pages[i].style.display = (i == idx) ? DisplayStyle.Flex : DisplayStyle.None;
            for (int i = 0; i < tabButtons.Length; i++)
                StyleTabButton(tabButtons[i], i == idx);
        }

        // ---------- 通用 MD3 组件 ----------

        private VisualElement Card(string heading, string caption = null)
        {
            var card = new VisualElement();
            card.style.backgroundColor = C_Surface;
            card.style.borderLeftWidth = 1;
            card.style.borderRightWidth = 1;
            card.style.borderTopWidth = 1;
            card.style.borderBottomWidth = 1;
            card.style.borderLeftColor = C_Outline;
            card.style.borderRightColor = C_Outline;
            card.style.borderTopColor = C_Outline;
            card.style.borderBottomColor = C_Outline;
            card.style.borderTopLeftRadius = 18;
            card.style.borderTopRightRadius = 18;
            card.style.borderBottomLeftRadius = 18;
            card.style.borderBottomRightRadius = 18;
            card.style.paddingLeft = 18;
            card.style.paddingRight = 18;
            card.style.paddingTop = 14;
            card.style.paddingBottom = 14;
            card.style.marginBottom = 12;

            var h = new Label(heading);
            h.style.fontSize = 16;
            h.style.unityFontStyleAndWeight = FontStyle.Bold;
            h.style.color = C_Primary;
            h.style.marginBottom = 2;
            card.Add(h);

            if (!string.IsNullOrEmpty(caption))
            {
                var c = new Label(caption);
                c.style.fontSize = 11;
                c.style.color = C_OnMuted;
                c.style.whiteSpace = WhiteSpace.Normal;
                c.style.marginBottom = 10;
                card.Add(c);
            }
            else
            {
                var spacer = new VisualElement();
                spacer.style.height = 8;
                card.Add(spacer);
            }
            return card;
        }

        private static void StyleTextField(TextField f)
        {
            f.style.backgroundColor = C_Surface2;
            f.style.color = C_OnText;
            f.style.borderLeftWidth = 1;
            f.style.borderRightWidth = 1;
            f.style.borderTopWidth = 1;
            f.style.borderBottomWidth = 1;
            f.style.borderLeftColor = C_Outline;
            f.style.borderRightColor = C_Outline;
            f.style.borderTopColor = C_Outline;
            f.style.borderBottomColor = C_Outline;
            f.style.borderTopLeftRadius = 8;
            f.style.borderTopRightRadius = 8;
            f.style.borderBottomLeftRadius = 8;
            f.style.borderBottomRightRadius = 8;
            f.style.paddingLeft = 8;
            f.style.paddingRight = 8;
            f.style.paddingTop = 4;
            f.style.paddingBottom = 4;
            f.style.marginBottom = 6;
            f.style.fontSize = 13;
        }

        private static void StyleButton(Button b, bool filled)
        {
            b.style.height = 36;
            b.style.paddingLeft = 18;
            b.style.paddingRight = 18;
            b.style.marginRight = 8;
            b.style.fontSize = 13;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            b.style.borderTopLeftRadius = 18;
            b.style.borderTopRightRadius = 18;
            b.style.borderBottomLeftRadius = 18;
            b.style.borderBottomRightRadius = 18;
            if (filled)
            {
                b.style.backgroundColor = C_Primary;
                b.style.color = C_OnPrimary;
                b.style.borderLeftWidth = 0;
                b.style.borderRightWidth = 0;
                b.style.borderTopWidth = 0;
                b.style.borderBottomWidth = 0;
            }
            else
            {
                b.style.backgroundColor = Color.clear;
                b.style.color = C_Primary;
                b.style.borderLeftWidth = 1;
                b.style.borderRightWidth = 1;
                b.style.borderTopWidth = 1;
                b.style.borderBottomWidth = 1;
                b.style.borderLeftColor = C_Outline;
                b.style.borderRightColor = C_Outline;
                b.style.borderTopColor = C_Outline;
                b.style.borderBottomColor = C_Outline;
            }
        }

        private static Label Hint(string text)
        {
            var l = new Label(text);
            l.style.fontSize = 11;
            l.style.color = C_OnMuted;
            l.style.whiteSpace = WhiteSpace.Normal;
            return l;
        }

        // ---------- 页面 0：项目 ----------

        private VisualElement BuildProjectPage()
        {
            var page = TwoColumnPage(out VisualElement left, out VisualElement right);

            var info = Card("程序信息", "这些值会写进 Install.ConfigMeow，也可以直接在“打包”页手改配置。");
            fieldAppName = AddField(info, "程序名", appName);
            fieldAppNameEn = AddField(info, "程序名（英文）", appNameEnglish);
            fieldVersion = AddField(info, "版本号", version);
            fieldPublisher = AddField(info, "发布者", publisher);
            fieldAppExe = AddField(info, "主程序（相对安装目录）", appExe);
            fieldInstallPath = AddField(info, "默认安装目录", defaultInstallPath);

            var pageRow = new VisualElement();
            pageRow.style.flexDirection = FlexDirection.Row;
            pageRow.style.alignItems = Align.Center;
            info.Add(pageRow);
            var pageLabel = new Label("内容页数");
            pageLabel.style.width = 110;
            pageLabel.style.color = C_OnText;
            pageLabel.style.fontSize = 13;
            pageRow.Add(pageLabel);
            var pageField = new SliderInt(2, 3) { value = setupMaxPages };
            pageField.style.flexGrow = 1;
            pageField.RegisterValueChangedCallback(e => setupMaxPages = e.newValue);
            pageRow.Add(pageField);
            left.Add(info);

            var files = Card("要安装的文件", "选择文件夹后，里面所有文件会原样复制进 Payload。");
            var sourceRow = new VisualElement();
            sourceRow.style.flexDirection = FlexDirection.Row;
            sourceRow.style.alignItems = Align.Center;
            files.Add(sourceRow);
            labelSource = new Label("(未选择)");
            labelSource.style.flexGrow = 1;
            labelSource.style.color = C_OnText;
            labelSource.style.unityTextAlign = TextAnchor.MiddleLeft;
            labelSource.style.fontSize = 12;
            sourceRow.Add(labelSource);
            var browseSource = new Button(() => PickSource()) { text = "选择文件夹…" };
            StyleButton(browseSource, false);
            browseSource.style.width = 130;
            browseSource.style.marginRight = 0;
            sourceRow.Add(browseSource);
            left.Add(files);

            var outCard = Card("输出");
            var outputRow = new VisualElement();
            outputRow.style.flexDirection = FlexDirection.Row;
            outputRow.style.alignItems = Align.Center;
            outCard.Add(outputRow);
            labelOutput = new Label("");
            labelOutput.style.flexGrow = 1;
            labelOutput.style.color = C_OnText;
            labelOutput.style.unityTextAlign = TextAnchor.MiddleLeft;
            labelOutput.style.fontSize = 12;
            outputRow.Add(labelOutput);
            var browseOutput = new Button(() => PickOutput()) { text = "选择目录…" };
            StyleButton(browseOutput, false);
            browseOutput.style.width = 130;
            browseOutput.style.marginRight = 0;
            outputRow.Add(browseOutput);
            left.Add(outCard);

            var tips = Card("快捷方式 / PATH", "安装时由向导勾选框与 Files 块标志位共同决定。");
            tips.Add(Hint("• desktop → 桌面快捷方式（Windows 真 .lnk / Linux .desktop）"));
            tips.Add(Hint("• menu → 开始菜单 / 应用菜单"));
            tips.Add(Hint("• path → 把主程序目录加入系统 PATH，卸载时自动还原"));
            tips.Add(Hint("• exec → 标为主程序；不写时会自动探测已安装的 .exe"));
            right.Add(tips);

            var flagsCard = Card("Files 块标志位（可选）", "点按钮把示例行插进“打包”页的配置框。");
            var flagRow = new VisualElement();
            flagRow.style.flexDirection = FlexDirection.Row;
            flagsCard.Add(flagRow);
            var addMapping = new Button(() => InsertSampleMapping()) { text = "插入示例映射" };
            StyleButton(addMapping, true);
            flagRow.Add(addMapping);
            right.Add(flagsCard);

            return page;
        }

        // ---------- 页面 1：本地化 ----------

        private VisualElement BuildLocalizationPage()
        {
            var page = new VisualElement();
            page.style.flexDirection = FlexDirection.Row;
            page.style.flexGrow = 1;

            var col = new VisualElement();
            col.style.flexGrow = 1;
            page.Add(col);

            var card = Card("Localization · TextWithLang",
                "编辑向导内置文案的覆盖值。列顺序固定：简中 | 繁中 | 日 | 韩 | 俄（英文走内置，不在文件里）。");

            var toolbar = new VisualElement();
            toolbar.style.flexDirection = FlexDirection.Row;
            toolbar.style.marginBottom = 10;
            var addBtn = new Button(() => AddLocRow("", null)) { text = "+ 添加一行" };
            StyleButton(addBtn, true);
            toolbar.Add(addBtn);
            var resetBtn = new Button(LoadDefaultLocRows) { text = "载入内置 Key" };
            StyleButton(resetBtn, false);
            toolbar.Add(resetBtn);
            var importBtn = new Button(ImportTextWithLang) { text = "从文件导入" };
            StyleButton(importBtn, false);
            toolbar.Add(importBtn);
            var genBtn = new Button(GenerateTextWithLang) { text = "生成 TextWithLang" };
            StyleButton(genBtn, true);
            toolbar.Add(genBtn);
            locCountLabel = new Label("");
            locCountLabel.style.flexGrow = 1;
            locCountLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            locCountLabel.style.color = C_OnMuted;
            locCountLabel.style.fontSize = 11;
            toolbar.Add(locCountLabel);
            card.Add(toolbar);

            // 表头
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.backgroundColor = C_Surface3;
            header.style.paddingTop = 6;
            header.style.paddingBottom = 6;
            header.style.paddingLeft = 6;
            header.style.paddingRight = 6;
            header.style.borderTopLeftRadius = 8;
            header.style.borderTopRightRadius = 8;
            var hKey = new Label("Key（文案标识）");
            hKey.style.width = 170;
            hKey.style.color = C_OnText;
            hKey.style.fontSize = 11;
            hKey.style.unityFontStyleAndWeight = FontStyle.Bold;
            header.Add(hKey);
            foreach (string lang in LangColumns)
            {
                var h = new Label(lang);
                h.style.flexGrow = 1;
                h.style.color = C_OnText;
                h.style.fontSize = 11;
                h.style.unityFontStyleAndWeight = FontStyle.Bold;
                header.Add(h);
            }
            var hDel = new Label("");
            hDel.style.width = 40;
            header.Add(hDel);
            card.Add(header);

            var scroll = new ScrollView();
            scroll.style.height = 330;
            scroll.style.backgroundColor = C_Surface2;
            scroll.style.borderBottomLeftRadius = 8;
            scroll.style.borderBottomRightRadius = 8;
            locRowsHost = new VisualElement();
            scroll.Add(locRowsHost);
            card.Add(scroll);

            localizationPathLabel = Hint("生成的 TextWithLang 会写进安装包根目录。");
            localizationPathLabel.style.marginTop = 8;
            card.Add(localizationPathLabel);

            col.Add(card);
            return page;
        }

        private void RebuildLocRowsUi()
        {
            if (locRowsHost == null) return;
            locRowsHost.Clear();

            for (int i = 0; i < locRows.Count; i++)
            {
                LocRow row = locRows[i];
                int idx = i;
                var line = new VisualElement();
                line.style.flexDirection = FlexDirection.Row;
                line.style.alignItems = Align.Center;
                line.style.paddingTop = 3;
                line.style.paddingBottom = 3;
                line.style.paddingLeft = 6;
                line.style.paddingRight = 6;
                if (i % 2 == 1)
                    line.style.backgroundColor = new Color(1, 1, 1, 0.02f);

                var keyField = new TextField { value = row.key ?? "" };
                keyField.style.width = 170;
                keyField.style.marginRight = 6;
                StyleTextField(keyField);
                keyField.style.marginBottom = 0;
                keyField.RegisterValueChangedCallback(e => row.key = e.newValue);
                line.Add(keyField);

                for (int c = 0; c < 5; c++)
                {
                    int ci = c;
                    var vf = new TextField { value = row.values[c] ?? "" };
                    vf.style.flexGrow = 1;
                    vf.style.minWidth = 60;
                    vf.style.marginRight = 6;
                    StyleTextField(vf);
                    vf.style.marginBottom = 0;
                    vf.RegisterValueChangedCallback(e => row.values[ci] = e.newValue);
                    line.Add(vf);
                }

                var del = new Button(() => { locRows.RemoveAt(idx); RebuildLocRowsUi(); }) { text = "×" };
                del.style.width = 32;
                del.style.height = 28;
                del.style.backgroundColor = Color.clear;
                del.style.color = C_Error;
                del.style.fontSize = 16;
                del.style.marginRight = 0;
                line.Add(del);

                locRowsHost.Add(line);
            }

            if (locCountLabel != null)
                locCountLabel.text = locRows.Count + " 行";
        }

        private void AddLocRow(string key, string[] values)
        {
            var r = new LocRow { key = key ?? "" };
            if (values != null)
                for (int i = 0; i < 5 && i < values.Length; i++)
                    r.values[i] = values[i] ?? "";
            locRows.Add(r);
            RebuildLocRowsUi();
        }

        /// <summary>载入一份常用内置 Key 作为编辑起点（列顺序：简中/繁中/日/韩/俄）。</summary>
        private void LoadDefaultLocRows()
        {
            locRows.Clear();
            // 内置表是 6 列（含英文），这里去掉英文列，保留 5 列
            string[,] seed =
            {
                { "WizardNext", "下一步", "下一步", "次へ", "다음", "Далее" },
                { "WizardBack", "上一步", "上一步", "戻る", "이전", "Назад" },
                { "WizardInstall", "安装", "安裝", "インストール", "설치", "Установить" },
                { "WizardCancel", "取消", "取消", "キャンセル", "취소", "Отмена" },
                { "WizardClose", "关闭", "關閉", "閉じる", "닫기", "Закрыть" },
                { "WizardLaunch", "启动程序", "啟動程式", "起動", "실행", "Запустить" },
                { "WizardOpenFolder", "打开安装目录", "開啟安裝目錄", "フォルダを開く", "폴더 열기", "Открыть папку" },
                { "WizardFinish", "完成", "完成", "完了", "완료", "Готово" },
                { "WizardPreparing", "正在准备...", "正在準備...", "準備中...", "준비 중...", "Подготовка..." },
                { "WizardCopying", "正在安装文件...", "正在安裝檔案...", "ファイルをインストール中...", "파일 설치 중...", "Установка файлов..." },
                { "WizardFinalizing", "正在收尾...", "正在收尾...", "仕上げ中...", "마무리 중...", "Завершение..." },
                { "WizardDone", "安装完成", "安裝完成", "インストール完了", "설치 완료", "Установка завершена" },
                { "WizardFailed", "安装失败", "安裝失敗", "インストール失敗", "설치 실패", "Ошибка установки" },
                { "WizardCancelled", "已取消安装", "已取消安裝", "インストール中止", "설치 취소됨", "Установка отменена" },
            };
            for (int i = 0; i < seed.GetLength(0); i++)
            {
                var r = new LocRow { key = seed[i, 0] };
                for (int c = 0; c < 5; c++) r.values[c] = seed[i, c + 1];
                locRows.Add(r);
            }
            RebuildLocRowsUi();
        }

        private void ImportTextWithLang()
        {
#if WinIDEBuild || LinuxIDEBuild || UNITY_EDITOR
            string[] paths = StandaloneFileBrowser.OpenFilePanel("选择 TextWithLang 文件", "", "", false);
            if (paths == null || paths.Length == 0 || !File.Exists(paths[0]))
                return;
            try
            {
                locRows.Clear();
                foreach (string raw in File.ReadAllLines(paths[0]))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int sep = line.IndexOf(':');
                    if (sep <= 0) continue;
                    string key = line.Substring(0, sep).Trim();
                    string[] vals = line.Substring(sep + 1).Split('|');
                    var r = new LocRow { key = key };
                    for (int i = 0; i < 5 && i < vals.Length; i++)
                        r.values[i] = vals[i].Trim();
                    locRows.Add(r);
                }
                RebuildLocRowsUi();
                Log("[完成] 已导入 " + locRows.Count + " 行：" + paths[0]);
            }
            catch (Exception e) { Log("[错误] 导入失败：" + e.Message); }
#endif
        }

        private string BuildTextWithLangContent()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# JumpMeow 文案覆盖文件（由 IDE 生成）");
            sb.AppendLine("# 格式：Key: 简中 | 繁中 | 日 | 韩 | 俄");
            sb.AppendLine("# 没写的 key 走 Unity 内置文案。");
            sb.AppendLine();
            foreach (LocRow r in locRows)
            {
                if (string.IsNullOrEmpty(r.key)) continue;
                sb.Append(r.key + ": ");
                for (int i = 0; i < 5; i++)
                {
                    if (i > 0) sb.Append(" | ");
                    sb.Append(r.values[i] ?? "");
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private void GenerateTextWithLang()
        {
            try
            {
                if (string.IsNullOrEmpty(outputDir))
                    outputDir = Path.Combine(AppDirectory(), "SetupOutput");
                Directory.CreateDirectory(outputDir);
                string path = Path.Combine(outputDir, "TextWithLang");
                File.WriteAllText(path, BuildTextWithLangContent(), new UTF8Encoding(false));
                if (localizationPathLabel != null)
                    localizationPathLabel.text = "已生成：" + path;
                Log("[完成] 已生成 TextWithLang：" + path);
            }
            catch (Exception e) { Log("[错误] 生成 TextWithLang 失败：" + e.Message); }
        }

        // ---------- 页面 2：外观 ----------

        private VisualElement BuildAppearancePage()
        {
            var page = new VisualElement();
            page.style.flexDirection = FlexDirection.Row;
            page.style.flexGrow = 1;

            var col = new VisualElement();
            col.style.flexGrow = 1;
            page.Add(col);

            var card = Card("背景图 · Background.png",
                "换一张图会立刻生效，并复制到输出目录的 Background.png。深色蒙版会自动保证文字对比度。");

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.marginBottom = 10;
            var pickBg = new Button(PickBackground) { text = "选择背景图…" };
            StyleButton(pickBg, true);
            row.Add(pickBg);
            var resetBg = new Button(ResetBackground) { text = "恢复默认" };
            StyleButton(resetBg, false);
            row.Add(resetBg);
            card.Add(row);

            backgroundLabel = Hint("当前：内置默认背景");
            card.Add(backgroundLabel);
            card.Add(Hint("支持 PNG / JPG。图片以 Cover 方式铺满，建议尺寸 1920×1080 以上。"));
            col.Add(card);

            var themeCard = Card("主题色", "点下面的预设色块切换主色，会同步更新按钮与标签页强调色。");
            var swatchRow = new VisualElement();
            swatchRow.style.flexDirection = FlexDirection.Row;
            swatchRow.style.marginBottom = 10;
            string[] accents = { "#B9C4FF", "#7DE0C3", "#FFB4C8", "#FFC98A", "#C9B6FF" };
            string[] accentNames = { "靛蓝", "青绿", "玫红", "琥珀", "紫罗兰" };
            for (int i = 0; i < accents.Length; i++)
            {
                int idx = i;
                var sw = new Button(() => ApplyAccentPreset(Hex(accents[idx]), accentNames[idx])) { text = "" };
                sw.style.width = 34;
                sw.style.height = 34;
                sw.style.marginRight = 8;
                sw.style.backgroundColor = Hex(accents[i]);
                sw.style.borderTopLeftRadius = 10;
                sw.style.borderTopRightRadius = 10;
                sw.style.borderBottomLeftRadius = 10;
                sw.style.borderBottomRightRadius = 10;
                sw.style.borderLeftWidth = 2;
                sw.style.borderRightWidth = 2;
                sw.style.borderTopWidth = 2;
                sw.style.borderBottomWidth = 2;
                sw.style.borderLeftColor = C_Outline;
                sw.style.borderRightColor = C_Outline;
                sw.style.borderTopColor = C_Outline;
                sw.style.borderBottomColor = C_Outline;
                swatchRow.Add(sw);
            }
            themeCard.Add(swatchRow);
            accentLabel = Hint("当前主色：靛蓝 #B9C4FF");
            themeCard.Add(accentLabel);
            themeCard.Add(Hint("深色底 + 亮色文字，符合 MD3 高对比要求。"));
            col.Add(themeCard);

            return page;
        }

        private void ApplyAccentPreset(Color accent, string presetName)
        {
            for (int i = 0; i < tabButtons.Length; i++)
            {
                bool active = i == activePage;
                tabButtons[i].style.borderBottomColor = accent;
                tabButtons[i].style.color = active ? C_OnText : accent;
            }
            if (buttonBuild != null)
            {
                buttonBuild.style.backgroundColor = accent;
                buttonBuild.style.color = C_OnPrimary;
            }
            if (accentLabel != null)
                accentLabel.text = "当前主色：" + presetName;
            Log("[提示] 已切换主色：" + presetName);
        }

        private void ApplyBackgroundTexture()
        {
            if (bgLayer == null) return;
            Texture2D bg = background != null ? background : LoadDefaultBackground();
            if (bg != null)
            {
                bgLayer.style.backgroundImage = new StyleBackground(bg);
                bgLayer.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            }
            else
            {
                bgLayer.style.backgroundImage = StyleKeyword.None;
            }
        }

        private void PickBackground()
        {
#if WinIDEBuild || LinuxIDEBuild || UNITY_EDITOR
            string[] paths = StandaloneFileBrowser.OpenFilePanel("选择背景图", "",
                new[] { new ExtensionFilter("图片", "png", "jpg", "jpeg") }, false);
            if (paths == null || paths.Length == 0 || !File.Exists(paths[0]))
                return;
            try
            {
                byte[] bytes = File.ReadAllBytes(paths[0]);
                var tex = new Texture2D(2, 2);
                if (!tex.LoadImage(bytes))
                    throw new Exception("不是可识别的图片格式");
                background = tex;
                ApplyBackgroundTexture();
                if (backgroundLabel != null)
                    backgroundLabel.text = "当前：" + Path.GetFileName(paths[0]);
                Log("[完成] 已更换背景图：" + paths[0]);

                // 同时导出到输出目录，打包时会被一并带进安装包
                if (!string.IsNullOrEmpty(outputDir))
                {
                    Directory.CreateDirectory(outputDir);
                    string dest = Path.Combine(outputDir, "Background.png");
                    File.WriteAllBytes(dest, bytes);
                    Log("[完成] 已写出 Background.png：" + dest);
                }
            }
            catch (Exception e) { Log("[错误] 更换背景图失败：" + e.Message); }
#endif
        }

        private void ResetBackground()
        {
            background = null;
            ApplyBackgroundTexture();
            if (backgroundLabel != null) backgroundLabel.text = "当前：内置默认背景";
            Log("已恢复默认背景。");
        }

        // ---------- 页面 3：打包 ----------

        private VisualElement BuildBuildPage()
        {
            var page = TwoColumnPage(out VisualElement left, out VisualElement right);

            var cfgCard = Card("Install.ConfigMeow（可以直接改）", "改动会原样写进安装包根目录。");
            fieldConfig = new TextField();
            fieldConfig.multiline = true;
            fieldConfig.style.height = 300;
            fieldConfig.style.whiteSpace = WhiteSpace.Normal;
            StyleTextField(fieldConfig);
            cfgCard.Add(fieldConfig);
            var cfgRow = new VisualElement();
            cfgRow.style.flexDirection = FlexDirection.Row;
            var fillFromFields = new Button(FillConfigFromFields) { text = "用“项目”页信息生成配置" };
            StyleButton(fillFromFields, false);
            cfgRow.Add(fillFromFields);
            cfgCard.Add(cfgRow);
            left.Add(cfgCard);

            var logCard = Card("日志");
            logView = new ScrollView();
            logView.style.flexGrow = 1;
            logView.style.height = 300;
            logView.style.backgroundColor = C_Surface2;
            logView.style.borderTopLeftRadius = 8;
            logView.style.borderTopRightRadius = 8;
            logView.style.borderBottomLeftRadius = 8;
            logView.style.borderBottomRightRadius = 8;
            logLabel = new Label();
            logLabel.style.whiteSpace = WhiteSpace.Normal;
            logLabel.style.color = C_OnText;
            logLabel.style.fontSize = 12;
            logLabel.style.paddingLeft = 8;
            logLabel.style.paddingRight = 8;
            logLabel.style.paddingTop = 6;
            logLabel.style.paddingBottom = 6;
            logLabel.style.unityTextAlign = TextAnchor.UpperLeft;
            logView.Add(logLabel);
            logCard.Add(logView);
            right.Add(logCard);

            var actions = Card("生成");
            var btnRow = new VisualElement();
            btnRow.style.flexDirection = FlexDirection.Row;
            buttonBuild = new Button(BuildPackage) { text = "生成安装包" };
            StyleButton(buttonBuild, true);
            btnRow.Add(buttonBuild);
            var buildSingle = new Button(BuildSingleFile) { text = "生成单文件安装包" };
            StyleButton(buildSingle, false);
            btnRow.Add(buildSingle);
            var openOutput = new Button(() => PlatformServices.OpenPath(outputDir)) { text = "打开输出目录" };
            StyleButton(openOutput, false);
            btnRow.Add(openOutput);
            actions.Add(btnRow);
            actions.Add(Hint("单文件会额外编译 bootstrapper.c 并把整包塞进引导器。"));
            right.Add(actions);

            return page;
        }

        private static VisualElement TwoColumnPage(out VisualElement left, out VisualElement right)
        {
            var page = new VisualElement();
            page.style.flexDirection = FlexDirection.Row;
            page.style.flexGrow = 1;

            left = new VisualElement();
            left.style.flexGrow = 0.5f;
            left.style.marginRight = 12;
            page.Add(left);

            right = new VisualElement();
            right.style.flexGrow = 0.5f;
            page.Add(right);
            return page;
        }

        private static TextField AddField(VisualElement parent, string label, string value)
        {
            var f = new TextField(label) { value = value };
            StyleTextField(f);
            parent.Add(f);
            return f;
        }

        private Texture2D LoadDefaultBackground()
        {
            try { return Resources.Load<Texture2D>("IDE/Background"); }
            catch { return null; }
        }

        // ==================================================================
        // 交互
        // ==================================================================

        private void PickSource()
        {
#if WinIDEBuild || LinuxIDEBuild || UNITY_EDITOR
            string[] paths = StandaloneFileBrowser.OpenFolderPanel("选择要打包的文件夹", sourceDir, false);
            if (paths != null && paths.Length > 0 && !string.IsNullOrEmpty(paths[0]))
            {
                sourceDir = paths[0];
                labelSource.text = sourceDir;
                Log("已选择源目录：" + sourceDir);
            }
#else
            Log("当前构建不支持目录选择。");
#endif
        }

        private void PickOutput()
        {
#if WinIDEBuild || LinuxIDEBuild || UNITY_EDITOR
            string[] paths = StandaloneFileBrowser.OpenFolderPanel("选择输出目录", outputDir, false);
            if (paths != null && paths.Length > 0 && !string.IsNullOrEmpty(paths[0]))
            {
                outputDir = paths[0];
                labelOutput.text = outputDir;
            }
#else
            Log("当前构建不支持目录选择。");
#endif
        }

        private void InsertSampleMapping()
        {
            if (fieldConfig == null) return;
            string exe = !string.IsNullOrEmpty(appExe) ? appExe : "MyApp.exe";
            string sample = exe + " -> " + exe + " : exec desktop menu path";
            string text = fieldConfig.value;
            int open = text.IndexOf("Files", StringComparison.Ordinal);
            int brace = open >= 0 ? text.IndexOf('{', open) : -1;
            int close = brace >= 0 ? text.IndexOf('}', brace) : -1;
            if (brace >= 0 && close >= 0)
            {
                string inner = text.Substring(brace + 1, close - brace - 1).TrimEnd();
                string rebuilt = text.Substring(0, brace + 1) + "\n    " + sample + inner +
                                 "\n" + text.Substring(close);
                fieldConfig.value = rebuilt;
            }
            else
            {
                fieldConfig.value += "\n\nFiles\n{\n    " + sample + "\n}\n";
            }
            Log("[提示] 已插入示例映射，可按需修改源文件名与目标名。");
            SwitchPage(3);
        }

        private void FillConfigFromFields()
        {
            if (fieldConfig == null) return;

            appName = fieldAppName != null ? fieldAppName.value : appName;
            appNameEnglish = fieldAppNameEn != null ? fieldAppNameEn.value : appNameEnglish;
            version = fieldVersion != null ? fieldVersion.value : version;
            publisher = fieldPublisher != null ? fieldPublisher.value : publisher;
            appExe = fieldAppExe != null ? fieldAppExe.value : appExe;
            defaultInstallPath = fieldInstallPath != null ? fieldInstallPath.value : defaultInstallPath;

            fieldConfig.value = BuildConfigText();
        }

        private string BuildConfigText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# JumpMeow 安装包配置（IDE 生成，可以直接改）");
            sb.AppendLine();
            sb.AppendLine($"name: {appName} | {appNameEnglish}");
            sb.AppendLine($"version: {version}");
            if (!string.IsNullOrEmpty(publisher))
                sb.AppendLine($"publisher: {publisher}");
            sb.AppendLine($"SetupMaxPages: {setupMaxPages}");
            sb.AppendLine("NeedDownloadFromNetwork: false");
            sb.AppendLine("LaunchAfterInstall: true");
            sb.AppendLine("PayloadDir: Payload");
            if (!string.IsNullOrEmpty(appExe))
                sb.AppendLine($"AppExe: {appExe}");
            if (!string.IsNullOrEmpty(defaultInstallPath))
                sb.AppendLine($"DefaultInstallPath: {defaultInstallPath}");
            sb.AppendLine();
            sb.AppendLine("Files");
            sb.AppendLine("{");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("Codes");
            sb.AppendLine("{");
            sb.AppendLine("}");
            return sb.ToString();
        }

        // ==================================================================
        // 打包
        // ==================================================================

        private void BuildPackage()
        {
            if (string.IsNullOrEmpty(sourceDir) || !Directory.Exists(sourceDir))
            {
                Log("[错误] 先选一个要打包的文件夹。");
                return;
            }
            if (string.IsNullOrEmpty(outputDir))
                outputDir = Path.Combine(AppDirectory(), "SetupOutput");

            FillConfigFromFields();

            try
            {
                string packageDir = Path.Combine(outputDir, "Package");
                Directory.CreateDirectory(packageDir);

                string payloadDir = Path.Combine(packageDir, "Payload");
                if (Directory.Exists(payloadDir))
                    Directory.Delete(payloadDir, true);
                Directory.CreateDirectory(payloadDir);

                CopyDirectory(sourceDir, payloadDir);
                Log("[完成] 已复制 " + CountFiles(payloadDir) + " 个文件到 Payload");

                string configPath = Path.Combine(packageDir, "Install.ConfigMeow");
                string configText = fieldConfig != null ? fieldConfig.value : null;
                if (string.IsNullOrEmpty(configText))
                    configText = BuildConfigText();
                File.WriteAllText(configPath, configText, new UTF8Encoding(false));
                Log("[完成] 已写入 Install.ConfigMeow");

                // 文案覆盖：优先用 IDE 里编辑/生成好的那份
                string textWithLang = Path.Combine(packageDir, "TextWithLang");
                string srcText = Path.Combine(outputDir, "TextWithLang");
                string content = File.Exists(srcText)
                    ? File.ReadAllText(srcText, Encoding.UTF8)
                    : BuildTextWithLangContent();
                File.WriteAllText(textWithLang, content, new UTF8Encoding(false));
                Log("[完成] 已写入 TextWithLang");

                // 背景图：换过就带进安装包
                string bgSrc = Path.Combine(outputDir, "Background.png");
                if (File.Exists(bgSrc))
                {
                    File.Copy(bgSrc, Path.Combine(packageDir, "Background.png"), true);
                    Log("[完成] 已带入 Background.png");
                }

                string setupBin = FindSetupBin();
                if (!string.IsNullOrEmpty(setupBin))
                {
                    CopyDirectory(setupBin, packageDir);
                    Log("[完成] 已把 Unity 安装器本体（" + setupBin + "）并入安装包");
                }
                else
                {
                    Log("[提示] 没找到 SetupBIN，产物里只有 Payload 和配置。");
                }

                Log("[完成] 安装包目录：" + packageDir);
            }
            catch (Exception e)
            {
                Log("[错误] " + e);
            }
        }

        private void BuildSingleFile()
        {
            if (string.IsNullOrEmpty(sourceDir) || !Directory.Exists(sourceDir))
            {
                Log("[错误] 先选一个要打包的文件夹。");
                return;
            }

            BuildPackage();

            string packageDir = Path.Combine(outputDir, "Package");
            if (!Directory.Exists(packageDir))
            {
                Log("[错误] 安装包目录都没生成成功。");
                return;
            }

            try
            {
                string source = FindBootstrapperSource();
                if (string.IsNullOrEmpty(source))
                {
                    Log("[错误] 找不到引导器源码（bootstrapper.c）。");
                    return;
                }

                string bsExe = Path.Combine(outputDir,
                    PlatformServices.IsWindows ? "bootstrapper.exe" : "bootstrapper");
                if (!BootstrapperCompiler.Compile(source, bsExe, Log))
                {
                    Log("[错误] 引导器编译失败，单文件安装包没生成。");
                    return;
                }

                string uninstallerName = PlatformServices.IsWindows ? "Uninstaller.exe" : "uninstaller";
                string uninstallerInPackage = Path.Combine(packageDir, uninstallerName);
                try
                {
                    File.Copy(bsExe, uninstallerInPackage, true);
                    Log("[完成] 已把引导器放进安装包（卸载器）：" + uninstallerName);
                }
                catch (Exception e)
                {
                    Log("[提示] 复制引导器失败，将使用脚本兜底卸载器：" + e.Message);
                }

                var entries = SetupArchiver.Collect(packageDir);
                string launcher = PlatformServices.IsWindows
                    ? "JumpMeowSetup.exe"
                    : "JumpMeowSetup.x86_64";
                string setupPath = Path.Combine(outputDir,
                    PlatformServices.IsWindows ? "setup.exe" : "setup-linux");

                if (!SetupArchiver.Embed(bsExe, setupPath, launcher, entries, Log))
                {
                    Log("[错误] 打包成单文件失败。");
                    return;
                }
                Log("[完成] 单文件安装包：" + setupPath);
            }
            catch (Exception e)
            {
                Log("[错误] " + e);
            }
        }

        // ==================================================================
        // 工具
        // ==================================================================

        private void Log(string line)
        {
            Debug.Log("[IDE] " + line);
            if (logLabel == null) return;
            logLabel.text += line + "\n";
            if (logView != null)
                logView.scrollOffset = new Vector2(0f, logLabel.contentRect.height);
        }

        private static string AppDirectory()
        {
            try
            {
                string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                string dir = Path.GetDirectoryName(exe);
                if (!string.IsNullOrEmpty(dir)) return dir;
            }
            catch { }
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        private string FindSetupBin()
        {
            string app = AppDirectory();
            string[] candidates =
            {
                Path.Combine(app, "SetupBIN", "JumpMeowBIN"),
                Path.Combine(app, "SetupBIN"),
                Path.Combine(app, "..", "SetupBIN", "JumpMeowBIN"),
                Path.Combine(app, "..", "SetupBIN"),
            };
            foreach (string c in candidates)
            {
                if (Directory.Exists(c) &&
                    (File.Exists(Path.Combine(c, "JumpMeowSetup.exe")) ||
                     File.Exists(Path.Combine(c, "JumpMeowSetup.x86_64"))))
                    return c;
            }
            string project = Path.Combine(app, "..", "..");
            string[] buildDirs =
            {
                Path.Combine(project, "Build", "Windows"),
                Path.Combine(project, "Build", "Linux"),
            };
            foreach (string b in buildDirs)
                if (Directory.Exists(b)) return b;
            return null;
        }

        private string FindBootstrapperSource()
        {
            string app = AppDirectory();
            string[] candidates =
            {
                Path.Combine(app, "bootstrapper.c"),
                Path.Combine(app, "Bootstrapper", "bootstrapper.c"),
                Path.Combine(app, "..", "..", bootstrapperSource),
                Path.Combine(app, "..", bootstrapperSource),
            };
            foreach (string c in candidates)
                if (File.Exists(c)) return c;
            return null;
        }

        private static void CopyDirectory(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string file in Directory.GetFiles(src))
                File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
            foreach (string dir in Directory.GetDirectories(src))
            {
                string name = Path.GetFileName(dir);
                if (name.EndsWith("_BackUpThisFolder_ButDontShipItWithYourGame",
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                CopyDirectory(dir, Path.Combine(dst, name));
            }
        }

        private static int CountFiles(string dir)
        {
            try { return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length; }
            catch { return 0; }
        }
    }
}
#endif
