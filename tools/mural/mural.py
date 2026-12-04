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
  tools/mural/mural.py extend --strip local/mural/strip-01.png --style bold --section jungle --size 1K \
                              --ref local/mural/anchor.png --extra "a temple ruin, a waterfall" --out local/mural/strip-02.png
  tools/mural/mural.py patch  --strip local/mural/strip-13.png --x0 1760 --x1 2240 --out local/mural/patched.png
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
DEFAULT_MODEL = "gemini-3-pro-image"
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
        contents += ["Match the art style, line work, colouring and character scale of this reference image exactly (its style, not its content):",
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


def placeholder_canvas(context: Image.Image, width: int, blur: float, fade: int) -> Image.Image:
    """
    The context, sharp, on the left. Right of it, a placeholder with no objects the model could copy: the context's
    last column smeared sideways, fading over `fade` px into each row's average colour, all blurred. It shows where
    sky, water and ground go, and the smear means there's no hard line for the model to read as a panel edge.
    """
    c = np.asarray(context, dtype=np.float32)
    h, keep = c.shape[:2]
    rows = c[:, -200:].mean(axis=1, keepdims=True)  # (h, 1, 3)
    edge = c[:, -4:].mean(axis=1, keepdims=True)
    t = np.clip(np.arange(width - keep) / fade, 0, 1)[None, :, None]
    right = edge * (1 - t) + rows * t
    right = np.asarray(Image.fromarray(right.round().astype(np.uint8)).filter(ImageFilter.GaussianBlur(blur / 3)))
    canvas = np.concatenate([c.round().astype(np.uint8), right], axis=1)
    return Image.fromarray(canvas)


def edge_jump(image: Image.Image, x: int) -> float:
    """How much sharper the change between columns x-1 and x is than the column-to-column changes around it."""
    a = np.asarray(image.convert("L"), dtype=np.float32)
    steps = np.abs(np.diff(a[:, x - 60:x + 60], axis=1)).mean(axis=0)
    return float(steps[59] / max(1e-3, np.median(steps)))


def cmd_extend(args) -> None:
    prompts = load_prompts()
    strip = Image.open(args.strip).convert("RGB")
    if args.trim:
        # The model's outermost pixels are its weakest (it sometimes draws a panel border there): drop them.
        strip = strip.crop((0, 0, strip.width - args.trim, strip.height))
    height = strip.height
    frame_width = round(height * 21 / 9)
    keep = round(frame_width * args.keep)
    if keep > strip.width:
        raise SystemExit(f"The strip is {strip.width} px wide, narrower than the {keep} px of context needed.")

    context = strip.crop((strip.width - keep, 0, strip.width, height))
    if args.placeholder == "grey":
        canvas = Image.new("RGB", (frame_width, height), BLANK)
        canvas.paste(context, (0, 0))
        blank = "the flat grey area on the right is blank"
    else:
        canvas = placeholder_canvas(context, frame_width, args.blur, args.fade)
        blank = "the blurry area on the right is only a placeholder showing roughly where sky, water and ground go"

    prompt = (
        f"This image is the left part of a wide illustration; {blank}. Fill it by continuing the illustration to the "
        "right, as one seamless scene: same art style, line work, colours, lighting, horizon height and character "
        "size, with no border, gap or panel edge. Objects cut off at the edge continue naturally into the new part. "
        "Leave the existing left part exactly as it is. Return the whole image. "
        "Bring in new characters, animals and activities instead of repeating ones already in the left part. "
        "What the new part shows: " + scene_prompt(prompts, args.style, args.section, args.next)
        + (f" Things to show in the new part specifically: {args.extra}" if args.extra else ""))
    contents: list = [prompt, canvas]
    if args.ref_tail:
        tail = strip.crop((max(0, strip.width - frame_width), 0, strip.width, height))
        contents += ["For context, this is the end of the illustration so far, which the left part of the first image "
                     "is cut from. Continue this scene; don't repeat what is already in it:", tail]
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
    # Shift by (-dx, -dy), filling what that uncovers with the nearest edge pixels (not blank).
    r = np.asarray(result)
    ys = np.clip(np.arange(r.shape[0]) + dy, 0, r.shape[0] - 1)
    xs = np.clip(np.arange(r.shape[1]) + dx, 0, r.shape[1] - 1)
    aligned = Image.fromarray(r[ys][:, xs])
    jump = edge_jump(aligned, keep)
    print(f"  edge where the new part starts: {jump:.1f}x the usual column change"
          + ("  <-- looks like a hard edge" if jump > 1.6 else ""), file=sys.stderr)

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
                           "overlap": overlap, "seam_diff": seam_diff, "edge_jump": jump, "extra": args.extra, "trim": args.trim, "placeholder": args.placeholder, "ref_tail": args.ref_tail, "blur": args.blur, "fade": args.fade, "style": args.style, "section": args.section, "next": args.next,
                           "ref": str(args.ref) if args.ref else None, "shift": [dx, dy], "diff": diff,
                           "prompt": prompt})


def cmd_patch(args) -> None:
    """Redraw a full-height band of the strip so its two sides join, e.g. to repair a bad seam."""
    strip = Image.open(args.strip).convert("RGB")
    height = strip.height
    frame_width = round(height * 21 / 9)
    if args.x1 - args.x0 + 2 * args.margin > frame_width:
        raise SystemExit("The band plus its margins must fit in one frame.")
    left = min(max(0, (args.x0 + args.x1) // 2 - frame_width // 2), strip.width - frame_width)
    window = strip.crop((left, 0, left + frame_width, height))
    b0, b1 = args.x0 - left, args.x1 - left
    canvas = window.copy()
    canvas.paste(Image.new("RGB", (b1 - b0, height), BLANK), (b0, 0))

    prompt = (
        "This is part of a wide illustration with a flat grey vertical band in it. Fill the grey band so the parts on "
        "its left and right join into one seamless, continuous scene: same art style, line work, colours, lighting, "
        "horizon height and character size, with no border or panel edge. Objects cut off at the band's edges "
        "continue naturally into it. Leave everything outside the band exactly as it is. Return the whole image. "
        + (f"What the band shows: {args.extra}" if args.extra else ""))
    if args.from_raw:
        result = Image.open(args.from_raw).convert("RGB").resize((frame_width, height), Image.LANCZOS)
    else:
        result = generate(args.model, [prompt, canvas], args.size).resize((frame_width, height), Image.LANCZOS)
        args.out.parent.mkdir(parents=True, exist_ok=True)
        result.save(args.out.with_stem(args.out.stem + "-raw"))

    old = np.asarray(window, dtype=np.float32)
    new = np.asarray(result, dtype=np.float32)
    cost = np.abs(old - new).sum(axis=2)
    m = args.margin
    left_seam = b0 - m + min_cost_seam(cost[:, b0 - m:b0])
    right_seam = b1 + min_cost_seam(cost[:, b1:b1 + m])
    cols = np.arange(frame_width)[None, :]
    take_new = ((cols >= left_seam[:, None]) & (cols < right_seam[:, None])).astype(np.uint8) * 255
    soft = np.asarray(Image.fromarray(take_new).filter(ImageFilter.BoxBlur(2)), dtype=np.float32)[:, :, None] / 255
    merged = (old * (1 - soft) + new * soft).round().astype(np.uint8)
    out = strip.copy()
    out.paste(Image.fromarray(merged), (left, 0))
    print(f"  difference outside the band {float(np.abs(old - new)[:, :b0 - m].mean()):.1f}/255; along the seams "
          f"{float(cost[np.arange(height), left_seam].mean() / 3):.1f} and "
          f"{float(cost[np.arange(height), right_seam].mean() / 3):.1f}", file=sys.stderr)
    save(out, args.out, {"command": "patch", "model": args.model, "strip": str(args.strip), "x0": args.x0,
                         "x1": args.x1, "margin": m, "extra": args.extra, "prompt": prompt})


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
    extend.add_argument("--overlap", type=int, default=320, help="width in px of the band the seam may wind through")
    extend.add_argument("--extra", help="specific things for this step, so steps don't repeat each other")
    extend.add_argument("--trim", type=int, default=160, help="px cut off the strip's right end before growing it")
    extend.add_argument("--placeholder", choices=["grey", "smear"], default="grey")
    extend.add_argument("--ref-tail", action="store_true", help="also send the strip's last full frame as context")
    extend.add_argument("--blur", type=float, default=28, help="blur radius of the placeholder in px")
    extend.add_argument("--fade", type=int, default=120, help="px over which the smeared edge fades into the row colours")
    extend.add_argument("--from-raw", type=Path, help="reuse a saved -raw.png instead of calling the model")
    extend.set_defaults(run=cmd_extend)

    patch = sub.add_parser("patch", help="redraw a full-height band so its sides join")
    patch.add_argument("--strip", type=Path, required=True)
    patch.add_argument("--x0", type=int, required=True, help="band start, strip px")
    patch.add_argument("--x1", type=int, required=True, help="band end, strip px")
    patch.add_argument("--margin", type=int, default=120, help="px on each side the seams may wind through")
    patch.add_argument("--extra", help="what the band should show")
    patch.add_argument("--model", default="gemini-3-pro-image")
    patch.add_argument("--size", default="1K")
    patch.add_argument("--from-raw", type=Path)
    patch.add_argument("--out", type=Path, required=True)
    patch.set_defaults(run=cmd_patch)

    sheet = sub.add_parser("sheet", help="stack images into one contact sheet")
    sheet.add_argument("images", nargs="+")
    sheet.add_argument("--out", type=Path, required=True)
    sheet.set_defaults(run=cmd_sheet)

    args = parser.parse_args()
    args.run(args)


if __name__ == "__main__":
    main()
