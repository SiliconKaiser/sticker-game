# Mural plan

Placeholder art for the next, larger room, made with AI image models as a stopgap until an artist is contracted. The
generator is `tools/mural/mural.py` (prompts in `tools/mural/sections.toml`); outputs go to `local/mural/`.

## Room and band

- Room **6.3 × 5.0 m** (in the game since mural v1), mural on all four walls, the **door is the one break**, so the
  mural is one strip that never has to loop back on itself: south wall from the door (5.24 m), west (4.9 m), north
  (6.2 m), east (4.9 m), 21.24 m in all.
- Band **1.2 m tall, 0.75–1.95 m above the floor** in a 2.7 m tall room: centred on the wall (1.35 m), 20 cm below
  standing eye height (1.55 m), so the whole band is in view standing a step back.
- Mural area ~24 m² against ~22–25 m² of free floor, so loose stickers can mostly lie flat.

## Look

- **One style family** for the whole strip: a dense picture-book scene, every part busy, many characters and objects
  of fairly even size, little empty background, no text.
- **A shared horizon**: sky in the top fifth everywhere, ground, water or seabed below, so every piece hints which way
  is up and roughly how high it belongs.
- **Sections ("biomes")** change subject and palette, keep the style and horizon. Order along the strip:
  1. Coral reef (teal, turquoise, coral pink)
  2. Beach and harbour (sand, sea blue, coral red)
  3. Jungle (greens with bright accents)
  4. Desert market town (ochre, orange, terracotta)
  5. Snowy mountains at night (deep blue, violet, warm lights)

  Each change happens over about half a metre, partway along a wall, prompted with both sections.

## Pipeline (what worked)

1. **Style:** first frames in each candidate style with `frame` (the cheap model is fine here); **bold** was chosen.
   The reef first frame is the **style anchor** (`--ref`) for every later step. Don't use an anchor whose content
   matches the section being drawn: the model copies it (a second lighthouse appeared).
2. **Grow the strip** with `extend` on **`gemini-3-pro-image` at 1K**. The strip's last 160 px are trimmed (the
   model's outermost pixels are weakest, sometimes a panel border), the next 40% of a 21:9 frame is context, the rest
   is flat grey. The original pixels are kept up to a **least-difference seam** through the overlap, then the new
   image takes over.
3. **Give each step its own `--extra` list** of things to show. With only the section prompt, consecutive steps
   repeat the same motifs almost like tiles, which is bad for a jigsaw.
4. **Repair** a bad stretch with `patch`: blank a full-height band, let the model redraw it, cut back in along
   least-difference seams on both sides.

What didn't work: `gemini-3.1-flash-lite-image` and `gemini-3.1-flash-image` for extending. They keep the left part
but usually start a separate picture at the grey area's edge (a hard vertical seam with a different horizon). Grey,
blurred-mirror and smeared placeholders were all tried: mirrored content gets copied, and blur inside the kept part
gets copied as blur.

## Mural v1 (2026-12-03)

`local/mural/mural-v1.png` (git-ignored; copies in `local/screenshots/mural/`): **11,897 × 672 px, about 21.2 m at
560 px/m** for a 1.2 m band. 1 first frame + 13 extend steps + 1 patch. Sections: reef → beach/harbour → jungle →
desert market → snowy mountains at night. Each step's prompt and settings are in the `.json` beside its image.

Step contents (`--extra`), for redoing: jungle 1 temple ruin, waterfall, bathing elephants, crocodiles; jungle 2 rope
swing, gorillas, sloth, leopard, jeep, painter; jungle→desert oasis; desert market, caravan, potter, kites, balloon;
desert fort, sandboarding, fennec foxes, tortoise, telescope; desert→mountains sunset to night; mountains 1 skating
pond, snowman, viaduct train; mountains 2 observatory, northern lights, husky sled; mountains 3 frozen waterfall, ice
climbers, cabin, snow plough.

Known flaws, left as is for a proof of concept: two moons in the night section, garbled lettering on an ice-cream
van, the day-to-night change happens within about a metre.

## Models and cost

- Gemini API on prepaid AI Studio credits, key in `GEMINI_API_KEY`.
- `gemini-3.1-flash-lite-image` (~$0.034 per 1K image) for style exploration; `gemini-3-pro-image` at 1K (~$0.13) for
  extending and patching. A 21:9 frame is ~1584 × 672 px; at 1.2 m that is 560 px/m, above the ~400 px/m the game
  samples now.
- True masked outpainting (Imagen `imagen-3.0-capability-001`) is Vertex AI only, not on these credits.
- v1 took about 30 calls in all, roughly $3.

## Open questions

- Entities come out smaller than asked (people ~1/10 of the band height, ~12 cm on the wall). Kept for now; judge in
  game whether pieces ~35 cm across read well.

## Edits to mural v1 (2026-12-05)

One sun and one moon only: the beach's left sun (and its glint on the sea) and the night's second moon were painted
out, and the desert's sunset (sun and glow) became a plain day-to-night sky. Done on `mural-v1-game.png` (the original
is kept as `mural-v1-game-before-sky-fix.png`), then exported with the v3-game labels, so the pieces didn't change.
