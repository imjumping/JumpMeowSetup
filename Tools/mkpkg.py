"""把安装包内容附加到引导器可执行文件末尾，生成自解压安装包。

格式（小端，与 Bootstrapper/bootstrapper.c 对应）：

    [原 exe 内容]
    [记录1][数据1][记录2][数据2]...
    记录 = uint16 名字长度 | 名字字节 | uint64 文件大小 | uint64 权限位
    末尾 32 字节：
        0  : magic "JMPMEW01"      (8 字节)
        8  : uint64 数据区起点
        16 : uint64 记录区起点
        24 : uint32 文件数
        28 : uint32 保留

用法：
    python Tools/mkpkg.py --exe bootstrapper.exe --out setup.exe \\
        --run JumpMeowSetup.exe --add payload_dir --add other_dir
"""
import argparse
import os
import struct
import sys

MAGIC = b"JMPMEW01"
FOOTER_LEN = 32


def collect_files(roots):
    """收集要打进包里的文件，返回 [(归档内相对路径, 磁盘路径)]。"""
    entries = []
    for root in roots:
        root = os.path.abspath(root)
        if os.path.isfile(root):
            entries.append((os.path.basename(root), root))
            continue
        for dirpath, dirnames, filenames in os.walk(root):
            dirnames.sort()
            for name in sorted(filenames):
                full = os.path.join(dirpath, name)
                rel = os.path.relpath(full, root).replace(os.sep, "/")
                entries.append((rel, full))
    return entries


def main():
    ap = argparse.ArgumentParser(description="生成 JumpMeow 自解压安装包")
    ap.add_argument("--exe", required=True, help="引导器可执行文件")
    ap.add_argument("--out", required=True, help="输出的安装包")
    ap.add_argument("--run", default="", help="要启动的可执行文件名（写进 __run__ 条目）")
    ap.add_argument("--add", action="append", default=[],
                    help="要打进包里的目录或文件，可以给多个")
    args = ap.parse_args()

    if not os.path.isfile(args.exe):
        print("[错误] 引导器不存在：%s" % args.exe)
        return 1

    files = collect_files(args.add)

    with open(args.exe, "rb") as fh:
        base = fh.read()

    out = bytearray(base)
    meta_offset = len(out)
    data_offset = len(out)
    count = 0

    def add_entry(rel, data, mode):
        nonlocal count
        name = rel.encode("utf-8")
        out.extend(struct.pack("<H", len(name)))
        out.extend(name)
        out.extend(struct.pack("<Q", len(data)))
        out.extend(struct.pack("<Q", mode))
        out.extend(data)
        count += 1

    if args.run:
        add_entry("__run__", args.run.encode("utf-8"), 0)

    for rel, path in files:
        with open(path, "rb") as fh:
            data = fh.read()
        mode = 0
        if os.name != "nt":
            mode = os.stat(path).st_mode & 0o777
        add_entry(rel, data, mode)

    footer = bytearray()
    footer += MAGIC
    footer += struct.pack("<Q", data_offset)
    footer += struct.pack("<Q", meta_offset)
    footer += struct.pack("<I", count)
    footer += struct.pack("<I", 0)
    assert len(footer) == FOOTER_LEN

    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    with open(args.out, "wb") as fh:
        fh.write(bytes(out))
        fh.write(bytes(footer))

    print("安装包已生成：%s（%d 个文件，%.1f MB）"
          % (args.out, count, (len(out) + FOOTER_LEN) / 1048576.0))
    return 0


if __name__ == "__main__":
    sys.exit(main())
