using System;
using System.Runtime.InteropServices;

/// <summary>
/// Linux 文件权限辅助。
///
/// .NET Standard 2.1 里没有 File.GetUnixFileMode / SetUnixFileMode（那是 .NET 7 才加的），
/// 所以这里直接 P/Invoke libc 的 chmod / access。
/// </summary>
public static class UnixFileHelper
{
    private const int X_OK = 1;          // access(): 是否可执行
    private const uint S_IXUSR = 0x40;  // 属主可执行
    private const uint S_IXGRP = 0x20;  // 属组可执行
    private const uint S_IXOTH = 0x10;  // 其他人可执行
    private const uint S_IRUSR = 0x100; // 属主可读
    private const uint S_IWUSR = 0x080; // 属主可写

    [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
    private static extern int chmod(string path, uint mode);

    [DllImport("libc", EntryPoint = "access", SetLastError = true)]
    private static extern int access(string path, int mode);

    /// <summary>给文件加上执行权限（755）。非 Linux 平台直接返回。</summary>
    public static void MakeExecutable(string path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        // Windows 上没有 libc/chmod，调用只会抛异常
        if (!PlatformServices.IsLinux)
            return;

        try
        {
            chmod(path, S_IXUSR | S_IXGRP | S_IXOTH | S_IRUSR | S_IWUSR);
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogWarning("[UnixFileHelper] chmod 失败：" + e.Message);
        }
    }

    /// <summary>文件是否带执行权限。非 Linux 平台一律返回 false。</summary>
    public static bool IsExecutable(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        if (!PlatformServices.IsLinux)
            return false;
        try
        {
            return access(path, X_OK) == 0;
        }
        catch
        {
            return false;
        }
    }
}
