"""Publish the self-contained Windows companion and its third-party notices."""
import json
import os
from pathlib import Path
import subprocess
from zipfile import ZipFile, ZIP_DEFLATED

here = Path(__file__).resolve().parent
build = here.parents[1] / "Build"
output = build / "windows"
subprocess.run([
    os.environ.get("DOTNET", "dotnet"), "publish", str(here / "JamPianoWindows.csproj"),
    "-c", "Release", "-r", "win-x64", "--self-contained", "true",
    "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true", "-p:DebugType=None", "-o", str(output),
], check=True)

assets = json.loads((here / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
framework = next(iter(assets["project"]["frameworks"].values()))
target = build / "Jam Piano Windows.zip"
with ZipFile(target.with_suffix(".zip.tmp"), "w", compression=ZIP_DEFLATED) as archive:
    archive.write(output / "Jam Piano Windows.exe", "Jam Piano Windows.exe")
    archive.write(here / "NAudio-LICENSE.txt", "Licenses/NAudio.txt")
    for dep in framework["downloadDependencies"]:
        name = dep["name"]
        if name not in ("Microsoft.NETCore.App.Runtime.win-x64", "Microsoft.WindowsDesktop.App.Runtime.win-x64"):
            continue
        version = dep["version"].strip("[]").split(",")[0]
        relative = Path(name.lower()) / version
        folder = next(Path(root) / relative for root in assets["packageFolders"] if (Path(root) / relative).is_dir())
        for file in folder.iterdir():
            if file.name.upper().startswith(("LICENSE", "THIRD-PARTY", "THIRDPARTY")):
                archive.write(file, f"Licenses/{name}/{file.name}")
target.with_suffix(".zip.tmp").replace(target)
print(target)
