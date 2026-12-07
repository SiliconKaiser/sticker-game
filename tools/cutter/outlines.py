#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy", "pillow", "mapbox-earcut", "shapely"]
# ///
"""
Writes every piece's outline as a smooth polygon, for the game's thick (wooden) pieces.

Reads each wall's label map (Assets/_Project/Resources/Murals/<wall>-labels.bytes, from export.py) and writes
<wall>-outlines.bytes next to it. The borders between pieces are traced along the pixel edges, split into chains
between junctions (where three or more pieces, or the mural's edge, meet; and the mural's corners), and each chain is
smoothed and simplified once: both pieces along a border use the very same points, so neighbours fit without gaps or
overlaps, and the outlines tile the wall exactly.

<wall>-outlines.bytes: "STKO", int32 piece count; then per piece, in label order: int32 n, n points (float32 x, y in
cells, from the wall's bottom-left corner, y up), counter-clockwise seen from the room; int32 t, then t triangles
(3 uint16 point indices each, counter-clockwise) covering the polygon.

Usage: tools/cutter/outlines.py south west north east [--tolerance 0.45]
"""
import argparse
import struct
from pathlib import Path

import mapbox_earcut
import numpy as np
from PIL import Image
from shapely.geometry import Polygon

PPC = 10  # pixels per 20 mm cell, as export.py writes them


def read_labels(path: Path) -> np.ndarray:
    rgb = np.array(Image.open(path).convert("RGB")).astype(np.int64)
    if (rgb[..., 2] != 255).any():
        raise SystemExit(f"{path}: not a label map")
    return (rgb[..., 0] | (rgb[..., 1] << 8))[::-1]  # row 0 at the bottom, like the cells


def trace_chains(labels: np.ndarray):
    """The borders as chains of pixel corners between junctions: (points, left label, right label)."""
    h, w = labels.shape
    pad = np.full((h + 2, w + 2), -1, dtype=np.int64)
    pad[1:-1, 1:-1] = labels
    W1 = w + 1

    def vid(x, y):
        return y * W1 + x

    edges = []  # (vertex a, vertex b, label left of a->b, label right of a->b)
    # Vertical edges at x = i, row y: going up, the pixel left of the line is on the left.
    left, right = pad[1:-1, :-1], pad[1:-1, 1:]
    ys, xs = np.nonzero(left != right)
    for y, i in zip(ys.tolist(), xs.tolist()):
        edges.append((vid(i, y), vid(i, y + 1), int(left[y, i]), int(right[y, i])))
    # Horizontal edges at y = j, column x: going right, the pixel above is on the left.
    below, above = pad[:-1, 1:-1], pad[1:, 1:-1]
    js, xs = np.nonzero(below != above)
    for j, x in zip(js.tolist(), xs.tolist()):
        edges.append((vid(x, j), vid(x + 1, j), int(above[j, x]), int(below[j, x])))

    incident: dict[int, list[int]] = {}
    for k, (a, b, _, _) in enumerate(edges):
        incident.setdefault(a, []).append(k)
        incident.setdefault(b, []).append(k)
    junctions = {v for v, ks in incident.items() if len(ks) != 2}
    junctions |= {vid(0, 0), vid(w, 0), vid(0, h), vid(w, h)}

    used = [False] * len(edges)
    chains = []
    for start in sorted(junctions):
        for k0 in incident.get(start, []):
            if used[k0]:
                continue
            a, b, l, r = edges[k0]
            if a != start:
                a, b, l, r = b, a, r, l
            points = [a, b]
            used[k0] = True
            while points[-1] not in junctions:
                v = points[-1]
                k = next(k for k in incident[v] if not used[k])
                used[k] = True
                ea, eb, el, er = edges[k]
                nxt, kl = (eb, el) if ea == v else (ea, er)
                if kl != l:
                    raise SystemExit(f"labels change along a chain at {v % W1},{v // W1}")
                points.append(nxt)
            chains.append(([(v % W1, v // W1) for v in points], l, r))
    if not all(used):
        raise SystemExit("a border loop has no junction (a piece inside another?)")
    return chains


def simplify(points: list[tuple[int, int]], tolerance: float) -> np.ndarray:
    """The chain smoothed (the staircase's edge midpoints) and simplified (Douglas-Peucker); its ends stay put."""
    p = np.array(points, dtype=np.float64)
    if len(p) > 2:
        p = np.vstack([p[:1], (p[:-1] + p[1:]) / 2, p[-1:]])
    keep = np.zeros(len(p), dtype=bool)
    keep[0] = keep[-1] = True
    stack = [(0, len(p) - 1)]
    while stack:
        i, j = stack.pop()
        if j - i < 2:
            continue
        a, b = p[i], p[j]
        d = b - a
        n = np.hypot(*d)
        seg = p[i + 1:j] - a
        dist = np.abs(seg[:, 0] * d[1] - seg[:, 1] * d[0]) / n if n > 0 else np.hypot(seg[:, 0], seg[:, 1])
        k = int(np.argmax(dist))
        if dist[k] > tolerance:
            m = i + 1 + k
            keep[m] = True
            stack += [(i, m), (m, j)]
    return p[keep]


def outlines(labels: np.ndarray, tolerance: float) -> list[np.ndarray]:
    count = int(labels.max()) + 1
    starts: list[dict] = [dict() for _ in range(count)]  # per label: start point -> (end point, interior points)
    for points, left, right in trace_chains(labels):
        s = simplify(points, tolerance)
        for label, line in ((left, s), (right, s[::-1])):
            if label < 0:
                continue
            a, b = tuple(line[0]), tuple(line[-1])
            if a in starts[label]:
                raise SystemExit(f"piece {label}: its outline pinches at {a}")
            starts[label][a] = (b, line)
    polygons = []
    for label in range(count):
        if not starts[label]:
            raise SystemExit(f"piece {label} has no outline")
        first = min(starts[label])
        at, ring, n = first, [], 0
        while True:
            end, line = starts[label][at]
            ring.append(line[:-1])
            n += 1
            at = end
            if at == first:
                break
        if n != len(starts[label]):
            raise SystemExit(f"piece {label}: its outline is more than one loop")
        polygons.append(np.vstack(ring))
    return polygons


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("walls", nargs="+")
    parser.add_argument("--tolerance", type=float, default=0.45, help="how far (px) a simplified border may stray")
    parser.add_argument("--folder", type=Path, default=Path("Assets/_Project/Resources/Murals"))
    args = parser.parse_args()

    for wall in args.walls:
        labels = read_labels(args.folder / f"{wall}-labels.bytes")
        h, w = labels.shape
        polygons = outlines(labels, args.tolerance)
        total, worst, points = 0.0, 0.0, 0
        out = bytearray(b"STKO" + struct.pack("<i", len(polygons)))
        for label, ring in enumerate(polygons):
            shape = Polygon(ring)
            if not shape.is_valid:
                raise SystemExit(f"{wall}: piece {label}'s outline crosses itself")
            if shape.exterior.is_ccw is False:
                raise SystemExit(f"{wall}: piece {label}'s outline runs clockwise")
            pixels = int((labels == label).sum())
            total += shape.area
            worst = max(worst, abs(shape.area - pixels) / pixels)
            triangles = mapbox_earcut.triangulate_float64(ring, np.array([len(ring)], dtype=np.uint32))
            if len(triangles) != 3 * (len(ring) - 2):
                raise SystemExit(f"{wall}: piece {label} doesn't triangulate")
            tri = triangles.reshape(-1, 3)
            # earcut's winding isn't promised; make every triangle counter-clockwise.
            a, b, c = ring[tri[:, 0]], ring[tri[:, 1]], ring[tri[:, 2]]
            cross = (b[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1]) - (b[:, 1] - a[:, 1]) * (c[:, 0] - a[:, 0])
            tri[cross < 0] = tri[cross < 0][:, ::-1]
            out += struct.pack("<i", len(ring)) + (ring / PPC).astype("<f4").tobytes()
            out += struct.pack("<i", len(tri)) + tri.astype("<u2").tobytes()
            points += len(ring)
        if abs(total - w * h) > 1e-3 * w * h:
            raise SystemExit(f"{wall}: the outlines cover {total:.0f} px², the wall {w * h}")
        (args.folder / f"{wall}-outlines.bytes").write_bytes(out)
        print(f"{wall}: {len(polygons)} outlines, {points / len(polygons):.0f} points each on average, "
              f"area within {100 * worst:.1f}% of the pixels, {len(out) // 1024} KiB")


if __name__ == "__main__":
    main()
