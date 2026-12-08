#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "pillow", "trimesh", "mapbox-earcut"]
# ///
"""
The band's frame: a straight run of Poly Haven's Ornate Mirror 01 (CC0, https://polyhaven.com/a/ornate_mirror_01),
made into a moulding that repeats without a seam, for the pieces along the band's top and bottom edges.

The mirror's left side is one profile swept straight along it, its gilding and rope in its textures (the rope is in
the normal map). This takes that profile (one slice across the side) and resamples the textures along the side into
a strip texture: across = along the profile (by arc length), along = along the side, a whole number of the rope's
repeats long, its last part blended into its first so it tiles. The normal map is turned into the strip's own
tangent frame (across, along).

Writes Assets/_Project/Resources/Frame/:
  frame-color.bytes, frame-normal.bytes, frame-arm.bytes  PNG (ARM: occlusion, roughness, metallic)
  frame-profile.bytes  STKF: the profile at game scale (see FrameArt.cs)

  python3 tools/props/fetch_polyhaven.py ornate_mirror_01 --res 2k
  tools/frame/strip.py art/polyhaven/ornate_mirror_01/ornate_mirror_01_2k.gltf
"""
import argparse
import struct
from pathlib import Path

import mapbox_earcut
import numpy as np
import trimesh
from PIL import Image

# The straight run of the mirror's left side (model metres; the side runs along y, the profile is in x/z).
RUN = (-0.34, 0.08)
SIDE_X = (-0.2433, -0.2160)   # outer edge .. inner edge (the step down to the glass)
PX_PER_M = 4000               # strip resolution, in model metres, both ways


def slice_side(mesh, y):
    """The profile at height y: ordered points from the outer back corner over the front to the inner back corner,
    each with its texture coordinate and normal (points repeat where the texture or normal jumps)."""
    v, f, uv, vn = mesh.vertices, mesh.faces, mesh.visual.uv, mesh.vertex_normals
    P = v[f]
    d = P[:, :, 1] - y
    hit = np.nonzero(~((d > 0).all(1) | (d < 0).all(1)))[0]
    segs = []
    for fi in hit:
        pts = []
        for a, b in ((0, 1), (1, 2), (2, 0)):
            da, db = d[fi, a], d[fi, b]
            if (da > 0) != (db > 0):
                t = da / (da - db)
                ia, ib = f[fi, a], f[fi, b]
                n = vn[ia] + t * (vn[ib] - vn[ia])
                pts.append((v[ia] + t * (v[ib] - v[ia]), uv[ia] + t * (uv[ib] - uv[ia]), n / np.linalg.norm(n)))
        if len(pts) != 2:
            continue
        xs = (pts[0][0][0], pts[1][0][0])
        zs = (pts[0][0][2], pts[1][0][2])
        if min(xs) < SIDE_X[0] or max(xs) > SIDE_X[1] or max(zs) < 0.001:
            continue  # off the side, or its back
        segs.append(pts)
    # Chain the segments by position, starting at the outer back corner.
    key = lambda p: (round(p[0] * 1e5), round(p[2] * 1e5))
    by_point = {}
    for i, s in enumerate(segs):
        for e in (0, 1):
            by_point.setdefault(key(s[e][0]), []).append((i, e))
    # The outer back corner: the loose end farthest out.
    loose_ends = [(segs[i][e][0][0], i, e) for pts in by_point.values() if len(pts) == 1 for i, e in pts]
    _, start, first = min(loose_ends)
    chain, used, cur, entry = [], {start}, start, first
    while True:
        a, b = segs[cur][entry], segs[cur][1 - entry]
        chain.append((a, b))
        nxt = [(i, e) for i, e in by_point.get(key(b[0]), []) if i not in used]
        if not nxt:
            # A gap (where the mirror's glass met the inner edge): bridge it to the nearest loose end within 5 mm.
            loose = [(np.linalg.norm(segs[i][e][0] - b[0]), i, e) for i in range(len(segs)) if i not in used for e in (0, 1)]
            if not loose or min(loose)[0] > 0.005:
                break
            _, i, e = min(loose)
            chain.append((b, (segs[i][e][0], b[1], b[2])))
            nxt = [(i, e)]
        cur, entry = nxt[0]
        used.add(cur)
    if len(used) != len(segs):
        raise SystemExit(f"slice at y={y}: chained {len(used)} of {len(segs)} segments (the profile isn't one line)")
    return chain


def arc(chain):
    lengths = np.array([np.linalg.norm((b[0] - a[0])[[0, 2]]) for a, b in chain])
    return np.concatenate([[0], np.cumsum(lengths)])


def sample_uv(chain, cum, s):
    """Texture coordinates at arc lengths s (and the segment each is on)."""
    k = np.clip(np.searchsorted(cum, s, side="right") - 1, 0, len(chain) - 1)
    t = np.clip((s - cum[k]) / np.maximum(cum[k + 1] - cum[k], 1e-12), 0, 1)
    ua = np.array([c[0][1] for c in chain])[k]
    ub = np.array([c[1][1] for c in chain])[k]
    return ua + (ub - ua) * t[:, None], k


def bilinear(img, uv):
    """img HxWxC float, uv Nx2 (glTF: v down from the top... trimesh flips to v up)."""
    h, w = img.shape[:2]
    x = uv[:, 0] * w - 0.5
    y = (1 - uv[:, 1]) * h - 0.5
    x0, y0 = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = (x - x0)[:, None], (y - y0)[:, None]
    def at(xx, yy):
        return img[np.clip(yy, 0, h - 1), np.clip(xx, 0, w - 1)]
    return (at(x0, y0) * (1 - fx) * (1 - fy) + at(x0 + 1, y0) * fx * (1 - fy) +
            at(x0, y0 + 1) * (1 - fx) * fy + at(x0 + 1, y0 + 1) * fx * fy)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("gltf", type=Path)
    ap.add_argument("--out", type=Path, default=Path("Assets/_Project/Resources/Frame"))
    ap.add_argument("--width", type=float, default=0.067,
                    help="the frame's width on the wall (m); it's raised on a plain base so its inner lip is as high as a "
                         "piece is thick (flush with the picture)")
    ap.add_argument("--piece", type=float, default=0.04, help="a piece's thickness (m), Room.PieceThickness")
    ap.add_argument("--repeats", type=int, default=0, help="rope repeats per tile (default: about 6 cm of model)")
    ap.add_argument("--preview", type=Path, default=None, help="also write a preview PNG of the tile here")
    args = ap.parse_args()

    mesh = list(trimesh.load(args.gltf).geometry.values())[0]
    tex = args.gltf.parent / "textures"
    stem = args.gltf.stem.removesuffix("_2k")
    def load(name, mode="RGB"):
        return np.asarray(Image.open(tex / f"{stem}_{name}_2k.jpg").convert(mode), dtype=np.float32) / 255
    color, normal, arm = load("diff"), load("nor_gl"), load("arm")

    y0 = RUN[0] + 0.01
    ref = slice_side(mesh, y0)
    cum = arc(ref)
    total = cum[-1]
    cols = int(round(total * PX_PER_M))
    s_cols = (np.arange(cols) + 0.5) / cols * total

    # The texture's rate along the side, per column: from two nearby slices.
    dy = 0.01
    uv_a, k = sample_uv(ref, cum, s_cols)
    other = slice_side(mesh, y0 + dy)
    uv_b, _ = sample_uv(other, arc(other), s_cols * arc(other)[-1] / total)
    duv_dy = (uv_b - uv_a) / dy
    ds = total / cols
    uv_n, _ = sample_uv(ref, cum, np.minimum(s_cols + ds, total))
    uv_p, _ = sample_uv(ref, cum, np.maximum(s_cols - ds, 0))
    duv_ds = (uv_n - uv_p) / np.maximum(np.minimum(s_cols + ds, total) - np.maximum(s_cols - ds, 0), 1e-9)[:, None]
    # Where the across-rate jumps (a texture seam), use the segment's own rate instead.
    seg_rate = np.array([(b[1] - a[1]) / max(np.linalg.norm((b[0] - a[0])[[0, 2]]), 1e-9) for a, b in ref])[k]
    seam = np.linalg.norm(duv_ds - seg_rate, axis=1) > 0.2 * np.linalg.norm(seg_rate, axis=1) + 1e-6
    duv_ds[seam] = seg_rate[seam]

    # The rope's repeat: autocorrelate the normal map's x along the side.
    long_rows = int((RUN[1] - y0) * PX_PER_M)
    ys = y0 + np.arange(long_rows) / PX_PER_M
    probe = []
    for y in ys:
        uv = uv_a + duv_dy * (y - y0)
        probe.append(bilinear(normal, uv)[:, 0])
    probe = np.array(probe)  # rows x cols
    sig = probe - probe.mean(0)
    best, period = -1, None
    for lag in range(int(0.003 * PX_PER_M), int(0.03 * PX_PER_M)):
        c = (sig[lag:] * sig[:-lag]).sum() / np.sqrt((sig[lag:] ** 2).sum() * (sig[:-lag] ** 2).sum())
        if c > best:
            best, period = c, lag
    # Refine: the period that best matches over many repeats (sub-pixel via the longest span).
    reps_avail = (long_rows - 1) // period
    span = reps_avail * period
    cands = []
    for p in np.arange(period - 1.5, period + 1.5, 0.05):
        lag = int(round(p * reps_avail))
        if lag >= long_rows:
            continue
        c = (sig[lag:] * sig[:-lag]).sum() / np.sqrt((sig[lag:] ** 2).sum() * (sig[:-lag] ** 2).sum())
        cands.append((c, p))
    corr, period = max(cands)
    print(f"profile {total * 1000:.1f} mm of arc, {len(ref)} segments; rope repeats every {period / PX_PER_M * 1000:.2f} mm "
          f"(correlation {corr:.2f} over {reps_avail} repeats)")

    repeats = args.repeats or max(1, int(round(0.06 * PX_PER_M / period)))
    tile_m = repeats * period / PX_PER_M
    rows = int(round(tile_m * PX_PER_M))
    blend = rows // 4
    # Rows from y0 over a tile and a blend's worth more; the last `blend` rows fade into the ones before the start
    # (which, a tile earlier, are the same rope), so row `rows` meets row 0.
    def rows_at(yv):
        out = {"color": [], "normal": [], "arm": []}
        for y in yv:
            uv = uv_a + duv_dy * (y - y0)
            out["color"].append(bilinear(color, uv))
            out["normal"].append(bilinear(normal, uv))
            out["arm"].append(bilinear(arm, uv))
        return {k: np.array(v) for k, v in out.items()}
    start = y0 + 0.002 + tile_m / rows * blend  # leave room before the start for the blend's source
    main_rows = rows_at(start + np.arange(rows) * tile_m / rows)
    before = rows_at(start - tile_m + np.arange(rows - blend, rows) * tile_m / rows)
    w = (np.arange(blend) + 0.5) / blend
    w = (w * w * (3 - 2 * w))[:, None, None]
    for name in main_rows:
        main_rows[name][rows - blend:] = main_rows[name][rows - blend:] * (1 - w) + before[name] * w

    # Normals into the strip's tangent frame: x along the profile (arc length), y along the side.
    n = main_rows["normal"] * 2 - 1
    J = np.stack([duv_ds, duv_dy], axis=2)  # cols x 2 (u, v) x 2 (s, y)
    det = np.linalg.det(J)
    ok = np.abs(det) > 1e-6 * np.abs(det).max()
    near = np.array([np.nonzero(ok)[0][np.argmin(np.abs(np.nonzero(ok)[0] - i))] for i in range(cols)])
    J = J[near]                              # columns without a texture of their own (the bridge): their neighbour's
    Jinv = np.linalg.inv(J)                  # (s, y) per (u, v)
    T = Jinv[:, :, 0]                        # surface direction of +u, in (s, y)
    B = Jinv[:, :, 1]
    T /= np.linalg.norm(T, axis=1, keepdims=True)
    B /= np.linalg.norm(B, axis=1, keepdims=True)
    ns = n[..., 0] * T[None, :, 0] + n[..., 1] * B[None, :, 0]
    ny = n[..., 0] * T[None, :, 1] + n[..., 1] * B[None, :, 1]
    nn = np.stack([ns, ny, n[..., 2]], axis=-1)
    nn /= np.linalg.norm(nn, axis=-1, keepdims=True)
    main_rows["normal"] = nn * 0.5 + 0.5

    # Profile at game scale: c = out from the band's edge, h = out from the wall. The inner edge (the step) is at c = 0.
    pts = [(a, b) for a, b in ref]
    inner_x = SIDE_X[1]
    lip = max(max(a[0][2], b[0][2]) for a, b in pts if max(a[0][0], b[0][0]) > inner_x - 0.0005)
    model_width = inner_x - min(min(a[0][0], b[0][0]) for a, b in pts)
    scale = args.width / model_width
    lift = args.piece - lip * scale
    if lift < 0:
        raise SystemExit(f"at {args.width} m wide the lip stands {-lift * 1000:.1f} mm proud of the picture: make it narrower")
    print(f"model: {model_width * 1000:.1f} mm wide, lip {lip * 1000:.1f} mm; scale {scale:.2f}: "
          f"{model_width * scale * 1000:.0f} mm wide, {(max(max(a[0][2], b[0][2]) for a, b in pts) * scale + lift) * 1000:.0f} mm deep "
          f"(on a {lift * 1000:.1f} mm base), "
          f"tile {tile_m * scale * 1000:.1f} mm ({repeats} repeats), {cols}x{rows} px")

    def game(p):
        return ((inner_x - p[0]) * scale, p[2] * scale + lift)
    seg_out = []
    for i, (a, b) in enumerate(pts):
        ca, cb = game(a[0]), game(b[0])
        # Profile normal in (c, h): the model's normal's x flips (c runs toward -x).
        na, nb = (-a[2][0], a[2][2]), (-b[2][0], b[2][2])
        seg_out.append((ca, cb, na, nb, cum[i] / total, cum[i + 1] / total))
    if lift > 1e-5:
        # The base: the outer and inner faces carried down to the wall.
        first, last = seg_out[0], seg_out[-1]
        seg_out.insert(0, ((first[0][0], 0.0), first[0], first[2], first[2], first[4], first[4]))
        seg_out.append((last[1], (last[1][0], 0.0), last[3], last[3], last[5], last[5]))
    # The cap: the profile closed along the wall (h = 0).
    outline = [seg_out[0][0]] + [s[1] for s in seg_out]
    poly = []
    for p in outline:
        if not poly or np.hypot(p[0] - poly[-1][0], p[1] - poly[-1][1]) > 1e-6:
            poly.append(p)
    if np.hypot(poly[0][0] - poly[-1][0], poly[0][1] - poly[-1][1]) < 1e-6:
        poly.pop()
    tris = mapbox_earcut.triangulate_float32(np.array(poly, np.float32), np.array([len(poly)], np.uint32))

    args.out.mkdir(parents=True, exist_ok=True)
    def save(name, a):
        img = Image.fromarray((np.clip(a, 0, 1) * 255 + 0.5).astype(np.uint8))
        img = img.transpose(Image.FLIP_TOP_BOTTOM)  # row 0 at the bottom, like Unity's textures (v up)
        path = args.out / f"frame-{name}.bytes"
        img.save(path, format="PNG", optimize=True)
        return img
    imgs = {name: save(name, main_rows[name]) for name in ("color", "normal", "arm")}
    with open(args.out / "frame-profile.bytes", "wb") as fh:
        fh.write(b"STKF")
        fh.write(struct.pack("<ff", tile_m * scale, scale))
        fh.write(struct.pack("<i", len(seg_out)))
        for ca, cb, na, nb, ua, ub in seg_out:
            fh.write(struct.pack("<10f", *ca, *cb, *na, *nb, ua, ub))
        fh.write(struct.pack("<i", len(poly)))
        for p in poly:
            fh.write(struct.pack("<ff", *p))
        fh.write(struct.pack("<i", len(tris) // 3))
        fh.write(struct.pack(f"<{len(tris)}H", *tris))
    print(f"wrote {args.out}/frame-*.bytes")
    if args.preview:
        # Three tiles end to end, each texture, to check the seam.
        strip = [np.tile(np.asarray(imgs[name]), (3, 1, 1)) for name in ("color", "normal", "arm")]
        Image.fromarray(np.concatenate(strip, axis=1)).rotate(90, expand=True).save(args.preview)


if __name__ == "__main__":
    main()
