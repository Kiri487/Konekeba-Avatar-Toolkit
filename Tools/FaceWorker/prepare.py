"""Prepare an offline x64 helper in a local host. No Python packages required."""
import argparse
import hashlib
import os
from pathlib import Path
import subprocess
import urllib.request
import zipfile

WHEEL = "https://files.pythonhosted.org/packages/fe/63/c9172142521fc334fa891be9ef6259a3790502041b395127d63755cb3f0b/mediapipe-0.10.32-py3-none-win_amd64.whl"
MODEL = "https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task"


def verify(data, digest):
    if hashlib.sha256(data).hexdigest() != digest:
        raise ValueError("SHA256 mismatch")
    return data


def fetch(path, url, digest):
    if path.exists():
        data = path.read_bytes()
        if hashlib.sha256(data).hexdigest() == digest:
            return data
        print(f"{path.name} is damaged, downloading it again")
    with urllib.request.urlopen(url, timeout=60) as response:
        try:
            data = verify(response.read(), digest)
        except ValueError:
            raise ValueError(f"SHA256 mismatch: {url}") from None
    path.write_bytes(data)
    return data


def prepare(cache, host, pose=False, hand=False):
    here = Path(__file__).resolve().parent
    output = host / "UserSettings/StudioFace/bin"
    cache.mkdir(parents=True, exist_ok=True)
    output.mkdir(parents=True, exist_ok=True)
    wheel = cache / "mp.whl"
    fetch(wheel, WHEEL, "438d98977a4e1b0f88070ad16537a328912f847ce9debf236da047b0b483cbfd")
    model = fetch(cache / "face_landmarker.task", MODEL,
                  "64184e229b263107bc2b804c6625db1341ff2bb731874b0bcc2fe6544e0bc9ff")
    if pose:
        name = "pose_landmarker_lite.task"
        data = fetch(cache / name,
                     "https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_lite/float16/1/" + name,
                     "59929e1d1ee95287735ddd833b19cf4ac46d29bc7afddbbf6753c459690d574a")
        (output / name).write_bytes(data)
    if hand:
        name = "hand_landmarker.task"
        data = fetch(cache / name,
                     "https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/1/" + name,
                     "fbc2a30080c3c557093b5ddfc334698132eb341044ccee322ccf8bcf3607cde1")
        (output / name).write_bytes(data)
    with zipfile.ZipFile(wheel) as z:
        dll = verify(z.read("mediapipe/tasks/c/libmediapipe.dll"),
                     "6dbb21a391cf79bead3d82efb00d02b3638435340c950545042b83194a5b87e7")
        (output / "LICENSE").write_bytes(z.read("mediapipe-0.10.32.dist-info/licenses/LICENSE"))
        (output / "libmediapipe.dll").write_bytes(dll)
    (output / "face_landmarker.task").write_bytes(model)
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    subprocess.run([compiler, "/nologo", "/optimize+", "/platform:x64",
                    "/out:" + str(output / "StudioFace.exe"), here / "Worker.cs",
                    here.parents[1] / "Packages/Studio/Runtime/Core/FaceChannel.cs",
                    here.parents[1] / "Packages/Studio/Runtime/Core/FaceGeometry.cs"], check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("cache", type=Path)
    parser.add_argument("host", type=Path)
    parser.add_argument("--pose", action="store_true")
    parser.add_argument("--hand", action="store_true")
    args = parser.parse_args()
    prepare(args.cache, args.host, args.pose, args.hand)
