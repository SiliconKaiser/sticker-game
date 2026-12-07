#!/usr/bin/env bash
# Sets up SAM 2 (Meta's Segment Anything 2) for tools/cutter/segment.py: a CPU-only Python environment in
# local/seg/venv (not tracked) and the model weights in ~/.cache/sam2 (~900 MB). Safe to re-run.
set -euo pipefail
cd "$(dirname "$0")/../.."
venv=local/seg/venv
weights="$HOME/.cache/sam2/sam2.1_hiera_large.pt"
if [ ! -x "$venv/bin/python" ]; then
    mkdir -p local/seg
    uv venv --python 3.12 "$venv"
fi
uv pip install --python "$venv/bin/python" -q torch torchvision --index-url https://download.pytorch.org/whl/cpu
SAM2_BUILD_CUDA=0 uv pip install --python "$venv/bin/python" -q \
    "git+https://github.com/facebookresearch/sam2.git" opencv-python-headless pillow numpy
if [ ! -s "$weights" ]; then
    mkdir -p "$(dirname "$weights")"
    curl -fSL -o "$weights.part" https://dl.fbaipublicfiles.com/segment_anything_2/092824/sam2.1_hiera_large.pt
    mv "$weights.part" "$weights"
fi
echo "SAM 2 ready: $venv/bin/python tools/cutter/segment.py ..."
