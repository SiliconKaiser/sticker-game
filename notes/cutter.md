# Sticker cutter

Two cutters, both without AI. **`tools/cutter/regions.py` (contour-first) is the preferred one**; `cut.py`
(edge-aware Voronoi) is the first version, kept as the baseline and as a library for `regions.py`.

## Contour-first (`regions.py`)

Pieces are shapes enclosed by the image's strongest edges, often whole objects (an elephant, a camel, a person, the
ice-cream van), of varied size.

1. **Contour map** as below, plus dark ink lines counted as contours themselves (so an outline is one ridge).
2. **Over-segment:** a watershed cuts the image into ~30,000 tiny regions whose borders lie on contour ridges; faint
   wavy lines underneath guide the borders through flat areas.
3. **Merge weakest borders first:** the two touching regions whose shared border has the lowest mean contour strength
   join, over and over. Strong outlines survive longest, so what's left is enclosed by strong edges; gaps in an
   outline are closed by the tiny regions' own borders. Rules: tiny regions merge first, nothing grows past 3× the
   average, very elongated and barely-touching merges are discouraged, bigger pieces resist growing a little. Stops at
   `--pieces` (400).

   v3 rules: nothing grows past **1.8×** the average and regions under **0.4×** merge first (`--max-size`,
   `--min-size`); a merge that would leave a neighbour completely surrounded by one piece is skipped; at the end any
   piece still under 0.3× merges away and any piece inside another joins it.
4. **Relax the cuts:** every piece shrinks to its core (3 cm in from its edge) and all cores regrow at once by
   cheapest path (crossing a contour is expensive). Cuts on contours snap back; cuts through flat areas become smooth
   curves halfway between pieces instead of staircases.
5. **Light cleanup:** smoothing, detached bits go to a neighbour, parts narrower than 1.5 cm (relaxed) are removed.
6. **Minimum contact** (`--min-contact-cm`, 4): two pieces that touch share at least 4 cm of border, so the art visibly
   runs on across it. Short contacts come from two junctions lying close together (pieces grazing at a corner).
   Crumbs of a piece across a wall corner are folded into their wall's pieces first. Then, one short contact at a
   time, it tries a straight 4 cm shared border through the contact at 12 angles and 3 widths (the pieces at its
   ends lose a sliver), and separating the two pieces there (a third piece takes the contact), each smoothed
   locally, and keeps the try that leaves no short contact nearby, splits no piece, makes the fewest thin parts and
   changes the fewest pixels. Fails if any contact is still short. On mural v1: 54 short contacts (the shortest
   4 mm), all fixed in two rounds; a few fixed spots keep a small kink.

On mural v1 (about 25 s), v3: 398 pieces, mean 640 cm² (~25 cm square), from 212 to 1,306 cm² (~14–36 cm across;
41% variation), 69% of the cut length on contours, aspect ratio mean 1.74, no piece inside another. (v2 had 79 to
1,950 cm² and a few enclosed pieces.) Weakest where the art has no clear objects (the coral reef): pieces there are
arbitrary blobs.

## Into the game (`export.py`)

1. Scale the strip to 10 px per 20 mm cell (600 px tall for 1.2 m): `local/mural/mural-v1-game.png`, 10,620 px.
2. Cut it with the wall corners as barriers:
   `tools/cutter/regions.py local/mural/mural-v1-game.png --out-dir local/cutter/v4-game --walls 2620,5070,8170`
3. Export: `tools/cutter/export.py local/mural/mural-v1-game.png local/cutter/v4-game/labels.png --walls south:262
   west:245 north:310 east:245`.
4. Outlines: `tools/cutter/outlines.py south west north east`, then `scripts/editor.sh compile`.

Per wall it writes `Resources/Murals/<wall>-image.bytes` (JPEG), `-labels.bytes` (PNG, piece per pixel; the game cuts
each sticker's texture along it) and `-cells.bytes` (owner per cell, for the core's rules). Crumbs the cutter leaves
at a corner are folded into a neighbour; a cell goes to the piece owning most of its pixels, and stray cells are moved
so every piece stays connected. The game joins pieces whose cells touch, so the export makes two pieces' cells touch
exactly when they touch in the art (rounding can make cells meet at a four-way corner; one of them then goes to the
third piece there) and fails if the two disagree. The room's size follows from the wall widths (`Room`).

`outlines.py` reads the label maps back and writes `-outlines.bytes`: every piece's outline as a smooth polygon (and
its triangles), for the game's 4 cm wooden pieces. The borders are traced along the pixel edges and split into chains
between junctions (three pieces, or the mural's edge, meeting; and the mural's corners); each chain is smoothed and
simplified once (within 0.45 px), and both pieces along it use the same points, so neighbours fit exactly and the
outlines tile the wall (it checks that). About 150 points per piece.

## Edge-aware Voronoi (`cut.py`)

`tools/cutter/cut.py` partitions a mural strip into sticker pieces without AI: an **edge-aware Voronoi** partition.
Pieces are of fairly even size, their cuts follow the image's contours where one is near, and otherwise cut through
objects along a wavy line, which gives shape and colour hints for matching neighbours.

### How it works

1. **Contour strength** (0..1): colour change in Lab per pixel after a light blur, so ink outlines and borders
   between colour areas score high and fine texture and flat areas low. Added to it: a faint, seeded field of
   **wavy fake contours** (the zero lines of smooth noise), so cuts through sky, sand or snow wiggle like a jigsaw
   instead of running straight.
2. **Edge-aware assignment:** seeds start on a jittered hex lattice at the target piece size. Each pixel goes to the
   seed it reaches most cheaply, where a step costs its length × (1 + `snap` × contour strength). Crossing a contour
   is expensive, so the cut between two seeds snaps onto an outline when one is near the midline and goes straight
   through otherwise. `snap` is the balance between following contours and cutting through objects.
3. **Relaxation:** a few rounds of moving seeds to their piece's centre and adjusting each seed's reach (an additive
   weight, as in a power diagram) towards the target area: even sizes, compact shapes.
4. **Cleanup** at full resolution: a majority filter irons small zig-zags out of the cuts; parts of a piece narrower
   than the minimum width, and detached fragments, go to the neighbour they touch most; tiny leftovers are merged.

The assignment is one Dijkstra over the pixel grid (scipy) from a virtual source linked to every seed, so a run on
the 21 m strip takes about a minute. `--walls` takes x positions (wall corners) no piece may cross.

### Defaults and results on mural v1

35 cm pieces (area = 35²), `snap` 8, waves 0.6, minimum width 6 cm, at half resolution then cleaned at full:
226 pieces, mean 1,128 cm², size variation 7.6%, aspect ratio mean 1.35 (6 pieces over 2), 43% of the cut length
on contours. `snap` 6 cuts through more and gives more even, compact pieces; `snap` 10 traces more outlines but
gives more uneven and elongated pieces.

Too convex and too even in size; superseded by `regions.py`.

## Not done yet

- Pieces don't avoid cutting through faces; cutting through objects is wanted, faces might be an exception.
