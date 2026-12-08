# Sticker cutter

Three cutters. **`tools/cutter/semantic.py` (object-aware) is the one in use.** It cuts around the objects that
SAM 2 (Meta's Segment Anything 2, an image segmentation model) finds in the mural. `regions.py` (contour-first, no AI)
was the cutter before it and is still a library for it (and a fallback that needs no model); `cut.py` (edge-aware
Voronoi) is the first version and a library for both.

## Object-aware (`segment.py` + `semantic.py`)

Why: outline-only pieces make it hard to see what matches what, and cutting at random looks arbitrary. Pieces here
are built around the art's objects, in three kinds, so every cut has a reason a player can sense:

- **Object with its surroundings** (most pieces): an object sits whole in the middle of its piece with the water,
  sand or sky around it. Most objects in the mural are smaller than a piece, so this is the common case; every piece
  then has something to remember it by.
- **Half an object:** a distinctive object (the submarine, the ice-cream van, the octopus cave) cut in two, each half
  in a piece of its own: "I've seen the other half of that." Cut between the object's own parts where SAM found them,
  else by a wavy line at the golden ratio.
- **Silhouette:** a compact object cut along its own outline: "so that's what it was."
- **Background** pieces fill the open areas between objects (open sea, sky, sand).

And no **leftover dough**: background pieces that look like what's left after stamping out cookies (wrapping around a
cut-out object, holes, most of their edge borrowed from silhouettes) are checked for and fixed.

### Steps

1. **Segment** (`segment.py`, once per mural, ~30 min on the CPU; the masks are tracked in `tools/cutter/masks/`, 260 KB, so re-cutting needs no SAM): SAM 2's
   automatic mask generator over overlapping 600×600 tiles. It finds objects and their parts at several levels of
   detail without being told what they are. Masks cut off by a tile's inner edge are dropped (the next tile sees the
   object whole); duplicates are kept once.
2. **Things** (`semantic.py` from here on, ~1 min): masks from 0.12× to 4× the average piece with SAM's predicted IoU ≥
   0.75 and solidity ≥ 0.45, largest first, so a whole camel wins over its saddle; overlaps go to the one chosen first.
   Masks from 0.02× to 0.12× (a fish, a child) aren't pieces but are never cut through: each ends up whole in one piece.
   Things are split at the wall corners.
3. **Too big:** things over `--split-above` (1.6×) are cut in two recursively by the **golden cut**: a wavy line across
   the long axis (PCA), 1-D noise of about 6% of the width, at the 38.2% area quantile, so the split is 38/62 exactly
   whatever the shape. Of 24 tries (axis turned up to ±15°, either end, other waves) it keeps the shortest cut that
   leaves both sides whole and not too thin.
4. **Halves:** the `--halves` share (30%) of things from `--halve-min` (0.3×) up with solidity ≥ 0.6, the most
   distinctive first (colour variety), are cut in two: between two of the thing's own parts (a SAM mask inside it
   taking 25-75% of it, both sides whole) if there is one, else by the golden cut.
5. **Silhouettes:** the `--silhouettes` share (50%) of the whole things from `--silhouette-min` (0.4×) up, most
   compact first, keep their outline as the cut.
6. **Sharing out the background:** every other thing grows into the background around it, alongside background seeds
   placed where no thing is near: one Dijkstra over the pixel grid from all seeds (`cut.py`'s method; crossing a
   contour is expensive, so cuts snap to the art's lines; faint wavy lines guide cuts through flat areas), with a few
   rounds of evening out sizes. Things close together grow as one piece (a group of children), but two halves of one
   thing never do.
7. **No dough:** a piece with solidity < 0.7, a hole, or more than half its edge on silhouettes makes the silhouette it
   wraps around grow instead, and step 6 runs again (up to 4 passes). Remaining dough pieces of 0.8× or more get a
   golden cut.
8. **Cleanup and the game's rules:** smoothing; parts narrower than 2.5 cm (more than a 2 cm cell) and detached bits
   go to a neighbour; tiny pieces merge; no piece inside another; touching pieces share at least 6 cm of border
   (`regions.py`'s fix; more than its 4 cm so the contact survives rounding to cells). A piece touches the band's
   top or bottom edge for at least 10 cm (`--min-edge-cm`) or not at all, since it carries that stretch of the
   band's frame in the game: where it touches for less, the part of it reaching the edge (a thin neck, or else a
   rounded bite, bigger each round) goes to its neighbours along the edge. These steps repeat after step 9 if fitting
   the cells made a short contact again.
9. **Fit the cells:** it runs `export.py`'s cell grid itself, and where the cells can't follow the art (a sliver about a
   cell wide squeezed between other pieces, so two pieces touch in the pixels but not in the cells, or the other way
   round) it smooths the cut there (a majority filter, a little wider each round) until `export.py` will accept it.
10. **No slivers:** a part of a piece under 1 cm wide and over 1 cm long goes to a neighbour after every round of 8–9,
   and the cut stops with an error if one is left. Region growing can send a tendril a pixel wide along a cheap path
   into a neighbour's ground; doubled to full size, it was a 2 px sliver, which the outline kept as a long spike (the
   neighbour got the matching slot). Step 8 used to keep any thin part smaller than a rounded-off corner, however long
   it was; now only short ones count as corners (`cut.py`'s `thin_parts`).

Outputs in `--out-dir`: `outlines.png` (the cuts on the mural), `check.png` (by kind: green silhouettes, yellow
objects with surroundings, blue halves, red pieces still flagged as dough), `labels.png`, `stats.json`.

On mural v1 (~5 min, after the 30 min segmentation): 2,096 SAM masks, 382 things; 395 pieces (the contour-first cut
had 398), mean 645 cm², from 180 to 1,740 cm². 263 objects with their surroundings, 80 pieces with half an object (34
objects cut in two, 2 of them between their own parts: the submarine, the ice-cream van, the treehouse, the jeep, the
lighthouse harbour, cabins, a camel...), 9 silhouettes, 43 background pieces; 19 pieces still flagged as dough (around
the viaduct and the jungle temple, mostly).

### Commands

```bash
tools/cutter/setup_sam.sh                       # once: SAM 2 in local/seg/venv, weights in ~/.cache/sam2
local/seg/venv/bin/python tools/cutter/segment.py local/mural/mural-v1-game.png --out tools/cutter/masks/mural-v1.npz
tools/cutter/semantic.py local/mural/mural-v1-game.png tools/cutter/masks/mural-v1.npz --out-dir local/cutter/semantic \
    --walls 2620,5070,8170
tools/cutter/export.py local/mural/mural-v1-game.png local/cutter/semantic/labels.png \
    --walls south:262 west:245 north:310 east:245
tools/cutter/outlines.py south west north east && scripts/editor.sh compile
```

Try settings on one wall first (a crop of the strip, segmented alone: ~7 minutes) before running the whole mural.

### Not done yet

- The game doesn't know which pieces are halves of the same object, so it can't scatter them far apart.
- Only 9 silhouettes survive: most objects are smaller than a piece, and silhouettes that leave dough grow instead.
- SAM sometimes takes something odd for an object (a fishing net as a triangle, a patch of open sea); such things can
  become halves or silhouettes with odd edges.
- The sky is cut into tall strips, one above each object below it.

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
2. Cut it with the wall corners as barriers (see "Object-aware" above for segmenting first):
   `tools/cutter/semantic.py local/mural/mural-v1-game.png tools/cutter/masks/mural-v1.npz --out-dir local/cutter/semantic
   --walls 2620,5070,8170`
3. Export: `tools/cutter/export.py local/mural/mural-v1-game.png local/cutter/semantic/labels.png --walls south:262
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
