#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy", "scipy", "pillow"]
# ///
"""
Exports a cut mural strip to the game: one image, label map and cell grid per wall.

The strip (at a whole number of pixels per cell) is sliced at the wall corners. Per wall, in Assets/_Project/Resources/:
  <art>-image.bytes   JPEG of the wall's slice
  <art>-labels.bytes  PNG, the piece index of every pixel (R = low byte, G = high byte); drawn edges come from this
  <art>-cells.bytes   the core's cell grid: "STKP", int32 width, height and piece count, then one
                      uint16 per cell (row-major, bottom row first, 0xFFFF = not mural). A cell belongs to the piece
                      that owns most of its pixels; stray cells are given to a neighbour so every piece is connected,
                      and two pieces' cells touch exactly when the pieces touch in the art (the game joins by cells).

Usage: tools/cutter/export.py local/mural/mural-v1-game.png local/cutter/v3-game/labels.png \
         --walls south:262 west:245 north:310 east:245
"""
import argparse
import struct
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage

Image.MAX_IMAGE_PIXELS = None
NONE = 0xFFFF


def cell_owners(labels: np.ndarray, ppc: int) -> np.ndarray:
    """Majority label per cell (rows top first, like the image)."""
    h, w = labels.shape[0] // ppc, labels.shape[1] // ppc
    blocks = labels.reshape(h, ppc, w, ppc).transpose(0, 2, 1, 3).reshape(h, w, ppc * ppc)
    owners = np.empty((h, w), dtype=np.int64)
    for y in range(h):
        for x in range(w):
            values, counts = np.unique(blocks[y, x], return_counts=True)
            owners[y, x] = values[np.argmax(counts)]
    return owners


def connect(owners: np.ndarray) -> int:
    """Gives every cell outside a piece's largest 4-connected part to the neighbour it touches most. Returns moves."""
    moved = 0
    while True:
        changed = 0
        for p in np.unique(owners):
            parts, n = ndimage.label(owners == p)
            if n <= 1:
                continue
            sizes = ndimage.sum(np.ones_like(parts), parts, range(1, n + 1))
            keep = 1 + int(np.argmax(sizes))
            for part in range(1, n + 1):
                if part == keep:
                    continue
                cells = parts == part
                ring = ndimage.binary_dilation(cells) & ~cells
                around = owners[ring]
                around = around[around != p]
                values, counts = np.unique(around, return_counts=True)
                owners[cells] = values[np.argmax(counts)]
                changed += int(cells.sum())
        if not changed:
            return moved
        moved += changed


def touching_pairs(grid: np.ndarray) -> set[tuple[int, int]]:
    """Pairs (a < b) of different values that are 4-neighbours somewhere in the grid."""
    pairs = set()
    for a, b in ((grid[:, :-1], grid[:, 1:]), (grid[:-1, :], grid[1:, :])):
        m = a != b
        pairs.update(zip(np.minimum(a[m], b[m]).tolist(), np.maximum(a[m], b[m]).tolist()))
    return pairs


def match_neighbours(owners: np.ndarray, labels: np.ndarray, ppc: int) -> int:
    """
    Makes the cell grid's neighbours the art's: the game joins pieces whose cells touch, so two pieces must touch in
    the cells exactly when they touch in the pixels. Rounding pixels to cells can make two pieces touch at a four-way
    corner where the art keeps them apart: one of the two cells there goes to the third piece with most pixels in it.
    Fails if the grids still disagree (also when pieces touch in the art but not in the cells). Returns cells moved.
    """
    art = touching_pairs(labels)
    moved = 0
    for _ in range(10):
        extra = touching_pairs(owners) - art
        if not extra:
            break
        for p, q in extra:
            best = None  # (pixels of the third piece, cell, third piece)
            for a, b in ((p, q), (q, p)):
                for dy, dx in ((0, 1), (1, 0), (0, -1), (-1, 0)):
                    here = owners == a
                    there = np.roll(owners, (-dy, -dx), axis=(0, 1)) == b
                    if dy == 1: there[-1, :] = False
                    if dy == -1: there[0, :] = False
                    if dx == 1: there[:, -1] = False
                    if dx == -1: there[:, 0] = False
                    for y, x in zip(*np.nonzero(here & there)):
                        block = labels[y * ppc:(y + 1) * ppc, x * ppc:(x + 1) * ppc]
                        values, counts = np.unique(block[(block != p) & (block != q)], return_counts=True)
                        if len(values) and (best is None or counts.max() > best[0]):
                            best = (int(counts.max()), (y, x), int(values[np.argmax(counts)]))
            if best is None:
                raise SystemExit(f"pieces {p} and {q} touch in the cells, not in the art, and no third piece is there")
            owners[best[1]] = best[2]
            moved += 1
        moved += connect(owners)
    cells = touching_pairs(owners)
    if cells != art:
        raise SystemExit(f"the cells' neighbours differ from the art's: only in the cells {sorted(cells - art)[:5]}, "
                         f"only in the art {sorted(art - cells)[:5]}")
    return moved


def fold_slivers(part: np.ndarray, min_pixels: int) -> int:
    """Merges pieces smaller than min_pixels (crumbs left by the cutter's smoothing) into the neighbour they touch most."""
    folded = 0
    for p in np.unique(part):
        piece = part == p
        if piece.sum() >= min_pixels:
            continue
        ring = ndimage.binary_dilation(piece, iterations=1) & ~piece
        values, counts = np.unique(part[ring], return_counts=True)
        part[piece] = values[np.argmax(counts)]
        folded += 1
    return folded


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("image", type=Path)
    parser.add_argument("labels", type=Path)
    parser.add_argument("--walls", nargs="+", required=True, help="name:width_in_cells, left to right")
    parser.add_argument("--pixels-per-cell", type=int, default=10)
    parser.add_argument("--resources", type=Path, default=Path("Assets/_Project/Resources"))
    parser.add_argument("--folder", default="Murals")
    parser.add_argument("--quality", type=int, default=90)
    args = parser.parse_args()

    ppc = args.pixels_per_cell
    image = np.array(Image.open(args.image).convert("RGB"))
    labels = np.array(Image.open(args.labels)).astype(np.int64)
    if image.shape[:2] != labels.shape:
        raise SystemExit(f"image {image.shape[:2]} and labels {labels.shape} differ")
    walls = [(name, int(width)) for name, width in (w.split(":") for w in args.walls)]
    total = sum(width for _, width in walls) * ppc
    if image.shape[1] != total or image.shape[0] % ppc:
        raise SystemExit(f"strip is {image.shape[1]}x{image.shape[0]} px; walls need {total} px wide, "
                         f"a height divisible by {ppc}")

    out = args.resources / args.folder
    out.mkdir(parents=True, exist_ok=True)
    x0 = 0
    seen: set[int] = set()
    for name, width in walls:
        x1 = x0 + width * ppc
        part = labels[:, x0:x1].copy()
        slivers = fold_slivers(part, 4 * ppc * ppc)
        ids = np.unique(part)
        shared = seen & set(ids.tolist())
        if shared:
            raise SystemExit(f"{name}: pieces {sorted(shared)[:5]} cross a corner")
        seen |= set(ids.tolist())
        local = np.searchsorted(ids, part)  # 0..n-1, in label order

        owners = cell_owners(local, ppc)
        moved = connect(owners)
        moved += match_neighbours(owners, local, ppc)
        missing = set(range(len(ids))) - set(np.unique(owners).tolist())
        if missing:
            raise SystemExit(f"{name}: pieces {sorted(missing)} own no cell")

        art = f"{args.folder}/{name}"
        Image.fromarray(image[:, x0:x1]).save(args.resources / f"{art}-image.bytes", format="JPEG",
                                              quality=args.quality, subsampling=0)
        rgb = np.stack([local & 0xFF, local >> 8, np.full_like(local, 255)], axis=-1).astype(np.uint8)
        Image.fromarray(rgb).save(args.resources / f"{art}-labels.bytes", format="PNG", optimize=True)
        rows, cols = owners.shape
        grid = owners[::-1].astype("<u2")  # bottom row first
        with open(args.resources / f"{art}-cells.bytes", "wb") as f:
            f.write(b"STKP" + struct.pack("<3i", cols, rows, len(ids)) + grid.tobytes())
        print(f"{name}: {cols}x{rows} cells, {len(ids)} pieces, {slivers} slivers folded, "
              f"{moved} cells moved to keep pieces connected")
        x0 = x1


if __name__ == "__main__":
    main()
