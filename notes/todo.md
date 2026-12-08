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
- **Teach the controls and features in play** (Fabian to improve the tutorialization): players need to learn
  dropping (right click / X), inspecting (Shift / Y), rotating, taking misplaced pieces off the wall, and that
  pieces can only leave the hand by dropping or onto the wall.
- **Power-ups** (ideas only):
  - **Spread out:** clicking the ground pushes the pieces near the cursor apart, so overlapping pieces on the floor
    are easier to see.
  - **Show the last pieces:** once the mural is 95% complete, the player can get every remaining piece highlighted
    wherever it lies in the room.
  - **Solve the held piece:** place it immediately, or show where it belongs (highlight the spot, or a smoke trail
    from the piece to its spot). Could also allow anchoring it even with no solved piece next to it (normally the
    correct spot only counts next to an already solved piece).

## From the playtest with James (December 2026)

The full notes are in Fabian's playtest write-up. These are the points to act on or decide.

### Bugs

- **Light bleeds into the room** through the corners and edges (screenshots to come).
- **A loose piece clipped into a drop cloth** on the floor.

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

### Placing and joining

- **Clear a blocked spot automatically:** placing into it moves the blocking misplaced stickers into the hand stack
  (onto the floor when the hand is full). Undecided: what to do when correctly placed pieces block too, since they
  can't move.

### Room

- **Rounded room corners** (dropped for now as too complex; the corner rails make the pictures meet flush instead):
  so the mural reads as one continuous picture. Would need pieces that sit on the curve; see "Groups around
  corners" in the GDD's decisions.
- **Telling correct from misplaced head-on:** only the white edges tell them apart, and they show at an angle. If
  that isn't enough, a small bevel on the front edge would show a thin white rim straight on (but grooves between
  placed pieces until the section is finished).
- **Furniture keeps about 1.5 m clear of the walls** (full game): blocking objects like the table should leave room
  to strafe along a wall while looking at it. Today the table is close enough that Fabian bumps into it.

### Requests and ideas

- **More (or unlimited) hand slots:** James wished for infinite slots. Weigh against "Hold slots as an upgrade" in
  the GDD's ideas.
- **Saving the game** (Fabian wants it, December 2026): the room's state (every piece's place, the hand) kept between
  visits, in PlayerPrefs like the settings (the browser's storage on the web).
- **Upgrade: find a spot's piece.** Click a spot on the wall and the game highlights the piece that belongs there,
  wherever it lies in the room.
- **A better sound for taking a piece off the wall.** It still plays `peel` (a gaffer tape being pulled off, see
  `audio.md`), from when the pieces were stickers; the pieces are wooden slabs now.
- **Web frame rate** wasn't smooth on a slow computer (itch.io build). Not urgent.

## Later

- **Holes in the mural when making art.** Export a template of the room's walls (unrolled, to scale) with windows,
  doors, furniture zones and corners marked, to paint or generate the mural on.
- **Steady aim at steep angles** while holding a sticker near a wall (slow the look so the aim point moves at a steady
  speed on the wall).
- **Pre-stuck top and bottom rows** as anchors and a sense of scale, with a shorter mural band.
