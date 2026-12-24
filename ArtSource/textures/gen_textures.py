"""Generates every texture used by the game (source of truth for Assets/_Project/Art/Textures).

Run from the repo root:  python ArtSource/textures/gen_textures.py
Deterministic (fixed seeds). Requires Pillow + numpy.
"""
import math
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

OUT = os.path.join("ElementGuardians", "Assets", "_Project", "Art", "Textures")
os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(1234)


def save(name, arr, mode="RGBA"):
    arr = np.clip(arr, 0, 1)
    img = Image.fromarray((arr * 255).astype(np.uint8), mode)
    img.save(os.path.join(OUT, name + ".png"))
    print("wrote", name, img.size)


def tile_noise(size, freq, seed):
    """Periodic value noise in [0,1]."""
    r = np.random.default_rng(seed).random((freq, freq))
    x = np.linspace(0, freq, size, endpoint=False)
    xi = np.floor(x).astype(int)
    xf = x - xi
    xf = xf * xf * (3 - 2 * xf)
    x0, x1 = xi % freq, (xi + 1) % freq
    a = r[np.ix_(x0, x0)]
    b = r[np.ix_(x0, x1)]
    c = r[np.ix_(x1, x0)]
    d = r[np.ix_(x1, x1)]
    fy, fx = np.meshgrid(xf, xf, indexing="ij")
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm(size, base, octaves, seed):
    total, amp, norm = np.zeros((size, size)), 1.0, 0.0
    for o in range(octaves):
        total += tile_noise(size, base * 2 ** o, seed + o) * amp
        norm += amp
        amp *= 0.5
    return total / norm


def worley_edges(size, cells, seed):
    """Tileable Worley F2-F1 (small near cell borders)."""
    pts = np.random.default_rng(seed).random((cells * cells, 2)) * size
    ys, xs = np.mgrid[0:size, 0:size].astype(np.float32)
    f1 = np.full((size, size), 1e9, np.float32)
    f2 = np.full((size, size), 1e9, np.float32)
    for px, py in pts:
        dx = np.abs(xs - px); dx = np.minimum(dx, size - dx)
        dy = np.abs(ys - py); dy = np.minimum(dy, size - dy)
        d = np.sqrt(dx * dx + dy * dy)
        f2 = np.where(d < f1, f1, np.minimum(f2, d))
        f1 = np.minimum(f1, d)
    return (f2 - f1) / (size / cells)


def radial(size):
    y, x = np.mgrid[0:size, 0:size]
    c = (size - 1) / 2
    return np.sqrt((x - c) ** 2 + (y - c) ** 2) / c


# ---- effects -------------------------------------------------------------
r = radial(128)
glow = np.clip(1 - r, 0, 1) ** 2.2 + np.exp(-(r / 0.12) ** 2) * 0.8
save("T_Glow", np.dstack([np.ones_like(r)] * 3 + [np.clip(glow, 0, 1)]))

r = radial(64)
dot = np.clip(1 - r, 0, 1) ** 1.6
save("T_Particle", np.dstack([np.ones_like(r)] * 3 + [dot]))

u = np.linspace(0, 1, 64)
v = np.linspace(0, 1, 64)
U, V = np.meshgrid(u, v)
core = np.exp(-((U - 0.5) / 0.16) ** 2)
ends = np.clip(np.minimum(V, 1 - V) / 0.04, 0, 1)
save("T_Beam", np.dstack([np.ones_like(U)] * 3 + [core * ends]))

# Ground markings: u = angle (constant), v = radius (0 centre .. 1 edge).
v = np.linspace(0, 1, 256)[:, None] * np.ones((1, 8))
fill = 0.35 + 0.35 * v ** 3 + np.exp(-((v - 0.965) / 0.02) ** 2) * 0.9
save("T_DiscFill", np.dstack([np.ones_like(v)] * 3 + [np.clip(fill, 0, 1)])[::-1])
band = np.exp(-((v - 0.5) / 0.22) ** 2)
save("T_RingBand", np.dstack([np.ones_like(v)] * 3 + [band])[::-1])

# ---- stone ----------------------------------------------------------------
S = 512
n = fbm(S, 4, 6, 10)
grain = fbm(S, 32, 3, 11)
cracks = worley_edges(S, 6, 20)
breakup = np.clip((fbm(S, 3, 3, 30) - 0.45) * 5, 0, 1)            # cracks only in some areas
crack_line = np.clip(1 - cracks / 0.025, 0, 1) * breakup
pits = np.clip((fbm(S, 16, 3, 40) - 0.64) * 4, 0, 1)
value = 0.58 + (n - 0.5) * 0.45 + (grain - 0.5) * 0.12 - crack_line * 0.28 - pits * 0.1
tint = fbm(S, 2, 2, 60)
stone = np.dstack([value * (0.97 + 0.06 * tint), value * 0.95, value * (0.9 - 0.04 * tint)])
save("T_Stone", stone, "RGB")

# Emissive crack mask for the guardian and floor seams.
cr = worley_edges(S, 5, 77)
thin = np.clip(1 - cr / 0.035, 0, 1) ** 1.5 * np.clip((fbm(S, 4, 3, 90) - 0.35) * 3, 0, 1)
save("T_Cracks", np.dstack([thin] * 3), "RGB")

# Cloth: soft woven modulation for robes.
C = 256
yy, xx = np.mgrid[0:C, 0:C]
weave = 0.5 + 0.25 * np.sin(xx / C * 2 * math.pi * 48) * np.sin(yy / C * 2 * math.pi * 48)
cloth = 0.82 + (fbm(C, 8, 4, 55) - 0.5) * 0.25 + (weave - 0.5) * 0.08
save("T_Cloth", np.dstack([cloth] * 3), "RGB")

# ---- rune strip (tileable along u) -----------------------------------------
W, H = 1024, 128
img = Image.new("L", (W, H), 0)
draw = ImageDraw.Draw(img)
glyphs = 16
grng = np.random.default_rng(5)
cell = W / glyphs
for g in range(glyphs):
    x0 = g * cell + cell * 0.18
    x1 = (g + 1) * cell - cell * 0.18
    y0, y1 = H * 0.18, H * 0.82
    pts = [(x0 + (x1 - x0) * grng.integers(0, 3) / 2, y0 + (y1 - y0) * grng.integers(0, 4) / 3) for _ in range(5)]
    draw.line([(x0 + (x1 - x0) / 2, y0), (x0 + (x1 - x0) / 2, y1)], fill=255, width=7)   # stave
    for a, b in zip(pts, pts[1:]):
        if grng.random() < 0.8:
            draw.line([a, b], fill=255, width=6)
    if grng.random() < 0.5:
        cx, cy = x0 + (x1 - x0) / 2, y0 + (y1 - y0) * grng.random()
        draw.ellipse([cx - 9, cy - 9, cx + 9, cy + 9], outline=255, width=5)
draw.line([(0, 6), (W, 6)], fill=160, width=4)
draw.line([(0, H - 7), (W, H - 7)], fill=160, width=4)
glow = img.filter(ImageFilter.GaussianBlur(6))
runes = np.maximum(np.asarray(img, np.float32) / 255, np.asarray(glow, np.float32) / 255 * 0.8)
save("T_Runes", np.dstack([runes] * 3), "RGB")
