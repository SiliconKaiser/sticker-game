# Sticker cutter

`tools/cutter/cut.py` partitions a mural strip into sticker pieces without AI: an **edge-aware Voronoi** partition.
Pieces are of fairly even size, their cuts follow the image's contours where one is near, and otherwise cut through
objects along a wavy line, which gives shape and colour hints for matching neighbours.

## How it works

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

## Defaults and results on mural v1

35 cm pieces (area = 35²), `snap` 8, waves 0.6, minimum width 6 cm, at half resolution then cleaned at full:
226 pieces, mean 1,128 cm², size variation 7.6%, aspect ratio mean 1.35 (6 pieces over 2), 43% of the cut length
on contours. `snap` 6 cuts through more and gives more even, compact pieces; `snap` 10 traces more outlines but
gives more uneven and elongated pieces.

## Not done yet

- **Into the game:** the game's pieces are sets of 20 mm cells, which would lose these outlines' detail. The
  label map (`labels.png`) should drive each piece's visual mask directly, with cells only for coarse occupancy.
- Pieces don't avoid cutting through faces; cutting through objects is wanted, faces might be an exception.
