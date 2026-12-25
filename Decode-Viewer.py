"""Read one PS2 GDE or cooked scene geometry with the corresponding local viewer."""
import argparse
import json
from pathlib import Path
import sys


def number(value):
	return int(value, 0)


def main():
	parser = argparse.ArgumentParser(description=__doc__)
	parser.add_argument("game", choices=("rac5", "rac6"))
	parser.add_argument("input", type=Path)
	parser.add_argument("output", type=Path)
	parser.add_argument("--offset", type=number)
	parser.add_argument("--size", type=number)
	parser.add_argument("--viewer", type=Path)
	args = parser.parse_args()
	if (args.offset or 0) < 0 or (args.size is not None and args.size <= 0):
		parser.error("Expected a nonnegative offset and a positive size.")
	sm = args.game == "rac5"
	name = "sm-asset-tools" if sm else "sac-asset-viewer"
	home = Path(__file__).resolve().parent
	if home.name == "net10.0" and home.parent.parent.name == "bin":
		home = home.parents[2]
	viewer = args.viewer or home.parent / name
	if not (viewer / ("models.py" if sm else "cooked.py")).is_file():
		parser.error("Specify the local decoder folder with --viewer.")
	sys.path.insert(0, str(viewer.resolve()))
	if sm:
		import models
		with args.input.open("rb") as f:
			f.seek(args.offset or 0)
			data = f.read(args.size or -1)
		if args.size and len(data) != args.size:
			parser.error("GDE exceeds input length.")
		model = models.decode(data)
	else:
		import cooked
		if args.size:
			parser.error("Load the complete cooked file and specify a geometry offset.")
		scene = cooked.load(args.input)
		if args.offset is None and len(scene.geometries) == 1:
			args.offset = scene.geometries[0]["offset"]
		if not any(g["offset"] == args.offset for g in scene.geometries):
			for g in scene.geometries:
				print(f"{g['name']}  --offset {g['offset']:#x}", file=sys.stderr)
			parser.error("Select one of the listed geometry offsets.")
		model = scene.model(args.offset)
	model["game"] = args.game
	data = json.dumps(model, allow_nan=False, separators=(",", ":"))
	if str(args.output) == "-":
		sys.stdout.buffer.write(data.encode("utf-8"))
		return
	with args.output.open("x", encoding="utf-8") as f:
		f.write(data)


if __name__ == "__main__":
	main()
