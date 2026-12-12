using System;

/// <summary>安装过程的阶段。</summary>
public enum InstallStage
{
    Idle,
    /// <summary>准备中：校验目录、展开映射表。</summary>
    Preparing,
    /// <summary>下载中（NeedDownloadFromNetwork = true 时）。</summary>
    Downloading,
    /// <summary>正在复制文件。</summary>
    Copying,
    /// <summary>收尾：写安装记录、建快捷方式、注册卸载项。</summary>
    Finalizing,
    Done,
    Failed,
    Cancelled,
}

/// <summary>安装进度快照。引擎在工作线程更新，主线程读取。</summary>
public struct InstallSnapshot
{
    public InstallStage stage;

    /// <summary>已复制的字节数。</summary>
    public long bytesDone;
    /// <summary>总字节数（0 表示未知，进度条走不确定态）。</summary>
    public long bytesTotal;

    /// <summary>当前文件序号（从 1 开始）。</summary>
    public int fileIndex;
    /// <summary>文件总数。</summary>
    public int fileCount;

    /// <summary>当前正在复制的文件（相对安装目录）。</summary>
    public string currentFile;

    /// <summary>当前速度（字节/秒）。</summary>
    public float bytesPerSecond;
    /// <summary>已耗时（秒）。</summary>
    public double elapsedSeconds;
    /// <summary>预计剩余（秒），-1 表示无法估算。</summary>
    public double etaSeconds;

    public bool hasError;
    public string error;

    /// <summary>0~1 的进度；total 未知时返回 -1。</summary>
    public float Normalized
    {
        get
        {
            if (bytesTotal <= 0)
                return -1f;
            return Mathf01((float)((double)bytesDone / bytesTotal));
        }
    }

    private static float Mathf01(float v)
    {
        if (v < 0f) return 0f;
        if (v > 1f) return 1f;
        return v;
    }
}

/// <summary>安装结束时的结果。</summary>
public sealed class InstallOutcome
{
    public bool succeeded;
    public bool cancelled;
    public string errorMessage;
    public string installDir;
    /// <summary>安装后的主程序绝对路径（如果配置了 AppExe）。</summary>
    public string mainExecutable;
    public int filesInstalled;
}
