"""Build and install the verified Windows KSP 1.12.5 release payload."""

from argparse import ArgumentParser
import csv
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path, PurePosixPath
import shutil
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


ROOT = Path(__file__).resolve().parent
PREFIX = "GameData/KerbalOverEngineering/"
OPTIONS = "PluginData/options.cfg"
PROCESSES = {"ksp.exe", "ksp_x64.exe", "ksp_research_x64.exe"}


def digest(data):
    return sha256(data).hexdigest()


def manifest():
    return json.loads((ROOT / "release-manifest.json").read_text(encoding="utf-8"))


def relative_name(name):
    path = PurePosixPath(name)
    if (not name.startswith(PREFIX) or "\\" in name or ":" in name
            or ".." in path.parts or path.as_posix() != name):
        raise ValueError(f"Invalid package path: {name}")
    return name.removeprefix(PREFIX)


def verify_zip(archive, expected):
    names = archive.namelist()
    if len(names) != len(expected) or set(names) != set(expected):
        raise ValueError("ZIP contents differ from the release manifest")
    for name, checksum in expected.items():
        relative_name(name)
        if digest(archive.read(name)) != checksum:
            raise ValueError(f"Unexpected file contents: {name}")


def build(output):
    expected = manifest()["files"]
    actual = {f.relative_to(ROOT).as_posix()
              for f in (ROOT / PREFIX).rglob("*") if f.is_file()}
    if actual != set(expected):
        raise ValueError("The tracked GameData files differ from the release manifest")
    for name, checksum in expected.items():
        if digest((ROOT / name).read_bytes()) != checksum:
            raise ValueError(f"Unexpected file contents: {name}")
    with ZipFile(output, "x", compression=ZIP_DEFLATED, compresslevel=9) as archive:
        for name in sorted(expected):
            entry = ZipInfo(name, date_time=(2026, 12, 7, 0, 0, 0))
            archive.writestr(entry, (ROOT / name).read_bytes(), compress_type=ZIP_DEFLATED, compresslevel=9)
    with ZipFile(output) as archive:
        verify_zip(archive, expected)
    return output


def check_game_closed():
    tasks = subprocess.check_output(["tasklist.exe", "/fo", "csv", "/nh"],
                                    text=True, errors="replace")
    if any(row and row[0].casefold() in PROCESSES for row in csv.reader(tasks.splitlines())):
        raise RuntimeError("Close KSP before installing Kerbal OverEngineering")


def install(game, package, backup_dir=None, *, process_guard=check_game_closed):
    game = game.resolve(strict=True)
    data = game / "GameData"
    if not data.is_dir() or data.resolve() != data or not (game / "KSP_x64.exe").is_file():
        raise ValueError("Expected a Windows KSP installation directory")
    build_id = (game / "buildID64.txt").read_text(encoding="utf-8-sig")
    if "build id = 03190" not in build_id.splitlines():
        raise ValueError("Expected KSP 1.12.5 build 03190")
    if not (data / "000_Harmony/0Harmony.dll").is_file() or not any(data.glob("ModuleManager*.dll")):
        raise ValueError("Install HarmonyKSP and ModuleManager before installing KOE")
    if (data / "StockOverEngineering").exists():
        raise ValueError("Remove the old StockOverEngineering installation first")
    process_guard()

    target = data / "KerbalOverEngineering"
    if target.is_symlink() or (target.exists() and (not target.is_dir() or target.resolve() != target)):
        raise ValueError("The KOE installation must be a normal directory")
    options = target / OPTIONS
    original_options = options.read_bytes() if options.is_file() else None
    backup_root = (backup_dir or game / ".koe-backups").resolve()
    backup = None
    if target.exists():
        if backup_root.anchor.casefold() != game.anchor.casefold() or backup_root.is_relative_to(data):
            raise ValueError("Use a backup directory outside GameData on the same drive")
        backup_root.mkdir(parents=True, exist_ok=True)
        backup = backup_root / datetime.now().strftime("KerbalOverEngineering-%Y%m%d-%H%M%S-%f")
    expected = manifest()["files"]
    with ZipFile(package) as archive, TemporaryDirectory(prefix=".koe-stage-", dir=game) as folder:
        verify_zip(archive, expected)
        stage = Path(folder) / "KerbalOverEngineering"
        for name in sorted(expected):
            destination = stage / relative_name(name)
            destination.parent.mkdir(parents=True, exist_ok=True)
            with archive.open(name) as source, destination.open("xb") as target_file:
                shutil.copyfileobj(source, target_file)
        if original_options is not None:
            (stage / OPTIONS).write_bytes(original_options)
        process_guard()
        if backup is not None:
            target.rename(backup)
        try:
            stage.rename(target)
        except OSError:
            if backup is not None:
                backup.rename(target)
            raise
    return backup


def main():
    parser = ArgumentParser(description=__doc__)
    subcommands = parser.add_subparsers(dest="command", required=True)
    builder = subcommands.add_parser("build")
    builder.add_argument("output", nargs="?", type=Path,
                         default=ROOT / f"KerbalOverEngineering-{manifest()['version']}.zip")
    installer = subcommands.add_parser("install")
    installer.add_argument("game", type=Path)
    installer.add_argument("package", type=Path)
    installer.add_argument("--backup-dir", type=Path)
    args = parser.parse_args()
    if args.command == "build":
        print(build(args.output))
    else:
        backup = install(args.game, args.package, args.backup_dir)
        print("Installed Kerbal OverEngineering")
        if backup is not None:
            print(f"Backup: {backup}")


if __name__ == "__main__":
    main()
