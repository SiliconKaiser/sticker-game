#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.12"
# dependencies = ["google-genai", "pillow", "numpy"]
# ///
"""
Mural generator: makes a first frame, then grows a long strip to the right by outpainting with Gemini image models.

Needs GEMINI_API_KEY in the environment. Prompts are in sections.toml next to this file; the plan is in notes/mural.md.
Outputs go wherever --out says (use local/mural/, which git ignores). Every image gets a .json beside it with the
model and prompt that made it.

  tools/mural/mural.py frame  --style bold --section reef --out local/mural/style/bold.png
  tools/mural/mural.py extend --strip local/mural/strip.png --style bold --section reef --next harbour \
                              --ref local/mural/style/bold.png --out local/mural/strip-02.png
  tools/mural/mural.py sheet  local/mural/style/*.png --out local/mural/style/sheet.png
"""
import argparse
import io
import json
import sys
import tomllib
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

HERE = Path(__file__).resolve().parent
DEFAULT_MODEL = "gemini-3.1-flash-lite-image"
ASPECT = "21:9"
BLANK = (128, 128, 128)


def load_prompts() -> dict:
    with open(HERE / "sections.toml", "rb") as f:
        return tomllib.load(f)


def clean(text: str) -> str:
    return " ".join(text.split())


def scene_prompt(prompts: dict, style: str, section: str, next_section: str | None) -> str:
    parts = [prompts["common"], prompts["styles"][style], prompts["sections"][section]]
    if next_section:
        parts.append("Towards the right edge the scene gradually turns into the next section, so the two blend "
                     "naturally:\n" + prompts["sections"][next_section])
    return clean("\n".join(parts))


def generate(model: str, contents: list, size: str | None) -> Image.Image:
    from google import genai
    from google.genai import types

    image_config = types.ImageConfig(aspect_ratio=ASPECT, image_size=size) if size else types.ImageConfig(aspect_ratio=ASPECT)
    client = genai.Client()  # keep a reference: a temporary client closes before the request is sent
    response = client.models.generate_content(
        model=model,
        contents=contents,
        config=types.GenerateContentConfig(response_modalities=["IMAGE"], image_config=image_config),
    )
    images = [p.inline_data.data for p in response.candidates[0].content.parts if p.inline_data]
    if len(images) != 1:
        raise RuntimeError(f"Expected one image, got {len(images)}. Finish reason: {response.candidates[0].finish_reason}")
    usage = response.usage_metadata
    print(f"  {model}: {usage.prompt_token_count} prompt tokens, {usage.candidates_token_count} output tokens",
          file=sys.stderr)
    return Image.open(io.BytesIO(images[0])).convert("RGB")


def save(image: Image.Image, out: Path, record: dict) -> None:
    out.parent.mkdir(parents=True, exist_ok=True)
    image.save(out)
    record["size"] = list(image.size)
    out.with_suffix(".json").write_text(json.dumps(record, indent=2) + "\n")
    print(out)


def cmd_frame(args) -> None:
    prompts = load_prompts()
    prompt = scene_prompt(prompts, args.style, args.section, args.next)
    contents: list = [prompt]
    if args.ref:
        contents += ["Match the art style, line work, colouring and character scale of this reference image exactly:",
                     Image.open(args.ref)]
    for i in range(args.count):
        out = args.out if args.count == 1 else args.out.with_stem(f"{args.out.stem}-{i + 1}")
        image = generate(args.model, contents, args.size)
        save(image, out, {"command": "frame", "model": args.model, "style": args.style, "section": args.section,
                          "next": args.next, "ref": str(args.ref) if args.ref else None, "prompt": prompt})


def best_shift(reference: np.ndarray, candidate: np.ndarray, radius: int) -> tuple[int, int, float]:
    """The (dx, dy) that best lines candidate up with reference (both greyscale), and the mean difference there."""
    h, w = reference.shape
    best = (0, 0, float("inf"))
    for dy in range(-radius, radius + 1):
        for dx in range(-radius, radius + 1):
            r = reference[max(0, dy):h + min(0, dy), max(0, dx):w + min(0, dx)]
            c = candidate[max(0, -dy):h + min(0, -dy), max(0, -dx):w + min(0, -dx)]
            diff = float(np.abs(r - c).mean())
            if diff < best[2]:
                best = (dx, dy, diff)
    return best


def min_cost_seam(cost: np.ndarray) -> np.ndarray:
    """A top-to-bottom path (one column per row, moving at most one column per row) with the least total cost."""
    h, w = cost.shape
    total = cost.copy()
    for y in range(1, h):
        prev = total[y - 1]
        best = np.minimum(prev, np.minimum(np.r_[np.inf, prev[:-1]], np.r_[prev[1:], np.inf]))
        total[y] += best
    seam = np.empty(h, dtype=int)
    seam[-1] = int(np.argmin(total[-1]))
    for y in range(h - 2, -1, -1):
        x = seam[y + 1]
        lo, hi = max(0, x - 1), min(w, x + 2)
        seam[y] = lo + int(np.argmin(total[y, lo:hi]))
    return seam


def cmd_extend(args) -> None:
    prompts = load_prompts()
    strip = Image.open(args.strip).convert("RGB")
    height = strip.height
    frame_width = round(height * 21 / 9)
    keep = round(frame_width * args.keep)
    if keep > strip.width:
        raise SystemExit(f"The strip is {strip.width} px wide, narrower than the {keep} px of context needed.")

    context = strip.crop((strip.width - keep, 0, strip.width, height))
    canvas = Image.new("RGB", (frame_width, height), BLANK)
    canvas.paste(context, (0, 0))

    prompt = (
        "This image is the left part of a wide illustration; the flat grey area on the right is blank. "
        "Fill the grey area by continuing the illustration to the right, as one seamless scene: same art style, line "
        "work, colours, lighting, horizon height and character size. Objects cut off at the edge of the grey area "
        "continue naturally into it. Leave the existing left part exactly as it is. Return the whole image. "
        "What the new part shows: " + scene_prompt(prompts, args.style, args.section, args.next))
    contents: list = [prompt, canvas]
    if args.ref:
        contents += ["Style reference (match its style and character scale, not its content):", Image.open(args.ref)]

    if args.from_raw:
        result = Image.open(args.from_raw).convert("RGB").resize((frame_width, height), Image.LANCZOS)
    else:
        result = generate(args.model, contents, args.size).resize((frame_width, height), Image.LANCZOS)
        args.out.parent.mkdir(parents=True, exist_ok=True)
        result.save(args.out.with_stem(args.out.stem + "-raw"))

    # The model may move the kept part slightly: line it up before pasting.
    scale = 4
    small = (keep // scale, height // scale)
    ref_grey = np.asarray(context.convert("L").resize(small), dtype=np.float32)
    new_grey = np.asarray(result.crop((0, 0, keep, height)).convert("L").resize(small), dtype=np.float32)
    dx, dy, diff = best_shift(ref_grey, new_grey, radius=6)
    dx, dy = dx * scale, dy * scale
    print(f"  kept part moved by ({dx}, {dy}) px; mean difference after aligning {diff:.1f}/255", file=sys.stderr)
    aligned = Image.new("RGB", result.size, BLANK)
    aligned.paste(result, (-dx, -dy))

    # Keep the original up to a seam that winds through the overlap where old and new agree best, then the new image.
    overlap = min(args.overlap, keep - 2 * dx - 8)
    x0 = keep - overlap  # in frame coordinates
    old = np.asarray(context.crop((x0, 0, keep, height)), dtype=np.float32)
    new = np.asarray(aligned.crop((x0, 0, keep, height)), dtype=np.float32)
    seam = min_cost_seam(np.abs(old - new).sum(axis=2))
    cols = np.arange(frame_width)[None, :]
    take_new = (cols >= (x0 + seam)[:, None]).astype(np.float32)
    # A few pixels of softening so the cut isn't a hard line.
    soft = np.array(Image.fromarray((take_new * 255).astype(np.uint8)).filter(ImageFilter.BoxBlur(2)))
    soft[:, :x0] = 0
    grown = Image.new("RGB", (strip.width + frame_width - keep, height))
    grown.paste(strip, (0, 0))
    left = strip.width - keep
    frame_old = np.asarray(grown.crop((left, 0, left + frame_width, height)), dtype=np.float32)
    frame_new = np.asarray(aligned, dtype=np.float32)
    w = soft.astype(np.float32)[:, :, None] / 255
    grown.paste(Image.fromarray((frame_old * (1 - w) + frame_new * w).round().astype(np.uint8)), (left, 0))
    seam_diff = float(np.abs(old - new).sum(axis=2)[np.arange(height), seam].mean() / 3)
    print(f"  seam: mean difference along the cut {seam_diff:.1f}/255", file=sys.stderr)

    save(grown, args.out, {"command": "extend", "model": args.model, "strip": str(args.strip), "keep": args.keep,
                           "overlap": overlap, "seam_diff": seam_diff, "style": args.style, "section": args.section, "next": args.next,
                           "ref": str(args.ref) if args.ref else None, "shift": [dx, dy], "diff": diff,
                           "prompt": prompt})


def cmd_sheet(args) -> None:
    images = [Image.open(p).convert("RGB") for p in args.images]
    width = max(i.width for i in images)
    label = 28
    sheet = Image.new("RGB", (width, sum(i.height + label for i in images)), (255, 255, 255))
    draw = ImageDraw.Draw(sheet)
    y = 0
    for path, image in zip(args.images, images):
        draw.text((8, y + 6), Path(path).stem, fill=(0, 0, 0))
        sheet.paste(image, (0, y + label))
        y += image.height + label
    args.out.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(args.out)
    print(args.out)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(required=True)

    def scene(p):
        p.add_argument("--style", required=True)
        p.add_argument("--section", required=True)
        p.add_argument("--next", help="the section this one blends into at its right edge")
        p.add_argument("--ref", type=Path, help="style anchor image")
        p.add_argument("--model", default=DEFAULT_MODEL)
        p.add_argument("--size", help="1K, 2K or 4K (models that support it)")
        p.add_argument("--out", type=Path, required=True)

    frame = sub.add_parser("frame", help="a first frame")
    scene(frame)
    frame.add_argument("--count", type=int, default=1)
    frame.set_defaults(run=cmd_frame)

    extend = sub.add_parser("extend", help="grow a strip to the right")
    scene(extend)
    extend.add_argument("--strip", type=Path, required=True)
    extend.add_argument("--keep", type=float, default=0.4, help="share of the frame given as context")
    extend.add_argument("--overlap", type=int, default=240, help="width in px of the band the seam may wind through")
    extend.add_argument("--from-raw", type=Path, help="reuse a saved -raw.png instead of calling the model")
    extend.set_defaults(run=cmd_extend)

    sheet = sub.add_parser("sheet", help="stack images into one contact sheet")
    sheet.add_argument("images", nargs="+")
    sheet.add_argument("--out", type=Path, required=True)
    sheet.set_defaults(run=cmd_sheet)

    args = parser.parse_args()
    args.run(args)


if __name__ == "__main__":
    main()
