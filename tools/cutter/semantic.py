#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "scipy", "scikit-image", "pillow"]
# ///
"""
Object-aware sticker cutter: pieces follow the objects SAM 2 found (tools/cutter/segment.py), and the background is
shared out among them rather than left over.

How it works:
  1. Things: SAM masks of a usable size (not huge sprawling areas like the sky or the sea), chosen largest first so a
     whole camel wins over its saddle; overlaps go to the one chosen first. Small masks (a fish, a child) are not
     pieces of their own but are never cut: each ends up whole inside one piece.
  2. Too big: a thing over --split-above times the average piece is cut in two, recursively, by a wavy line across
     its long axis at the golden ratio (38.2% / 61.8% of its area, exactly). Of ~24 tries (axis turned up to 15°,
     either end, different waves) it keeps the shortest cut that leaves both sides whole and not too thin.
  3. Silhouettes vs grown: about --silhouettes of the things (the most compact ones) are cut along their own outline.
     The rest grow out into the background around them, so their piece is the object plus the ground it stands on.
  4. Background: seeds where there are no things nearby. Grown things and background seeds share out the background
     by cheapest path (crossing a contour is expensive, so cuts snap to the art's lines; faint wavy lines guide cuts
     through flat areas), with a few rounds of evening out sizes.
  5. No leftover dough: a piece that wraps around a silhouette (low solidity, or most of its edge borrowed from
     silhouettes) or encloses one makes that silhouette grow instead, and the background is shared out again.
  6. Cleanup at full resolution (smoothing, thin parts, detached bits, tiny pieces), then the checks: pieces that
     still look like leftover dough are reported, and drawn in red in check.png.

  tools/cutter/semantic.py local/mural/mural-v1-game.png tools/cutter/masks/mural-v1.npz --out-dir local/cutter/semantic \\
      --walls 2620,5070,8170
"""
import argparse
import json
import math
import sys
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage, sparse
from scipy.sparse.csgraph import dijkstra
from skimage.measure import regionprops

sys.path.insert(0, str(Path(__file__).parent))
from cut import (boundaries, compact, contour_strength, draw_outlines, initial_seeds, log, merge_small,  # noqa: E402
                 pixel_graph, remove_thin_parts, smooth_cuts, thin_parts, wavy_lines)

from regions import lengthen_short_contacts, merge_enclosed  # noqa: E402
import export  # noqa: E402
from skimage.filters.rank import majority  # noqa: E402
from skimage.morphology import disk  # noqa: E402

Image.MAX_IMAGE_PIXELS = None


# ---------------------------------------------------------------- masks

def load_masks(path: Path) -> list[dict]:
    data = np.load(path)
    masks = []
    for i, (x, y, w, h) in enumerate(data["boxes"]):
        bits = data["bits"][data["offsets"][i]:data["offsets"][i + 1]]
        m = np.unpackbits(bits)[:w * h].reshape(h, w).astype(bool)
        masks.append({"x": int(x), "y": int(y), "mask": m, "area": int(m.sum()),
                      "iou": float(data["scores"][i, 0]), "stability": float(data["scores"][i, 1])})
    return masks


def solidity(mask: np.ndarray) -> float:
    props = regionprops(mask.astype(np.uint8))
    return float(props[0].solidity) if props else 0.0


def paste(canvas: np.ndarray, m: dict, value) -> None:
    region = canvas[m["y"]:m["y"] + m["mask"].shape[0], m["x"]:m["x"] + m["mask"].shape[1]]
    region[m["mask"]] = value


# ---------------------------------------------------------------- golden split

def smooth_noise(t: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    """1-D noise, two octaves (a sway and a wobble), about -1..1, varying over a unit of t."""
    out = np.zeros_like(t, dtype=float)
    for freq, amp in ((1.0, 1.0), (2.7, 0.35)):
        lo = math.floor(t.min() * freq) - 1
        values = rng.uniform(-1, 1, int(math.ceil(t.max() * freq)) - lo + 3)
        s = t * freq - lo
        i = np.floor(s).astype(int)
        f = s - i
        f = f * f * (3 - 2 * f)
        out += amp * (values[i] * (1 - f) + values[i + 1] * f)
    return out / 1.35


def golden_split(mask: np.ndarray, rng: np.random.Generator, min_width: int, tries: int = 24) -> np.ndarray | None:
    """Splits a mask in two (returns the 38.2% side as a mask), or None if no try leaves both sides whole."""
    ys, xs = np.nonzero(mask)
    pts = np.stack([xs, ys], 1).astype(float)
    centre = pts.mean(0)
    cov = np.cov((pts - centre).T)
    _, vecs = np.linalg.eigh(cov)
    long_axis = vecs[:, 1]
    area = len(pts)
    best, best_score = None, math.inf
    footprint = np.ones((2 * min_width + 1,) * 2, bool)
    for _ in range(tries):
        angle = math.radians(rng.uniform(-15, 15))
        c, s = math.cos(angle), math.sin(angle)
        u = np.array([c * long_axis[0] - s * long_axis[1], s * long_axis[0] + c * long_axis[1]])
        v = np.array([-u[1], u[0]])
        pu, pv = (pts - centre) @ u, (pts - centre) @ v
        width = max(pv.max() - pv.min(), 1.0)
        f = pu - 0.06 * width * smooth_noise(pv / (0.5 * width), rng)
        ratio = 0.382 if rng.random() < 0.5 else 0.618
        side = f < np.quantile(f, ratio)
        small = np.zeros_like(mask)
        small[ys[side], xs[side]] = True
        large = mask & ~small
        ok = True
        for part, other in ((small, large), (large, small)):
            comps, n = ndimage.label(part)
            if n > 1:
                sizes = ndimage.sum(part, comps, range(1, n + 1))
                main = 1 + int(np.argmax(sizes))
                if sizes.sum() - sizes.max() > 0.02 * area:
                    ok = False
                    break
                stray = part & (comps != main)
                part &= ~stray
                other |= stray
        if not ok:
            continue
        thin = 0.0
        for part in (small, large):
            opened = ndimage.binary_opening(part, structure=footprint)
            thin += (part & ~opened).sum() / part.sum()
        if thin > 0.25:
            continue
        cut = (small[:, 1:] != small[:, :-1]) & mask[:, 1:] & mask[:, :-1]
        cut_len = cut.sum() + ((small[1:, :] != small[:-1, :]) & mask[1:, :] & mask[:-1, :]).sum()
        score = cut_len / math.sqrt(area) + thin
        if score < best_score:
            best, best_score = small.copy(), score
    return best


def split_thing(m: dict, limit: float, rng: np.random.Generator, min_width: int) -> list[dict]:
    if m["area"] <= limit:
        return [m]
    small = golden_split(m["mask"], rng, min_width)
    if small is None:
        log(f"  no clean split for a thing of {m['area']} px at x {m['x']}; kept whole")
        return [m]
    out = []
    for child in halves_of(m, small):
        out += split_thing(child, limit, rng, min_width)
    return out


_pairs = iter(range(1, 1 << 30))


def halves_of(m: dict, part: np.ndarray) -> list[dict]:
    """The two halves of thing m (part = one side, in m's crop), each marking the other as its pair."""
    pair = next(_pairs)
    out = []
    for side in (part, m["mask"] & ~part):
        ys, xs = np.nonzero(side)
        y0, x0 = ys.min(), xs.min()
        crop = side[y0:ys.max() + 1, x0:xs.max() + 1]
        out.append(dict(m, x=m["x"] + int(x0), y=m["y"] + int(y0), mask=crop, area=int(crop.sum()),
                        pairs=m.get("pairs", frozenset()) | {pair}))
    return out


def part_split(m: dict, masks: list[dict], min_width: int) -> np.ndarray | None:
    """One side of a cut between the thing's own parts (SAM masks inside it: a van's cab, a submarine's tail), or None.
    The part must take 25-75% of the thing and both sides must stay whole and not too thin."""
    h, w = m["mask"].shape
    best, best_score = None, math.inf
    footprint = np.ones((2 * min_width + 1,) * 2, bool)
    for p in masks:
        if p["x"] >= m["x"] + w or p["y"] >= m["y"] + h or p["x"] + p["mask"].shape[1] <= m["x"] or \
                p["y"] + p["mask"].shape[0] <= m["y"]:
            continue
        canvas = np.zeros((h, w), bool)
        y0, x0 = max(p["y"], m["y"]), max(p["x"], m["x"])
        y1, x1 = min(p["y"] + p["mask"].shape[0], m["y"] + h), min(p["x"] + p["mask"].shape[1], m["x"] + w)
        canvas[y0 - m["y"]:y1 - m["y"], x0 - m["x"]:x1 - m["x"]] = \
            p["mask"][y0 - p["y"]:y1 - p["y"], x0 - p["x"]:x1 - p["x"]]
        inside = canvas & m["mask"]
        if inside.sum() < 0.9 * p["area"]:
            continue  # not a part of this thing
        ratio = inside.sum() / m["area"]
        if not 0.25 <= ratio <= 0.75:
            continue
        sides = []
        for side in (inside, m["mask"] & ~inside):
            side = ndimage.binary_opening(side, structure=footprint) & side
            comps, n = ndimage.label(side)
            if n == 0:
                break
            sizes = ndimage.sum(side, comps, range(1, n + 1))
            if sizes.max() < 0.9 * (inside.sum() if not sides else m["area"] - inside.sum()):
                break
            sides.append(comps == 1 + int(np.argmax(sizes)))
        if len(sides) < 2:
            continue
        part = sides[0]
        cut = ((part[:, 1:] != part[:, :-1]) & m["mask"][:, 1:] & m["mask"][:, :-1]).sum() + \
            ((part[1:, :] != part[:-1, :]) & m["mask"][1:, :] & m["mask"][:-1, :]).sum()
        score = abs(ratio - 0.45) + 0.3 * cut / math.sqrt(m["area"])
        if score < best_score:
            best, best_score = part, score
    return best


def colourfulness(image: np.ndarray, m: dict) -> float:
    """How distinctive a thing looks: how varied its colours are (the spread part of Hasler and Suesstrunk's measure)."""
    px = image[m["y"]:m["y"] + m["mask"].shape[0], m["x"]:m["x"] + m["mask"].shape[1]][m["mask"]].astype(float)
    rg = px[:, 0] - px[:, 1]
    yb = (px[:, 0] + px[:, 1]) / 2 - px[:, 2]
    return float(math.hypot(rg.std(), yb.std()))


def split_at_walls(m: dict, walls: list[int]) -> list[dict]:
    parts = []
    x0, w = m["x"], m["mask"].shape[1]
    edges = [x0] + [c for c in walls if x0 < c < x0 + w] + [x0 + w]
    for a, b in zip(edges[:-1], edges[1:]):
        crop = m["mask"][:, a - x0:b - x0]
        if crop.sum() > 0:
            parts.append(dict(m, x=a, mask=crop, area=int(crop.sum())))
    return parts


# ---------------------------------------------------------------- sharing out the background

def assign_multi(graph: sparse.csr_matrix, seed_pixels: list[np.ndarray], reach: np.ndarray,
                 shape: tuple[int, int]) -> np.ndarray:
    """Each pixel's seed: argmin over seeds (each a set of pixels) of path cost - reach. One Dijkstra."""
    h, w = shape
    virtual = h * w
    offset = reach.max() + 1.0
    rows = np.concatenate([np.full(len(p), virtual) for p in seed_pixels])
    cols = np.concatenate(seed_pixels)
    vals = np.concatenate([np.full(len(p), offset - r) for p, r in zip(seed_pixels, reach)])
    extra = sparse.csr_matrix((vals, (rows, cols)), shape=graph.shape)
    _, pred = dijkstra(graph + extra, directed=True, indices=virtual, return_predecessors=True)
    seed_of = np.full(h * w + 1, -1)
    for k, p in enumerate(seed_pixels):
        seed_of[p] = k
    parent = pred.copy()
    parent[cols] = cols
    parent[virtual] = virtual
    if (parent[:virtual] < 0).any():
        raise RuntimeError("Some pixels can't be reached from any seed.")
    while True:
        nxt = parent[parent]
        if np.array_equal(nxt, parent):
            break
        parent = nxt
    return seed_of[parent[:virtual]].reshape(h, w)


def share_out(cost: np.ndarray, walls: list[int], fixed: np.ndarray, grown: list[np.ndarray], target: float,
              rng: np.random.Generator, rounds: int) -> np.ndarray:
    """Labels (work px): silhouettes keep `fixed` (>= 0), grown things are 0..len(grown)-1 offset after them, then
    background seeds. Returns the label per pixel."""
    h, w = cost.shape
    n_fixed = int(fixed.max()) + 1
    blocked = fixed >= 0
    c = cost.copy()
    c[blocked] = 1e6
    graph = pixel_graph(c, walls)
    spacing = math.sqrt(target)
    occupied = blocked.copy()
    for p in grown:
        occupied.ravel()[p] = True
    far = ndimage.distance_transform_edt(~occupied) > 0.45 * spacing
    edges_x = [0] + walls + [w]
    lattice = initial_seeds((h, w), target, list(zip(edges_x[:-1], edges_x[1:])), rng)
    background = [np.array([s]) for s in lattice if far.ravel()[s]]
    seeds = grown + background
    want = np.array([max(1.15 * len(p), target) for p in grown] + [target] * len(background))
    reach = np.zeros(len(seeds))
    mean_cost = float(cost.mean())
    for r in range(rounds + 1):
        labels = assign_multi(graph, seeds, reach, (h, w))
        labels[~blocked] += n_fixed
        labels[blocked] = fixed[blocked]
        if r == rounds:
            break
        areas = np.bincount(labels.ravel(), minlength=n_fixed + len(seeds))[n_fixed:]
        reach += 0.6 * mean_cost * (np.sqrt(want / math.pi) - np.sqrt(np.maximum(areas, 1) / math.pi))
        reach = np.clip(reach, -spacing, spacing)
        # Background seeds move to the middle of their piece.
        flat = labels.ravel()
        ys, xs = np.divmod(np.arange(h * w), w)
        for k in range(len(grown), len(seeds)):
            sel = np.nonzero(flat == n_fixed + k)[0]
            if len(sel) == 0:
                continue
            cy, cx = ys[sel].mean(), xs[sel].mean()
            seeds[k] = np.array([sel[np.argmin((ys[sel] - cy) ** 2 + (xs[sel] - cx) ** 2)]])
    return labels


# ---------------------------------------------------------------- dough checks

def dough_report(labels: np.ndarray, is_silhouette: np.ndarray) -> dict[int, list[str]]:
    """Pieces (not silhouettes) that look like leftover dough, with the reasons."""
    count = labels.max() + 1
    report: dict[int, list[str]] = {}
    # Border lengths between pieces.
    pairs = []
    for a, b in ((labels[:, 1:], labels[:, :-1]), (labels[1:, :], labels[:-1, :])):
        d = a != b
        pairs.append(np.stack([a[d], b[d]], 1))
    pairs = np.concatenate(pairs)
    perimeter = np.bincount(pairs.ravel(), minlength=count)
    sil_a = is_silhouette[pairs[:, 1]]
    borrowed = np.bincount(pairs[sil_a, 0], minlength=count) + np.bincount(pairs[is_silhouette[pairs[:, 0]], 1],
                                                                             minlength=count)
    neighbours: dict[int, set[int]] = {}
    for a, b in pairs:
        neighbours.setdefault(int(a), set()).add(int(b))
        neighbours.setdefault(int(b), set()).add(int(a))
    for prop in regionprops(labels + 1):
        p = prop.label - 1
        if is_silhouette[p]:
            continue
        reasons = []
        if prop.solidity < 0.7:
            reasons.append(f"wraps around (solidity {prop.solidity:.2f})")
        if perimeter[p] and borrowed[p] / perimeter[p] > 0.5:
            reasons.append(f"{100 * borrowed[p] / perimeter[p]:.0f}% of its edge is silhouettes")
        if prop.euler_number < 1:
            reasons.append("has a hole")
        if reasons:
            report[p] = reasons
    for p in range(count):  # a piece enclosed by one other piece
        if len(neighbours.get(p, ())) == 1:
            touches_edge = (labels[0] == p).any() or (labels[-1] == p).any() or (labels[:, 0] == p).any() or (
                labels[:, -1] == p).any()
            if not touches_edge:
                (other,) = neighbours[p]
                if not is_silhouette[other]:
                    report.setdefault(other, []).append("encloses another piece")
    return report


# ---------------------------------------------------------------- cells

def cell_mismatches(labels: np.ndarray, walls: list[int], ppc: int) -> list[np.ndarray]:
    """Runs export.py's cell grid per wall and returns, for every pair of pieces that touch in the art but not in the
    cells or the other way round, a mask of where (full px). Empty when export.py will accept the labels."""
    h, w = labels.shape
    edges = [0] + walls + [w]
    spots = []
    for x0, x1 in zip(edges[:-1], edges[1:]):
        part = labels[:, x0:x1].copy()
        export.fold_slivers(part, 4 * ppc * ppc)
        ids = np.unique(part)
        local = np.searchsorted(ids, part)
        owners = export.cell_owners(local, ppc)
        export.connect(owners)
        try:
            export.match_neighbours(owners, local, ppc)
            continue
        except SystemExit:
            pass
        art, cells = export.touching_pairs(local), export.touching_pairs(owners)
        for p, q in art ^ cells:
            pair = (local == p) | (local == q)
            if (p, q) in art:  # where they touch in the pixels
                spot = ndimage.binary_dilation((local == p), iterations=2) & ndimage.binary_dilation(
                    (local == q), iterations=2)
            else:  # where their cells touch
                cp = np.kron(owners == p, np.ones((ppc, ppc), bool))
                cq = np.kron(owners == q, np.ones((ppc, ppc), bool))
                spot = ndimage.binary_dilation(cp, iterations=ppc) & ndimage.binary_dilation(cq, iterations=ppc)
            spot &= ndimage.binary_dilation(pair, iterations=ppc)
            full = np.zeros_like(labels, bool)
            full[:, x0:x1] = ndimage.binary_dilation(spot, iterations=ppc)
            spots.append(full)
    return spots


def short_edge_runs(labels: np.ndarray, walls: list[int], min_px: float) -> list[tuple[int, int, int, int]]:
    """Where a piece touches the band's top or bottom edge for less than min_px: (row, x0, x1, piece). The game hangs a
    run of frame on each piece along the edge (FrameArt), so a short contact makes a stub of frame."""
    found = []
    bounds = [0] + list(walls) + [labels.shape[1]]
    for row in (0, labels.shape[0] - 1):
        line = labels[row]
        for a, b in zip(bounds[:-1], bounds[1:]):  # a run never continues round a corner
            start = a
            for x in range(a + 1, b + 1):
                if x == b or line[x] != line[start]:
                    if x - start < min_px:
                        found.append((row, start, x, int(line[start])))
                    start = x
    return found


def widen_edge_contacts(labels: np.ndarray, walls: list[int], min_px: float, rounds: int = 8) -> np.ndarray:
    """Every piece touches the band's top and bottom edges either not at all or along at least min_px. Where it touches
    for less, the part of it that reaches the edge goes to its neighbours along the edge: a thin neck or tongue running
    to the edge (narrower than min_px), or else a rounded bite out of the piece, bigger each round, until it no longer
    touches (or touches enough)."""
    labels = labels.copy()
    side = np.searchsorted(np.array(walls), np.arange(labels.shape[1]), side="right")
    for r in range(rounds):
        runs = short_edge_runs(labels, walls, min_px)
        if not runs:
            return labels
        log(f"  edges: {len(runs)} short contacts with the band's edge, cutting them back (round {r + 1})")
        reach = int(min_px * (0.6 + 0.3 * r))
        neck = max(1, int(min_px / 4))
        for row, x0, x1, piece in runs:
            if labels[row, x0] != piece:
                continue  # changed by an earlier fix this round
            y0, y1 = (0, min(labels.shape[0], reach + 2 * neck + 3)) if row == 0 else \
                (max(0, labels.shape[0] - reach - 2 * neck - 3), labels.shape[0])
            c0, c1 = max(0, x0 - reach - 2 * neck - 3), min(labels.shape[1], x1 + reach + 2 * neck + 3)
            crop = labels[y0:y1, c0:c1]
            own = crop == piece
            # Its thin parts (narrower than min_px / 2), and everything of it within `reach` of the contact.
            body = ndimage.binary_dilation(ndimage.binary_opening(own, structure=disk(neck)), structure=disk(neck)) & own
            contact = np.zeros_like(own)
            contact[row - y0, x0 - c0:x1 - c0] = True
            near = ndimage.distance_transform_edt(~contact) <= reach
            parts, _ = ndimage.label(own & (near | ~body))
            touching = np.unique(parts[contact & own])
            region = np.isin(parts, touching[touching > 0])
            if region.sum() == own.sum() and own.sum() == (labels == piece).sum():
                continue  # the whole piece: leave it to merge_small
            # Each pixel to the nearest other piece on the same wall.
            others = (crop != piece) & (side[c0:c1][None, :] == side[x0])
            if not others.any():
                continue
            _, (iy, ix) = ndimage.distance_transform_edt(~others, return_indices=True)
            crop[region] = crop[iy[region], ix[region]]
    raise SystemExit("pieces still touch the band's edge too briefly after cutting them back")


def fit_cells(labels: np.ndarray, walls: list[int], ppc: int, rounds: int = 12) -> np.ndarray:
    """Smooths the art where the cell grid can't follow it (a sliver about a cell wide between other pieces), a bit
    more each round, until export.py's check passes."""
    labels = labels.copy()
    side = np.broadcast_to(np.searchsorted(np.array(walls), np.arange(labels.shape[1]), side="right")[None, :],
                           labels.shape)
    for r in range(rounds):
        spots = cell_mismatches(labels, walls, ppc)
        if not spots:
            return labels
        log(f"  cells: {len(spots)} spots the cells can't follow, smoothing (round {r + 1})")
        label_side = np.zeros(labels.max() + 1, int)
        label_side[labels.ravel()] = side.ravel()
        radius = ppc // 2 + r
        for spot in spots:
            ys, xs = np.nonzero(spot)
            y0, y1 = max(0, ys.min() - radius), ys.max() + radius + 1
            x0, x1 = max(0, xs.min() - radius), xs.max() + radius + 1
            crop = labels[y0:y1, x0:x1]
            ids, local = np.unique(crop, return_inverse=True)
            smooth = ids[majority(local.reshape(crop.shape).astype(np.uint16), disk(radius))]
            region = spot[y0:y1, x0:x1] & (label_side[smooth] == side[y0:y1, x0:x1])  # never across a corner
            crop[region] = smooth[region]
        labels, _ = merge_enclosed(labels)
    raise SystemExit("the cell grid still can't follow the art after smoothing")


# ---------------------------------------------------------------- output

def tint(image: np.ndarray, mask: np.ndarray, colour: tuple[int, int, int], alpha: float) -> None:
    image[mask] = (image[mask] * (1 - alpha) + np.array(colour) * alpha).astype(np.uint8)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("image", type=Path)
    parser.add_argument("masks", type=Path)
    parser.add_argument("--out-dir", type=Path, required=True)
    parser.add_argument("--band-m", type=float, default=1.2)
    parser.add_argument("--piece-cm2", type=float, default=570,
                        help="target piece area (the result averages a little more: ~400 pieces on mural v1)")
    parser.add_argument("--thing-min", type=float, default=0.12, help="smallest thing, times the average piece")
    parser.add_argument("--silhouette-min", type=float, default=0.4, help="smallest silhouette, times the average")
    parser.add_argument("--thing-max", type=float, default=4.0, help="bigger masks are background, times the average")
    parser.add_argument("--split-above", type=float, default=1.6, help="things bigger than this are split")
    parser.add_argument("--keep-small", type=float, default=0.02, help="masks above this (times the average) are kept whole")
    parser.add_argument("--silhouettes", type=float, default=0.5, help="share of things cut along their outline")
    parser.add_argument("--halves", type=float, default=0.3,
                        help="share of the things (of --halve-min or more) cut in two, each half in its own piece")
    parser.add_argument("--halve-min", type=float, default=0.3, help="smallest thing cut in two, times the average")
    parser.add_argument("--snap", type=float, default=8.0)
    parser.add_argument("--waves", type=float, default=0.4)
    parser.add_argument("--min-width-cm", type=float, default=2.5, help="parts narrower than this go to a neighbour (over a 2 cm cell)")
    parser.add_argument("--min-contact-cm", type=float, default=6.0,
                        help="touching pieces share at least this much border (above the 2 cm cells, for export.py)")
    parser.add_argument("--min-edge-cm", type=float, default=10.0,
                        help="a piece touches the band's top or bottom edge for at least this long, or not at all "
                             "(it carries that stretch of the frame)")
    parser.add_argument("--rounds", type=int, default=6)
    parser.add_argument("--work-scale", type=float, default=0.5)
    parser.add_argument("--walls", type=str, default="")
    parser.add_argument("--seed", type=int, default=1)
    args = parser.parse_args()

    rng = np.random.default_rng(args.seed)
    image = np.asarray(Image.open(args.image).convert("RGB"))
    H, W = image.shape[:2]
    cm_per_px = 100 * args.band_m / H
    A = args.piece_cm2 / cm_per_px ** 2  # average piece, full px
    walls_full = [int(x) for x in args.walls.split(",") if x.strip()]
    min_width = max(1, round(args.min_width_cm / 2 / cm_per_px))

    # 1. Things.
    masks = load_masks(args.masks)
    log(f"{len(masks)} masks; average piece {A:.0f} px")
    candidates = []
    for m in masks:
        if not (args.thing_min * A <= m["area"] <= args.thing_max * A) or m["iou"] < 0.75:
            continue
        m["solidity"] = solidity(m["mask"])
        if m["solidity"] < 0.45:
            continue
        candidates.append(m)
    candidates.sort(key=lambda m: -m["area"])
    claimed = np.zeros((H, W), bool)
    things = []
    for m in candidates:
        region = claimed[m["y"]:m["y"] + m["mask"].shape[0], m["x"]:m["x"] + m["mask"].shape[1]]
        overlap = (region & m["mask"]).sum() / m["area"]
        if overlap > 0.2:
            continue
        mask = m["mask"] & ~region
        mask = ndimage.binary_fill_holes(ndimage.binary_opening(mask, iterations=2))
        comps, n = ndimage.label(mask)
        if n == 0:
            continue
        if n > 1:
            sizes = ndimage.sum(mask, comps, range(1, n + 1))
            mask = comps == 1 + int(np.argmax(sizes))
        if mask.sum() < args.thing_min * A:
            continue
        m = dict(m, mask=mask, area=int(mask.sum()))
        region |= mask
        things.append(m)
    log(f"{len(things)} things")

    # 2. Too big: golden splits; and nothing crosses a wall corner.
    pieces = []
    for m in things:
        for part in split_at_walls(m, walls_full):
            if part["area"] < args.thing_min * A:
                continue
            pieces += split_thing(part, args.split_above * A, rng, min_width)
    log(f"{len(pieces)} thing pieces after splitting")

    # 3. Halves: the most distinctive things are cut in two (between their own parts where SAM found
    # them, else a golden cut); each half grows into a piece of its own, so the player meets the other half elsewhere.
    others = [i for i in range(len(pieces)) if not pieces[i].get("pairs") and pieces[i]["area"] >= args.halve_min * A
              and solidity(pieces[i]["mask"]) >= 0.6]
    others.sort(key=lambda i: -colourfulness(image, pieces[i]))
    chosen = set(others[:round(args.halves * len(others))])
    by_parts = 0
    rest = []
    for i in range(len(pieces)):
        if i in chosen:
            part = part_split(pieces[i], masks, min_width)
            if part is not None:
                by_parts += 1
            else:
                part = golden_split(pieces[i]["mask"], rng, min_width)
            if part is not None:
                rest += halves_of(pieces[i], part)
                continue
        rest.append(pieces[i])
    pieces = rest
    log(f"{len(chosen)} things cut in two ({by_parts} between their own parts)")

    # 3b. Silhouettes: the most compact, well-found of the big-enough whole ones.
    for p in pieces:
        p["solidity"] = solidity(p["mask"])
        p["score"] = p["solidity"] + 0.5 * p["iou"] + rng.uniform(0, 0.1)
    eligible = [i for i in range(len(pieces)) if pieces[i]["area"] >= args.silhouette_min * A and not pieces[i].get("pairs")]
    eligible.sort(key=lambda i: -pieces[i]["score"])
    silhouette = set(eligible[:round(args.silhouettes * len(eligible))])
    log(f"{len(eligible)} big enough for a silhouette, {len(silhouette)} chosen")

    # Small masks are kept whole later (never cut through): smallest last, so they win.
    small_masks = sorted((m for m in masks if args.keep_small * A <= m["area"] < args.thing_min * A),
                         key=lambda m: -m["area"])

    # 4.-5. Share out the background; demote silhouettes that leave dough.
    s = args.work_scale
    small_img = np.asarray(Image.fromarray(image).resize((round(W * s), round(H * s)), Image.LANCZOS))
    h, w = small_img.shape[:2]
    contours = contour_strength(small_img, sigma=1.5)
    target = A * s * s
    strength = np.maximum(contours, args.waves * wavy_lines((h, w), math.sqrt(target), rng))
    cost = 1.0 + args.snap * strength
    walls = [round(x * s) for x in walls_full]

    def to_work(p: dict) -> np.ndarray:
        canvas = np.zeros((H, W), bool)
        paste(canvas, p, True)
        small = np.asarray(Image.fromarray(canvas).resize((w, h), Image.NEAREST))
        return np.flatnonzero(small)

    work_pixels = [to_work(p) for p in pieces]
    grown_halved: list[bool] = []

    def grown_groups() -> list[np.ndarray]:
        """Grown things close together share one piece (a cluster of fish, two people talking)."""
        ids = [i for i in range(len(pieces)) if i not in silhouette and len(work_pixels[i])]
        centre = {i: np.array([pieces[i]["x"] + pieces[i]["mask"].shape[1] / 2,
                               pieces[i]["y"] + pieces[i]["mask"].shape[0] / 2]) for i in ids}
        group = {i: [i] for i in ids}
        area = {i: pieces[i]["area"] for i in ids}
        pairs_of = {i: set(pieces[i].get("pairs", ())) for i in ids}
        root = {i: i for i in ids}
        def find(i):
            while root[i] != i:
                i = root[i]
            return i
        pairs = sorted((float(np.linalg.norm(centre[a] - centre[b])), a, b) for ai, a in enumerate(ids)
                       for b in ids[ai + 1:] if abs(centre[a][0] - centre[b][0]) < math.sqrt(A))
        for d, a, b in pairs:
            ra, rb = find(a), find(b)
            if ra == rb or d > 0.6 * math.sqrt(A) or area[ra] + area[rb] > 1.2 * A:
                continue
            if pairs_of[ra] & pairs_of[rb]:
                continue  # two halves of one thing stay in different pieces
            same_wall = all((centre[a][0] < c) == (centre[b][0] < c) for c in walls_full)
            if not same_wall:
                continue
            root[rb] = ra
            group[ra] += group.pop(rb)
            area[ra] += area.pop(rb)
            pairs_of[ra] |= pairs_of.pop(rb)
        nonlocal grown_halved
        grown_halved = [any(pieces[i].get("pairs") for i in g) for g in group.values()]
        return [np.concatenate([work_pixels[i] for i in g]) for g in group.values()]
    for attempt in range(4):
        sil = sorted(silhouette)
        fixed = np.full(h * w, -1)
        for k, i in enumerate(sil):
            fixed[work_pixels[i]] = k
        fixed = fixed.reshape(h, w)
        grown = grown_groups()
        labels = share_out(cost, walls, fixed, grown, target, rng, args.rounds)
        is_sil = np.zeros(labels.max() + 1, bool)
        is_sil[:len(sil)] = True
        report = dough_report(labels, is_sil)
        # Which silhouettes do dough pieces wrap around? The one each shares the longest border with.
        demote = set()
        for p in report:
            ring = ndimage.binary_dilation(labels == p) & (labels != p)
            touching = labels[ring]
            touching = touching[touching < len(sil)]
            if len(touching):
                demote.add(sil[int(np.bincount(touching).argmax())])
        log(f"pass {attempt}: {len(sil)} silhouettes, {labels.max() + 1} pieces, {len(report)} dough pieces; "
            f"{len(demote)} silhouettes grow instead")
        if not demote:
            break
        silhouette -= demote

    # 6. Full resolution: silhouettes take their exact outline, small objects stay whole, cleanup.
    labels_full = np.asarray(Image.fromarray(labels.astype(np.int32)).resize((W, H), Image.NEAREST)).astype(np.int64)
    labels_full = smooth_cuts(labels_full, radius=max(1, round(0.5 / cm_per_px)), rounds=2)
    sil = sorted(silhouette)
    for k, i in enumerate(sil):
        paste(labels_full, pieces[i], k)
    for m in small_masks:
        region = labels_full[m["y"]:m["y"] + m["mask"].shape[0], m["x"]:m["x"] + m["mask"].shape[1]]
        inside = m["mask"] & (region >= len(sil))
        if inside.sum() < 0.9 * m["area"]:
            continue  # overlaps a silhouette: leave it
        region[inside] = np.bincount(region[inside]).argmax()
    labels_full = remove_thin_parts(labels_full, min_width, min_area=min_width * min_width * 0.5, rounds=3)
    labels_full = merge_small(labels_full, 0.3 * A)
    kinds = np.zeros(labels_full.max() + 1, np.int8)  # 0 background, 1 grown thing(s), 2 silhouette, 3 half a thing
    kinds[len(sil):len(sil) + len(grown)] = np.where(grown_halved, 3, 1)
    kinds[:len(sil)] = 2
    old_ids = np.unique(labels_full)
    labels_full = compact(labels_full)
    kinds = kinds[old_ids]
    is_sil = kinds == 2
    report = dough_report(labels_full, is_sil)
    # Dough that no silhouette caused (a piece squeezed into a wrap-around shape): a golden cut across it.
    for p in sorted(report):
        box = ndimage.find_objects((labels_full == p).astype(np.int32))[0]
        mask = labels_full[box] == p
        if mask.sum() < 0.8 * A:
            continue
        small = golden_split(mask, rng, min_width)
        if small is None:
            continue
        labels_full[box][small] = labels_full.max() + 1
        kinds = np.append(kinds, kinds[p])
    # What the game needs (as regions.py): no piece inside another, and pieces that touch share at least
    # --min-contact-cm of border. Kinds follow the pixels.
    kind_map = kinds[labels_full]
    # Lengthening contacts and fitting the cells move borders a little, which can make a new short contact with the
    # band's edge: round again until none is left.
    min_edge = args.min_edge_cm / cm_per_px
    sliver, sliver_long = max(1, round(0.5 / cm_per_px)), round(1 / cm_per_px)  # parts under 1 cm wide, over 1 cm long
    for attempt in range(4):
        labels_full, _ = merge_enclosed(labels_full)
        labels_full = widen_edge_contacts(labels_full, walls_full, min_edge)
        labels_full, _ = merge_enclosed(labels_full)
        labels_full = lengthen_short_contacts(labels_full, walls_full, args.min_contact_cm / cm_per_px)
        labels_full, enclosed = merge_enclosed(labels_full)
        if enclosed:
            raise SystemExit(f"lengthening short contacts left {enclosed} pieces inside another")
        labels_full = compact(fit_cells(labels_full, walls_full, round(2 / cm_per_px)))
        # The steps above move borders: no sliver may come out of them (thin_parts: a long one isn't a corner).
        labels_full = compact(remove_thin_parts(labels_full, sliver, min_area=math.inf, rounds=3, max_corner=sliver_long))
        left = short_edge_runs(labels_full, walls_full, min_edge * 0.8)
        if not left:
            break
        log(f"  edges: {len(left)} short contacts again after fitting the cells")
    else:
        raise SystemExit(f"{len(left)} pieces still touch the band's edge too briefly: {left}")
    slivers = []
    for p, box in enumerate(ndimage.find_objects(labels_full + 1)):
        if box is not None:
            box = tuple(slice(max(0, s.start - 2), s.stop + 2) for s in box)
            slivers += [(p, int(r.sum())) for r in thin_parts(labels_full[box] == p, sliver, math.inf, sliver_long)]
    if slivers:
        raise SystemExit(f"slivers (piece, px) left after the cleanup: {slivers}")
    count = labels_full.max() + 1
    kinds = np.array([np.bincount(kind_map.ravel()[labels_full.ravel() == p], minlength=4).argmax()
                      for p in range(count)], np.int8)
    is_sil = kinds == 2
    report = dough_report(labels_full, is_sil)

    # Stats and pictures.
    count = labels_full.max() + 1
    areas = np.bincount(labels_full.ravel()) * cm_per_px ** 2
    stats = {
        "pieces": int(count), "silhouettes": int(is_sil.sum()), "grown_things": int((kinds == 1).sum()),
        "halves": int((kinds == 3).sum()),
        "background": int((kinds == 0).sum()),
        "area_cm2": {"mean": round(float(areas.mean())), "min": round(float(areas.min())),
                     "max": round(float(areas.max())), "cv": round(float(areas.std() / areas.mean()), 3)},
        "dough_pieces": {str(k): v for k, v in sorted(report.items())},
        "settings": {k: (str(v) if isinstance(v, Path) else v) for k, v in vars(args).items()},
    }
    log(json.dumps({k: v for k, v in stats.items() if k not in ("settings", "dough_pieces")}))
    log(f"dough pieces: {len(report)}")
    out = args.out_dir
    out.mkdir(parents=True, exist_ok=True)
    Image.fromarray(draw_outlines(image, labels_full)).save(out / "outlines.png")
    check = image.copy()
    tint(check, is_sil[labels_full], (60, 200, 90), 0.35)
    tint(check, kinds[labels_full] == 1, (250, 200, 40), 0.3)
    tint(check, kinds[labels_full] == 3, (70, 140, 255), 0.4)
    for p in report:
        tint(check, labels_full == p, (230, 30, 30), 0.45)
    Image.fromarray(draw_outlines(check, labels_full)).save(out / "check.png")
    Image.fromarray(labels_full.astype(np.uint16)).save(out / "labels.png")
    (out / "stats.json").write_text(json.dumps(stats, indent=2) + "\n")
    log(f"wrote {out}")


if __name__ == "__main__":
    main()
