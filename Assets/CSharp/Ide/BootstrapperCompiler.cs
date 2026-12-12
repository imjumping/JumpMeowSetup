#if WinIDEBuild || LinuxIDEBuild || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace JumpMeow.Ide
{
    /// <summary>
    /// 调用 C 编译器把引导器源码编成可执行文件。
    ///
    /// Windows：找 Visual Studio 的 vcvars64.bat，用 cl 编译。
    /// Linux：直接用 gcc / clang。
    ///
    /// IDE 在打包时先跑这个，拿到引导器二进制，再把 setup 塞进去。
    /// </summary>
    public static class BootstrapperCompiler
    {
        /// <summary>编译引导器。成功返回 true。</summary>
        public static bool Compile(string sourcePath, string outputPath, Action<string> log)
        {
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                log?.Invoke("[错误] 引导器源码不存在：" + sourcePath);
                return false;
            }

            string outDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            string command;
            string workDir = outDir;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            string vcvars = FindVcvars();
            if (string.IsNullOrEmpty(vcvars))
            {
                log?.Invoke("[错误] 找不到 Visual Studio 的 vcvars64.bat，无法编译引导器。");
                return false;
            }
            // 注意：/Fo 后面必须跟具体文件名。写成目录（末尾带反斜杠）会让
            // 命令行里的引号被转义掉，链接阶段直接失败。
            string objFile = Path.Combine(outDir, "bootstrapper.obj");
            command = string.Format(
                "call \"{0}\" >nul 2>&1 && cl /nologo /W3 /O2 /utf-8 /D_CRT_SECURE_NO_WARNINGS " +
                "advapi32.lib shell32.lib /Fo:\"{1}\" /Fe:\"{2}\" \"{3}\"",
                vcvars, objFile, outputPath, sourcePath);
#else
            command = string.Format("gcc -O2 -Wall -o \"{0}\" \"{1}\"", outputPath, sourcePath);
#endif

            log?.Invoke("[编译] " + command);

            try
            {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                string shell = "cmd.exe";
                string shellArgs = "/c \"" + command + "\"";
#else
                string shell = "/bin/sh";
                string shellArgs = "-c \"" + command.Replace("\"", "\\\"") + "\"";
#endif
                var psi = new ProcessStartInfo(shell, shellArgs)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = workDir,
                };
                psi.EnvironmentVariables["PATH"] = Environment.GetEnvironmentVariable("PATH");

                using (Process p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit();

                    if (!string.IsNullOrEmpty(stdout))
                        log?.Invoke(stdout.Trim());
                    if (!string.IsNullOrEmpty(stderr))
                        log?.Invoke(stderr.Trim());

                    if (p.ExitCode != 0)
                    {
                        log?.Invoke("[错误] 引导器编译失败，退出码 " + p.ExitCode);
                        return false;
                    }
                }

                if (!File.Exists(outputPath))
                {
                    log?.Invoke("[错误] 编译结束但没有产出文件：" + outputPath);
                    return false;
                }

                log?.Invoke("[完成] 引导器已编译：" + outputPath);
                return true;
            }
            catch (Exception e)
            {
                log?.Invoke("[错误] 编译引导器时出错：" + e.Message);
                return false;
            }
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        private static string FindVcvars()
        {
            string[] roots =
            {
                @"C:\Program Files\Microsoft Visual Studio\2022\Community",
                @"C:\Program Files\Microsoft Visual Studio\2022\Professional",
                @"C:\Program Files\Microsoft Visual Studio\2022\Enterprise",
                @"C:\Program Files\Microsoft Visual Studio\2022\BuildTools",
                @"C:\Program Files (x86)\Microsoft Visual Studio\2022\Community",
                @"C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools",
            };

            foreach (string root in roots)
            {
                string p = Path.Combine(root, @"VC\Auxiliary\Build\vcvars64.bat");
                if (File.Exists(p))
                    return p;
            }
            return null;
        }
#endif
    }
}
#endif
