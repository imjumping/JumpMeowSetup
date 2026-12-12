using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using UnityEngine;

/// <summary>
/// 网络下载支持（Install.ConfigMeow 里 NeedDownloadFromNetwork = true 时启用）。
///
/// 下载清单写在配置文件的 Download 块里：
///   Download
///   {
///       https://example.com/payload.zip -&gt; payload.zip
///   }
///
/// 下载的文件会落到安装包根目录的 Payload 里，再参与后续的安装流程。
/// </summary>
public class NetworkDownloader : MonoBehaviour
{
    private Thread worker;
    private volatile bool cancelRequested;
    private readonly object snapLock = new object();

    // 完成回调同样要回到主线程（调用方会去碰 Unity UI）
    private volatile bool finishedPending;
    private bool pendingSuccess;
    private string pendingMessage = "";

    // 进度回调也要回主线程，调用方会改 UI
    private volatile bool progressPending;
    private string pendingUrl = "";
    private long pendingDone;
    private long pendingTotal;

    private long totalBytes;
    private long doneBytes;
    private string currentUrl = "";

    public event Action<string, long, long> OnProgress;   // url, doneBytes, totalBytes
    public event Action<bool, string> OnFinished;          // success, message

    public bool IsRunning { get { return worker != null && worker.IsAlive; } }

    /// <summary>开始下载。entries 为空时直接回调完成。</summary>
    public void Begin(List<DownloadEntry> entries, string targetDir)
    {
        if (IsRunning)
            return;

        cancelRequested = false;
        doneBytes = 0;
        totalBytes = 0;

        if (entries == null || entries.Count == 0)
        {
            if (OnFinished != null)
                OnFinished(true, "无需下载。");
            return;
        }

        worker = new Thread(() => Run(entries, targetDir));
        worker.IsBackground = true;
        worker.Start();
    }

    void Update()
    {
        if (progressPending)
        {
            progressPending = false;
            if (OnProgress != null)
                OnProgress(pendingUrl, pendingDone, pendingTotal);
        }

        if (!finishedPending)
            return;

        finishedPending = false;
        bool ok = pendingSuccess;
        string msg = pendingMessage;
        pendingMessage = "";

        if (OnFinished != null)
            OnFinished(ok, msg);
    }

    public void Cancel()
    {
        cancelRequested = true;
    }

    private void Run(List<DownloadEntry> entries, string targetDir)
    {
        try
        {
            Directory.CreateDirectory(targetDir);

            // 先把总大小摸清楚（走一次 HEAD 或直接用 GET 的 Content-Length）
            foreach (DownloadEntry e in entries)
            {
                if (cancelRequested)
                    throw new OperationCanceledException();
                totalBytes += ProbeContentLength(e.Url);
            }

            foreach (DownloadEntry e in entries)
            {
                if (cancelRequested)
                    throw new OperationCanceledException();

                currentUrl = e.Url;
                string dest = Path.Combine(targetDir, e.Target);
                string destDir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destDir))
                    Directory.CreateDirectory(destDir);

                DownloadOne(e.Url, dest);
            }

            pendingSuccess = true;
            pendingMessage = "下载完成。";
            finishedPending = true;
        }
        catch (OperationCanceledException)
        {
            pendingSuccess = false;
            pendingMessage = "下载已取消。";
            finishedPending = true;
        }
        catch (Exception e)
        {
            Debug.LogError("[NetworkDownloader] 下载失败：" + e);
            pendingSuccess = false;
            pendingMessage = "下载失败：" + e.Message;
            finishedPending = true;
        }
    }

    private void DownloadOne(string url, string dest)
    {
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.Method = "GET";
        request.UserAgent = "JumpMeowSetup";
        request.Timeout = 30000;
        request.ReadWriteTimeout = 60000;
        request.AllowAutoRedirect = true;
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

        EnsureTls();

        using (var response = (HttpWebResponse)request.GetResponse())
        {
            long total = response.ContentLength;
            using (var input = response.GetResponseStream())
            using (var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[64 * 1024];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (cancelRequested)
                        throw new OperationCanceledException();
                    output.Write(buffer, 0, read);
                    doneBytes += read;
                    pendingUrl = url;
                    pendingDone = doneBytes;
                    pendingTotal = totalBytes > 0 ? totalBytes : doneBytes;
                    progressPending = true;
                }
                output.Flush();
            }
        }
    }

    private long ProbeContentLength(string url)
    {
        try
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "HEAD";
            request.Timeout = 15000;
            EnsureTls();
            using (var response = (HttpWebResponse)request.GetResponse())
                return response.ContentLength;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>老系统默认可能不启用 TLS 1.2，这里强制打开。</summary>
    private static void EnsureTls()
    {
        try
        {
            const SecurityProtocolType tls12 = (SecurityProtocolType)3072; // 0x0C00
            if ((ServicePointManager.SecurityProtocol & tls12) != tls12)
                ServicePointManager.SecurityProtocol |= tls12;
        }
        catch { }
    }
}
