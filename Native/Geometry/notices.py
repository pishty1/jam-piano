"""Collect redistributable runtime notices from the exact OpenCV and Android NDK source packages."""
from pathlib import Path
import os
import re
import shutil
import uuid

root = Path(__file__).resolve().parents[2]
src = Path(os.environ.get("JAM_GEOMETRY_CACHE", "/tmp/jam-geometry-opencv")) / "opencv-4.12.0"
ndk = Path(os.environ.get("ANDROID_NDK_ROOT", "/Applications/Unity/Hub/Editor/6000.3.28f1/PlaybackEngines/AndroidPlayer/NDK"))
out = root / "Assets/StreamingAssets/OpenCVLicenses"
out.mkdir(exist_ok=True)
shutil.copyfile(src / "LICENSE", out / "OpenCV-Apache-2.0.txt")
shutil.copyfile(src / "COPYRIGHT", out / "OpenCV-copyright.txt")
# OpenCV retains the legacy licenses of individual contributors and bundled algorithms.
# Include the notices of the compiled modules; normalize just for deduplication.
parts = []
seen = set()
for module in ("core", "imgproc", "features2d", "flann", "calib3d"):
    m = src / "modules" / module
    for sub in ("src", "include", "3rdparty"):
        for f in sorted((m / sub).rglob("*")):
            if f.suffix.lower() not in (".cpp", ".c", ".hpp", ".h", ".inl"): continue
            content = f.read_text(errors="replace")
            for match in re.finditer(r"/\*[\s\S]*?\*/|(?:^[ \t]*//[^\n]*(?:\n|$))+", content, re.M):
                text = match.group()
                if not re.search(r"copyright|redistribution and use|permission is hereby granted|this software is provided",text,re.I): continue
                if not re.search(r"licen[sc]e|all rights reserved|redistribut|permission is hereby",text,re.I): continue
                clean = "\n".join(re.sub(r"^\s*[/\*]+\s?", "", l).rstrip() for l in text.splitlines())
                key = re.sub(r"[^a-zA-Z0-9]+", "", clean).lower()
                if key not in seen:
                    seen.add(key)
                    parts.append(str(f.relative_to(src)) + "\n" + clean.strip() + "\n")
for name in ("modules/core/3rdparty/SoftFloat/COPYING.txt", "modules/features2d/3rdparty/mscr/chi_table_LICENSE.txt",
             "3rdparty/cpufeatures/LICENSE", "3rdparty/zlib/LICENSE"):
    parts.append(name+"\n"+(src/name).read_text(errors="replace"))
(out/"OpenCV-module-notices.txt").write_text("\n".join(parts))
shutil.copyfile(ndk/"toolchains/llvm/prebuilt/darwin-x86_64/sysroot/NOTICE",out/"Android-runtime-notices.txt")
# Deterministic Unity asset IDs for rebuilt notices.
ref = root/"Assets/StreamingAssets/KeyNetLicenses"
for item in [out, *sorted(out.glob("*.txt"))]:
    meta = Path(str(item)+".meta")
    if meta.exists(): continue
    template = Path(str(ref)+".meta") if item.is_dir() else next(ref.glob("*.txt.meta"))
    value = uuid.uuid5(uuid.NAMESPACE_URL,"local.jam.questpiano/"+str(item.relative_to(root))).hex
    meta.write_text(re.sub(r"^guid: \S+", "guid: "+value, template.read_text(), flags=re.M))
