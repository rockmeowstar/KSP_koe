"""Check an offline Unix ZIP and constrain replacements against its local base."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
from zipfile import ZipFile


def entries(archive):
    names = archive.namelist()
    seen = set()
    for name in names:
        path = PurePosixPath(name)
        if path.is_absolute() or ".." in path.parts or "\\" in name or ":" in name or name.lower() in seen:
            raise ValueError(f"Unsafe or duplicate entry: {name}")
        seen.add(name.lower())
    return set(names)


def inspect(archive):
    names = entries(archive)
    tracked = set()
    for index in sorted(name for name in names if name.endswith("/files.tsv")):
        root = index[:-len("files.tsv")]
        for line in archive.read(index).decode("utf-8-sig").splitlines():
            fields = line.split("\t")
            if len(fields) == 4 and "/PotatoLauncher/" in index and fields[0] in ("archive", "shaders", "copy"):
                resource = str(PurePosixPath(root).parent / fields[3])
                if resource not in names:
                    raise ValueError(f"Missing launch resource: {resource}")
                continue
            if len(fields) != 2:
                raise ValueError(f"Unexpected manifest row in {index}")
            digest, path = fields
            target = root + path + ".koefile"
            if target in tracked or hashlib.sha256(archive.read(target)).hexdigest() != digest:
                raise ValueError(f"Duplicate or mismatched payload: {target}")
            tracked.add(target)
    if not tracked:
        raise ValueError("No payload hashes found")
    layers = [name for name in names if "/Native/Vulkan/Linux-x64/" in name and name.endswith(".json")]
    if len(layers) != 1:
        raise ValueError("Expected one Linux x64 Vulkan layer")
    layer = json.loads(archive.read(layers[0]))["layer"]
    library = PurePosixPath(layers[0]).parent / layer["library_path"]
    header = archive.read(str(library))[:20]
    if header[:6] != b"\x7fELF\x02\x01" or header[16:20] != b"\x03\x00\x3e\x00":
        raise ValueError("Expected an x86-64 Linux shared object")
    return names, tracked, str(library)


def check_staging(archive, folder):
    expected = {name for name in archive.namelist() if not name.endswith("/")}
    files = {p.relative_to(folder).as_posix() for p in folder.rglob("*") if p.is_file()}
    if expected != files:
        raise ValueError(f"Unexpected staging inventory: {sorted(expected ^ files)[:3]}")
    for name in sorted(files):
        path = folder / name
        if path.is_symlink() or archive.read(name) != path.read_bytes():
            raise ValueError(f"Staged file differs from ZIP: {name}")
    print(f"{len(files)} staged files match the ZIP")


def compare(base, candidate):
    names, tracked, library = inspect(candidate)
    if names != entries(base):
        raise ValueError("Unexpected change to archive inventory")
    changed = {name for name in names if base.read(name) != candidate.read(name)}
    for name in changed:
        if name == library:
            continue
        if "/Runtimes/1.12.5" not in name or not (name in tracked or name.endswith("/files.tsv")):
            raise ValueError(f"Change outside stock runtime or Vulkan library: {name}")
    print(f"{len(names)} entries, {len(tracked)} payload hashes, {len(changed)} changed entries")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--staged", type=Path, help="Exact unmodified folder mounted by the stock stand")
    args = parser.parse_args()
    with ZipFile(args.base) as original, ZipFile(args.candidate) as current:
        compare(original, current)
        if args.staged:
            check_staging(current, args.staged)
