#if WinIDEBuild || LinuxIDEBuild || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace JumpMeow.Ide
{
    /// <summary>
    /// 把安装包附加到引导器可执行文件末尾，生成自解压安装包。
    ///
    /// 格式跟 Bootstrapper/bootstrapper.c 完全对应（小端）：
    ///
    ///   [原 exe 内容]
    ///   [记录1][数据1][记录2][数据2]...
    ///   记录 = uint16 名字长度 | 名字 | uint64 文件大小 | uint64 权限位
    ///   末尾 32 字节：
    ///     0  : magic "JMPMEW01"      (8 字节)
    ///     8  : uint64 数据区起点
    ///     16 : uint64 记录区起点
    ///     24 : uint32 文件数
    ///     28 : uint32 保留
    ///
    /// IDE 直接用这个类把 setup 塞进 bootstrapper，不用外挂脚本。
    /// </summary>
    public static class SetupArchiver
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("JMPMEW01");
        private const int FooterLen = 32;

        /// <summary>要打进包里的一个文件。</summary>
        public struct Entry
        {
            /// <summary>包内相对路径（用 '/' 分隔）。</summary>
            public string RelativePath;
            /// <summary>磁盘上的源文件。</summary>
            public string SourcePath;
            /// <summary>权限位（Linux 用），0 表示不管。</summary>
            public uint UnixMode;
        }

        /// <summary>
        /// 生成自解压安装包。
        /// </summary>
        /// <param name="bootstrapperExe">引导器可执行文件。</param>
        /// <param name="outputPath">输出的 setup 文件。</param>
        /// <param name="launcherName">
        /// 包内要启动的可执行文件名（对应 "__run__" 条目）。
        /// Windows 传 "JumpMeowSetup.exe"，Linux 传 "JumpMeowSetup.x86_64"。
        /// </param>
        /// <param name="entries">要打进去的文件。</param>
        /// <param name="log">过程日志。</param>
        public static bool Embed(string bootstrapperExe, string outputPath, string launcherName,
            List<Entry> entries, Action<string> log)
        {
            if (string.IsNullOrEmpty(bootstrapperExe) || !File.Exists(bootstrapperExe))
            {
                log?.Invoke("[错误] 引导器不存在：" + bootstrapperExe);
                return false;
            }

            var outBytes = new MemoryStream();
            byte[] baseBytes = File.ReadAllBytes(bootstrapperExe);
            outBytes.Write(baseBytes, 0, baseBytes.Length);

            long metaOffset = outBytes.Length;
            long dataOffset = outBytes.Length;
            int count = 0;

            // __run__ 条目：只放名字
            if (!string.IsNullOrEmpty(launcherName))
            {
                byte[] name = Encoding.UTF8.GetBytes(launcherName);
                WriteRecord(outBytes, "__run__", name.Length, 0);
                outBytes.Write(name, 0, name.Length);
                count++;
            }

            foreach (Entry e in entries)
            {
                if (string.IsNullOrEmpty(e.SourcePath) || !File.Exists(e.SourcePath))
                {
                    log?.Invoke("[跳过] 文件不存在：" + e.SourcePath);
                    continue;
                }

                byte[] data = File.ReadAllBytes(e.SourcePath);
                WriteRecord(outBytes, e.RelativePath, data.Length, e.UnixMode);
                outBytes.Write(data, 0, data.Length);
                count++;
            }

            byte[] footer = new byte[FooterLen];
            Buffer.BlockCopy(Magic, 0, footer, 0, 8);
            WriteUInt64(footer, 8, (ulong)dataOffset);
            WriteUInt64(footer, 16, (ulong)metaOffset);
            WriteUInt32(footer, 24, (uint)count);
            WriteUInt32(footer, 28, 0);

            string dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using (var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
            {
                byte[] body = outBytes.ToArray();
                fs.Write(body, 0, body.Length);
                fs.Write(footer, 0, footer.Length);
            }

            log?.Invoke(string.Format("[完成] 安装包已生成：{0}（{1} 个文件，{2:0.0} MB）",
                outputPath, count, (outBytes.Length + FooterLen) / 1048576.0));
            return true;
        }

        /// <summary>递归收集目录下的所有文件，转换成 Entry 列表。</summary>
        public static List<Entry> Collect(string root, string prefix = "")
        {
            var list = new List<Entry>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return list;

            string[] files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);

            foreach (string f in files)
            {
                string rel = f.Substring(root.Length).TrimStart('/', '\\').Replace('\\', '/');
                if (!string.IsNullOrEmpty(prefix))
                    rel = prefix.TrimEnd('/') + "/" + rel;

                uint mode = 0;
                try
                {
                    // Linux 上要保留可执行位；.sh 一律当脚本给 755
                    if (!IsWindows())
                    {
                        bool exec = UnixFileHelper.IsExecutable(f);
                        if (!exec && f.EndsWith(".sh", StringComparison.OrdinalIgnoreCase))
                            exec = true;
                        // 注意：C# 没有八进制字面量，0755 在这里是十进制 755！
                        // 必须写 0x1ED（= 493 = 八进制 755）。
                        mode = exec ? 0x1EDu : 0x1A4u;   // 755 / 644
                    }
                }
                catch { }

                list.Add(new Entry { RelativePath = rel, SourcePath = f, UnixMode = mode });
            }

            return list;
        }

        private static bool IsWindows()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return true;
#else
            return false;
#endif
        }

        private static void WriteRecord(Stream s, string name, long size, uint mode)
        {
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            var header = new byte[2];
            header[0] = (byte)(nameBytes.Length & 0xFF);
            header[1] = (byte)((nameBytes.Length >> 8) & 0xFF);
            s.Write(header, 0, 2);
            s.Write(nameBytes, 0, nameBytes.Length);

            var meta = new byte[16];
            WriteUInt64(meta, 0, (ulong)size);
            WriteUInt64(meta, 8, mode);
            s.Write(meta, 0, 16);
        }

        private static void WriteUInt32(byte[] buf, int offset, uint v)
        {
            buf[offset] = (byte)(v & 0xFF);
            buf[offset + 1] = (byte)((v >> 8) & 0xFF);
            buf[offset + 2] = (byte)((v >> 16) & 0xFF);
            buf[offset + 3] = (byte)((v >> 24) & 0xFF);
        }

        private static void WriteUInt64(byte[] buf, int offset, ulong v)
        {
            WriteUInt32(buf, offset, (uint)(v & 0xFFFFFFFFUL));
            WriteUInt32(buf, offset + 4, (uint)((v >> 32) & 0xFFFFFFFFUL));
        }
    }
}
#endif
