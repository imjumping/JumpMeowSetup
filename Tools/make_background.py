"""生成 IDE 的背景图 Background.png（纯 Python，不依赖 PIL）。

画一张竖直渐变 + 斜向柔光带的深色背景，尺寸可调。
"""
import struct
import sys
import zlib


def write_png(path, width, height, pixel_fn):
    raw = bytearray()
    for y in range(height):
        raw.append(0)  # 每行的 filter 类型：None
        for x in range(width):
            r, g, b = pixel_fn(x, y, width, height)
            raw += bytes((r, g, b))

    def chunk(tag, data):
        return (struct.pack(">I", len(data)) + tag + data +
                struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF))

    header = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    png = (b"\x89PNG\r\n\x1a\n" +
           chunk(b"IHDR", header) +
           chunk(b"IDAT", zlib.compress(bytes(raw), 9)) +
           chunk(b"IEND", b""))

    with open(path, "wb") as fh:
        fh.write(png)


def lerp(a, b, t):
    return a + (b - a) * t


def pixel(x, y, w, h):
    # 竖直渐变：上方偏蓝紫，下方偏深
    t = y / max(1, h - 1)
    r = int(lerp(38, 18, t))
    g = int(lerp(42, 20, t))
    b = int(lerp(64, 38, t))

    # 斜向柔光带
    band = (x / max(1, w - 1)) * 0.6 + (y / max(1, h - 1)) * 0.4
    glow = max(0.0, 1.0 - abs(band - 0.32) * 5.0)
    glow = glow * glow

    r = min(255, int(r + glow * 70))
    g = min(255, int(g + glow * 95))
    b = min(255, int(b + glow * 150))

    # 左上角再压一点暗，做出层次
    vign = ((x / max(1, w - 1) - 0.5) ** 2 + (y / max(1, h - 1) - 0.5) ** 2)
    shade = 1.0 - min(0.35, vign * 0.5)
    return int(r * shade), int(g * shade), int(b * shade)


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "Assets/Resources/IDE/Background.png"
    w = int(sys.argv[2]) if len(sys.argv) > 2 else 1024
    h = int(sys.argv[3]) if len(sys.argv) > 3 else 640
    write_png(out, w, h, pixel)
    print("已生成 %s (%dx%d)" % (out, w, h))


if __name__ == "__main__":
    main()
