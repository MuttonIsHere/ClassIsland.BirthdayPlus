#!/usr/bin/env python3
"""Generate a 256x256 birthday-cake icon using only the Python standard library.

Design: candy-gradient rounded square, two-tier cake with pink frosting scallops,
a lit striped candle with warm glow, colorful sprinkles and a soft gloss.
No PIL / no third-party deps, so it builds anywhere the .NET SDK does.
"""
import struct
import zlib

SIZE = 256
SS = 4  # supersampling factor
W = SIZE * SS


def lerp(a, b, t):
    t = max(0.0, min(1.0, t))
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def rounded_rect(x, y, x0, y0, x1, y1, r):
    if x < x0 or x > x1 or y < y0 or y > y1:
        return False
    cx = min(max(x, x0 + r), x1 - r)
    cy = min(max(y, y0 + r), y1 - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r


def ellipse(x, y, cx, cy, rx, ry):
    return ((x - cx) / rx) ** 2 + ((y - cy) / ry) ** 2 <= 1.0


def main():
    px = [[(0, 0, 0, 0)] * W for _ in range(W)]

    # ── background: rounded square, candy gradient ────────────────────────
    top = (255, 186, 158)
    bottom = (255, 86, 140)
    for y in range(W):
        sy = y / SS
        row = px[y]
        for x in range(W):
            sx = x / SS
            if not rounded_rect(sx, sy, 8, 8, 248, 248, 58):
                continue
            t = (sx * 0.35 + sy * 0.65 - 16) / 448.0
            r, g, b = lerp(top, bottom, t)
            row[x] = (r, g, b, 255)

    def fill(shape, color, alpha=255, bbox=(0, 0, SIZE, SIZE)):
        """Alpha-composite a shape over the canvas, limited to bbox for speed."""
        x0, y0, x1, y1 = bbox
        nx0 = max(0, int(x0 * SS))
        nx1 = min(W, int(x1 * SS) + 1)
        ny0 = max(0, int(y0 * SS))
        ny1 = min(W, int(y1 * SS) + 1)
        sa = alpha / 255.0
        for y in range(ny0, ny1):
            row = px[y]
            sy = y / SS
            for x in range(nx0, nx1):
                if not shape(x / SS, sy):
                    continue
                old = row[x]
                da = old[3] / 255.0
                na = sa + da * (1 - sa)
                if na <= 0:
                    continue
                row[x] = (
                    round((color[0] * sa + old[0] * da * (1 - sa)) / na),
                    round((color[1] * sa + old[1] * da * (1 - sa)) / na),
                    round((color[2] * sa + old[2] * da * (1 - sa)) / na),
                    round(na * 255),
                )

    # ── soft top light ───────────────────────────────────────────────────
    fill(lambda x, y: ellipse(x, y, 128, 44, 112, 64), (255, 255, 255), 26, (12, 8, 244, 126))

    # ── plate (shadow + plate + inner ring) ──────────────────────────────
    fill(lambda x, y: ellipse(x, y, 128, 213, 94, 13), (96, 22, 54), 62, (30, 197, 226, 228))
    fill(lambda x, y: ellipse(x, y, 128, 205, 92, 16), (255, 255, 255), 244, (34, 187, 222, 223))
    fill(lambda x, y: ellipse(x, y, 128, 205, 68, 10), (255, 214, 228), 150, (58, 194, 198, 216))

    # ── bottom tier ──────────────────────────────────────────────────────
    fill(lambda x, y: rounded_rect(x, y, 60, 148, 196, 202, 9), (255, 244, 226), 255, (56, 144, 200, 206))
    fill(lambda x, y: rounded_rect(x, y, 60, 192, 196, 202, 8), (250, 214, 188), 120, (56, 188, 200, 206))
    fill(lambda x, y: rounded_rect(x, y, 58, 136, 198, 158, 9), (255, 138, 172), 255, (54, 132, 202, 162))
    for i in range(7):
        cx = 70 + i * 19
        fill(
            lambda x, y, cx=cx: ellipse(x, y, cx, 157, 10, 11),
            (255, 138, 172),
            255,
            (cx - 12, 144, cx + 12, 171),
        )

    # ── top tier ─────────────────────────────────────────────────────────
    fill(lambda x, y: rounded_rect(x, y, 76, 112, 180, 152, 8), (255, 249, 238), 255, (72, 108, 184, 156))
    fill(lambda x, y: rounded_rect(x, y, 76, 144, 180, 152, 6), (250, 218, 196), 90, (72, 140, 184, 156))
    fill(lambda x, y: rounded_rect(x, y, 74, 102, 182, 120, 8), (255, 120, 158), 255, (70, 98, 186, 124))
    for i in range(5):
        cx = 86 + i * 21
        fill(
            lambda x, y, cx=cx: ellipse(x, y, cx, 119, 9, 10),
            (255, 120, 158),
            255,
            (cx - 11, 108, cx + 11, 131),
        )

    # ── candle with stripes and wick ─────────────────────────────────────
    fill(lambda x, y: 120 <= x <= 136 and 72 <= y <= 106, (255, 255, 255), 255, (116, 68, 140, 110))
    for stripe_y in (78, 90, 100):
        fill(
            lambda x, y, sy=stripe_y: 120 <= x <= 136 and sy <= y <= sy + 5,
            (255, 96, 146),
            225,
            (116, stripe_y - 1, 140, stripe_y + 7),
        )
    fill(lambda x, y: 126 <= x <= 130 and 66 <= y <= 74, (92, 70, 70), 255, (122, 62, 134, 78))

    # ── warm glow + flame (outer / inner / core) ─────────────────────────
    fill(lambda x, y: ellipse(x, y, 128, 55, 21, 27), (255, 214, 90), 48, (104, 24, 152, 86))
    fill(lambda x, y: ellipse(x, y, 128, 52, 10, 15), (255, 168, 40), 255, (114, 34, 142, 70))
    fill(lambda x, y: ellipse(x, y, 128, 54, 5, 9), (255, 236, 130), 255, (120, 42, 136, 66))
    fill(lambda x, y: ellipse(x, y, 128, 56, 2.4, 4.5), (255, 255, 240), 255, (123, 48, 133, 62))

    # ── sprinkles on the bottom frosting ─────────────────────────────────
    sprinkle_colors = [(255, 255, 255), (255, 214, 92), (118, 222, 236), (196, 160, 255)]
    for i in range(10):
        sx = 70 + (i * 23) % 116
        sy = 164 + (i * 11) % 28
        fill(
            lambda x, y, sx=sx, sy=sy: (x - sx) ** 2 + (y - sy) ** 2 <= 2.6 ** 2,
            sprinkle_colors[i % 4],
            245,
            (sx - 4, sy - 4, sx + 4, sy + 4),
        )

    # ── soft gloss on the cake body ──────────────────────────────────────
    fill(lambda x, y: ellipse(x, y, 96, 172, 26, 14), (255, 255, 255), 40, (60, 150, 132, 192))

    # ── downsample (alpha-weighted, avoids dark fringes) ─────────────────
    rows = []
    for oy in range(SIZE):
        row = bytearray()
        for ox in range(SIZE):
            r_sum = g_sum = b_sum = a_sum = 0
            for dy in range(SS):
                src = px[oy * SS + dy]
                for dx in range(SS):
                    r, g, b, a = src[ox * SS + dx]
                    r_sum += r * a
                    g_sum += g * a
                    b_sum += b * a
                    a_sum += a
            n = SS * SS
            if a_sum == 0:
                row += bytes((0, 0, 0, 0))
            else:
                row += bytes(
                    (
                        min(255, round(r_sum / a_sum)),
                        min(255, round(g_sum / a_sum)),
                        min(255, round(b_sum / a_sum)),
                        min(255, round(a_sum / n)),
                    )
                )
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
