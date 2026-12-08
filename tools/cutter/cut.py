#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "scipy", "scikit-image", "pillow"]
# ///
"""
Sticker cutter: partitions a mural strip into sticker pieces of fairly even size whose cuts follow the image's
contours where there are contours nearby, and otherwise cut through objects (wavy rather than straight, for shape
hints). No AI: an edge-aware Voronoi partition.

How it works:
  1. Contour strength B in [0, 1]: colour change (in Lab) across each pixel, so ink outlines and borders between
     colour areas score high and flat areas low. A faint seeded field of wavy "fake contours" is added so cuts through
     flat areas (sky, sand) wiggle instead of running straight.
  2. Seeds on a jittered hex lattice at the target piece size. Each pixel goes to the seed it reaches most cheaply,
     where a step costs its length times (1 + snap * B): crossing a contour is expensive, so a cut between two seeds
     snaps onto an outline when one is near the midline, and goes straight through otherwise. `snap` is the balance
     between following contours and cutting through objects.
  3. A few rounds of moving each seed to its piece's centre and adjusting its reach (an additive weight, like a power
     diagram) towards the target area keep sizes even and shapes compact.
  4. Cleanup at full resolution: parts of a piece narrower than --min-width-cm are cut off and given to the
     neighbouring piece they touch most, as are detached fragments; pieces far below the target size are merged.

Outputs in --out-dir: outlines.png (the mural with the cuts drawn on), overview.png (small, in rows), labels.png
(16-bit piece id per pixel, 0-based), stats.json.

  tools/cutter/cut.py local/mural/mural-v1.png --out-dir local/cutter/v1
"""
import argparse
import json
import math
import time
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage, sparse
from scipy.sparse.csgraph import dijkstra
from skimage.color import rgb2lab
from skimage.filters.rank import majority
from skimage.morphology import disk

Image.MAX_IMAGE_PIXELS = None


def log(message: str, started: list[float] = [time.time()]) -> None:
    print(f"[{time.time() - started[0]:6.1f}s] {message}", flush=True)


# ---------------------------------------------------------------- contours

def contour_strength(rgb: np.ndarray, sigma: float) -> np.ndarray:
    """Colour-change strength per pixel, 0..1 (1 = among the strongest ~5% of the image)."""
    lab = rgb2lab(rgb)
    lab = ndimage.gaussian_filter(lab, sigma=(sigma, sigma, 0))
    weights = (1.0, 0.8, 0.8)  # lightness matters most; a/b catch borders between equally bright colours
    mag = np.zeros(rgb.shape[:2])
    for c, w in enumerate(weights):
        gx = ndimage.sobel(lab[:, :, c], axis=1)
        gy = ndimage.sobel(lab[:, :, c], axis=0)
        mag += w * (gx * gx + gy * gy)
    mag = np.sqrt(mag)
    return np.clip(mag / np.percentile(mag, 95), 0, 1)


def wavy_lines(shape: tuple[int, int], spacing: float, rng: np.random.Generator) -> np.ndarray:
    """Soft wavy lines (the zero level set of smooth noise), 0..1, a bit closer together than `spacing`."""
    noise = ndimage.gaussian_filter(rng.standard_normal(shape), sigma=spacing * 0.22)
    noise /= noise.std()
    gy, gx = np.gradient(noise)
    distance = np.abs(noise) / np.maximum(np.hypot(gx, gy), 1e-6)  # ~distance in px to the zero line
    return np.exp(-((distance / 1.5) ** 2))


# ---------------------------------------------------------------- partition

def pixel_graph(cost: np.ndarray, blocked_columns: list[int]) -> sparse.csr_matrix:
    """8-connected grid graph; an edge costs its length times the mean pixel cost of its ends."""
    h, w = cost.shape
    index = np.arange(h * w).reshape(h, w)
    rows, cols, data = [], [], []
    for dy, dx in ((0, 1), (1, 0), (1, 1), (1, -1)):
        x0, x1 = max(0, -dx), w - max(0, dx)  # columns of the first end
        a = index[0:h - dy, x0:x1]
        b = index[dy:h, x0 + dx:x1 + dx]
        weight = math.hypot(dy, dx) * (cost[0:h - dy, x0:x1] + cost[dy:h, x0 + dx:x1 + dx]) / 2
        keep = np.ones(a.shape, dtype=bool)
        if dx != 0:
            xa = np.arange(x0, x1)[None, :]
            for c in blocked_columns:  # no edge may cross between column c-1 and c
                keep &= ~((np.minimum(xa, xa + dx) < c) & (np.maximum(xa, xa + dx) >= c))
        rows += [a[keep], b[keep]]
        cols += [b[keep], a[keep]]
        data += [weight[keep], weight[keep]]
    n = h * w + 1  # plus one virtual source node, the last
    return sparse.csr_matrix((np.concatenate(data), (np.concatenate(rows), np.concatenate(cols))), shape=(n, n))


def assign(graph: sparse.csr_matrix, seeds: np.ndarray, reach: np.ndarray, shape: tuple[int, int]) -> np.ndarray:
    """Each pixel's piece: argmin over seeds of (path cost - reach). One Dijkstra from a virtual source."""
    h, w = shape
    virtual = h * w
    offset = reach.max() + 1.0
    extra = sparse.csr_matrix((offset - reach, (np.full(len(seeds), virtual), seeds)), shape=graph.shape)
    _, predecessors = dijkstra(graph + extra, directed=True, indices=virtual, return_predecessors=True)
    parent = predecessors.copy()
    parent[seeds] = seeds
    parent[virtual] = virtual
    if (parent < 0).any():
        raise RuntimeError("Some pixels can't be reached from any seed.")
    while True:  # pointer jumping up to the seeds
        nxt = parent[parent]
        if np.array_equal(nxt, parent):
            break
        parent = nxt
    seed_label = np.full(h * w + 1, -1)
    seed_label[seeds] = np.arange(len(seeds))
    return seed_label[parent[:virtual]].reshape(h, w)


def initial_seeds(shape: tuple[int, int], area: float, segments: list[tuple[int, int]],
                  rng: np.random.Generator) -> np.ndarray:
    h, w = shape
    spacing = math.sqrt(2 * area / math.sqrt(3))  # hex cell area = sqrt(3)/2 * spacing^2
    points = []
    for x0, x1 in segments:
        row_step = spacing * math.sqrt(3) / 2
        rows = max(1, round(h / row_step))
        row_step = h / rows
        for r in range(rows):
            y = (r + 0.5) * row_step
            cols = max(1, round((x1 - x0) / spacing))
            step = (x1 - x0) / cols
            shift = 0.5 * step if r % 2 else 0
            for c in range(cols + 1):
                x = x0 + (c + 0.25) * step + shift - step / 4
                if x0 <= x < x1:
                    points.append((y + rng.uniform(-0.2, 0.2) * row_step,
                                   x + rng.uniform(-0.2, 0.2) * step))
    pts = np.array(points)
    ys = np.clip(pts[:, 0].round().astype(int), 0, h - 1)
    xs = np.clip(pts[:, 1].round().astype(int), 0, w - 1)
    return np.unique(ys * w + xs)


def relax(labels: np.ndarray, count: int) -> np.ndarray:
    """New seed per piece: the piece's pixel nearest its centroid."""
    h, w = labels.shape
    flat = labels.ravel()
    ys, xs = np.divmod(np.arange(h * w), w)
    n = np.bincount(flat, minlength=count)
    cy = np.bincount(flat, ys, minlength=count) / np.maximum(n, 1)
    cx = np.bincount(flat, xs, minlength=count) / np.maximum(n, 1)
    d2 = (ys - cy[flat]) ** 2 + (xs - cx[flat]) ** 2
    order = np.lexsort((d2, flat))
    _, first = np.unique(flat[order], return_index=True)
    return order[first]


# ---------------------------------------------------------------- cleanup

def neighbour_vote(labels: np.ndarray, region: np.ndarray, exclude: int) -> int:
    ring = ndimage.binary_dilation(region, iterations=2) & ~region
    values = labels[ring]
    values = values[(values != exclude) & (values >= 0)]
    if len(values) == 0:
        return exclude
    return int(np.bincount(values).argmax())


def thin_parts(mask: np.ndarray, radius: int, min_area: float, max_corner: int | None = None) -> list[np.ndarray]:
    """
    A piece's thin parts (narrower than 2 * radius), as masks. What opening rounds off at a corner isn't one: small
    (under min_area) and short (no longer than max_corner, default 2 * radius). A sliver is small too, but long, so it is
    one.
    """
    max_corner = 2 * radius if max_corner is None else max_corner
    footprint = disk(radius)
    opened = ndimage.binary_opening(mask, structure=footprint)
    parts, n = ndimage.label(opened)
    if n == 0:
        return []
    if n > 1:  # keep the biggest solid part
        sizes = ndimage.sum(opened, parts, range(1, n + 1))
        opened = parts == (1 + int(np.argmax(sizes)))
    body = ndimage.binary_dilation(opened, structure=footprint) & mask  # opening's own pixels + rounding
    pieces, m = ndimage.label(mask & ~body)
    found = []
    for k, box in enumerate(ndimage.find_objects(pieces), start=1):
        region = pieces == k
        length = max(s.stop - s.start for s in box)
        if region.sum() < min_area and length <= max_corner:
            continue  # a rounded-off corner
        found.append(region)
    return found


def remove_thin_parts(labels: np.ndarray, radius: int, min_area: float, rounds: int,
                      max_corner: int | None = None) -> np.ndarray:
    """Give thin parts (narrower than 2 * radius, thin_parts) and detached fragments to the neighbour they touch most."""
    labels = labels.copy()
    for _ in range(rounds):
        moved = 0
        for piece, box in enumerate(ndimage.find_objects(labels + 1)):
            if box is None:
                continue
            pad = radius + 3
            box = tuple(slice(max(0, s.start - pad), s.stop + pad) for s in box)
            crop = labels[box]
            for region in thin_parts(crop == piece, radius, min_area, max_corner):
                target = neighbour_vote(crop, region, piece)
                if target != piece:
                    crop[region] = target
                    moved += int(region.sum())
            # Fragments not connected to the body at all.
            whole, w = ndimage.label(crop == piece)
            if w > 1:
                sizes = ndimage.sum(np.ones_like(whole), whole, range(1, w + 1))
                for k in range(1, w + 1):
                    if k != 1 + int(np.argmax(sizes)):
                        region = whole == k
                        target = neighbour_vote(crop, region, piece)
                        crop[region] = target
                        moved += int(region.sum())
        log(f"  thin parts / fragments moved: {moved} px")
        if moved == 0:
            break
    return labels


def merge_small(labels: np.ndarray, min_area: float) -> np.ndarray:
    labels = labels.copy()
    while True:
        areas = np.bincount(labels.ravel())
        small = [p for p in np.argsort(areas) if 0 < areas[p] < min_area]
        if not small:
            return labels
        piece = small[0]
        region = labels == piece
        labels[region] = neighbour_vote(labels, region, piece)


def smooth_cuts(labels: np.ndarray, radius: int, rounds: int) -> np.ndarray:
    """Majority filter: irons small zig-zags out of the cut lines (and the upscaling's staircase)."""
    if labels.max() >= 4096:
        raise ValueError("The majority filter handles at most 4096 pieces.")
    out = labels.astype(np.uint16)
    for _ in range(rounds):
        out = majority(out, disk(radius))
    return out.astype(np.int64)


def compact(labels: np.ndarray) -> np.ndarray:
    _, inverse = np.unique(labels, return_inverse=True)
    return inverse.reshape(labels.shape)


# ---------------------------------------------------------------- output

def boundaries(labels: np.ndarray) -> np.ndarray:
    edge = np.zeros(labels.shape, dtype=bool)
    edge[:, 1:] |= labels[:, 1:] != labels[:, :-1]
    edge[1:, :] |= labels[1:, :] != labels[:-1, :]
    return edge


def draw_outlines(image: np.ndarray, labels: np.ndarray) -> np.ndarray:
    """White cut lines with a dark edge, so they show on light and dark art alike."""
    line = boundaries(labels)
    halo = ndimage.binary_dilation(line, iterations=2)
    core = ndimage.binary_dilation(line, iterations=1)
    out = image.copy()
    out[halo] = (20, 20, 20)
    out[core] = (255, 255, 255)
    return out


def overview(image: np.ndarray, labels: np.ndarray, rows: int, width: int) -> Image.Image:
    """The whole strip in rows, small, with the cuts drawn at this scale so they stay visible."""
    h, w = image.shape[:2]
    per = -(-w // rows)
    scale = width / per
    rh = round(h * scale)
    sheet = Image.new("RGB", (width, (rh + 8) * rows), (255, 255, 255))
    for r in range(rows):
        x0, x1 = r * per, min(w, (r + 1) * per)
        size = (round((x1 - x0) * scale), rh)
        part = np.asarray(Image.fromarray(image[:, x0:x1]).resize(size, Image.LANCZOS))
        small = np.asarray(Image.fromarray(labels[:, x0:x1].astype(np.int32)).resize(size, Image.NEAREST))
        sheet.paste(Image.fromarray(draw_outlines(part, small)), (0, r * (rh + 8)))
    return sheet


def piece_stats(labels: np.ndarray, contours: np.ndarray, cm_per_px: float) -> dict:
    count = labels.max() + 1
    areas = np.bincount(labels.ravel(), minlength=count) * cm_per_px ** 2
    ratios = []
    for piece, box in enumerate(ndimage.find_objects(labels + 1)):
        ys, xs = np.nonzero(labels[box] == piece)
        cov = np.cov(np.vstack([ys, xs]))
        ev = np.linalg.eigvalsh(cov)
        ratios.append(math.sqrt(ev[1] / max(ev[0], 1e-9)))
    line = boundaries(labels)
    line[:, 0] = line[:, -1] = line[0, :] = line[-1, :] = False
    on_contour = float((contours[line] > 0.5).mean())
    return {
        "pieces": int(count),
        "area_cm2": {"mean": round(float(areas.mean()), 1), "min": round(float(areas.min()), 1),
                     "max": round(float(areas.max()), 1), "cv": round(float(areas.std() / areas.mean()), 3)},
        "aspect_ratio": {"mean": round(float(np.mean(ratios)), 2), "max": round(float(np.max(ratios)), 2),
                         "over_2": int(np.sum(np.array(ratios) > 2))},
        "cuts_on_contours": round(on_contour, 3),
    }


# ---------------------------------------------------------------- main

def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("image", type=Path)
    parser.add_argument("--out-dir", type=Path, required=True)
    parser.add_argument("--band-m", type=float, default=1.2, help="the image's height on the wall, in metres")
    parser.add_argument("--piece-cm", type=float, default=35, help="target piece size: area = piece-cm squared")
    parser.add_argument("--snap", type=float, default=8.0,
                        help="extra cost of crossing a contour: higher = cuts bend further to follow outlines")
    parser.add_argument("--waves", type=float, default=0.6, help="strength of the wavy fake contours, 0 = none")
    parser.add_argument("--smooth-cm", type=float, default=0.8, help="radius of the cut-smoothing filter")
    parser.add_argument("--contour-blur", type=float, default=1.5, help="blur (work px) before measuring contours")
    parser.add_argument("--min-width-cm", type=float, default=6.0, help="no part of a piece narrower than this")
    parser.add_argument("--rounds", type=int, default=8, help="relaxation rounds")
    parser.add_argument("--work-scale", type=float, default=0.5, help="resolution the partition is computed at")
    parser.add_argument("--walls", type=str, default="", help="x positions (px) where pieces must not cross, e.g. corners")
    parser.add_argument("--seed", type=int, default=1)
    args = parser.parse_args()

    rng = np.random.default_rng(args.seed)
    image = np.asarray(Image.open(args.image).convert("RGB"))
    full_h, full_w = image.shape[:2]
    px_per_m = full_h / args.band_m
    cm_per_px = 100 / px_per_m
    s = args.work_scale
    small = np.asarray(Image.fromarray(image).resize((round(full_w * s), round(full_h * s)), Image.LANCZOS))
    h, w = small.shape[:2]
    target_area = (args.piece_cm / cm_per_px * s) ** 2  # in work px
    log(f"image {full_w}x{full_h} px ({full_w / px_per_m:.1f} x {args.band_m} m), work {w}x{h}, "
        f"target piece area {target_area:.0f} work px")

    contours = contour_strength(small, sigma=args.contour_blur)
    spacing = math.sqrt(target_area)
    strength = np.maximum(contours, args.waves * wavy_lines((h, w), spacing, rng)) if args.waves else contours
    cost = 1.0 + args.snap * strength

    walls = [round(int(x) * s) for x in args.walls.split(",") if x.strip()]
    edges_x = [0] + walls + [w]
    segments = list(zip(edges_x[:-1], edges_x[1:]))
    graph = pixel_graph(cost, walls)
    log(f"graph: {graph.nnz} edges")

    seeds = initial_seeds((h, w), target_area, segments, rng)
    reach = np.zeros(len(seeds))
    mean_cost = float(cost.mean())
    for r in range(args.rounds + 1):
        labels = assign(graph, seeds, reach, (h, w))
        areas = np.bincount(labels.ravel(), minlength=len(seeds))
        log(f"round {r}: {len(seeds)} pieces, area cv {areas.std() / areas.mean():.3f}, "
            f"min {areas.min() / target_area:.2f}, max {areas.max() / target_area:.2f} of target")
        if r == args.rounds:
            break
        # Grow small pieces' reach, shrink big ones', then move seeds to the middle of their pieces.
        reach += 0.6 * mean_cost * (np.sqrt(target_area / math.pi) - np.sqrt(areas / math.pi))
        reach = np.clip(reach, -spacing, spacing)
        seeds = relax(labels, len(seeds))

    # Back to full resolution, then clean up there.
    labels_full = np.asarray(Image.fromarray(labels.astype(np.int32)).resize((full_w, full_h), Image.NEAREST))
    labels_full = labels_full.astype(np.int64)
    labels_full = smooth_cuts(labels_full, radius=max(1, round(args.smooth_cm / cm_per_px)), rounds=2)
    radius = max(1, round(args.min_width_cm / 2 / cm_per_px))
    labels_full = remove_thin_parts(labels_full, radius, min_area=radius * radius * 0.5, rounds=3)
    full_target = (args.piece_cm / cm_per_px) ** 2
    labels_full = compact(merge_small(labels_full, 0.3 * full_target))

    contours_full = np.asarray(Image.fromarray((contours * 255).astype(np.uint8)).resize((full_w, full_h)),
                               dtype=np.float32) / 255
    stats = piece_stats(labels_full, contours_full, cm_per_px)
    stats["settings"] = {k: (str(v) if isinstance(v, Path) else v) for k, v in vars(args).items()}
    log(json.dumps({k: v for k, v in stats.items() if k != "settings"}))

    args.out_dir.mkdir(parents=True, exist_ok=True)
    outlined = draw_outlines(image, labels_full)
    Image.fromarray(outlined).save(args.out_dir / "outlines.png")
    overview(image, labels_full, rows=4, width=1600).save(args.out_dir / "overview.png")
    Image.fromarray(labels_full.astype(np.uint16)).save(args.out_dir / "labels.png")
    Image.fromarray((strength * 255).astype(np.uint8)).save(args.out_dir / "contours.png")
    (args.out_dir / "stats.json").write_text(json.dumps(stats, indent=2) + "\n")
    log(f"wrote {args.out_dir}")


if __name__ == "__main__":
    main()
