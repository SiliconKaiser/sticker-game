#!/usr/bin/env -S uv run --script
# /// script
# dependencies = ["numpy", "pillow"]
# ///
"""For the room preview render: the mural band per wall with some pieces missing (transparent), and the missing pieces
as cut-out PNGs to scatter. Writes local/room-preview/band-<wall>.png, pieces/<id>.png and pieces.txt (id w h in px)."""
import numpy as np
from PIL import Image
rng = np.random.default_rng(7)
img = np.asarray(Image.open("local/mural/mural-v1-game.png").convert("RGB"))
lab = np.asarray(Image.open("local/cutter/v3-game/labels.png")).astype(int)
ids = np.unique(lab)
missing = set(rng.choice(ids, size=int(len(ids) * 0.4), replace=False).tolist())
alpha = np.where(np.isin(lab, list(missing)), 0, 255).astype(np.uint8)
walls = {"south": (0, 2620), "west": (2620, 5070), "north": (5070, 8170), "east": (8170, 10620)}
for name, (a, b) in walls.items():
    Image.fromarray(np.dstack([img[:, a:b], alpha[:, a:b]])).save(f"local/room-preview/band-{name}.png")
lines = []
for i in sorted(missing):
    ys, xs = np.where(lab == i)
    y0, y1, x0, x1 = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
    a = np.where(lab[y0:y1, x0:x1] == i, 255, 0).astype(np.uint8)
    Image.fromarray(np.dstack([img[y0:y1, x0:x1], a])).save(f"local/room-preview/pieces/{i}.png")
    lines.append(f"{i} {x1 - x0} {y1 - y0}")
open("local/room-preview/pieces.txt", "w").write("\n".join(lines))
print(len(missing), "pieces out")
