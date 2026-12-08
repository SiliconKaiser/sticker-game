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

def tinted(src, dst, tint, desaturate=0.0):
    """The colour map times tint (linear), first moved `desaturate` of the way to its own grey."""
    a = np.asarray(Image.open(src).convert("RGB")) / 255.0
    lin = to_linear(a)
    grey = lin @ np.array([0.2126, 0.7152, 0.0722])
    lin = lin + desaturate * (grey[..., None] - lin)
    lin = np.clip(lin * np.array(tint), 0, 1)
    Image.fromarray((to_srgb(lin) * 255 + 0.5).astype(np.uint8)).save(dst, quality=92)

SURFACES = {  # name: (Poly Haven texture, tint in linear colour, desaturation)
    "plaster": ("painted_plaster_wall", (1.77, 1.8, 1.57), 0.0),
    "ceiling": ("painted_plaster_wall", (1.9, 2.05, 1.95), 0.0),
    "floor": ("wood_floor", (1.6, 1.6, 1.5), 0.3),
    "cloth": ("hessian_380", (1.5, 2.0, 2.9), 0.0),
    "wood": ("oak_veneer_01", (1.0, 1.0, 1.0), 0.0),  # the trim and the door; RoomBake stains it per use
}
for name, (tex, tint, desaturate) in SURFACES.items():
    tinted(SRC / tex / f"{tex}_diff_1k.jpg", OUT / f"{name}-color.jpg", tint, desaturate)
    Image.open(SRC / tex / f"{tex}_nor_gl_1k.jpg").save(OUT / f"{name}-normal.jpg", quality=95)

# The work table's own wood (its UVs are the model's), stained: (desaturation, linear tint).
TABLE_STAINS = {
    "natural": (0.0, (1.0, 1.0, 1.0)),
    "light oak": (0.45, (1.55, 1.3, 1.0)),
    "walnut": (0.35, (0.42, 0.29, 0.2)),
    "weathered grey": (0.85, (1.15, 1.12, 1.08)),
}
TABLE_STAIN = "natural"
desaturate, tint = TABLE_STAINS[TABLE_STAIN]
tinted(SRC / "WoodenTable_01/textures/WoodenTable_01_diff_1k.jpg", OUT / "table-color.jpg", tint, desaturate)

print("textures:", sorted(p.name for p in OUT.iterdir()))
