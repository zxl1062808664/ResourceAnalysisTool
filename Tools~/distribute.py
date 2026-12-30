"""Create both local distribution archives without invoking Unity or editing Assets."""
import io
import gzip
import json
import time
import pathlib
import re
import tarfile

pkg = pathlib.Path(__file__).resolve().parents[1]
out = pkg / "Distribution~"
out.mkdir(exist_ok=True)
files = sorted(p for p in pkg.rglob("*") if p.is_file() and out not in p.parents
               and "__pycache__" not in p.parts and not p.name.startswith("."))
name = "AssetAnalyzer"
version = json.loads((pkg / "package.json").read_text(encoding="utf-8"))["version"]

def emit(archive, filename, data):
    entry = tarfile.TarInfo(filename)
    entry.mode = 0o644
    entry.mtime = int(time.time())
    entry.size = len(data)
    archive.addfile(entry, io.BytesIO(data))

with tarfile.open(out / ("com.zxl.asset-analyzer-" + version + ".tgz"), "w:gz") as upm:
    for path in files:
        emit(upm, "package/" + path.relative_to(pkg).as_posix(), path.read_bytes())

# Match the GNU tar layout used by Unity's ExportPackage, including a .tar gzip name.
with (out / (name + "-" + version + ".unitypackage")).open("wb") as target, \
     gzip.GzipFile(filename="archtemp.tar", mode="wb", fileobj=target, compresslevel=1) as zipped, \
     tarfile.open(fileobj=zipped, mode="w", format=tarfile.GNU_FORMAT) as legacy:
    # Unity's importer enumerates explicit GUID directories and expects the root folder too.
    root = "c6e1d8f5e74dafc4da57fbe781ea2753"
    catalog = {root: ("Assets/" + name, (
        "fileFormatVersion: 2\nguid: " + root + "\nfolderAsset: yes\nDefaultImporter:\n"
        "  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
    ).encode("utf-8"), None)}
    for meta in files:
        if meta.suffix != ".meta" or meta.name == "package.json.meta":
            continue
        source = meta.with_suffix("")
        guid = re.search(r"(?m)^guid: ([a-f0-9]+)", meta.read_text(encoding="utf-8")).group(1)
        virtual = "Assets/" + name + "/" + source.relative_to(pkg).as_posix()
        if guid in catalog:
            raise ValueError("Duplicate GUID in package: " + guid)
        catalog[guid] = (virtual, meta.read_bytes(), source if source.is_file() else None)
    for guid, (virtual, metadata, source) in sorted(catalog.items()):
        directory = tarfile.TarInfo(guid + "/")
        directory.type = tarfile.DIRTYPE
        directory.mode = 0o755
        directory.mtime = int(time.time())
        legacy.addfile(directory)
        if source is not None:
            emit(legacy, guid + "/asset", source.read_bytes())
        emit(legacy, guid + "/asset.meta", metadata)
        emit(legacy, guid + "/pathname", virtual.encode("utf-8"))
