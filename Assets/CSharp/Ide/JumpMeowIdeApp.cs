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
    /// 界面用 UI Toolkit 写（不是 uGUI），所以运行时直接用代码搭，
    /// 不需要在场景里摆一堆 GameObject。
    ///
    /// 流程：
    ///   1. 选一个要装的文件夹
    ///   2. 填程序信息，或者直接手写 Install.ConfigMeow
    ///   3. 生成安装包（Payload + 配置 + Unity 安装器本体）
    ///   4. 需要单文件的话，再把引导器编译出来并把安装包塞进去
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

        void OnEnable()
        {
            // UIDocument 在 Unity 6000.7 已经废弃，运行时 UI 改用 PanelRenderer。
            // PanelRenderer 的 rootVisualElement 不能在 OnEnable/Start 里拿，
            // 只能通过 UI 重载回调拿。
            if (panelRenderer == null)
                panelRenderer = GetComponent<PanelRenderer>();

            if (panelRenderer != null)
            {
                panelRenderer.RegisterUIReloadCallback(OnUiReloaded);
                return;
            }

            // 兜底：老版本 Unity 只有 UIDocument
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
            // 默认输出目录：exe 同级的 Setup 目录
            if (string.IsNullOrEmpty(outputDir))
            {
                outputDir = Path.Combine(AppDirectory(), "SetupOutput");
                if (labelOutput != null)
                    labelOutput.text = outputDir;
            }

            Log("JumpMeow IDE 就绪。选一个要打包的文件夹，然后点“生成安装包”。");

            // 命令行模式：--pack <源目录> [--out <输出目录>] [--single]
            // 用来做无人值守打包 / 脚本化调用。
            if (cliSourceDir != null)
            {
                sourceDir = cliSourceDir;
                if (labelSource != null)
                    labelSource.text = sourceDir;
                if (cliOutputDir != null)
                {
                    outputDir = cliOutputDir;
                    if (labelOutput != null)
                        labelOutput.text = outputDir;
                }

                // 命令行给的参数要盖过界面上的默认值
                if (fieldAppName != null) fieldAppName.value = appName;
                if (fieldAppNameEn != null) fieldAppNameEn.value = appNameEnglish;
                if (fieldVersion != null) fieldVersion.value = version;
                if (fieldAppExe != null) fieldAppExe.value = appExe;

                BuildPackage();

                if (cliSingleFile)
                    BuildSingleFile();

                if (cliQuitWhenDone)
                    Quit();
            }
        }

        // ==================================================================
        // 界面
        // ==================================================================

        private void BuildUi(VisualElement root)
        {
            root.style.flexGrow = 1;

            // ---- 背景 ----
            Texture2D bg = background != null ? background : LoadDefaultBackground();
            if (bg != null)
            {
                var bgLayer = new VisualElement();
                bgLayer.style.position = Position.Absolute;
                bgLayer.style.left = 0;
                bgLayer.style.top = 0;
                bgLayer.style.right = 0;
                bgLayer.style.bottom = 0;
                bgLayer.style.backgroundImage = new StyleBackground(bg);
                bgLayer.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
                bgLayer.pickingMode = PickingMode.Ignore;
                root.Add(bgLayer);
            }

            // ---- 主体 ----
            var main = new VisualElement();
            main.style.flexGrow = 1;
            main.style.paddingLeft = 18;
            main.style.paddingRight = 18;
            main.style.paddingTop = 14;
            main.style.paddingBottom = 14;
            root.Add(main);

            var title = new Label("JumpMeow IDE");
            title.style.fontSize = 22;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 8;
            main.Add(title);

            // 两栏
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexGrow = 1;
            main.Add(row);

            var left = MakeColumn(row, 0.46f);
            var right = MakeColumn(row, 0.54f);

            // ---------- 左栏：项目信息 ----------
            Section(left, "程序信息");
            fieldAppName = AddField(left, "程序名", appName);
            fieldAppNameEn = AddField(left, "程序名（英文）", appNameEnglish);
            fieldVersion = AddField(left, "版本号", version);
            fieldPublisher = AddField(left, "发布者", publisher);
            fieldAppExe = AddField(left, "主程序", appExe);
            fieldInstallPath = AddField(left, "默认安装目录", defaultInstallPath);

            var pageRow = new VisualElement();
            pageRow.style.flexDirection = FlexDirection.Row;
            left.Add(pageRow);
            var pageLabel = new Label("内容页数");
            pageLabel.style.width = 110;
            pageRow.Add(pageLabel);
            var pageField = new SliderInt(2, 3) { value = setupMaxPages };
            pageField.style.flexGrow = 1;
            pageField.RegisterValueChangedCallback(e => setupMaxPages = e.newValue);
            pageRow.Add(pageField);

            Section(left, "要安装的文件");
            var sourceRow = new VisualElement();
            sourceRow.style.flexDirection = FlexDirection.Row;
            left.Add(sourceRow);
            labelSource = new Label("(未选择)");
            labelSource.style.flexGrow = 1;
            labelSource.style.unityTextAlign = TextAnchor.MiddleLeft;
            sourceRow.Add(labelSource);
            var browseSource = new Button(() => PickSource()) { text = "选择文件夹…" };
            browseSource.style.width = 110;
            sourceRow.Add(browseSource);

            Section(left, "输出");
            var outputRow = new VisualElement();
            outputRow.style.flexDirection = FlexDirection.Row;
            left.Add(outputRow);
            labelOutput = new Label("");
            labelOutput.style.flexGrow = 1;
            labelOutput.style.unityTextAlign = TextAnchor.MiddleLeft;
            outputRow.Add(labelOutput);
            var browseOutput = new Button(() => PickOutput()) { text = "选择目录…" };
            browseOutput.style.width = 110;
            outputRow.Add(browseOutput);

            // ---------- 右栏：配置文件 + 日志 ----------
            Section(right, "Install.ConfigMeow（可以直接改）");
            fieldConfig = new TextField();
            fieldConfig.multiline = true;
            fieldConfig.style.height = 260;
            fieldConfig.style.unityFontStyleAndWeight = FontStyle.Normal;
            right.Add(fieldConfig);

            var cfgRow = new VisualElement();
            cfgRow.style.flexDirection = FlexDirection.Row;
            cfgRow.style.marginTop = 4;
            right.Add(cfgRow);
            var fillFromFields = new Button(FillConfigFromFields) { text = "用左边的信息生成配置" };
            fillFromFields.style.flexGrow = 1;
            cfgRow.Add(fillFromFields);

            Section(right, "日志");
            logView = new ScrollView();
            logView.style.flexGrow = 1;
            logView.style.backgroundColor = new Color(0, 0, 0, 0.25f);
            right.Add(logView);
            logLabel = new Label();
            logLabel.style.whiteSpace = WhiteSpace.Normal;
            logLabel.style.paddingLeft = 6;
            logLabel.style.paddingRight = 6;
            logLabel.style.paddingTop = 4;
            logLabel.style.paddingBottom = 4;
            logLabel.style.unityTextAlign = TextAnchor.UpperLeft;
            logView.Add(logLabel);

            // ---------- 底部按钮 ----------
            var bottom = new VisualElement();
            bottom.style.flexDirection = FlexDirection.Row;
            bottom.style.marginTop = 10;
            main.Add(bottom);

            buttonBuild = new Button(BuildPackage) { text = "生成安装包" };
            buttonBuild.style.height = 32;
            buttonBuild.style.marginRight = 8;
            bottom.Add(buttonBuild);

            var buildSingle = new Button(BuildSingleFile) { text = "生成单文件安装包（含引导器）" };
            buildSingle.style.height = 32;
            buildSingle.style.marginRight = 8;
            bottom.Add(buildSingle);

            var openOutput = new Button(() => PlatformServices.OpenPath(outputDir)) { text = "打开输出目录" };
            openOutput.style.height = 32;
            bottom.Add(openOutput);

            FillConfigFromFields();
        }

        private static VisualElement MakeColumn(VisualElement parent, float flexGrow)
        {
            var col = new VisualElement();
            col.style.flexGrow = flexGrow;
            col.style.marginRight = 12;
            parent.Add(col);
            return col;
        }

        private static void Section(VisualElement parent, string title)
        {
            var label = new Label(title);
            label.style.fontSize = 14;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.marginTop = 8;
            label.style.marginBottom = 4;
            parent.Add(label);
        }

        private static TextField AddField(VisualElement parent, string label, string value)
        {
            var field = new TextField(label) { value = value };
            field.style.marginBottom = 2;
            parent.Add(field);
            return field;
        }

        private Texture2D LoadDefaultBackground()
        {
            try
            {
                return Resources.Load<Texture2D>("IDE/Background");
            }
            catch
            {
                return null;
            }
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
                // 1) 组装安装包目录
                string packageDir = Path.Combine(outputDir, "Package");
                Directory.CreateDirectory(packageDir);

                string payloadDir = Path.Combine(packageDir, "Payload");
                if (Directory.Exists(payloadDir))
                    Directory.Delete(payloadDir, true);
                Directory.CreateDirectory(payloadDir);

                CopyDirectory(sourceDir, payloadDir);
                Log("[完成] 已复制 " + CountFiles(payloadDir) + " 个文件到 Payload");

                // 2) 配置文件（优先用文本框里手写的）
                string configPath = Path.Combine(packageDir, "Install.ConfigMeow");
                string configText = fieldConfig != null ? fieldConfig.value : null;
                if (string.IsNullOrEmpty(configText))
                    configText = BuildConfigText();
                File.WriteAllText(configPath, configText, new UTF8Encoding(false));
                Log("[完成] 已写入 Install.ConfigMeow");

                // 3) 文案覆盖（存在就带着）
                string textWithLang = Path.Combine(packageDir, "TextWithLang");
                if (!File.Exists(textWithLang))
                    File.WriteAllText(textWithLang,
                        "# JumpMeow 文案覆盖文件\n# Key: 简中 | 繁中 | 日 | 韩 | 俄\n",
                        new UTF8Encoding(false));

                // 4) Unity 安装器本体（SetupBIN）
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

            // 先把普通安装包目录准备好
            BuildPackage();

            string packageDir = Path.Combine(outputDir, "Package");
            if (!Directory.Exists(packageDir))
            {
                Log("[错误] 安装包目录都没生成成功。");
                return;
            }

            try
            {
                // 1) 编译引导器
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

                // 把引导器也放进安装包根目录，安装器会把它复制到安装目录当卸载器用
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

                // 2) 把整个安装包塞进引导器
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
            // 同时写进日志，方便排查（IDE 是开发工具，日志是有用的）
            Debug.Log("[IDE] " + line);

            if (logLabel == null)
                return;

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
                if (!string.IsNullOrEmpty(dir))
                    return dir;
            }
            catch { }
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        /// <summary>找 Unity 安装器本体（SetupBIN）。</summary>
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

            // 编辑器里退而求其次：用工程里的 Build 目录
            string project = Path.Combine(app, "..", "..");
            string[] buildDirs =
            {
                Path.Combine(project, "Build", "Windows"),
                Path.Combine(project, "Build", "Linux"),
            };
            foreach (string b in buildDirs)
            {
                if (Directory.Exists(b))
                    return b;
            }

            return null;
        }

        /// <summary>找引导器源码。</summary>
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
            {
                if (File.Exists(c))
                    return c;
            }
            return null;
        }

        private static void CopyDirectory(string src, string dst)
        {
            Directory.CreateDirectory(dst);

            foreach (string file in Directory.GetFiles(src))
            {
                File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
            }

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
            try
            {
                return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length;
            }
            catch
            {
                return 0;
            }
        }
    }
}
#endif
