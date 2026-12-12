# JumpMeow Setup

[![点个Star谢谢喵](https://img.shields.io/github/stars/imjumping/jumpmeowsetup)](https://github.com/imjumping/jumpmeowsetup)

因为 Inno Setup 不满足我的审美（无恶意），所以我打算写一个这个安装器。

这个安装器极度重量级，但是易用，也不失美观性，支持签名，也完全支持 Linux + Windows 双平台。

**因为 MACOS 已经有自带的安装程序，所以不打算开发 mac 平台**

后端是 **Unity 6**

> ,//OwO/,

---

## 现在它是一个真正的安装向导

之前这套东西只有页面切换和配置解析，**并没有真正把文件装到硬盘上**。现在补齐了：

| 环节 | 状态 |
| --- | --- |
| 向导页面流转（欢迎 → 选项 → 许可 → 安装中 → 完成） | ✅ |
| 真正复制文件到目标目录（后台线程 + 字节级进度 + 速度/ETA） | ✅ |
| 取消安装并回滚已复制的文件 | ✅ |
| 桌面快捷方式 / 开始菜单（Windows 真 `.lnk` + Linux `.desktop`） | ✅ |
| 把程序目录加进系统 PATH，卸载时还原 | ✅ |
| 卸载器（原生卸载程序 + 脚本兜底） | ✅ |
| 无写权限时自动降级到用户级目录 | ✅ |
| Windows 卸载列表（"应用和功能"里能看到） | ✅ |
| 网络下载（`NeedDownloadFromNetwork`） | ✅ |
| 自解压安装包（原生引导器 + 自删 + 自动提权） | ✅ |
| 命令行无人值守安装 | ✅ |
| IDE：选文件夹 → 打包 → 编译引导器 → 合成单文件 | ✅ |
| 多语言（6 语种内置文案 + `TextWithLang` 覆盖） | ✅ |

### 已经跑通的端到端验证

```
Windows:  安装 -> 文件落地 -> 安装记录 -> 真 .lnk 快捷方式 -> PATH -> 自动启动 -> 卸载 -> 清干净   8/8
Linux:    同上（WSL Ubuntu 26.04 实跑，.desktop 应用菜单）                                            8/8
单文件:   setup.exe 解压到临时目录 -> 装 -> 退出 -> 临时目录清理
原生 .lnk 插件：冒烟测试生成 913 字节 ShellLink（头部 4C 00 00 00 + ShellLink CLSID），非 .url 兜底
```

---

## 一分钟跑通

```bash
# 1) 在 Unity 里构建安装器本体（Windows / Linux）
#    菜单：JumpMeow -> 重建安装向导场景

# 2) 把要安装的文件夹打包成安装包
#    Unity 里：菜单 JumpMeow -> 安装包生成器

# 3) 双击 setup.exe 就能走完整个安装向导
```

---

## 安装包长什么样

```
setup.exe                       ← 自解压的安装包（Windows）
setup-linux                     ← 自解压的安装包（Linux）
├── JumpMeowSetup.exe           ← Unity 安装器本体
├── JumpMeowSetup_Data/         ←   运行时资源
├── UnityPlayer.dll
├── MonoBleedingEdge/
├── dstorage.dll ...
├── Install.ConfigMeow          ← 主配置
├── TextWithLang                ← 文案覆盖（可选）
└── Payload/                    ← 要被装到目标目录的东西
    ├── manifest.json           ←   文件清单（大小、可执行位）
    └── ...
```

引导器把上面这些解到临时目录，拉起 `JumpMeowSetup.exe`，它从**自己所在目录**读 `Install.ConfigMeow`
和 `Payload/`，装完退出，引导器再把临时目录删掉。

---

## 配置格式：`Install.ConfigMeow`

冒号后面是值，换行即分割（不用分号）。`//` 后面是注释（`https://` 不会被误伤）。

```
name: 程序名字 | English Name
version: 1.0.0
publisher: 某某公司
SetupMaxPages: 3
DefaultInstallPath: C:\Program Files
PayloadDir: Payload
AppExe: MyApp.exe
icon: icon.png
NeedDownloadFromNetwork: false
LaunchAfterInstall: true

Files
{
    MyApp.exe -> MyApp.exe : exec desktop menu
    Data -> Data
}

Download
{
    https://example.com/payload.zip -> payload.zip
}

Codes
{
    native/hello.bin
}
```

要点：

- `name` 第一个是主语言，第二个是英文；**安装目录名用的是第一个**。
- `DefaultInstallPath` 如果已经以程序名结尾就当完整安装目录，否则当父目录，程序名自动拼上去。
- 没有写权限（比如往 `C:\Program Files` 或 `/opt` 装）会**自动降级**到
  `%LOCALAPPDATA%\Programs` / `~/.local/share`，并在界面上说明。
- `Files` 块为空 = 整个 `Payload` 原样装到安装目录。
- `Files` 的标志位：`exec`（主程序）、`desktop`（桌面快捷方式）、`menu`（应用菜单）、`path`（加入 PATH）。

### `TextWithLang`

覆盖内置文案，列顺序固定为 **简中 | 繁中 | 日 | 韩 | 俄**：

```
WizardNext: 下一步 | 下一步 | 次へ | 다음 | Далее
```

没写的 key 走内置文案。内置文案在 `Assets/CSharp/App/UiText.cs`。

---

## 代码结构

```
Assets/CSharp/
├── Core/                          ← 与 UI 无关的核心逻辑
│   ├── InstallConfig.cs           ← Install.ConfigMeow 解析
│   ├── PayloadManifest.cs         ← Payload 清单 + 安装记录 + 路径约定
│   ├── InstallProgress.cs         ← 进度快照与安装结果
│   ├── InstallEngine.cs           ← 安装引擎（复制/进度/取消/回滚）
│   ├── PlatformServices.cs         ← 默认路径/写权限探测/PATH/提权
│   ├── WindowsRegistry.cs          ← 注册表（.NET Standard 2.1 没有 Registry 类）
│   ├── ShortcutManager.cs          ← .lnk（原生插件优先）/ .desktop
│   ├── UninstallManager.cs         ← 卸载器落位 + 卸载清单 + 系统登记
│   ├── NetworkDownloader.cs        ← 网络下载
│   ├── UnixFileHelper.cs           ← chmod/access（P/Invoke libc）
│   └── SetupPackageBuilder.cs      ← 打包器（运行时程序集，IDE 也要用）
├── App/
│   ├── InstallerController.cs      ← 向导状态机
│   ├── InstallerUiRefs.cs          ← 新页面的 UI 引用
│   └── UiText.cs                   ← 内置多语言文案
├── Ide/                           ← 只有 IDE 构建才编进去
│   ├── JumpMeowIdeApp.cs           ← UI Toolkit 写的 IDE
│   ├── SetupArchiver.cs            ← .NET 实现的归档器（把安装包塞进引导器）
│   └── BootstrapperCompiler.cs     ← 调 C 编译器编译引导器
├── PageManager.cs                  ← 页码 + 配置 + 语言下拉框
├── FileChooser.cs                  ← 安装目录选择
├── CheckMarkChecker.cs             ← 三个勾选框
└── TextWithLangOverride.cs         ← 文案覆盖组件

Assets/Editor/
├── SetupUIBuilder.cs               ← 生成"安装中/完成"两页（可重复执行）
├── SetupIdeBuilder.cs              ← 生成 IDE 场景 + PanelSettings
├── JumpMeowPackageWindow.cs        ← 安装包生成器窗口
└── JumpMeowAutoRunner.cs           ← 让开着的编辑器也能被命令行驱动

Bootstrapper/
├── bootstrapper.c                  ← 原生引导器 / 卸载器（Win32 + POSIX）
├── build_windows.bat
└── build_linux.sh

NativeShortcut/
├── JumpMeowShortcut.cpp            ← 原生 .lnk 插件（IShellLinkW + IPersistFile）
├── build_windows.bat               ← MSVC x64 编译 → Assets/Plugins/Windows/x86_64/
└── test_shortcut.cpp / test_build.bat ← 冒烟测试（验证生成的 .lnk 二进制）

Tools/
├── mkpkg.py                        ← 生成自解压安装包（独立于 IDE 时用）
├── e2e_test.sh / e2e_test_linux.sh ← 端到端测试
├── make_background.py              ← 生成 IDE 背景图
└── scenescan.py                    ← 场景层级查看
```

### 不用关掉 Unity 也能跑构建

`Assets/Editor/JumpMeowAutoRunner.cs` 会盯着 `Temp/jumpmeow_task.txt`，
编辑器一刷新就自动执行，结果写进 `Temp/jumpmeow_result.txt`：

```bash
printf 'task: player:windows\noutput: D:/out\nappName: JumpMeowSetup\n' > Temp/jumpmeow_task.txt
```

任务：`scene` / `scene:ide` / `player:windows|linux|ide:windows|ide:linux` / `package`。

---

## 构建

### 安装器本体

Unity 里切到对应平台后直接 Build，或者用 Build Profile：
`JumpMeowSetup`（Windows）/ `LinuxJumpMeowSetup`（Linux），场景都是 `Assets/Scenes/InstallerUI.unity`。

> ⚠️ Addressables 的本地化字符串表是随平台构建的。**跨平台构建前要切活动平台**，
> 否则会把上一个平台的 catalog 打进包里，日志里会出现
> `Invalid path in AssetBundleProvider` 和 `No Locale could be selected`。

### 安装向导场景

场景里新增了"安装中"和"安装完成"两页，是脚本生成的，可以随时重建：

菜单 **JumpMeow → 重建安装向导场景**，或命令行：

```bash
Unity -batchmode -quit -projectPath . \
  -executeMethod JumpMeow.EditorTools.SetupUIBuilder.Build
```

### 原生引导器

```bash
# Windows（需要 Visual Studio 2022）
cd Bootstrapper && cmd //c build_windows.bat

# Linux（需要 gcc）
cd Bootstrapper && sh build_linux.sh
```

引导器源码 `Bootstrapper/bootstrapper.c` 一个文件同时覆盖两个平台，不依赖第三方库。

### 原生 `.lnk` 插件（Windows）

Mono 禁用了 COM 后期绑定（`Unmanaged activation is not supported`），C# 里用
`WScript.Shell` 建不出真正的 `.lnk`，只能退而求其次写 `.url`。所以快捷方式的核心
逻辑放进一个原生 DLL，由原生代码去 `CoCreateInstance`，就能生成标准二进制 `.lnk`。

- 源码：`NativeShortcut/JumpMeowShortcut.cpp`（导出 C ABI：`JM_CreateShortcutW` / `JM_GetLastError`）
- 产物：`Assets/Plugins/Windows/x86_64/JumpMeowShortcut.dll`（**已随仓库提交**，开箱即用）
- 重新编译（需要 VS2022 x64）：

```bash
cd NativeShortcut && cmd //c build_windows.bat
```

Unity 侧 `ShortcutManager` 会先 P/Invoke 这个插件；插件缺失或失败时依次退回
`WScript.Shell` COM、`.url`，Linux 始终走 `.desktop`。插件 `.meta` 已限定只在
Windows/Win64 与编辑器启用，不会被打进 Linux 构建。

冒烟测试（可选）：`cd NativeShortcut && cmd //c test_build.bat`，然后
`test_shortcut.exe out.lnk C:\Windows\System32\notepad.exe`。
用十六进制看 `out.lnk`：开头应是 `4C 00 00 00`，随后是 ShellLink 的 CLSID
`01 14 02 00 00 00 00 00 C0 00 00 00 00 00 00 46`。

---

## IDE

`Assets/Scenes/IDE.unity` 就是 IDE 的场景，界面用 **UI Toolkit** 写的
（运行时用代码搭，不用在场景里摆 GameObject）。它做三件事：

1. 选一个要装的文件夹
2. 填程序信息，或者直接手改 `Install.ConfigMeow`
3. 生成安装包；再点一次还能生成**单文件**安装包

单文件那条链是：

```
选中的文件夹
   └─> Payload/ + Install.ConfigMeow + TextWithLang + Unity 安装器本体
         └─> 编译 bootstrapper.c（Windows 走 MSVC，Linux 走 gcc）
               └─> 把整包塞进引导器 -> setup.exe
```

界面元素：

- 背景图 `Assets/Resources/IDE/Background.png`（`Tools/make_background.py` 生成）
- 主题 `Assets/IDETheme.tss`
- 面板设置 `Assets/IDEAssets/PanelSettings.asset`

> Unity 6000.7 起 `UIDocument` 已废弃，IDE 用的是 `PanelRenderer`
> （根元素只能从 `RegisterUIReloadCallback` 拿）。

### IDE 也能从命令行跑

```bash
JumpMeowIDE.exe --pack <要安装的文件夹> --out <输出目录> --single \
                --name "程序名" --version 1.0.0 --app-exe MyApp.exe --quit-when-done
```

`--single` 会额外编译引导器并合成单文件安装包。

### IDE 需要什么

- Unity 安装器本体放在 IDE 同级的 `SetupBIN/JumpMeowBIN/`（或者工程里的 `Build/Windows`、`Build/Linux`）
- 引导器源码 `bootstrapper.c` 放在 IDE 同级目录
- 编译引导器需要 Visual Studio 2022（Windows）或 gcc（Linux）

---

## 原生引导器

`Bootstrapper/bootstrapper.c` 一个文件同时覆盖两个平台，不依赖第三方库。

职责：

1. **自解压**：把附加在自身末尾的安装包解到临时目录
2. **提权**：装到 `C:\Program Files` / `/opt` 需要管理员权限
   - Windows：`ShellExecuteEx` 的 `runas`（UAC）
   - Linux：依次尝试 `pkexec`、`sudo`
3. **拉起安装器**：把命令行参数转发给 Unity 安装器，等它退出
4. **清理**：删掉临时目录
5. **卸载**：读同目录的 `uninstall.txt`，删文件、删快捷方式、撤 PATH、删注册表条目，最后自删

```bash
setup.exe                    # 解包并启动安装向导（会申请管理员权限）
setup.exe uninstall          # 卸载
setup.exe --no-elevate       # 不申请管理员权限（装到用户目录时用）
```

构建：

```bash
cd Bootstrapper && cmd //c build_windows.bat    # 需要 Visual Studio 2022
cd Bootstrapper && sh build_linux.sh            # 需要 gcc
```

---

## 命令行（无人值守）

```
JumpMeowSetup.exe --auto-install --install-to "D:\Apps\Foo" --exit-when-done
JumpMeowSetup.exe --uninstall --install-to "D:\Apps\Foo"
```

| 参数 | 作用 |
| --- | --- |
| `--auto-install` | 跳过向导直接装 |
| `--install-to <目录>` | 指定安装目录 |
| `--no-shortcuts` | 不建快捷方式、不改 PATH |
| `--no-launch` | 装完不自动启动 |
| `--exit-when-done` | 装完退出 |
| `--uninstall` | 执行卸载 |

> 无人值守建议加 `-batchmode -nographics`，不建窗口也就不会被窗口重建搞崩。

---

## 测试

```bash
bash Tools/e2e_test.sh D:/JumpMeowSetupBuild/package-win
```

会真的跑一遍安装 → 校验文件落地和安装记录 → 跑卸载 → 校验清干净。

---

## 还没做的

- **签名**：流程位置留了（安装器本体、引导器），但证书链和双签名没接。
- **Codes 块**：原生代码的调用链在引导器侧还没实现，目前只是解析出来放着。
- **IDE 的界面没在真机上点过**：自动化跑通了打包链路，但窗口交互只做到"能起来、UI 建出来了"。
- **自定义页面**：向导目前固定 5 页，`SetupMaxPages` 只控制要不要显示许可页。

Windows 快捷方式已通过原生插件生成真正的 `.lnk`（不再是 `.url` 兜底），详见上文
"原生 `.lnk` 插件"一节。

---

## 老文档里的说明（仍然有效）

`JumpMetupIDE` 和 `JumpSetup` 都存在于这个项目，通过宏定义 / Unity 6 构建配置文件切换。

构建 `JumpMetupIDE` 后，把 `JumpSetup` 打包到 `JumpMetupIDE` 目录下的 `SetupBIN/JumpMeowBIN`：

```filestree
JumpMeowIDE/
├── JumpMeowIDE.exe
├── UnityPlayer.dll
├── UnityCrashHandler64.exe
├── JumpMeowIDE_Data/
└── SetupBIN/
    └── JumpMeowBIN/
        ├── JumpMeowSetup.exe
        ├── UnityPlayer.dll
        └── UnityCrashHandler64.exe
```

不放 `SetupBIN` 的话 IDE 无法正常启动。
