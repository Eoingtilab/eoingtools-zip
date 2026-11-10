"""Creates the package logo from the approved app icon.

The Windows package manifest needs a square PNG logo. The approved source is
Resources/icon-source.png. This script produces logo.png (and the square tile
sizes) without touching the original.
"""
from pathlib import Path
import sys

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "EoingZip" / "Resources" / "icon-source.png"
TARGET = ROOT / "deploy" / "logo.png"


def main() -> int:
    if not SOURCE.is_file():
        print(f"ICON_SOURCE_MISSING={SOURCE}")
        return 1

    with Image.open(SOURCE) as image:
        image.load()
        rgba = image.convert("RGBA")

        # The app icon is square, but a centered square crop keeps the manifest
        # happy even if a future source is not.
        side = min(rgba.size)
        left = (rgba.width - side) // 2
        top = (rgba.height - side) // 2
        square = rgba.crop((left, top, left + side, top + side))

        square.save(TARGET, format="PNG")

        for size in (44, 71, 150, 310):
            tile = square.resize((size, size), Image.LANCZOS)
            tile.save(TARGET.with_name(f"logo-{size}.png"), format="PNG")

    print(f"LOGO_OK={TARGET}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as error:
        print(f"LOGO_PREPARATION_FAILED: {error}", file=sys.stderr)
        sys.exit(1)
