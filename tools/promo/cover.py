"""The itch.io cover (630x500): the title in Italianno with an underline, on light gray.

Run from the project root: python3 tools/promo/cover.py  ->  promo/itch-cover.png
"""
from PIL import Image, ImageDraw, ImageFont

WIDTH, HEIGHT = 630, 500
BACKGROUND = (228, 227, 224)
INK = (52, 49, 46)
LINE = (176, 138, 74)  # the intro's gold line
FONT = "Assets/_Project/Resources/Fonts/Italianno-Regular.ttf"
TITLE = "Quiet Restoration"

scale = 4  # draw big, then shrink, for smooth edges
image = Image.new("RGB", (WIDTH * scale, HEIGHT * scale), BACKGROUND)
draw = ImageDraw.Draw(image)
font = ImageFont.truetype(FONT, 100 * scale)
left, top, right, bottom = draw.textbbox((0, 0), TITLE, font=font)
x = (WIDTH * scale - (right - left)) / 2 - left
y = (HEIGHT * scale - (bottom - top)) / 2 - top - 18 * scale
draw.text((x, y), TITLE, font=font, fill=INK)
line_width = 220 * scale
line_y = y + bottom + 16 * scale
draw.rectangle(((WIDTH * scale - line_width) / 2, line_y, (WIDTH * scale + line_width) / 2, line_y + 2 * scale), fill=LINE)
image.resize((WIDTH, HEIGHT), Image.LANCZOS).save("promo/itch-cover.png")
print("promo/itch-cover.png")
