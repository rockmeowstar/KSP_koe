"""Reindex stock texture ranges after an official Retooled asset rebuild."""

import argparse
from collections import defaultdict
from hashlib import sha256
from pathlib import Path

import UnityPy


def make_catalog(legacy: Path, data: Path) -> tuple[list[str], list[str]]:
    wanted = {}
    for row in legacy.read_text(encoding="utf-8-sig").splitlines():
        name, _, _, _, digest, width, height, mips, format_, bindings = row.split("\t")
        wanted[(name, int(width), int(height), int(mips), int(format_))] = (digest, bindings)

    names = {key[0] for key in wanted}
    ranges = defaultdict(list)
    for asset_file in sorted(data.glob("*.assets")):
        for reader in UnityPy.load(str(asset_file)).objects:
            if reader.type.name != "Texture2D" or reader.peek_name() not in names:
                continue
            texture = reader.read()
            key = (
                texture.m_Name,
                texture.m_Width,
                texture.m_Height,
                texture.m_MipCount,
                int(texture.m_TextureFormat),
            )
            if key not in wanted:
                continue
            stream = texture.m_StreamData
            if not stream or not stream.size:
                continue
            name = Path(stream.path).name
            if name != stream.path or not name.endswith(".assets.resS"):
                continue
            with (data / name).open("rb") as source:
                source.seek(stream.offset)
                payload = source.read(stream.size)
            if len(payload) != stream.size:
                raise ValueError(f"Truncated asset range for {key[0]}")
            ranges[key].append((name, stream.offset, stream.size, sha256(payload).hexdigest()))

    catalog = []
    skipped = []
    for key, (old_digest, bindings) in wanted.items():
        matches = ranges[key]
        if len(matches) != 1 or matches[0][3] != old_digest:
            skipped.append(f"{key[0]}\t{len(matches)}\t{bindings}")
            continue
        name, width, height, mips, format_ = key
        source, offset, size, digest = matches[0]
        catalog.append("\t".join(map(str, (
            name, source, offset, size, digest, width, height, mips, format_, bindings
        ))))
    return catalog, skipped


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("legacy", type=Path)
    parser.add_argument("retooled_data", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    catalog, rejected = make_catalog(args.legacy, args.retooled_data.resolve(strict=True))
    with args.output.open("x", encoding="utf-8", newline="\n") as stream:
        for row in catalog:
            stream.write(row + "\n")
    print(f"{len(catalog)} byte-identical texture ranges, {len(rejected)} unresolved")
    for row in rejected:
        print(row)


if __name__ == "__main__":
    main()
