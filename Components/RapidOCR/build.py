"""Assemble a local development component from pinned archives only."""
import hashlib
import json
from pathlib import Path
import shutil
import sys
import tarfile
import zipfile


def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def build(archives, lock):
    runtime = Path(sys.executable).parent
    root = runtime.parent
    for line in lock.read_text("ascii").splitlines():
        digest, name = line.split()
        archive = archives / name
        if sha(archive) != digest.lower():
            raise ValueError(name)
        if name.endswith(".whl"):
            with zipfile.ZipFile(archive) as wheel:
                wheel.extractall(runtime)
        elif name.endswith(".tar.gz"):
            with tarfile.open(archive) as package:
                for item in package:
                    if item.isfile() and item.name.startswith("antlr4-python3-runtime-4.9.3/src/antlr4/"):
                        target = runtime / item.name.split("/", 2)[2]
                        target.parent.mkdir(exist_ok=True, parents=True)
                        with package.extractfile(item) as src, target.open("xb") as dst:
                            shutil.copyfileobj(src, dst)
    (runtime / "python314._pth").write_bytes(b"python314.zip\n.\n")
    # Normalize checkout line endings so the pinned manifest is reproducible.
    worker = Path(__file__).with_name("worker.py").read_bytes().replace(b"\r\n", b"\n")
    (root / "worker.py").write_bytes(worker)
    licenses = root / "licenses"
    licenses.mkdir()
    for path in runtime.rglob("*"):
        if path.is_file() and path.name.lower().startswith(("license", "notice", "thirdparty", "copying")):
            target = licenses / path.relative_to(runtime)
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, target)
    manifest = dict(component=1, protocol=1, parameters=1, arch="amd64", engine="3.10.1",
                    runtime="3.14.5", ort="1.32.0", entry="worker.py",
                    dictionary="f7aa897ca828a4c7c9e2739c30f9161a33306d532f020bcdb91dcfb664a5507e",
                    files=[dict(path=p.relative_to(root).as_posix(), size=p.stat().st_size, sha256=sha(p))
                           for p in sorted(root.rglob("*")) if p.is_file()])
    (root / "manifest.json").write_bytes(json.dumps(manifest, separators=(",", ":")).encode())


if __name__ == "__main__":
    build(Path(sys.argv[1]), Path(sys.argv[2]))
