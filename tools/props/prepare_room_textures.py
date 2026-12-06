#!/usr/bin/env -S uv run --script
# /// script
# dependencies = ["numpy", "pillow"]
# ///
"""
Copies the room's Poly Haven textures into Assets/_Project/Art/Room/Textures, with the colour tints chosen in the Blender
preview (tools/props/room_preview.py) baked into the colour maps, plus hue-shifted copies of the paint tin's colour map.
"""
from pathlib import Path
import numpy as np
from PIL import Image

SRC = Path("art/polyhaven")
OUT = Path("Assets/_Project/Art/Room/Textures")
OUT.mkdir(parents=True, exist_ok=True)

def to_linear(a): return np.where(a <= 0.04045, a / 12.92, ((a + 0.055) / 1.055) ** 2.4)
def to_srgb(a): return np.where(a <= 0.0031308, a * 12.92, 1.055 * np.power(a, 1 / 2.4) - 0.055)

def tinted(src, dst, tint):
    a = np.asarray(Image.open(src).convert("RGB")) / 255.0
    lin = np.clip(to_linear(a) * np.array(tint), 0, 1)
    Image.fromarray((to_srgb(lin) * 255 + 0.5).astype(np.uint8)).save(dst, quality=92)

SURFACES = {  # name: (Poly Haven texture, tint in linear colour)
    "plaster": ("painted_plaster_wall", (1.77, 1.8, 1.57)),
    "ceiling": ("painted_plaster_wall", (1.9, 2.05, 1.95)),
    "floor": ("wood_floor", (1.6, 1.6, 1.5)),
    "cloth": ("hessian_380", (1.5, 2.0, 2.9)),
}
for name, (tex, tint) in SURFACES.items():
    tinted(SRC / tex / f"{tex}_diff_1k.jpg", OUT / f"{name}-color.jpg", tint)
    Image.open(SRC / tex / f"{tex}_nor_gl_1k.jpg").save(OUT / f"{name}-normal.jpg", quality=95)

# Paint tins: the rusted can's colour map in three hues (as in the preview).
can = np.asarray(Image.open(SRC / "can_rusted/textures/can_rusted_diff_1k.jpg").convert("RGB")) / 255.0
for i, (hue, sat) in enumerate([(0.0, 1.0), (0.33, 0.7), (0.6, 0.6)]):
    flat = can.reshape(-1, 3)
    # hue rotation in HSV
    r, g, b = flat.T
    mx, mn = flat.max(1), flat.min(1)
    d = mx - mn + 1e-9
    h = np.where(mx == r, ((g - b) / d) % 6, np.where(mx == g, (b - r) / d + 2, (r - g) / d + 4)) / 6
    s = np.where(mx > 0, d / (mx + 1e-9), 0) * sat
    v = mx
    h = (h + hue) % 1
    i6 = np.floor(h * 6).astype(int) % 6
    f = h * 6 - np.floor(h * 6)
    p_, q, t = v * (1 - s), v * (1 - s * f), v * (1 - s * (1 - f))
    out = np.select([(i6 == k)[:, None] for k in range(6)],
                    [np.stack(c, 1) for c in ((v, t, p_), (q, v, p_), (p_, v, t), (p_, q, v), (t, p_, v), (v, p_, q))])
    Image.fromarray((out.reshape(can.shape) * 255 + 0.5).astype(np.uint8)).save(OUT / f"tin-{i}-color.jpg", quality=92)
print("textures:", sorted(p.name for p in OUT.iterdir()))
