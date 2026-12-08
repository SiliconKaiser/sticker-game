#!/usr/bin/env bash
# Writes the web loading screen's fonts (Assets/WebGLTemplates/Fill/TemplateData): Italianno for the title and Noto
# Serif for the rest, cut down to the characters the page shows (printable ASCII), as WOFF2, so the page loads fast.
# Needs fontTools with brotli: pip install fonttools brotli (in a venv), then run with that venv's bin on the PATH.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
fonts="${root}/Assets/_Project/Resources/Fonts"
out="${root}/Assets/WebGLTemplates/Fill/TemplateData"
mkdir -p "${out}"
for font in Italianno-Regular NotoSerif-Regular; do
  pyftsubset "${fonts}/${font}.ttf" --unicodes="U+0020-007E,U+2026" --flavor=woff2 --output-file="${out}/${font}.woff2"
done
cp "${fonts}/Italianno-OFL.txt" "${fonts}/NotoSerif-OFL.txt" "${out}/"
ls -l "${out}"
