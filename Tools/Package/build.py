"""Builds Konekeba-<version>.unitypackage outside the repository.

Usage: python Tools/Package/build.py <work folder>

The output window has to be built first with Tools/OutputWindow/build.ps1. Only the standard library is used.
"""
import argparse
import gzip
import hashlib
import io
import json
from pathlib import Path
import re
import subprocess
import sys
import tarfile
import time
import urllib.request
import zipfile

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "Tools/FaceWorker"))
import prepare  # noqa: E402

KLAK = "https://registry.npmjs.org/jp.keijiro.klak.spout/-/jp.keijiro.klak.spout-2.0.6.tgz"
KLAK_SHA256 = "2d9d295dfa4db97730e097ae8219aaedc1bc6bc6b91ac23f2f27ae92e3f5adf3"
WORKER = ["StudioFace.exe", "libmediapipe.dll", "LICENSE", "face_landmarker.task",
          "pose_landmarker_lite.task", "hand_landmarker.task"]
PROGRAMS_GUID = "32d4e77174684474bea6d2a99c884847"
READMES = {"README.md": "2af9d00ce9d34611b9676af382ba0d80", "README.zh-TW.md": "ed39a3c67f024622ae3c73a0f391a984",
           "README.ja.md": "7362ec3ccdac404e93a401cfd959ade1"}
LICENSE_GUID = "32d7278853384eb89857da53207c5dbe"
# Source files of 0.1.0 that no longer exist. Importing a package deletes nothing, so an update would leave the old
# ones beside the new code. An empty file takes the place of each.
RETIRED = {
    "Runtime/Unity/ContinuousMapping.cs": "aee707ab86b4482d9a63f71e83ea4a50",
    "Runtime/Unity/NearHeadMapping.cs": "15c9a2e0b6da41aa8beb02e50db51d8d",
    "Runtime/Unity/SpatialMapping.cs": "7d21e267bd2a44a5a7980c7231506559",
    "Runtime/Unity/SpatialCalibration.cs": "5e5f1c666e0344f3b09313b611a00a13",
    "Runtime/Unity/IndexProjection.cs": "c7d5b304d55c40c4b3b32b9c10742e2f",
    "Runtime/Unity/WristSpacing.cs": "19f6faa92429457f86a1371af8f63287",
    "Runtime/Core/FrameLane.cs": "73324bcaf151ff8469120b68de717193",
}
STAMP = (2026, 1, 1, 0, 0, 0)


def anonymous(content):
    """Blanks the place of the debug symbols, which names folders of this computer. The length stays."""
    return re.sub(rb"(RSDS.{20})([ -~]+\.pdb)(?=\0)", lambda m: m[1] + bytes(len(m[2])), content, flags=re.S)


# Every file that Unity 2022.3.62f3 puts into the output window. Change it when the window really needs others.
PLAYER = Path(__file__).with_name("player.txt")


def only_committed():
    """Stops at files that go into the package and are not part of the last commit, ignored ones included."""
    def git(*args):
        return subprocess.run(["git", "-C", str(REPO), *args], capture_output=True, text=True, encoding="utf-8")
    top = git("rev-parse", "--show-toplevel")
    if top.returncode or Path(top.stdout.strip()).resolve() != REPO:
        raise SystemExit("Not a Git repository, so the files cannot be checked: " + str(REPO))
    state = git("status", "--porcelain", "--ignored", "--untracked-files=all", "--", "Packages", "Tools/Package", "LICENSE", *READMES)
    # Python leaves ignored files beside the sources of the programs.
    source = git("status", "--porcelain", "--untracked-files=all", "--", "Tools/FaceWorker", "Tools/OutputWindow")
    if state.returncode or source.returncode or state.stdout.strip() or source.stdout.strip():
        raise SystemExit("Commit or remove these files first:\n" +
                         ((state.stdout + source.stdout).rstrip() or state.stderr + source.stderr))


def version():
    """The version that both own packages state. It becomes part of the file name."""
    stated = {json.loads((REPO / "Packages" / n / "package.json").read_text(encoding="utf-8"))["version"]
              for n in ("Studio", "Studio.VrmProbe")}
    if len(stated) != 1:
        raise SystemExit("The packages state different versions: " + ", ".join(sorted(stated)))
    return stated.pop()


def programs(work, player, klak):
    """The programs that StudioSetup puts into the project, with a version made from their content."""
    prepare.prepare(work.parent / "A1", work / "host", pose=True, hand=True)
    files = {"StudioFace/bin/" + n: work / "host/UserSettings/StudioFace/bin" / n for n in WORKER}
    if not (player / "KonekebaOutput.exe").exists():
        raise SystemExit("Build the output window first: Tools/OutputWindow/build.ps1")
    files.update({"StudioOutput/" + p.relative_to(player).as_posix(): p for p in sorted(player.rglob("*")) if p.is_file()})
    found = {n[len("StudioOutput/"):] for n in files if n.startswith("StudioOutput/")}
    expected = set(PLAYER.read_text(encoding="utf-8").splitlines())
    if found != expected:
        raise SystemExit("The files of the output window differ from player.txt:\n" +
                         "\n".join(["Unexpected: " + n for n in sorted(found - expected)] +
                                   ["Missing: " + n for n in sorted(expected - found)]))
    data = {name: path.read_bytes() for name, path in files.items()}
    if data["StudioOutput/KonekebaOutput_Data/Plugins/x86_64/KlakSpout.dll"] != klak:
        raise SystemExit("KlakSpout.dll in the output window is not the one of the package")
    # Only the own file. Those of others are handed out as they are.
    own = "StudioOutput/KonekebaOutput_Data/Managed/Assembly-CSharp.dll"
    data[own] = anonymous(data[own])
    # StudioSetup checks it in the same way before it replaces anything.
    digest = hashlib.sha256()
    for name in sorted(data):
        digest.update(name.encode() + hashlib.sha256(data[name]).digest())
    home = str(REPO.parent).encode()
    for name, content in data.items():
        if home.lower() in content.lower():
            raise SystemExit("Names a folder of this computer: " + name)
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for name, content in [("version.txt", digest.hexdigest()[:16].encode())] + sorted(data.items()):
            z.writestr(zipfile.ZipInfo(name, STAMP), content, zipfile.ZIP_DEFLATED)
    return out.getvalue()


def sources(work):
    """Every file with its path in the project. Tests stay at home."""
    files = {}
    for folder, name in (("Studio", "com.kiri487.konekeba"), ("Studio.VrmProbe", "com.kiri487.konekeba.vrm")):
        base = REPO / "Packages" / folder
        for path in sorted(base.rglob("*")):
            inside = path.relative_to(base).as_posix()
            if path.is_file() and not inside.startswith("Tests"):
                files[f"Packages/{name}/{inside}"] = path.read_bytes()
    for name, guid in RETIRED.items():
        name = "Packages/com.kiri487.konekeba/" + name
        if name in files:
            raise SystemExit("Listed as gone but still here: " + name)
        files[name] = b"// Empty on purpose. It replaces a file of an earlier version.\n"
        files[name + ".meta"] = f"fileFormatVersion: 2\nguid: {guid}\n".encode()
    klak = prepare.fetch(work / "klak.tgz", KLAK, KLAK_SHA256)
    with tarfile.open(fileobj=io.BytesIO(klak)) as t:
        for item in t.getmembers():
            inside = item.name.split("/", 1)[1]
            if item.isfile() and not inside.startswith("."):
                files["Packages/jp.keijiro.klak.spout/" + inside] = t.extractfile(item).read()
    return files


def write(files, target):
    """A unitypackage is a compressed tar with one folder per asset, named by its GUID."""
    seen = {}
    raw = io.BytesIO()
    # Unity keeps this time on the files and compiles again only when it differs. With a fixed one an update
    # would bring new files and still run the old code.
    now = int(time.time())
    with tarfile.open(fileobj=raw, mode="w", format=tarfile.USTAR_FORMAT) as t:
        def put(name, content):
            info = tarfile.TarInfo(name)
            info.size = len(content)
            info.mtime = now
            t.addfile(info, io.BytesIO(content))
        for name in sorted(files):
            if not name.endswith(".meta"):
                if name + ".meta" not in files:
                    raise SystemExit("No meta file: " + name)
                continue
            asset = name[:-5]
            guid = re.search(rb"^guid: ([0-9a-f]{32})", files[name], re.M).group(1).decode()
            if guid in seen:
                raise SystemExit(f"Same GUID: {asset}, {seen[guid]}")
            seen[guid] = asset
            if asset in files:
                put(guid + "/asset", files[asset])
            put(guid + "/asset.meta", files[name])
            put(guid + "/pathname", asset.encode())
    target.write_bytes(gzip.compress(raw.getvalue(), 6, mtime=0))
    return len(seen)


def build(work):
    only_committed()
    target = work / f"Konekeba-{version()}.unitypackage"
    work.mkdir(parents=True, exist_ok=True)
    files = sources(work)
    archive = "Packages/com.kiri487.konekeba/Programs.zip"
    files[archive] = programs(work, work.parent / "OutputWindow/Player",
                              files["Packages/jp.keijiro.klak.spout/Plugin/KlakSpout.dll"])
    files[archive + ".meta"] = f"fileFormatVersion: 2\nguid: {PROGRAMS_GUID}\n".encode()
    # The pages for users.
    for name, guid in READMES.items():
        guide = (REPO / name).read_text(encoding="utf-8").strip() + "\n"
        guide = guide.replace("](LICENSE)", "](LICENSE.md)").replace("](Packages/Studio/", "](")
        guide = guide.replace("](CONTRIBUTING.md)", "](https://github.com/Kiri487/Konekeba-Avatar-Toolkit/blob/main/CONTRIBUTING.md)")
        files["Packages/com.kiri487.konekeba/" + name] = guide.encode()
        files[f"Packages/com.kiri487.konekeba/{name}.meta"] = f"fileFormatVersion: 2\nguid: {guid}\n".encode()
    files["Packages/com.kiri487.konekeba/LICENSE.md"] = (REPO / "LICENSE").read_bytes().replace(b"\r\n", b"\n")
    files["Packages/com.kiri487.konekeba/LICENSE.md.meta"] = f"fileFormatVersion: 2\nguid: {LICENSE_GUID}\n".encode()
    for name in files:
        if re.search(r"\.(fbx|vrm|prefab|png|jpg|anim|unity)(\.meta)?$", name, re.I):
            raise SystemExit("A model, picture or scene does not belong here: " + name)
    count = write(files, target)
    listing = [f"{hashlib.sha256(files[n]).hexdigest()}  {n}" for n in sorted(files) if not n.endswith(".meta")]
    (work / "Konekeba.files.txt").write_text("\n".join(listing) + "\n", encoding="utf-8")
    print(f"{target}  {count} assets, {target.stat().st_size / 1e6:.0f} MB")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("work", type=Path)
    build(parser.parse_args().work.resolve())
