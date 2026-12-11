"""Reuse unobscured source assets behind supported phone overlays.

The HTML extractor captures inline SVGs with their rendered backgrounds. An
overlay screenshot includes its backdrop in those crops, so the Flutter
renderer would otherwise apply the backdrop a second time.
"""

import argparse
import json
from pathlib import Path


MANIFEST = Path(__file__).resolve().parents[2] / "packages/maqtoop_ui/assets/screens.json"
BACKGROUND_SCREENS = {"C02": "C01", "C08": "C05", "R31": "R15"}


def image_slot(layer):
    return (tuple(layer["box"]), layer.get("color"), layer.get("fit"), layer.get("radius"))


def is_scrim(layer):
    return (
        layer["type"] == "rect"
        and layer["box"][2] >= 280
        and layer["box"][3] >= 450
        and layer["color"].startswith("rgba(")
    )


def restore(manifest):
    screens = {screen["id"]: screen for screen in manifest["screens"]}
    counts = {}
    for overlay_id, background_id in BACKGROUND_SCREENS.items():
        background = {}
        for layer in screens[background_id]["layers"]:
            if layer["type"] == "image":
                background.setdefault(image_slot(layer), []).append(layer["asset"])
        layers = screens[overlay_id]["layers"]
        scrim_index = next(i for i, layer in enumerate(layers) if is_scrim(layer))
        changed = 0
        for layer in layers[:scrim_index]:
            if layer["type"] != "image":
                continue
            assets = background.get(image_slot(layer), ())
            if len(assets) == 1 and assets[0] != layer["asset"]:
                layer["asset"] = assets[0]
                changed += 1
        counts[overlay_id] = changed
    return counts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", type=Path, default=MANIFEST)
    args = parser.parse_args()
    manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
    counts = restore(manifest)
    if any(counts.values()):
        args.manifest.write_text(json.dumps(manifest, ensure_ascii=False, separators=(",", ":")),
                                 encoding="utf-8")
    print(json.dumps(counts))


if __name__ == "__main__":
    main()
