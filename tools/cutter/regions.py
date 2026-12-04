#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "scipy", "scikit-image", "pillow"]
# ///
"""
Contour-first sticker cutter: pieces are shapes enclosed by the image's strongest edges, often whole objects.

How it works:
  1. Contour strength 0..1 per pixel (colour change, plus dark ink lines counted as contours themselves).
  2. Over-segmentation: a watershed cuts the image into ~30,000 tiny regions whose borders lie on contour ridges.
  3. Merging, weakest border first: two neighbouring regions whose shared border is the weakest (lowest mean contour
     strength) join. Strong outlines survive longest, so the pieces left are areas enclosed by strong edges; gaps in an
     outline are closed by the tiny regions' own borders. Rules shape the merging: tiny regions go first, no piece grows
     past --max-size times the average, very elongated or barely-touching merges are discouraged, and bigger pieces
     merge a little more reluctantly. It stops at --pieces.
  4. Light cleanup at full resolution: smoothing the jaggies, giving detached bits to a neighbour, and (relaxed)
     removing parts narrower than --min-width-cm.

  tools/cutter/regions.py local/mural/mural-v1.png --out-dir local/cutter/regions
"""
import argparse
import heapq
import json
import math
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage
from skimage.color import rgb2lab
from skimage.segmentation import watershed

from cut import (assign, boundaries, compact, contour_strength, draw_outlines, log, merge_small, overview,
                 piece_stats, pixel_graph, remove_thin_parts, smooth_cuts, wavy_lines)

Image.MAX_IMAGE_PIXELS = None


def edge_map(rgb: np.ndarray, sigma: float) -> np.ndarray:
    """Colour-change strength, maxed with ink-ness, so a black outline is one ridge rather than two."""
    grad = contour_strength(rgb, sigma)
    lightness = rgb2lab(rgb)[:, :, 0]
    ink = np.clip((45 - lightness) / 25, 0, 1)
    return np.maximum(grad, ndimage.gaussian_filter(ink, 0.7))


def adjacency(labels: np.ndarray, strength: np.ndarray, walls: list[int]):
    """Per pair of touching regions: summed border strength and border length (in pixel edges)."""
    pairs, values = [], []
    for a, b, sa, sb, axis in ((labels[:, :-1], labels[:, 1:], strength[:, :-1], strength[:, 1:], 1),
                               (labels[:-1, :], labels[1:, :], strength[:-1, :], strength[1:, :], 0)):
        differ = a != b
        if axis == 1 and walls:
            columns = np.arange(a.shape[1])[None, :]
            for c in walls:
                differ &= ~np.broadcast_to(columns == c - 1, a.shape)  # nothing joins across a wall
        lo, hi = np.minimum(a, b)[differ], np.maximum(a, b)[differ]
        pairs.append(lo.astype(np.int64) * (labels.max() + 1) + hi)
        values.append(np.maximum(sa, sb)[differ])
    keys = np.concatenate(pairs)
    vals = np.concatenate(values)
    unique, inverse = np.unique(keys, return_inverse=True)
    sums = np.bincount(inverse, vals)
    lengths = np.bincount(inverse)
    n = labels.max() + 1
    return unique // n, unique % n, sums, lengths


class Merger:
    def __init__(self, labels: np.ndarray, strength: np.ndarray, walls: list[int], target: float, args):
        self.args = args
        self.target = target
        n = int(labels.max()) + 1
        flat = labels.ravel()
        h, w = labels.shape
        ys, xs = np.divmod(np.arange(h * w), w)
        self.area = np.bincount(flat, minlength=n).astype(float)
        # Moments for elongation: sums of x, y, x², y², xy.
        self.m = np.stack([np.bincount(flat, v, minlength=n) for v in (xs, ys, xs * xs, ys * ys, xs * ys)], axis=1)
        border = np.zeros(n)
        for edge in (labels[0, :], labels[-1, :], labels[:, 0], labels[:, -1]):
            border += np.bincount(edge, minlength=n)
        a, b, sums, lengths = adjacency(labels, strength, walls)
        self.adj: list[dict[int, list[float]]] = [dict() for _ in range(n)]
        for i, j, s, l in zip(a.tolist(), b.tolist(), sums.tolist(), lengths.tolist()):
            self.adj[i][j] = [s, l]
            self.adj[j][i] = [s, l]
        self.perimeter = border + np.array([sum(e[1] for e in d.values()) for d in self.adj])
        self.border = border
        self.parent = np.arange(n)
        self.alive = np.ones(n, dtype=bool)
        self.version = np.zeros(n, dtype=int)
        self.count = n
        self.heap = []
        for i in range(n):
            for j in self.adj[i]:
                if i < j:
                    self.push(i, j)

    def elongation(self, i: int, j: int) -> float:
        area = self.area[i] + self.area[j]
        sx, sy, sxx, syy, sxy = self.m[i] + self.m[j]
        cx, cy = sx / area, sy / area
        vxx, vyy, vxy = sxx / area - cx * cx, syy / area - cy * cy, sxy / area - cx * cy
        tr, det = vxx + vyy, vxx * vyy - vxy * vxy
        disc = math.sqrt(max(0.0, tr * tr / 4 - det))
        big, small = tr / 2 + disc, max(tr / 2 - disc, 1e-9)
        return math.sqrt(big / small)

    def cost(self, i: int, j: int) -> float:
        args = self.args
        s, length = self.adj[i][j]
        strength = s / length
        area = self.area[i] + self.area[j]
        if area > args.max_size * self.target:
            return math.inf
        c = strength * (1 + args.size_bias * area / self.target)
        small = min(self.area[i], self.area[j])
        if small < args.min_size * self.target:
            c *= (small / (args.min_size * self.target)) ** 2  # tiny bits merge first
        ratio = self.elongation(i, j)
        if ratio > args.max_aspect:
            c *= 1 + 4 * (ratio - args.max_aspect)
        contact = length / min(self.perimeter[i], self.perimeter[j])
        c *= 1 + args.contact_bias * (1 - min(1.0, 3 * contact))  # merging along a short border makes odd shapes
        return c

    def push(self, i: int, j: int) -> None:
        c = self.cost(i, j)
        if c < math.inf:
            heapq.heappush(self.heap, (c, self.version[i], self.version[j], i, j))

    def merge(self, i: int, j: int) -> None:
        """j joins i."""
        shared = self.adj[i].pop(j)[1]
        del self.adj[j][i]
        for k, (s, l) in self.adj[j].items():
            del self.adj[k][j]
            edge = self.adj[i].setdefault(k, [0.0, 0.0])
            edge[0] += s
            edge[1] += l
            self.adj[k][i] = edge
        self.adj[j] = {}
        self.area[i] += self.area[j]
        self.m[i] += self.m[j]
        self.perimeter[i] += self.perimeter[j] - 2 * shared
        self.border[i] += self.border[j]
        self.parent[j] = i
        self.alive[j] = False
        self.version[i] += 1
        self.count -= 1
        for k in self.adj[i]:
            self.push(i, k) if i < k else self.push(k, i)

    def would_enclose(self, i: int, j: int) -> bool:
        """Whether merging i and j would leave a sizeable neighbour completely inside the merged piece."""
        settled = self.args.min_size * self.target
        for k in set(self.adj[i]) | set(self.adj[j]):
            if k in (i, j) or self.border[k] > 0 or self.area[k] < settled:
                continue
            if all(n in (i, j) for n in self.adj[k]):
                return True
        return False

    def run(self, pieces: int) -> None:
        self.blocked = 0
        while self.count > pieces and self.heap:
            c, vi, vj, i, j = heapq.heappop(self.heap)
            if not (self.alive[i] and self.alive[j]) or vi != self.version[i] or vj != self.version[j]:
                continue
            if self.would_enclose(i, j):
                self.blocked += 1
                continue
            if self.area[i] < self.area[j]:
                i, j = j, i
            self.merge(i, j)

    def labels(self) -> np.ndarray:
        root = self.parent.copy()
        while True:
            nxt = root[root]
            if np.array_equal(nxt, root):
                return root
            root = nxt


def relax_cuts(labels: np.ndarray, cost: np.ndarray, walls: list[int], radius: float) -> np.ndarray:
    """
    Shrinks every piece to its core (pixels at least `radius` from its edge, less for slim pieces) and regrows all
    cores at once by cheapest path, where crossing a contour is expensive. Cuts on contours snap back onto them;
    cuts through flat areas become smooth lines halfway between the pieces instead of the over-segmentation's steps.
    """
    n = labels.max() + 1
    dt = ndimage.distance_transform_edt(~boundaries(labels))
    deepest = ndimage.maximum(dt, labels, index=np.arange(n))
    core = dt >= np.minimum(radius, 0.6 * deepest)[labels]
    seeds = np.flatnonzero(core)
    graph = pixel_graph(cost, walls)
    owner = assign(graph, seeds, np.zeros(len(seeds)), labels.shape)
    return labels.ravel()[seeds][owner]


def merge_enclosed(labels: np.ndarray) -> tuple[np.ndarray, int]:
    """Merges every piece that touches only one other piece (and not the image's edge) into that piece."""
    merged = 0
    while True:
        n = labels.max() + 1
        pairs = set()
        for a, b in ((labels[:, :-1], labels[:, 1:]), (labels[:-1, :], labels[1:, :])):
            differ = a != b
            pairs.update(zip(a[differ].tolist(), b[differ].tolist()))
        neighbours: list[set[int]] = [set() for _ in range(n)]
        for a, b in pairs:
            neighbours[a].add(b)
            neighbours[b].add(a)
        on_edge = set(np.unique(np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]])).tolist())
        enclosed = [p for p in range(n) if p not in on_edge and len(neighbours[p]) == 1]
        if not enclosed:
            return labels, merged
        remap = np.arange(n)
        for p in enclosed:
            remap[p] = next(iter(neighbours[p]))
        labels = compact(remap[labels])
        merged += len(enclosed)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("image", type=Path)
    parser.add_argument("--out-dir", type=Path, required=True)
    parser.add_argument("--band-m", type=float, default=1.2, help="the image's height on the wall, in metres")
    parser.add_argument("--pieces", type=int, default=400)
    parser.add_argument("--superpixels", type=int, default=30000, help="tiny regions to start from")
    parser.add_argument("--max-size", type=float, default=1.8, help="no piece bigger than this times the average")
    parser.add_argument("--min-size", type=float, default=0.4, help="regions below this times the average merge first")
    parser.add_argument("--final-min-size", type=float, default=0.3, help="pieces still below this are merged away")
    parser.add_argument("--size-bias", type=float, default=0.5, help="how much bigger pieces resist growing")
    parser.add_argument("--max-aspect", type=float, default=2.5, help="merges past this elongation are discouraged")
    parser.add_argument("--contact-bias", type=float, default=0.5, help="how much short shared borders resist merging")
    parser.add_argument("--min-width-cm", type=float, default=1.5, help="parts narrower than this go to a neighbour")
    parser.add_argument("--smooth-cm", type=float, default=0.5)
    parser.add_argument("--flat-smooth-cm", type=float, default=2.0, help="rounding of cuts away from contours")
    parser.add_argument("--waves", type=float, default=0.3, help="wavy lines guiding cuts through flat areas")
    parser.add_argument("--seed", type=int, default=1)
    parser.add_argument("--relax-cm", type=float, default=3.0, help="how far from each piece's edge cuts are redone")
    parser.add_argument("--snap", type=float, default=8.0, help="when redoing cuts: pull of contours")
    parser.add_argument("--work-scale", type=float, default=0.5)
    parser.add_argument("--walls", type=str, default="", help="x positions (px) where pieces must not cross")
    args = parser.parse_args()

    image = np.asarray(Image.open(args.image).convert("RGB"))
    full_h, full_w = image.shape[:2]
    cm_per_px = 100 * args.band_m / full_h
    s = args.work_scale
    small = np.asarray(Image.fromarray(image).resize((round(full_w * s), round(full_h * s)), Image.LANCZOS))
    h, w = small.shape[:2]
    target = h * w / args.pieces
    log(f"image {full_w}x{full_h}, work {w}x{h}, {args.pieces} pieces of ~{target / (s * s) * cm_per_px ** 2:.0f} cm²")

    strength = edge_map(small, sigma=1.0)
    walls = [round(int(x) * s) for x in args.walls.split(",") if x.strip()]
    # Wavy lines under the watershed, so in flat areas the tiny regions' borders (and later the cuts) are smooth waves
    # rather than the arbitrary steps of a compact watershed. They're weaker than real contours.
    rng = np.random.default_rng(args.seed)
    waves = args.waves * wavy_lines((h, w), math.sqrt(target) * 0.7, rng)
    tiny = watershed(np.maximum(strength, waves), markers=args.superpixels, compactness=1e-4) - 1
    if walls:  # split tiny regions that straddle a wall
        side = np.searchsorted(np.array(walls), np.arange(w), side="right")[None, :]
        tiny = compact(tiny * (len(walls) + 1) + side)
    log(f"over-segmented into {tiny.max() + 1} tiny regions")

    merger = Merger(tiny, strength, walls, target, args)
    merger.run(args.pieces)
    labels = compact(merger.labels()[tiny])
    log(f"merged into {labels.max() + 1} pieces ({merger.blocked} merges skipped so no piece ends up inside another)")
    relax_radius = args.relax_cm / cm_per_px * s
    labels = compact(relax_cuts(labels, 1 + args.snap * np.maximum(strength, waves), walls, relax_radius))
    log("relaxed the cuts")

    labels_full = np.asarray(Image.fromarray(labels.astype(np.int32)).resize((full_w, full_h), Image.NEAREST))
    labels_full = smooth_cuts(labels_full.astype(np.int64), radius=max(1, round(args.smooth_cm / cm_per_px)), rounds=1)
    # Round cuts off harder where they don't follow a contour (flat areas), keeping contour-following cuts as they are.
    strength_full = np.asarray(Image.fromarray((strength * 255).astype(np.uint8)).resize((full_w, full_h)),
                               dtype=np.float32) / 255
    flat = ndimage.maximum_filter(strength_full, size=5) < 0.35
    rounded = smooth_cuts(labels_full, radius=max(1, round(args.flat_smooth_cm / cm_per_px)), rounds=2)
    labels_full = np.where(flat, rounded, labels_full)
    radius = max(1, round(args.min_width_cm / 2 / cm_per_px))
    labels_full = remove_thin_parts(labels_full, radius, min_area=radius * radius * 0.5, rounds=2)
    full_target = full_h * full_w / args.pieces
    labels_full = compact(merge_small(labels_full, args.final_min_size * full_target))
    labels_full, enclosed = merge_enclosed(labels_full)
    log(f"{enclosed} pieces left inside another merged into it")

    stats = piece_stats(labels_full, strength_full, cm_per_px)
    stats["settings"] = {k: (str(v) if isinstance(v, Path) else v) for k, v in vars(args).items()}
    log(json.dumps({k: v for k, v in stats.items() if k != "settings"}))

    args.out_dir.mkdir(parents=True, exist_ok=True)
    Image.fromarray(draw_outlines(image, labels_full)).save(args.out_dir / "outlines.png")
    overview(image, labels_full, rows=4, width=1600).save(args.out_dir / "overview.png")
    Image.fromarray(labels_full.astype(np.uint16)).save(args.out_dir / "labels.png")
    Image.fromarray((strength * 255).astype(np.uint8)).save(args.out_dir / "contours.png")
    (args.out_dir / "stats.json").write_text(json.dumps(stats, indent=2) + "\n")
    log(f"wrote {args.out_dir}")


if __name__ == "__main__":
    main()
