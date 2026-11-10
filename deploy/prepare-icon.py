"""Convert the owner-approved local PNG into a verified Windows ICO. No network access."""
from pathlib import Path
import os
import sys

from PIL import Image


def main() -> int:
	root = Path(__file__).resolve().parents[1]
	resources = root / "EoingZip" / "Resources"
	source = resources / "icon-source.png"
	target = resources / "icon.ico"
	if not source.is_file():
		raise FileNotFoundError(f"Approved icon source is missing: {source}")
	if resources.resolve().parent.parent != root:
		raise ValueError("Resources must remain inside this project.")
	if source.is_symlink() or target.is_symlink():
		raise ValueError("Refusing redirected icon paths.")
	with Image.open(source) as image:
		image.load()
		if image.width != image.height:
			raise ValueError("The approved app icon must be square.")
		icon = image.convert("RGBA")
		sizes = [(n, n) for n in (16, 20, 24, 32, 40, 48, 64, 128, 256)]
		temporary = target.with_name("icon.prepared.tmp")
		try:
			icon.save(temporary, format="ICO", sizes=sizes)
			with Image.open(temporary) as check:
				if check.format != "ICO":
					raise ValueError("The generated file is not an ICO.")
				actual = check.ico.sizes()
				if set(sizes) != actual:
					raise ValueError(f"Missing icon sizes: {set(sizes) - actual}")
				for size in sorted(actual):
					check.ico.getimage(size).load()
			os.replace(temporary, target)
		finally:
			if temporary.exists():
				temporary.unlink()
	print(f"ICO_OK={target}")
	print("ICO_SIZES=" + ",".join(str(s[0]) for s in sizes))
	return 0


if __name__ == "__main__":
	try:
		raise SystemExit(main())
	except Exception as error:
		print(f"ICON_PREPARATION_FAILED: {error}", file=sys.stderr)
		raise SystemExit(1)
