"""Compila el fork del mod, lo parchea con MonoMod en staging y lo instala en el juego.

  python tools/install_mod.py            compilar + parchear + verificar + instalar
  python tools/install_mod.py --check    solo compilar + parchear + verificar (no toca el juego)
  python tools/install_mod.py --restore  volver a los DLL del release oficial

Respaldo: la primera vez guarda los DLL instalados en Managed/lm2tracker-backup/official/
(se asume que son los del release oficial; si ya existe, no se pisa nunca).
Si algo falla, "Verificar integridad de archivos" en Steam deja el juego vanilla.
"""
import os, shutil, subprocess, sys, tempfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
GAME = os.environ.get("LM2_GAME", r"D:\Steam\steamapps\common\La-Mulana 2")
MANAGED = os.path.join(GAME, "LaMulana2_Data", "Managed")
BACKUP = os.path.join(MANAGED, "lm2tracker-backup", "official")
FILES = ["Assembly-CSharp.dll", "Assembly-CSharp.mm.dll"]
ASMDIFF = os.path.join(ROOT, "tools", "AsmDiff")


def run(cmd, **kw):
    r = subprocess.run(cmd, capture_output=True, text=True, **kw)
    if r.returncode != 0:
        print(r.stdout[-3000:], r.stderr[-3000:])
        raise SystemExit(f"fallo: {' '.join(cmd)}")
    return r.stdout


def game_running():
    out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq LaMulana2.exe"], capture_output=True, text=True).stdout
    return "LaMulana2.exe" in out


def backup_official():
    if os.path.isdir(BACKUP):
        return
    os.makedirs(BACKUP)
    for f in FILES:
        shutil.copy2(os.path.join(MANAGED, f), BACKUP)
    print("respaldo oficial guardado en", BACKUP)


def build_and_patch():
    run(["dotnet", "build", "-c", "Release", "--nologo", "-v", "q"], cwd=os.path.join(ROOT, "..", "Assembly-CSharp"))
    mm = os.path.join(ROOT, "..", "Assembly-CSharp", "bin", "Release", "Assembly-CSharp.mm.dll")
    stage = tempfile.mkdtemp(prefix="lm2mod-")
    for f in os.listdir(MANAGED):
        if f.endswith(".dll") or f == "MonoMod.exe":
            shutil.copy2(os.path.join(MANAGED, f), stage)
    shutil.copy2(os.path.join(MANAGED, "Original", "Assembly-CSharp.dll"), os.path.join(stage, "Assembly-CSharp.dll"))
    shutil.copy2(mm, stage)
    run([os.path.join(stage, "MonoMod.exe"), "Assembly-CSharp.dll"], cwd=stage)
    patched = os.path.join(stage, "MONOMODDED_Assembly-CSharp.dll")
    # verificacion: el resultado tiene el bridge y el hook de la tienda
    dump = run(["dotnet", "run", "-c", "Release", "--", "--dump", patched, r"TrackerBridge|^\.ShopScript$"], cwd=ASMDIFF)
    for needle in ("LM2RandomiserMod.TrackerBridge::NotifyShopOpened", "LM2RandomiserMod.TrackerBridge::BuildItems", ".ShopScript::itemCallBack"):
        if needle not in dump:
            raise SystemExit(f"verificacion fallida: falta {needle} en el DLL parcheado")
    print("parcheado y verificado:", patched)
    return patched, mm


def install():
    if game_running():
        raise SystemExit("el juego esta abierto: cerralo antes de instalar")
    backup_official()
    patched, mm = build_and_patch()
    shutil.copy2(patched, os.path.join(MANAGED, "Assembly-CSharp.dll"))
    shutil.copy2(mm, os.path.join(MANAGED, "Assembly-CSharp.mm.dll"))
    print("instalado en", MANAGED)


def restore():
    if game_running():
        raise SystemExit("el juego esta abierto: cerralo antes de restaurar")
    if not os.path.isdir(BACKUP):
        raise SystemExit("no hay respaldo oficial")
    for f in FILES:
        shutil.copy2(os.path.join(BACKUP, f), os.path.join(MANAGED, f))
    print("restaurado el release oficial")


if __name__ == "__main__":
    arg = sys.argv[1] if len(sys.argv) > 1 else ""
    if arg == "--check":
        build_and_patch()
    elif arg == "--restore":
        restore()
    else:
        install()
