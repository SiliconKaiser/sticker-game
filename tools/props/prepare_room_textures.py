#!/usr/bin/env -S uv run --script
# /// script
# dependencies = ["numpy", "pillow"]
# ///
"""
Copies the room's Poly Haven textures into Assets/_Project/Art/Room/Textures, with the colour tints chosen in the Blender
preview (tools/props/room_preview.py) baked into the colour maps.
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
    "wood": ("oak_veneer_01", (1.0, 1.0, 1.0)),  # the trim and the door; RoomBake stains it per use
}
for name, (tex, tint) in SURFACES.items():
    tinted(SRC / tex / f"{tex}_diff_1k.jpg", OUT / f"{name}-color.jpg", tint)
    Image.open(SRC / tex / f"{tex}_nor_gl_1k.jpg").save(OUT / f"{name}-normal.jpg", quality=95)

print("textures:", sorted(p.name for p in OUT.iterdir()))
