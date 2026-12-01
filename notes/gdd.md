# Sticker Game: game design document

Source of truth for rules and numbers. Rule questions this doc doesn't answer go in
[Decisions to confirm](#decisions-to-confirm), not into code as silent guesses.

## Pitch

A cozy first-person tidy-up game. A huge, contiguous sticker mural runs along the walls of the house you're in, but
it has been cut into thousands of loose sticker pieces scattered over the floor and furniture. A few pieces still sit
on the walls as anchors. You pick pieces up, sort them by their visible properties, and stick them back where they
belong. A jigsaw where the board is the house and the box art is the pieces' properties.

No failure, no timer, no score, no pressure.

## Pieces

- **Shape:** simple sticker cut-outs (like "sticker by letter" books), not jigsaw knobs. Ideally cuts follow
  boundaries in the image; for now cuts are random (see [Cutting](#cutting)).
- **Rotation:** a piece's correct orientation is one of **4 steps (90°)**. Scattered pieces get a random step.
- **No rotational look-alikes:** a piece must never look the same in two different rotations (e.g. a single-color
  square). A square cut is acceptable only if its art breaks the symmetry. Square pieces aren't expected anyway.
- **Properties** that help the player group pieces:
  - color (pieces of one part of the mural share a color or color set)
  - texture: **matte, glossy, holographic**
  - art style (cartoon styles, styles of famous painters, ...)
  - theme (abstract, places on earth, animals, ...)
- Properties belong to regions of the mural, not to rooms. No compartmentalizing to teach properties.

## The mural

- Covers **walls only**: no ceiling, no floor. Windows and furniture against a wall are not covered and break up
  the mural.
- **Regions** (a theme/style/texture area) can blend into each other at their own borders, independent of the wall
  geometry. The mural isn't constrained by the room shape (open; see decisions).
- **Anchors:** about **5% of pieces**, spread evenly, never on an edge. Placed at load, they look exactly like
  correctly placed pieces.
- The whole house is open from the start. No progressive unlocking of rooms (it would force each room's pieces to
  live in that room).
- **Sections:** completing a section plays a small animation. A section is presumably one theme region (open).

## Placing stickers

### On the wall

- You can stick a held piece (or group) anywhere on an empty wall area, correct or not.
- **No overlaps, ever.** A sticker on the wall can't overlap another, whether misplaced or correct, in any
  combination. It must sit fully on free wall (not over a window, furniture or wall edge).
- **Correct placement** is permanent: the piece is flush with the wall and can't be removed.
- **Misplaced** pieces have **curled-up edges** (not flush), signalling they're wrong. They can be peeled off and
  moved again.

### Snap hint

While aiming a held piece/group at the wall, a snap preview shows when all of these hold:

- the crosshair is within **half a piece width** of the true position,
- the **rotation is correct**,
- the player is within **arm's reach of the wall (1.5 m)**.

Together these make sweeping the walls with a piece impractical. If the target spot is blocked by a misplaced
sticker, the preview still shows at the snapped position but **red** ("can't place here"). The same tolerance applies
to snapping onto a misplaced group (below).

### Groups

- A misplaced piece on the wall accepts **true neighbors** placed adjacent to it in the correct relative position
  and rotation: they snap together into a **group**.
- Groups form **only on the wall**.
- A group is one piece from then on: picked up, rotated, held and placed as a whole, never unsnapped. It snaps to its
  correct position all or nothing.
- A held group takes **1 hand slot**.
- **Size limit:** a piece can't join a group if the resulting shape's **circumscribed circle** would exceed a
  threshold (roughly a 10-piece group; exact value tuned in the slice).

## Player

- First person, **desktop** (keyboard + mouse).
- Holds up to **5 items** (pieces or groups) and cycles between them.
- Verbs: pick up, cycle, rotate, inspect (bring close and tilt to read texture), toss forward, set down on a surface,
  stick to the wall, peel a misplaced sticker off.

### Controls

| Input | Action |
| --- | --- |
| WASD + mouse | move, look |
| Left click | pick up from floor/surface; stick to wall; set down on a table (by context); on a misplaced sticker: peel it off (blocked when hands are full) |
| Q / E | rotate held item one 90° step |
| Scroll, Z / X, 1–5 | cycle held items (Z/X = left/right) |
| Right click (hold) | inspect: bring the held piece close; mouse tilts it |
| G | toss held item a little forward |

## Cutting

Vertical slice: **Voronoi cutting** of each image.

- Piece areas even, within **±30%** of the mean.
- Aspect ratio controlled: no skinny/tall pieces (threshold tuned in the slice).
- Reject cells that look alike under a 90° rotation; move their seed and recompute.

Later: cuts that follow contours in the image, done by an offline tool whose output (shapes + data) is committed.

## Art

AI-generated, not low-poly, not pixel art. The pipeline needs control over region shapes (inpainting/masking).
Undecided; Fabian is investigating tools.

## Vertical slice

Goal: prove the core loop and get real numbers for pacing.

- **One children's room**: gray walls, everything else colorful. Window, shelf, desk, and a bed against a wall.
- **3 images in different art styles, one per wall**, hard edges at the corners, no blending.
- About **100–150 pieces** in total, Voronoi-cut as above, ~5% anchors.
- Pieces scattered on the **floor and surfaces** (shelves, desk) only.
- Textures: one per image (matte, glossy, holographic), with lighting good enough to read them (a real lamp,
  reflections).
- Full verb set and controls above, group snapping, red blocked hint, curled misplaced edges, section-complete
  animation (one section per image).
- **No saving**; every session is a fresh scatter.
- Placeholder art.

## Decisions to confirm

- **Piece count / playtime.** Target ~4 h of play. 5,000 pieces was the first guess, but at real jigsaw pace
  (~1–2 pieces/min) 4 h is more like 300–600 pieces. Decide after the slice measures time per piece.
- **What a section is** (presumably a theme region).
- **Mural vs room shape:** does the image continue around corners, and can groups bend around a corner?
- **Art pipeline** with control over region shapes.
- Exact group circumscribed-circle threshold and aspect-ratio limit for cuts.

## Ideas for later

- **Shrink held groups** so large groups don't block the view (rejected for now).
- **Selective outline hints** on the blank wall (e.g. outlines of some target spots).
- **Hidden pieces**: under the bed, in drawers, face down. More interaction with the world.
- Contour-following cuts and more diverse sticker properties.
