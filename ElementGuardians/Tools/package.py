"""T82 (AC-P4, AC-P6, AC-S5): the release zip.

    Tools/build.sh Release            # Build/Release/ElementGuardians
    python Tools/package.py           # ../Build/ElementGuardians-v<version>-win64.zip and .txt (size, file list)
    python Tools/package.py --selftest

The game folder is copied from Build/Release without *_DoNotShip folders and debug symbols; OKU-BENI.txt and LICENSES/
(the font OFL texts, FishNet's licence, Newtonsoft.Json's, docs/ASSETS.md) go beside it. Nothing is zipped unless:
- no development build marker: boot.config has no player-connection lines, and no EG.*.dll holds the strings that
  -debug-* and -cheat-* flags are read with (they are compiled only into development builds);
- every file that is not the project's own matches a row of docs/ASSETS.md's "Paketteki motor ve kütüphane
  dosyaları" table (its first column: glob patterns in backticks, relative to the game folder).
"""
import fnmatch
import glob
import os
import re
import shutil
import sys
import tempfile
import zipfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
REPO = os.path.abspath(os.path.join(ROOT, ".."))
BUILD = os.path.join(REPO, "Build")
RELEASE = os.path.join(BUILD, "Release", "ElementGuardians")
ASSETS_MD = os.path.join(REPO, "docs", "ASSETS.md")
TABLE = "## Paketteki motor ve kütüphane dosyaları"
# What the build makes from this project: the exe, the scenes and assets it packed, the project's own assemblies.
OWN = ["ElementGuardians.exe", "ElementGuardians_Data/*.assets", "ElementGuardians_Data/*.assets.resS", "ElementGuardians_Data/level*",
       "ElementGuardians_Data/globalgamemanagers*", "ElementGuardians_Data/resources.*", "ElementGuardians_Data/boot.config",
       "ElementGuardians_Data/app.info", "ElementGuardians_Data/*.json", "ElementGuardians_Data/Managed/EG.*.dll",
       "ElementGuardians_Data/Managed/Assembly-CSharp.dll"]
LICENSES = {"Cinzel-OFL.txt": "ElementGuardians/Assets/_Project/Art/Fonts/Cinzel/OFL.txt",
            "FiraSans-OFL.txt": "ElementGuardians/Assets/_Project/Art/Fonts/FiraSans/OFL.txt",
            "LiberationSans-OFL.txt": "ElementGuardians/Assets/TextMesh Pro/Fonts/LiberationSans - OFL.txt",
            "FishNet-LICENSE.txt": "ElementGuardians/Assets/FishNet/LICENSE.txt",
            "Newtonsoft.Json-LICENSE.md": "ElementGuardians/Library/PackageCache/com.unity.nuget.newtonsoft-json@*/LICENSE.md",
            "ASSETS.md": "docs/ASSETS.md"}


def version():
    text = open(os.path.join(ROOT, "ProjectSettings", "ProjectSettings.asset"), encoding="utf-8").read()
    return re.search(r"^\s*bundleVersion: (\S+)", text, re.M).group(1)


def shipped(name):
    """False for what never goes out: Burst's debug folder (*_DoNotShip) and debug symbols."""
    return not (name.endswith("_DoNotShip") or name.endswith(".pdb"))


def files(folder):
    """Every file under `folder`, relative, with forward slashes."""
    return sorted(os.path.relpath(os.path.join(d, f), folder).replace("\\", "/") for d, _, fs in os.walk(folder) for f in fs)


def dev_markers(game):
    """Why `game` looks like a development build (an empty list: it does not)."""
    found = []
    boot = os.path.join(game, "ElementGuardians_Data", "boot.config")
    if os.path.exists(boot) and "player-connection" in open(boot, encoding="utf-8", errors="replace").read():
        found.append("boot.config has player-connection lines (a development build)")
    for dll in glob.glob(os.path.join(game, "ElementGuardians_Data", "Managed", "EG.*.dll")):
        data = open(dll, "rb").read()
        for flag in ("-debug-", "-cheat-"):
            if flag.encode("utf-16-le") in data:   # .NET string literals are UTF-16
                found.append(f"{os.path.basename(dll)} reads {flag}* flags")
    found += [f"{p} is shipped" for p in files(game) if any(not shipped(part) for part in p.split("/"))]
    return found


def table_patterns(markdown):
    """The glob patterns of the package table's rows (first column, in backticks)."""
    if TABLE not in markdown:
        return []
    section = markdown.split(TABLE, 1)[1].split("\n## ", 1)[0]
    return [p for line in section.splitlines() if line.startswith("| `")
            for p in re.findall(r"`([^`]+)`", line.split("|")[1])]


def unlisted(game, patterns):
    """Files in `game` that are neither the project's own nor in the table."""
    return [f for f in files(game) if not any(fnmatch.fnmatchcase(f, p) for p in OWN + patterns)]


def selftest():
    with tempfile.TemporaryDirectory() as t:
        game = os.path.join(t, "ElementGuardians")
        data = os.path.join(game, "ElementGuardians_Data")
        os.makedirs(os.path.join(data, "Managed")); os.makedirs(os.path.join(game, "MonoBleedingEdge", "x64"))
        for f, body in [("ElementGuardians.exe", b""), ("UnityPlayer.dll", b""), ("MonoBleedingEdge/x64/mono.dll", b""),
                        ("ElementGuardians_Data/boot.config", b"gfx-enable-gfx-jobs=1\n"), ("ElementGuardians_Data/level0", b""),
                        ("ElementGuardians_Data/Managed/EG.Net.dll", "x-server y".encode("utf-16-le"))]:
            open(os.path.join(game, f), "wb").write(body)
        assert dev_markers(game) == [], dev_markers(game)
        md = f"# A\n\n{TABLE} (T82)\n\n| Dosya | Kaynak |\n|---|---|\n| `UnityPlayer.dll`, `MonoBleedingEdge/*` | Unity |\n\n## Sonra\n| `X` | y |\n"
        assert table_patterns(md) == ["UnityPlayer.dll", "MonoBleedingEdge/*"], table_patterns(md)
        assert unlisted(game, table_patterns(md)) == []
        assert unlisted(game, ["UnityPlayer.dll"]) == ["MonoBleedingEdge/x64/mono.dll"], "a file the table misses"
        open(os.path.join(data, "Managed", "EG.Net.dll"), "wb").write("a -debug-wave b".encode("utf-16-le"))
        open(os.path.join(data, "boot.config"), "w").write("player-connection-mode=Listen\n")
        os.makedirs(os.path.join(game, "ElementGuardians_BurstDebugInformation_DoNotShip"))
        open(os.path.join(game, "ElementGuardians_BurstDebugInformation_DoNotShip", "a.txt"), "w").close()
        found = dev_markers(game)
        assert len(found) == 3 and "player-connection" in found[0] and "-debug-" in found[1] and "DoNotShip" in found[2], found
        assert not shipped("ElementGuardians_BurstDebugInformation_DoNotShip") and not shipped("x.pdb") and shipped("UnityPlayer.dll")
    print("selftest PASS")


def main():
    ver = version()
    name = f"ElementGuardians-v{ver}-win64"
    stage = os.path.join(BUILD, "Package", name)
    shutil.rmtree(stage, ignore_errors=True)
    game = os.path.join(stage, "ElementGuardians")
    shutil.copytree(RELEASE, game, ignore=lambda d, names: [n for n in names if not shipped(n)])
    shutil.copy(os.path.join(REPO, "docs", "OKU-BENI.txt"), os.path.join(stage, "OKU-BENI.txt"))
    os.makedirs(os.path.join(stage, "LICENSES"))
    for to, src in LICENSES.items():
        found = glob.glob(os.path.join(REPO, src))
        if not found:
            sys.exit(f"missing licence text: {src}")
        shutil.copy(found[0], os.path.join(stage, "LICENSES", to))

    problems = dev_markers(game)
    patterns = table_patterns(open(ASSETS_MD, encoding="utf-8").read())
    problems += [f"not in docs/ASSETS.md: {f}" for f in unlisted(game, patterns)]
    if not patterns:
        problems.append(f"docs/ASSETS.md has no '{TABLE}' table")
    if problems:
        print("\n".join(problems))
        shutil.rmtree(os.path.join(BUILD, "Package"), ignore_errors=True)
        sys.exit("package refused")

    zip_path = os.path.join(BUILD, name + ".zip")
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for f in files(stage):
            z.write(os.path.join(stage, f), f"{name}/{f}")
    listed = files(stage)
    sizes = {f: os.path.getsize(os.path.join(stage, f)) for f in listed}
    mb = lambda n: n / (1024 * 1024)
    audio = sizes.get("ElementGuardians/ElementGuardians_Data/resources.resource", 0)   # music and effects stream from here (T72, T73)
    with open(os.path.join(BUILD, name + ".txt"), "w", encoding="utf-8") as f:
        f.write(f"{name}.zip: {mb(os.path.getsize(zip_path)):.1f} MB zipped, {mb(sum(sizes.values())):.1f} MB unpacked, {len(listed)} files\n")
        f.write(f"resources.resource (music and sound effects): {mb(audio):.1f} MB (AC-S5 limit 60 MB)\n")
        f.write("checks: no development build marker, no -debug-/-cheat- flag code, no *_DoNotShip; every third-party file in docs/ASSETS.md\n\n")
        f.writelines(f"{sizes[p]:>12}  {p}\n" for p in listed)
    print(f"{zip_path}: {mb(os.path.getsize(zip_path)):.1f} MB ({len(listed)} files, {mb(sum(sizes.values())):.1f} MB unpacked); audio {mb(audio):.1f} MB")
    shutil.rmtree(os.path.join(BUILD, "Package"), ignore_errors=True)   # the zip and its .txt list are what is kept


if __name__ == "__main__":
    selftest() if "--selftest" in sys.argv else main()
