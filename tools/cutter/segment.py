"""
Object masks for a mural strip, from SAM 2 (Meta's Segment Anything 2), for tools/cutter/semantic.py.

SAM's automatic mask generator finds every object and part it can in a square image, at several levels of detail
(a camel, its saddle, its head), without being told what they are. The strip is long and thin, so it runs over
overlapping square tiles; a mask cut off by a tile's inner edge is dropped (the neighbouring tile sees that object
whole), and the same object found by two tiles is kept once.

Runs in its own environment (torch + SAM 2, CPU; tools/cutter/setup_sam.sh makes it), not as a uv script. About a
minute per 600 px tile on this server's CPU, so ~30 minutes for the whole mural:
  local/seg/venv/bin/python tools/cutter/segment.py local/mural/mural-v1-game.png --out tools/cutter/masks/mural-v1.npz
Weights: ~/.cache/sam2/sam2.1_hiera_large.pt (https://dl.fbaipublicfiles.com/segment_anything_2/092824/).
"""
import argparse
import time
from pathlib import Path

import numpy as np
import torch
from PIL import Image
from sam2.automatic_mask_generator import SAM2AutomaticMaskGenerator
from sam2.build_sam import build_sam2


def log(message: str, started: list[float] = [time.time()]) -> None:
    print(f"[{time.time() - started[0]:7.1f}s] {message}", flush=True)


def tile_starts(length: int, size: int, stride: int) -> list[int]:
    starts = list(range(0, max(1, length - size + 1), stride))
    if starts[-1] + size < length:
        starts.append(length - size)
    return starts


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("image", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--checkpoint", type=Path, default=Path.home() / ".cache/sam2/sam2.1_hiera_large.pt")
    parser.add_argument("--config", default="configs/sam2.1/sam2.1_hiera_l.yaml")
    parser.add_argument("--stride", type=int, default=350, help="tile step; tiles are as wide as the strip is tall")
    parser.add_argument("--points", type=int, default=32, help="prompt points per tile side")
    parser.add_argument("--threads", type=int, default=5)
    parser.add_argument("--tiles", type=str, default="", help="only these tile indices (comma list), for trying out")
    args = parser.parse_args()

    torch.set_num_threads(args.threads)
    image = np.asarray(Image.open(args.image).convert("RGB"))
    h, w = image.shape[:2]
    model = build_sam2(args.config, str(args.checkpoint), device="cpu")
    generator = SAM2AutomaticMaskGenerator(
        model, points_per_side=args.points, points_per_batch=64, pred_iou_thresh=0.7,
        stability_score_thresh=0.88, box_nms_thresh=0.7, min_mask_region_area=40, multimask_output=True)

    starts = tile_starts(w, h, args.stride)
    chosen = [int(t) for t in args.tiles.split(",") if t.strip()] or range(len(starts))
    log(f"image {w}x{h}, {len(starts)} tiles of {h}x{h}")
    found: list[tuple[int, int, np.ndarray, float, float]] = []  # x0, y0, crop mask, iou, stability
    for t in chosen:
        x = starts[t]
        with torch.inference_mode():
            masks = generator.generate(image[:, x:x + h])
        kept = 0
        for m in masks:
            seg = m["segmentation"]
            ys, xs = np.nonzero(seg)
            x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
            cut_left = x0 <= 1 and x > 0
            cut_right = x1 >= h - 1 and x + h < w
            if cut_left or cut_right:
                continue  # cut off by this tile's inner edge: another tile sees it whole
            found.append((x + x0, y0, seg[y0:y1, x0:x1].copy(), m["predicted_iou"], m["stability_score"]))
            kept += 1
        log(f"tile {t} (x {x}): {len(masks)} masks, {kept} kept")

    # The same object found by two tiles: keep the better-scored copy.
    order = sorted(range(len(found)), key=lambda i: -(found[i][3] + found[i][4]))
    kept_ids: list[int] = []
    by_column: dict[int, list[int]] = {}
    for i in order:
        x0, y0, m, _, _ = found[i]
        area = m.sum()
        duplicate = False
        for col in range(x0 // 100, (x0 + m.shape[1]) // 100 + 1):
            for j in by_column.get(col, []):
                if j == i:
                    continue
                a0, b0, n, _, _ = found[j]
                ix0, ix1 = max(x0, a0), min(x0 + m.shape[1], a0 + n.shape[1])
                iy0, iy1 = max(y0, b0), min(y0 + m.shape[0], b0 + n.shape[0])
                if ix0 >= ix1 or iy0 >= iy1:
                    continue
                inter = np.logical_and(m[iy0 - y0:iy1 - y0, ix0 - x0:ix1 - x0],
                                       n[iy0 - b0:iy1 - b0, ix0 - a0:ix1 - a0]).sum()
                if inter / (area + n.sum() - inter) > 0.85:
                    duplicate = True
                    break
            if duplicate:
                break
        if duplicate:
            continue
        kept_ids.append(i)
        for col in range(x0 // 100, (x0 + m.shape[1]) // 100 + 1):
            by_column.setdefault(col, []).append(i)
    log(f"{len(found)} masks, {len(kept_ids)} after removing duplicates")

    boxes = np.array([(found[i][0], found[i][1], found[i][2].shape[1], found[i][2].shape[0]) for i in kept_ids],
                     dtype=np.int32).reshape(-1, 4)
    scores = np.array([(found[i][3], found[i][4]) for i in kept_ids], dtype=np.float32).reshape(-1, 2)
    bits = [np.packbits(found[i][2].ravel()) for i in kept_ids]
    offsets = np.cumsum([0] + [len(b) for b in bits]).astype(np.int64)
    args.out.parent.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(args.out, boxes=boxes, scores=scores, offsets=offsets,
                        bits=np.concatenate(bits) if bits else np.zeros(0, np.uint8), size=np.array([w, h]))
    log(f"wrote {args.out}")


if __name__ == "__main__":
    main()
