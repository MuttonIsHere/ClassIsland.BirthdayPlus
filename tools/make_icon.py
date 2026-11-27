#!/usr/bin/env python3
"""Generate a 256x256 birthday-cake icon with the Python standard library only."""
import math
import struct
import zlib

SIZE = 256
SS = 2  # supersampling factor
W = SIZE * SS


def rounded_rect(x, y, x0, y0, x1, y1, r):
    if x < x0 or x > x1 or y < y0 or y > y1:
        return False
    cx = min(max(x, x0 + r), x1 - r)
    cy = min(max(y, y0 + r), y1 - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r


def ellipse(x, y, cx, cy, rx, ry):
    return ((x - cx) / rx) ** 2 + ((y - cy) / ry) ** 2 <= 1.0


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def main():
    px = [[(0, 0, 0, 0) for _ in range(W)] for _ in range(W)]

    top = (255, 154, 118)
    bottom = (255, 72, 133)

    for y in range(W):
        for x in range(W):
            bx, by = x / SS, y / SS
            if not rounded_rect(bx, by, 10, 10, 246, 246, 52):
                continue
            t = (bx + by - 20) / 472.0
            r, g, b = lerp(top, bottom, max(0.0, min(1.0, t)))
            px[y][x] = (r, g, b, 255)

    def fill(shape, color, alpha=255):
        for y in range(W):
            for x in range(W):
                if shape(x / SS, y / SS):
                    old = px[y][x]
                    if old[3] == 0:
                        px[y][x] = (color[0], color[1], color[2], alpha)
                    else:
                        a = alpha / 255.0
                        px[y][x] = (
                            round(old[0] * (1 - a) + color[0] * a),
                            round(old[1] * (1 - a) + color[1] * a),
                            round(old[2] * (1 - a) + color[2] * a),
                            255,
                        )

    # plate
    fill(lambda x, y: ellipse(x, y, 128, 198, 88, 16), (255, 255, 255), 245)
    # cake body
    fill(lambda x, y: 66 <= x <= 190 and 126 <= y <= 190, (255, 240, 220))
    # frosting
    fill(lambda x, y: 66 <= x <= 190 and 116 <= y <= 140, (255, 143, 171))
    for i in range(5):
        cx = 78 + i * 26
        fill(lambda x, y, cx=cx: ellipse(x, y, cx, 140, 10, 11), (255, 143, 171))
    # layer line
    fill(lambda x, y: 72 <= x <= 184 and 166 <= y <= 169, (255, 143, 171), 110)
    # candle
    fill(lambda x, y: 122 <= x <= 134 and 86 <= y <= 118, (255, 255, 255))
    fill(lambda x, y: 124 <= x <= 132 and 92 <= y <= 96, (255, 92, 138))
    fill(lambda x, y: 124 <= x <= 132 and 104 <= y <= 108, (255, 92, 138))
    # flame
    fill(lambda x, y: ellipse(x, y, 128, 78, 10, 13), (255, 196, 0))
    fill(lambda x, y: ellipse(x, y, 128, 80, 4, 7), (255, 255, 255))
    # sprinkles
    colors = [(255, 255, 255), (255, 214, 102), (120, 220, 232)]
    for i in range(9):
        sx = 74 + (i * 13) % 110
        sy = 146 + (i * 7) % 34
        fill(lambda x, y, sx=sx, sy=sy: (x - sx) ** 2 + (y - sy) ** 2 <= 9, colors[i % 3])

    # downsample (alpha-weighted to avoid dark fringes)
    rows = []
    for oy in range(SIZE):
        row = bytearray()
        for ox in range(SIZE):
            r_sum = g_sum = b_sum = a_sum = 0
            for dy in range(SS):
                for dx in range(SS):
                    r, g, b, a = px[oy * SS + dy][ox * SS + dx]
                    r_sum += r * a
                    g_sum += g * a
                    b_sum += b * a
                    a_sum += a
            n = SS * SS
            if a_sum == 0:
                row += bytes((0, 0, 0, 0))
            else:
                row += bytes((
                    min(255, round(r_sum / a_sum)),
                    min(255, round(g_sum / a_sum)),
                    min(255, round(b_sum / a_sum)),
                    min(255, round(a_sum / n)),
                ))
        rows.append(b"\x00" + bytes(row))

    raw = b"".join(rows)

    def chunk(kind, data):
        body = kind + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9))
    png += chunk(b"IEND", b"")

    with open("icon.png", "wb") as f:
        f.write(png)
    print("wrote icon.png", len(png), "bytes")


if __name__ == "__main__":
    main()
