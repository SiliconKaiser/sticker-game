# To do and ideas

Ideas and later work that aren't in the GDD yet. Move an item into `gdd.md` once it's decided.

## Ideas

- **Finished sections grant abilities.** A section's picture shows the thing it grants, and finishing the section
  makes it real, as if it steps out of the mural. Examples: a section showing a box gives a real box you can push
  around and climb on to reach high stickers; a section showing someone drinking a potion gives a flask you can pick
  up and drink for a temporary boon. Fits with the idea of one extra-tall section that needs a powerup (stilts, or a
  box you move around), kept to one section so few pieces are unusable early. Keep the pieces of a gated section out
  of the main area until it's unlocked, so they don't clutter the room early.

- **Difficulty settings** (if there ever is one):
  - A variable **snap radius**: larger means you can be farther from the correct position and still snap into it.
  - **Continuous rotation** instead of 90° steps: harder to tell the true orientation. The snap would then also
    need a tolerance on the angle (how far off the true direction still counts).
  - **More pieces pre-solved** at the start (more anchors).
- **Thick pieces instead of paper stickers:** pieces as actual thick pieces of something, e.g. wood, or glass. Thick
  pieces would pile up on the floor into heaps instead of lying flat. To think through: how a thick piece goes on the
  wall (it no longer sticks, peels or curls like a sticker, so misplaced pieces need another tell), whether glass
  stays readable (art seen through or behind glass), and what it means for the game's sticker theme.
- **Power-ups** (ideas only):
  - **Spread out:** clicking the ground pushes the pieces near the cursor apart, so overlapping pieces on the floor
    are easier to see.
  - **Solve the held piece:** place it immediately, or show where it belongs (highlight the spot, or a smoke trail
    from the piece to its spot). Could also allow anchoring it even with no solved piece next to it (normally the
    correct spot only counts next to an already solved piece).

## From the playtest with James (December 2026)

The full notes are in Fabian's playtest write-up. These are the points to act on or decide.

### Bugs

- **Light bleeds into the room** through the corners and edges (screenshots to come).
- **A loose piece clipped into a drop cloth** on the floor.
- **Two pieces didn't join although they looked correct** (screenshot to come). Maybe their shared border is too
  short (see the cutter item below).

### Mural art

- **Make every section very distinctive**, so one piece alone shows where it belongs. Apart from snow, the mural looks
  alike (especially beach and desert), which makes starting daunting. Snow works: its pieces stand out.
- **Give sections their own sky** (e.g. thick clouds in one, rain in another). The sky is the same light blue
  everywhere except over the snow, so a player can't trust a color to belong to one place.
- **Group the foxes in one area**, and fewer of them: they're spread over several regions.
- **Tell stories in the pictures** (cf. Bosch's *The Garden of Earthly Delights*).
- **A patterned border along the mural's top and bottom edges**, so a held edge piece clearly reads as one.

### Cutting

- **Cut through objects rather than along their outlines.** Matching two outlines rarely happens in play; two halves
  of a fox are easy to match.
- **A minimum length for shared borders**, so neighbors never touch along only a short stretch.

### Placing and joining

- **Clear a blocked spot automatically:** placing into it moves the blocking misplaced stickers into the hand stack
  (onto the floor when the hand is full). Undecided: what to do when correctly placed pieces block too, since they
  can't move.

### Room

- **Rounded room corners** instead of square ones (Fabian wants this too), so the mural reads as one big continuous
  picture instead of ending at each wall's edge. Needs pieces that can sit on the curve, so the band would run
  across the corners rather than being four separate walls (today no piece crosses a corner); see also "Groups
  around corners" in the GDD's decisions.
- **The dado rail blocks placing pieces** where it sits. Maybe acceptable.

### Requests and ideas

- **More (or unlimited) hand slots:** James wished for infinite slots. Weigh against "Hold slots as an upgrade" in
  the GDD's ideas.
- **Saving the game.**
- **Upgrade: find a spot's piece.** Click a spot on the wall and the game highlights the piece that belongs there,
  wherever it lies in the room.
- **Web frame rate** wasn't smooth on a slow computer (itch.io build). Not urgent.

## Later

- **Holes in the mural when making art.** Export a template of the room's walls (unrolled, to scale) with windows,
  doors, furniture zones and corners marked, to paint or generate the mural on.
- **Steady aim at steep angles** while holding a sticker near a wall (slow the look so the aim point moves at a steady
  speed on the wall).
- **Pre-stuck top and bottom rows** as anchors and a sense of scale, with a shorter mural band.
