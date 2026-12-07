"""Reproduce the ZIP from the tracked, verified GameData payload."""

from argparse import ArgumentParser
from hashlib import sha256
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


ROOT = Path(__file__).resolve().parents[1]
GAME_DATA = ROOT / "GameData/KerbalOverEngineering"


def build(output, expected):
    actual = {item.relative_to(ROOT).as_posix() for item in GAME_DATA.rglob("*") if item.is_file()}
    if actual != set(expected):
        raise ValueError("The tracked GameData files differ from the release manifest")

    payloads = {}
    for name, checksum in expected.items():
        data = (ROOT / name).read_bytes()
        if sha256(data).hexdigest() != checksum:
            raise ValueError(f"Unexpected file contents: {name}")
        payloads[name] = data

    with ZipFile(output, "x", compression=ZIP_DEFLATED, compresslevel=9) as archive:
        for name, data in sorted(payloads.items()):
            entry = ZipInfo(name, date_time=(2026, 12, 7, 0, 0, 0))
            archive.writestr(entry, data, compress_type=ZIP_DEFLATED, compresslevel=9)

    with ZipFile(output) as archive:
        if archive.namelist() != sorted(expected) or archive.testzip() is not None:
            raise ValueError("The ZIP failed verification")
    return output


def main():
    manifest = json.loads((ROOT / "release-manifest.json").read_text(encoding="utf-8"))
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("output", nargs="?", type=Path,
                        default=ROOT / f"KerbalOverEngineering-{manifest['version']}.zip")
    print(build(parser.parse_args().output, manifest["files"]))


if __name__ == "__main__":
    main()
