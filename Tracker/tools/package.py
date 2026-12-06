"""Arma el zip de release: el randomizer + el mod con bridge + el tracker autocontenido.

  python Tracker/tools/package.py            -> Tracker/dist/LaMulana2Randomizer-<rando>-tracker-<ver>.zip

Contenido (se descomprime en la carpeta del juego, al lado de LaMulana2.exe):
  LaMulana2Randomizer/
    LaMulana2Randomizer.exe, Data/, Monomod/ (con nuestro mod), Seed/ (VACIA: no pisa el seed de nadie)
    Tracker/LM2Tracker.exe (.NET 8 self-contained, single file), web/, data/, maps/
    README.md, INSTALL.txt
No incluye Settings.json, log.txt, pdbs ni las capturas crudas de mapas.
"""
import os, re, shutil, subprocess, sys, zipfile

TRACKER = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
REPO = os.path.dirname(TRACKER)
DIST = os.path.join(TRACKER, "dist")
TRACKER_VERSION = "0.1.0"

INSTALL_TXT = """LA-MULANA 2 RANDOMIZER + LIVE CHECK TRACKER
===========================================

Unofficial fork of Coookie93's La-Mulana 2 Randomizer with a live check tracker.

INSTALL
  1. Extract this zip into your La-Mulana 2 folder (the one with LaMulana2.exe).
     In Steam: right click La-Mulana 2 > Manage > Browse local files.
  2. Open LaMulana2Randomizer\\LaMulana2Randomizer.exe and generate a seed.
  3. Run LaMulana2Randomizer\\Tracker\\LM2Tracker.exe once. It patches the game
     (with a backup) and opens the tracker in your browser.

PLAY
  Start La-Mulana 2. On the title screen click "Open Tracker" or press F6 at any
  time: the tracker starts in the background and opens in your browser. It
  closes by itself when you close the game.

UNINSTALL
  Run in a terminal:  LaMulana2Randomizer\\Tracker\\LM2Tracker.exe uninstall
  The game files go back to how they were before installing. Or use Steam's
  "Verify integrity of game files".

Already had the original randomizer installed? No problem: the installer starts
from the game's original DLL and keeps a backup of what you had.
"""


def run(cmd, **kw):
    print(">", " ".join(cmd))
    r = subprocess.run(cmd, **kw)
    if r.returncode != 0:
        raise SystemExit(f"fallo: {' '.join(cmd)}")


def rando_version():
    src = open(os.path.join(REPO, "LM2RandomiserShared", "Version.cs"), encoding="utf-8-sig").read()
    return re.search(r'version\s*=\s*"([^"]+)"', src).group(1)


def main():
    ver = rando_version()
    name = f"LaMulana2Randomizer-{ver}-tracker-{TRACKER_VERSION}"
    stage = os.path.join(DIST, name)
    root = os.path.join(stage, "LaMulana2Randomizer")
    shutil.rmtree(stage, ignore_errors=True)
    os.makedirs(root)

    run(["dotnet", "build", os.path.join(REPO, "LaMulana2Randomizer.sln"), "-c", "Release", "--nologo", "-v", "q"])
    run(["dotnet", "publish", os.path.join(TRACKER, "tracker", "LM2Tracker.csproj"), "-c", "Release", "-r", "win-x64",
         "--self-contained", "true", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
         "-p:DebugType=none", "-p:EnableCompressionInSingleFile=true", "-p:IsTransformWebConfigDisabled=true", "--nologo", "-v", "q", "-o", os.path.join(root, "Tracker")])

    # randomizer (salida del build), sin estado local
    built = os.path.join(REPO, "LaMulana2Randomizer", "bin", "Release")
    for item in os.listdir(built):
        if item.endswith(".pdb") or item in ("log.txt", "Settings.json", "Seed"):
            continue
        src = os.path.join(built, item)
        (shutil.copytree if os.path.isdir(src) else shutil.copy2)(src, os.path.join(root, item))
    os.makedirs(os.path.join(root, "Seed"))
    shutil.copy2(os.path.join(REPO, "README.md"), root)
    with open(os.path.join(root, "INSTALL.txt"), "w", encoding="utf-8", newline="\r\n") as f:
        f.write(INSTALL_TXT)

    # tracker: UI + datos + mapas (sin capturas crudas)
    t = os.path.join(root, "Tracker")
    shutil.copytree(os.path.join(TRACKER, "web"), os.path.join(t, "web"))
    os.makedirs(os.path.join(t, "data"))
    for f in ("locations.json", "fields.json", "maps.json"):
        shutil.copy2(os.path.join(TRACKER, "data", f), os.path.join(t, "data", f))
    shutil.copytree(os.path.join(TRACKER, "maps"), os.path.join(t, "maps"), ignore=shutil.ignore_patterns("captures"))
    for junk in os.listdir(t):
        if junk.endswith(".pdb"):
            os.remove(os.path.join(t, junk))

    # checks del paquete antes de comprimir
    must = ["LaMulana2Randomizer.exe", "Monomod/Assembly-CSharp.mm.dll", "Monomod/MonoMod.exe",
            "Monomod/LaMulana2RandomizerShared.dll", "Data/World.json", "Tracker/LM2Tracker.exe",
            "Tracker/web/index.html", "Tracker/data/locations.json", "Tracker/data/maps.json"]
    missing = [m for m in must if not os.path.exists(os.path.join(root, m))]
    if missing:
        raise SystemExit(f"faltan en el paquete: {missing}")
    if os.listdir(os.path.join(root, "Seed")):
        raise SystemExit("Seed/ debe ir vacia")

    zpath = os.path.join(DIST, name + ".zip")
    with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED) as z:
        for d, dirs, files in os.walk(stage):
            rel = os.path.relpath(d, stage)
            if not files and not dirs:
                z.writestr(rel.replace(os.sep, "/") + "/", "")  # carpeta vacia (Seed/)
            for f in files:
                z.write(os.path.join(d, f), os.path.join(rel, f))
    print(f"\n{zpath}  ({os.path.getsize(zpath) / 1e6:.1f} MB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
