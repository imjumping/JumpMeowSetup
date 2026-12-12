"""解开 JumpMeow 自解压安装包（调试用）。

用法：python Tools/unpkg.py <setup.exe|setup-linux> <目标目录>
"""
import os
import struct
import sys

MAGIC = b"JMPMEW01"
FOOTER_LEN = 32


def main():
    src = sys.argv[1]
    dst = sys.argv[2]

    with open(src, "rb") as fh:
        fh.seek(-FOOTER_LEN, os.SEEK_END)
        footer = fh.read(FOOTER_LEN)

    if footer[:8] != MAGIC:
        print("不是 JumpMeow 安装包")
        return 1

    data_offset, meta_offset = struct.unpack("<QQ", footer[8:24])
    count = struct.unpack("<I", footer[24:28])[0]
    print("文件数: %d" % count)

    with open(src, "rb") as fh:
        fh.seek(meta_offset)
        for i in range(count):
            hdr = fh.read(2)
            namelen = struct.unpack("<H", hdr)[0]
            name = fh.read(namelen).decode("utf-8")
            size, mode = struct.unpack("<QQ", fh.read(16))

            out = os.path.join(dst, name.replace("/", os.sep))
            os.makedirs(os.path.dirname(out), exist_ok=True)
            if name == "__run__":
                fh.read(size)
                print("  __run__ -> %s" % fh)
                continue
            with open(out, "wb") as of:
                left = size
                while left > 0:
                    chunk = fh.read(min(1 << 20, left))
                    if not chunk:
                        break
                    of.write(chunk)
                    left -= len(chunk)
            if mode:
                os.chmod(out, mode & 0o777)

    print("解到 " + dst)
    return 0


if __name__ == "__main__":
    sys.exit(main())
