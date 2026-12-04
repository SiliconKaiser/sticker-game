# Mural plan

Placeholder art for the next, larger room, made with AI image models as a stopgap until an artist is contracted. The
generator is `tools/mural/mural.py` (prompts in `tools/mural/sections.toml`); outputs go to `local/mural/`.

## Room and band (proposed)

- Room about **6 × 5 m**, mural on all four walls, the **door is the one break**, so the mural is one strip of about
  **20 m** that never has to loop back on itself.
- Band **1.2 m tall, 0.4–1.6 m above the floor**: the top is at standing eye height, the bottom is reached crouching.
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

## Pipeline

1. **Style:** generate a first frame in each candidate style (`frame`), pick one. That frame is the **style anchor**
   passed as a reference to every later step.
2. **Grow the strip** to the right (`extend`): the last 40% of the strip goes on a 21:9 canvas, the rest is blank
   grey, and the model is asked to fill it. Gemini image models have no mask parameter, so the mask is applied
   afterwards: the original pixels are kept up to a **least-difference seam** that winds through the overlap where
   the model's redraw agrees best with the original, then the new image takes over. About 12 steps for 20 m.
3. **Review** every step, redo bad ones; the user checks the style choice and each section change.
4. **Touch-ups** (later): inpaint over seam artefacts (e.g. an object cut in half at a seam), the same
   keep-the-original-outside-the-area trick.
5. **Into the game:** slice the strip per wall, save as JPEG `.bytes` under `Assets/_Project/Resources/Murals/`.

## Models and cost

- Gemini API on prepaid AI Studio credits, key in `GEMINI_API_KEY`.
- Exploring with `gemini-3.1-flash-lite-image` (the cheapest): a 21:9 frame is 1584 × 672 px, ~1,600 output tokens.
  At 1.2 m that is 560 px/m, above the ~400 px/m the game samples now.
- Move to `gemini-3-pro-image` (2K/4K) only for final frames, and only if flash quality isn't enough.
- True masked outpainting (Imagen `imagen-3.0-capability-001`) is Vertex AI only, not on these credits; a fallback
  if the seams don't hold up.

## Status

- 2026-12-03: generator written; four style options made for the harbour section (`wimmel`, `bold`, `gouache`,
  `papercut`); one extend step tested on `bold` (seam clean, one boat cut in half). Waiting for the style choice.

## Open questions

- Entities come out smaller than asked (people ~1/10 of the band height). Is that dense texture good for pieces
  ~35 cm across, or should prompts push for fewer, larger things?
- The models sometimes add text (signs like "GELATO"); the prompt forbids it, touch-ups may be needed.
