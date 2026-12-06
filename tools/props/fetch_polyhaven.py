#!/usr/bin/env python3
"""Downloads Poly Haven (CC0) models (glTF) and textures (diffuse, normal, roughness/ARM) at a resolution into art/polyhaven/<id>/.

Usage: tools/props/fetch_polyhaven.py [--res 1k] id [id ...]
"""
import argparse, json, urllib.request
from pathlib import Path

UA = {"User-Agent": "asset-fetch"}

def get(url):
    return urllib.request.urlopen(urllib.request.Request(url, headers=UA)).read()

def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("ids", nargs="+")
    p.add_argument("--res", default="1k")
    p.add_argument("--out", type=Path, default=Path("art/polyhaven"))
    a = p.parse_args()
    for asset in a.ids:
        files = json.loads(get(f"https://api.polyhaven.com/files/{asset}"))
        out = a.out / asset
        out.mkdir(parents=True, exist_ok=True)
        if "gltf" in files and "Diffuse" not in files or "fbx" in files:  # a model
            g = files["gltf"][a.res]["gltf"]
            (out / Path(g["url"]).name).write_bytes(get(g["url"]))
            for rel, f in g.get("include", {}).items():
                (out / rel).parent.mkdir(parents=True, exist_ok=True)
                (out / rel).write_bytes(get(f["url"]))
        else:  # a texture
            for kind in ("Diffuse", "nor_gl", "Rough", "arm"):
                if kind in files:
                    f = files[kind][a.res]["jpg"]
                    (out / Path(f["url"]).name).write_bytes(get(f["url"]))
        print(asset, sum(x.stat().st_size for x in out.rglob("*") if x.is_file()) // 1024, "KB")

if __name__ == "__main__":
    main()
