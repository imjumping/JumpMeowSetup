using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

/// <summary>安装选项：由向导页面上的勾选框决定。</summary>
[Serializable]
public sealed class InstallOptions
{
    public bool createDesktopShortcut = true;
    public bool createStartMenuShortcut = true;
    public bool addToPath = true;
    public bool launchAfterInstall = true;

    public static InstallOptions Default()
    {
        return new InstallOptions();
    }
}

/// <summary>
/// 安装引擎：真正把文件复制到目标目录。
///
/// 设计要点：
/// - 文件复制跑在后台线程，Unity 主线程只负责轮询快照并刷新 UI，不会卡帧。
/// - 进度按字节计算，附带速度和 ETA。
/// - 出错时回滚已复制的文件，不留半截安装。
/// - Windows / Linux 共用同一套逻辑，平台差异全部下沉到 PlatformServices / ShortcutManager。
/// </summary>
public class InstallEngine : MonoBehaviour
{
    private const int CopyBufferSize = 64 * 1024;

    private InstallConfig config;
    private InstallOptions options;
    private string installDir;
    private string payloadRoot;
    private PayloadManifest manifest;

    private Thread worker;
    private volatile bool cancelRequested;
    private readonly object snapLock = new object();
    private InstallSnapshot snapshot;

    // 完成回调必须回到主线程执行。
    // Unity 的 API（GameObject.SetActive、TMP 的 Awake 之类）只能在主线程调用，
    // 后台线程直接回调会导致进程崩溃。
    private volatile bool finishedPending;
    private InstallOutcome pendingOutcome;

    // 进度更新节流：字节数变化超过阈值才通知主线程
    private long lastReportedBytes;

    public event Action<InstallSnapshot> OnProgress;
    public event Action<InstallOutcome> OnFinished;

    public bool IsRunning { get { return worker != null && worker.IsAlive; } }
    public InstallSnapshot Current { get { lock (snapLock) return snapshot; } }
    public string InstallDirectory { get { return installDir; } }

    // ------------------------------------------------------------------
    // 配置与启动
    // ------------------------------------------------------------------

    /// <summary>在开始安装前调用，设定安装参数。</summary>
    public void Configure(InstallConfig cfg, string targetInstallDir, InstallOptions opts,
        PayloadManifest payloadManifest, string payloadDirectory)
    {
        config = cfg;
        options = opts ?? InstallOptions.Default();
        installDir = targetInstallDir;
        manifest = payloadManifest;
        payloadRoot = payloadDirectory;

        lock (snapLock)
        {
            snapshot = new InstallSnapshot { stage = InstallStage.Idle, etaSeconds = -1 };
        }
    }

    /// <summary>开始安装。重复调用会被忽略。</summary>
    public void Begin()
    {
        if (IsRunning)
            return;
        if (config == null)
        {
            Fail("安装引擎尚未配置。");
            return;
        }

        cancelRequested = false;
        worker = new Thread(RunInstall);
        worker.IsBackground = true;
        worker.Start();
    }

    /// <summary>请求取消安装。当前正在复制的文件会写完再停。</summary>
    public void Cancel()
    {
        cancelRequested = true;
    }

    private void Update()
    {
        InstallSnapshot s;
        lock (snapLock)
            s = snapshot;

        if (OnProgress != null)
            OnProgress(s);

        // 完成事件在主线程派发
        if (finishedPending)
        {
            finishedPending = false;
            InstallOutcome outcome = pendingOutcome;
            pendingOutcome = null;
            if (OnFinished != null)
                OnFinished(outcome);
        }
    }

    // ------------------------------------------------------------------
    // 工作线程
    // ------------------------------------------------------------------

    private void Fail(string message)
    {
        lock (snapLock)
        {
            snapshot.stage = InstallStage.Failed;
            snapshot.hasError = true;
            snapshot.error = message;
        }
        if (OnFinished != null)
            OnFinished(new InstallOutcome { succeeded = false, errorMessage = message, installDir = installDir });
    }

    private void SetStage(InstallStage stage)
    {
        lock (snapLock)
        {
            snapshot.stage = stage;
            snapshot.elapsedSeconds = (DateTime.Now - startedAt).TotalSeconds;
        }
    }

    private DateTime startedAt = DateTime.Now;

    private void RunInstall()
    {
        startedAt = DateTime.Now;
        var installed = new List<string>();   // 安装目录内的相对路径，用于回滚和卸载记录
        var createdDirs = new List<string>();
        var outcome = new InstallOutcome { installDir = installDir };

        try
        {
            SetStage(InstallStage.Preparing);

            if (string.IsNullOrEmpty(installDir))
                throw new Exception("安装目录为空。");

            // ---- 建立目标目录 ----
            EnsureDirectory(installDir, createdDirs);

            // ---- 组装要复制的文件列表 ----
            List<CopyTask> tasks = BuildTasks();
            if (tasks.Count == 0)
                throw new Exception("没有找到任何可安装的文件（Payload 为空或映射全部落空）。");

            long total = 0;
            foreach (CopyTask t in tasks)
                total += t.Size;

            lock (snapLock)
            {
                snapshot.bytesTotal = total;
                snapshot.bytesDone = 0;
                snapshot.fileCount = tasks.Count;
                snapshot.fileIndex = 0;
                snapshot.currentFile = "";
                snapshot.bytesPerSecond = 0;
                snapshot.etaSeconds = -1;
            }

            SetStage(InstallStage.Copying);

            // ---- 复制 ----
            int index = 0;
            foreach (CopyTask task in tasks)
            {
                if (cancelRequested)
                    throw new OperationCanceledException();

                index++;
                string destAbs = Path.Combine(installDir, task.DestRel.Replace('/', Path.DirectorySeparatorChar));

                EnsureDirectory(Path.GetDirectoryName(destAbs), createdDirs);

                lock (snapLock)
                {
                    snapshot.fileIndex = index;
                    snapshot.currentFile = task.DestRel;
                }

                CopyOne(task.SourceAbs, destAbs, task.Executable);

                installed.Add(task.DestRel);

                lock (snapLock)
                {
                    snapshot.bytesDone += task.Size;
                }
            }

            // 收尾阶段：每一步都单独兜住。
            // 登记注册表之类的失败不应该让整个安装前功尽弃。
            SetStage(InstallStage.Finalizing);

            if (cancelRequested)
                throw new OperationCanceledException();

            // Files 块里的标志位也要生效（IDE 生成的配置靠这个驱动，而不是向导复选框）。
            // 任一来源要求创建就创建：向导选项 OR 文件映射标志。
            bool wantDesktop = options.createDesktopShortcut;
            bool wantMenu = options.createStartMenuShortcut;
            bool wantPath = options.addToPath;
            foreach (FileMapping m in config.Mappings)
            {
                if (m.DesktopShortcut) wantDesktop = true;
                if (m.MenuShortcut) wantMenu = true;
                if (m.AddToPath) wantPath = true;
            }

            string mainExe = ResolveMainExecutable(installed);
            outcome.mainExecutable = mainExe;
            outcome.filesInstalled = installed.Count;

            // 写安装记录（卸载器靠它）
            var record = new InstalledRecord
            {
                installDir = installDir,
                appName = config.NameLocal,
                version = config.Version,
                publisher = config.Publisher,
                installedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            };
            record.files.AddRange(installed);

            // 快捷方式：mainExe 为空时不再整段跳过，先从已安装文件里兜底探测一次。
            if ((wantDesktop || wantMenu) && string.IsNullOrEmpty(mainExe))
            {
                mainExe = GuessMainExecutable(installed);
                outcome.mainExecutable = mainExe;
            }

            if (wantDesktop && !string.IsNullOrEmpty(mainExe))
            {
                TryStep("桌面快捷方式", delegate
                {
                    string lnk = ShortcutManager.Create(mainExe, installDir, ResolveIconPath(),
                        config.NameLocal, ShortcutManager.ShortcutKind.Desktop);
                    if (!string.IsNullOrEmpty(lnk))
                        record.shortcuts.Add(lnk);
                });
            }
            if (wantMenu && !string.IsNullOrEmpty(mainExe))
            {
                TryStep("应用菜单快捷方式", delegate
                {
                    string lnk = ShortcutManager.Create(mainExe, installDir, ResolveIconPath(),
                        config.NameLocal, ShortcutManager.ShortcutKind.StartMenu);
                    if (!string.IsNullOrEmpty(lnk))
                        record.shortcuts.Add(lnk);
                });
            }

            // 系统 PATH：没主程序时退化为把整个安装目录加进 PATH
            if (wantPath)
            {
                TryStep("写入系统 PATH", delegate
                {
                    string pathDir = !string.IsNullOrEmpty(mainExe)
                        ? Path.GetDirectoryName(mainExe)
                        : installDir;
                    if (string.IsNullOrEmpty(pathDir))
                        pathDir = installDir;
                    string backup = PlatformServices.AddToSystemPath(pathDir);
                    if (backup != null)
                    {
                        record.pathModified = true;
                        record.pathBackup = backup;
                        record.pathDir = pathDir;
                    }
                });
            }

            // 卸载器 + 系统登记
            TryStep("安装卸载器", delegate
            {
                UninstallManager.InstallUninstaller(installDir, config, record);
            });

            // 安装记录必须最后写：里面要带上快捷方式和 PATH 的改动，
            // 卸载器（Unity 侧）靠它才能把桌面快捷方式、应用菜单和 PATH 都还原。
            TryStep("写安装记录", delegate
            {
                UninstallManager.WriteRecord(installDir, record);
            });

            SetStage(InstallStage.Done);
            outcome.succeeded = true;

            lock (snapLock)
            {
                snapshot.fileIndex = snapshot.fileCount;
                snapshot.currentFile = "";
                snapshot.bytesDone = snapshot.bytesTotal;
                snapshot.etaSeconds = 0;
            }
        }
        catch (OperationCanceledException)
        {
            Rollback(installed, createdDirs);
            SetStage(InstallStage.Cancelled);
            outcome.cancelled = true;
            outcome.errorMessage = "用户取消了安装。";
        }
        catch (Exception e)
        {
            Debug.LogError("[InstallEngine] 安装失败：" + e);
            Rollback(installed, createdDirs);
            SetStage(InstallStage.Failed);
            outcome.succeeded = false;
            outcome.errorMessage = e.Message;
        }

        // 注意：这里只把结果挂起来，真正的回调交给主线程的 Update 派发。
        // 在后台线程里直接调 OnFinished 会让调用方碰到 Unity API，进程会崩。
        pendingOutcome = outcome;
        finishedPending = true;
    }

    // ------------------------------------------------------------------
    // 复制
    // ------------------------------------------------------------------

    private sealed class CopyTask
    {
        public string SourceAbs;
        public string DestRel;
        public long Size;
        public bool Executable;
    }

    /// <summary>根据 Files 映射表 + 清单，组装出真正要复制的文件。</summary>
    private List<CopyTask> BuildTasks()
    {
        var tasks = new List<CopyTask>();

        if (manifest == null || manifest.files == null || manifest.files.Count == 0)
            manifest = PayloadManifest.Scan(payloadRoot);

        var mappings = (config != null ? config.Mappings : null);
        bool hasMappings = mappings != null && mappings.Count > 0;

        foreach (PayloadEntry entry in manifest.files)
        {
            string rel = entry.path.Replace('\\', '/');
            string destRel;

            if (!hasMappings)
            {
                destRel = rel;
            }
            else
            {
                string matched = null;
                foreach (FileMapping m in mappings)
                {
                    string src = m.Source.Replace('\\', '/').TrimEnd('/');
                    if (src.Length == 0)
                    {
                        matched = m.Destination;
                        break;
                    }
                    if (string.Equals(rel, src, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = m.Destination;
                        break;
                    }
                    if (rel.StartsWith(src + "/", StringComparison.OrdinalIgnoreCase))
                    {
                        matched = m.Destination.TrimEnd('/') + "/" + rel.Substring(src.Length + 1);
                        break;
                    }
                }
                if (matched == null)
                    continue; // 没被任何映射覆盖 -> 不安装
                destRel = matched;
            }

            string srcAbs = Path.Combine(payloadRoot,
                rel.Replace('/', Path.DirectorySeparatorChar));

            if (!File.Exists(srcAbs))
                continue;

            var fi = new FileInfo(srcAbs);
            tasks.Add(new CopyTask
            {
                SourceAbs = srcAbs,
                DestRel = destRel.Replace('\\', '/').TrimStart('/'),
                Size = fi.Length,
                Executable = entry.executable,
            });
        }

        return tasks;
    }

    private void CopyOne(string sourceAbs, string destAbs, bool executable)
    {
        const int bufferSize = CopyBufferSize;
        var buffer = new byte[bufferSize];

        using (var input = new FileStream(sourceAbs, FileMode.Open, FileAccess.Read,
                   FileShare.Read, bufferSize, FileOptions.SequentialScan))
        using (var output = new FileStream(destAbs, FileMode.Create, FileAccess.Write,
                   FileShare.None, bufferSize, FileOptions.SequentialScan))
        {
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);

                lock (snapLock)
                {
                    snapshot.bytesDone += read;
                }

                if (cancelRequested)
                    break;
            }

            output.Flush();
        }

        if (executable)
            TrySetExecutable(destAbs);
    }

    private static void TrySetExecutable(string path)
    {
        try
        {
            // Windows 上由扩展名决定可执行性，无需处理
            UnixFileHelper.MakeExecutable(path);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[InstallEngine] 设置执行权限失败：" + e.Message);
        }
    }

    private void EnsureDirectory(string dir, List<string> createdDirs)
    {
        if (string.IsNullOrEmpty(dir))
            return;
        if (Directory.Exists(dir))
            return;

        var stack = new Stack<string>();
        string cur = dir;
        while (!string.IsNullOrEmpty(cur) && !Directory.Exists(cur))
        {
            stack.Push(cur);
            string parent = Path.GetDirectoryName(cur);
            if (parent == cur)
                break;
            cur = parent;
        }

        Directory.CreateDirectory(dir);

        // 记录从下往上的顺序，回滚时反序删除
        foreach (string d in stack)
            createdDirs.Add(d);
    }

    private void Rollback(List<string> installed, List<string> createdDirs)
    {
        try
        {
            for (int i = installed.Count - 1; i >= 0; i--)
            {
                string abs = Path.Combine(installDir,
                    installed[i].Replace('/', Path.DirectorySeparatorChar));
                try
                {
                    if (File.Exists(abs))
                        File.Delete(abs);
                }
                catch { }
            }

            for (int i = createdDirs.Count - 1; i >= 0; i--)
            {
                try
                {
                    if (Directory.Exists(createdDirs[i]) &&
                        Directory.GetFileSystemEntries(createdDirs[i]).Length == 0)
                        Directory.Delete(createdDirs[i]);
                }
                catch { }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[InstallEngine] 回滚时出错：" + e.Message);
        }
    }

    // ------------------------------------------------------------------
    // 辅助
    // ------------------------------------------------------------------

    /// <summary>
    /// 执行一个收尾步骤，出错只记日志不中断安装。
    /// 快捷方式、PATH、注册表登记这类事失败，不该让已经装好的文件回滚掉。
    /// </summary>
    private static void TryStep(string name, Action action)
    {
        try
        {
            action();
            Debug.Log("[InstallEngine] 收尾步骤完成：" + name);
        }
        catch (Exception e)
        {
            Debug.LogError("[InstallEngine] 收尾步骤失败：" + name + " -> " + e);
        }
    }

    private string ResolveMainExecutable(List<string> installed)
    {
        if (config == null)
            return null;

        string appExe = config.AppExe;
        if (string.IsNullOrEmpty(appExe))
        {
            // 没配置就找 Files 映射里第一个标了 exec 的
            foreach (FileMapping m in config.Mappings)
            {
                if (m.Executable)
                {
                    appExe = m.Destination;
                    break;
                }
            }
        }

        // 配置里没写 AppExe / exec 时，从实际装进去的文件里挑一个可执行文件
        if (string.IsNullOrEmpty(appExe))
            return GuessMainExecutable(installed);

        string abs = Path.Combine(installDir, appExe.Replace('/', Path.DirectorySeparatorChar));
        // 配置写的路径可能带前缀目录或大小写不符，找不到就同样兜底探测
        return File.Exists(abs) ? abs : GuessMainExecutable(installed);
    }

    /// <summary>
    /// 从已安装的文件里挑一个最像主程序的：优先 .exe / 无扩展名可执行文件，
    /// 其次带可执行位的；都没有就返回 null。返回的是绝对路径。
    /// </summary>
    private string GuessMainExecutable(List<string> installed)
    {
        if (installed == null || installed.Count == 0)
            return null;

        string[] preferExt = PlatformServices.IsWindows
            ? new[] { ".exe", ".com", ".bat", ".cmd" }
            : new[] { "", ".x86_64", ".sh", ".bin" };

        foreach (string want in preferExt)
        {
            foreach (string rel in installed)
            {
                string ext = Path.GetExtension(rel);
                if (!string.Equals(ext, want, StringComparison.OrdinalIgnoreCase))
                    continue;
                string abs = Path.Combine(installDir,
                    rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(abs))
                    return abs;
            }
        }
        return null;
    }

    private string ResolveIconPath()
    {
        if (config == null || string.IsNullOrEmpty(config.Icon))
            return null;
        string p = Path.Combine(PackageContext.PackageRoot, config.Icon);
        return File.Exists(p) ? p : null;
    }
}
