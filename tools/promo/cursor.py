"""The mouse cursor (32x32: a gold dot in a cream ring, dark outlines), drawn 8x and shrunk for smooth edges.

Run from the project root: python3 tools/promo/cursor.py  ->  Assets/_Project/Resources/Cursors/cursor.bytes (a PNG,
kept as raw bytes so the game reads it as is; its hotspot is the centre).
"""
import io
from PIL import Image, ImageDraw

S, N = 8, 32
cream, ink, gold = (255, 246, 228, 255), (40, 34, 30, 255), (214, 170, 96, 255)
image = Image.new("RGBA", (N * S, N * S), (0, 0, 0, 0))
draw = ImageDraw.Draw(image)
c = 16 * S


def ring(r, width, color):
    draw.ellipse([c - r * S, c - r * S, c + r * S, c + r * S], outline=color, width=int(width * S))


def dot(r, color):
    draw.ellipse([c - r * S, c - r * S, c + r * S, c + r * S], fill=color)


ring(7, 3, ink)
ring(6.4, 1.6, cream)
dot(3, ink)
dot(2.1, gold)
out = io.BytesIO()
image.resize((N, N), Image.LANCZOS).save(out, "PNG")
open("Assets/_Project/Resources/Cursors/cursor.bytes", "wb").write(out.getvalue())
print("Assets/_Project/Resources/Cursors/cursor.bytes")
