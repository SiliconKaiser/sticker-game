# Quiet Restoration: game design document

(Working title was "Sticker Game"; the code and repo still use that name.)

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
  boundaries in the image (see [Cutting](#cutting)).
- **Rotation:** a piece's correct orientation is one of **4 steps (90°)**. Scattered pieces get a random step.
- **No rotational look-alikes:** a piece must never look the same in two different rotations (e.g. a single-color
  square). A square cut is acceptable only if its art breaks the symmetry. Square pieces aren't expected anyway.
- **Properties** that help the player group pieces:
  - color (pieces of one part of the mural share a color or color set)
  - art style (cartoon styles, styles of famous painters, ...)
  - theme (abstract, places on earth, animals, ...)
- Properties belong to regions of the mural, not to rooms. No compartmentalizing to teach properties.

## The mural

- Covers **walls only**: no ceiling, no floor. Windows and furniture against a wall are not covered and break up
  the mural.
- **Regions** (a theme/style/texture area) can blend into each other at their own borders, independent of the wall
  geometry. The mural isn't constrained by the room shape (open; see decisions).
- **Anchors:** about **5% of all pieces**, never on an edge. Placed at load, they look exactly like correctly placed
  pieces. **No two pre-solved pieces touch** (anchors and corners alike). They're spread to leave no big empty patch:
  each anchor goes next to the piece farthest from every pre-solved piece so far (across walls and sections), and
  every section gets at least one pre-solved piece. The level seed varies the layout a little.
- **Pre-solved corners:** the pieces in the four corners of each wall's band also start correctly placed (besides the
  anchors; 16 in the mural room). They show the mural's size and give the edges a place to start.
- The whole house is open from the start. No progressive unlocking of rooms (it would force each room's pieces to
  live in that room).
- **Sections:** completing a section plays a small animation. A section is presumably one theme region (open).

## Placing stickers

### On the wall

- You can stick a held piece (or group) anywhere on an empty wall area, correct or not, including the bare wall
  **above and below the mural band** (from just above the skirting to just below the ceiling), as a parking spot.
  Only misplaced stickers can go there, since no piece belongs there.
- **No overlaps, ever.** A sticker on the wall can't overlap another, whether misplaced or correct, in any
  combination. It must sit fully on free wall (not over a window, furniture, the skirting or a wall edge).
- **Aiming past the edge pins:** if the aim would put part of the sticker past the outer edge of the stickable area
  (a wall's end, the free wall's top or bottom), the sticker is moved back just far enough to touch that edge, so you
  can keep looking up (even at the ceiling) and still stick it at the top. Only the outer rectangle does this;
  furniture, the window and other stickers still just block.
- **Correct placement** is permanent: the piece can't be removed, and its **edges turn flat matte white**.
- **Misplaced** pieces sit against the wall just like correct ones, but their edges stay **plain wood** (as on the
  floor and in the hand); they can be taken off and moved again. Seen straight on, the two look alike; the black shows
  on the edges seen at an angle.

### Snap hint

While aiming a held piece/group at the wall, a snap preview shows when all of these hold:

- the crosshair is within **half a piece width** of the true position,
- the **rotation is correct**,
- the player is within **arm's reach of the wall (1.5 m)**,
- the piece/group would **touch a correctly placed piece** (an anchor or one placed before). A spot in open wall
  never snaps or hints, so guessing isn't rewarded; the finished part grows outward from the anchors.

Together these make sweeping the walls with a piece impractical. If the target spot is blocked by a misplaced
sticker, the preview still shows at the snapped position, **green** like any snap, and the stickers in the way **pulse
amber** (slowly, about once a second): placing knocks them off (they fall, loose). When a correctly placed piece is in
the way, the preview is **red** ("can't place here") and that piece pulses red. A snap (its own
spot, or a join), also a blocked one, makes the **outline it would share** with the pieces it snaps to **glow** green,
and those stuck pieces themselves (only the ones it would touch) **pulse green** like the blockers pulse red, so the
player sees which pieces it belongs with. The same tolerance applies to snapping onto a misplaced
group (below), and so does the blocked preview: a join spot that's in the way still shows (unless the group would be
too big).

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
- The held stack sits low in the bottom-right corner, the items below the selected one close together and
  overlapping.
- Holds up to **5 items** (pieces or groups) and cycles between them. A newly picked-up item goes on top and the one
  that was selected moves to just below it. They show as a **stack** in the bottom right:
  the selected one on top, facing the player and about twice the size of the others, the others below it in hand order, tipped well away (about
  50°) with gaps so their art still shows. Cycling turns them round the stack. The selected one stays in the stack
  while its ghost shows on the wall. Held items (the stack and inspecting) are drawn by their own **orthographic** camera, so they look the same at any
  field of view, over everything, so they never sink into a wall the player
  stands against, and lit by their own fixed light (not the room's), also while inspected, so walking round doesn't
  change their sheen; tilting one while inspecting does.
- Verbs: pick up, cycle, rotate, inspect (bring close and tilt to read texture), drop (leaves from the middle of the
  view, full size, and falls a little forward), stick to the wall, take a misplaced piece off. There's **no putting
  down** on the floor or a table: a held piece leaves the hand only by Drop or onto the wall.
- **Full hands never drop anything by themselves:** clicking a loose piece with all 5 held says no (the stack flashes
  amber). Only Drop lets one go.
- **Scattered** over the furniture and the whole floor, up to about 16 cm from the walls: each laid clear above
  whatever is already there, then physics settles them all before play starts.
- **Loose pieces are always physical:** they fall, tip and pile up, and they keep reacting: take away a piece that
  props another up and that one topples. One that leaves the room (through the floor or a wall) is brought back,
  dropping onto the floor nearby.
- **Pieces are 4 cm thick wood**, cut along their outlines: the mural on the front, wood on the edges and back.
  The wood's grain runs up the mural, as if every piece were cut from one panel of vertical planks: a piece's top and
  bottom edges show **end grain** (darker, ring arcs and pores), its left and right edges **long grain** (stripes
  along the edge), slanted edges a mix. So an edge hints at a held piece's rotation (upright or on its side, though
  not which way up). Loose pieces pile up on the floor; a dropped piece lands however the throw takes it, face down included.
- **Picking up keeps the turn you see:** a piece comes into the hand at the 90° step closest to how it looked on
  screen as it lay, so it doesn't spin round on the way up.
- The view turns up and down as far as **straight down / straight up** (±90°).
- **Controller aim** (right stick): past the dead zone (tilt below 0.125 does nothing, above 0.925 counts as full),
  r = (tilt − 0.125) / 0.8 turns the view at 105°/s × (0.05·r + 0.95·r⁵), so most of the travel aims finely and only
  near full tilt turns fast.

### Controls

| Action | Mouse and keyboard | Controller |
| --- | --- | --- |
| Move | W·A·S·D / arrow keys | left stick |
| Look | mouse | right stick |
| Pick up / Place (on the wall; on a misplaced piece: take it off) | left click | A |
| Rotate (one 90° step) | Q·E | LB·RB |
| Cycle pieces | Z·X / scroll wheel | LT·RT |
| Inspect (hold: bring it close; mouse or right stick tilts) | Shift | Y |
| Drop | right click | X |
| Pause menu | Esc / P | Start (also closes it) |
| Debug overlay (development builds only; not listed in the menu) | ` (backtick) | Back |

### HUD

- A **title screen** first: the room fades in from black while the view drifts round to the start view, and the title
  **Quiet Restoration** with its underline fades in (Italianno, the game's
  title font). After about 4.5 s a **Play** button shows in the bottom-right corner, on a soft shadow fading out of
  the corner, with a faint warm glow and underline that breathe slowly (click, Enter / Space, A or Start)
  and the screen waits for it. Any input before then skips to that point. The pause menu only appears once playing.
- The mouse pointer (title screen, pause menu) is the game's own: a gold dot in a cream ring. It's kept inside the
  window on desktop builds (browsers don't allow that).

- The **crosshair** says what a click would do, without text: a dot (nothing, including out of reach), a breathing
  ring (pick up / peel), a ring with ticks (put it here, on the wall), a green popping ring
  (snaps into place), red ring with a slash (can't go here), amber ring with a slash (hands full). The ghost on the
  wall shows where it would go.
- **Rotate hint:** while a piece is held, "Press Q or E to rotate" shows below the crosshair (with a controller: "Press
  LB or RB to rotate"; it follows whichever was used last), until the player has rotated 3 times.
- Top left: **pieces left** (not yet in their own spot), one total for the room. Finishing a section still announces
  it.
- The **pause menu** (Esc / Start; also shown at the start, with Play): **Resume**, **Settings**, **Reset** (asks
  first, then puts every piece back where it lay at the start: same seeds, so the same scatter; finished sections
  come down; the player stays put). The game is frozen and the music paused while it's open. Every menu action makes
  the same soft click. It works with the mouse, the keyboard
  (arrows, Enter, Esc back) and a controller (d-pad / left stick, A, B back, LB/RB tabs, Start resumes). The settings
  panel keeps one size whichever tab shows.
- **Settings** (saved between sessions; applied as they change):
  - Graphics: **field of view**, 50–100° (vertical), default 70°.
  - Audio: **music** and **sound effects** volume, default 60% and 80% (through the audio mixer, notes/audio.md).
  - Controls: **mouse sensitivity** and **controller sensitivity** (0.25–3×, default 1×), invert Y for each, and one
    list of the bindings with a column for each (as in the table above).
- A **debug overlay** (backtick; development builds and the Editor only, not release builds) shows frame rate, build, seeds, piece states, the player's position, and what the aim
  and placement preview are.
- **Sound effects** for every verb and outcome, and calm piano **music** (see notes/audio.md).

## Cutting

Cuts are made **offline** by `tools/cutter/regions.py` (contour-first, see `notes/cutter.md`) and committed: per wall
an image, a label map (exact piece outlines) and a cell grid (which piece owns each 20 mm cell, for the rules).

- Pieces follow the strongest outlines, often whole objects; ~400 pieces for the 21 m strip.
- Sizes vary, but within about **0.3–1.8×** the mean area (~14–36 cm across).
- No piece lies completely inside another.

## Art

AI-generated, not low-poly, not pixel art. The pipeline needs control over region shapes (inpainting/masking).
Undecided; Fabian is investigating tools.

## Vertical slice

Goal: prove the core loop and get real numbers for pacing.

- **One room, a restorer's workroom**, about 6.2 × 4.9 m (the pictures' box; the walls stand 4 cm outside it, behind
  the pieces) and 3.8 m tall: warm plaster walls, plank floor, a dark wood skirting, a painted crown moulding, the
  door in the south wall, painted a muted brick red, in an oak frame as deep as a piece, two arched
  windows above the band on the north wall (equal wall either side of and between them). A wooden work table in the
  middle of the room, its length along the room's, and two drop cloths on the floor clear of it. The table collides as
  it's drawn: pieces can end up under it, on its stretchers or leaning on its legs. The corners stay clear (no props in the way). Low afternoon sun through the windows and soft daylight fill, baked; a colour
  grade lifts saturation by a quarter. Props and textures are free Poly Haven assets (`tools/props`).
- **One mural strip** (`notes/mural.md`), 1.2 m tall at 0.75–1.95 m, running around all four walls from the door
  frame to the south-east corner, continuing around the corners; no piece crosses a corner. A **gilt frame** runs
  along the band's top and bottom edges (a slim reeded moulding with a twisted rope, ~7 cm wide, on a plain base
  so its inner lip is flush with the picture, standing ~2 cm proud of it; from Poly Haven's Ornate Mirror 01): the **pieces along those edges carry it**, each its own
  stretch, so the frame builds up as they go in and is whole, without a seam, once they're all placed; edge pieces
  stand out on the floor like a jigsaw's straight-edged pieces. At the room's corners the walls' frames meet in
  mitres. An edge piece's stretch of frame counts as part of it wherever it's stuck: no other sticker may overlap it, and it
must lie on open wall like the piece (in its own spot the room is built round it). Misplaced stickers can still go
on the free wall where the frame goes; one in the way of an edge piece's own spot is knocked off like any blocker. A 4 × 4 cm oak rail stands in every corner from floor to
  ceiling, so the pictures on two walls meet flush at its edge. The band
  itself is freshly painted, lighter and smoother than the plaster around it. Misplaced pieces can still go on the
  free wall above and below the band.
- About **400 pieces** in total, cut as above, ~5% anchors.
- Pieces scattered on the **floor and surfaces** (the floor with its drop cloths, and the table) only.
- One finish for every piece's front: matte with a slight sheen.
- Full verb set and controls above, group snapping, red blocked hint, correct pieces' edges white.
- **The ghost** (where a held item would go) is a see-through copy of its slabs; where a piece in the way hides it,
  it shows through faintly.
- **Sections:** the strip is split into 10 horizontal sections along its scenes (Octopus cave … Northern lights,
  `Levels.MuralRoom`), ~40 pieces each; a piece belongs to the section its centre is in, so section borders follow
  piece outlines, and a section may run around a corner. Each section has at least one pre-solved piece. While a section is being worked on its seams show
  (the cuts between placed pieces); when its last piece goes in, a
  golden front sweeps out from its middle with sparkles and leaves one seamless picture.
- **No saving**; every session is a fresh scatter.
- Placeholder art.

## Decisions to confirm

- **Piece count / playtime.** Target ~4 h of play. 5,000 pieces was the first guess, but at real jigsaw pace
  (~1–2 pieces/min) 4 h is more like 300–600 pieces. Decide after the slice measures time per piece.
- **Rotational look-alikes and skinny pieces:** the offline cutter doesn't check for them yet (the old in-game
  Voronoi cutter did).
- **Halves of one object** (the cutter cuts some distinctive objects in two, `notes/cutter.md`): should the scatter
  put the two halves far apart, so finding the second relies on remembering the first? The export doesn't pass the
  pairs to the game yet.
- **Groups around corners:** the image continues around corners, but a group can't bend around one.
- **Art pipeline** with control over region shapes.
- Exact group circumscribed-circle threshold.

## Ideas for later

- **Shrink held groups** so large groups don't block the view (rejected for now).
- **Selective outline hints** on the blank wall (e.g. outlines of some target spots).
- **Hidden pieces**: under the bed, in drawers, face down. More interaction with the world.
- Contour-following cuts and more diverse sticker properties.
- **Hold slots as an upgrade**: the player starts with no hold slots (one piece in hand at a time) and earns more.
- **Section hint as an upgrade**: shows which mural section a piece belongs to.
