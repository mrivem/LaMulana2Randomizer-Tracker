"""Validacion cruzada de la conversion mundo -> celda.

World.json nombra 64 salidas con su coordenada ("Gate of Guidance Left Gate (A-3)").
ExitDB.cs del mod dice que ancla PlayerStart y que campo usa cada salida.
Si la formula de extract.py es correcta, la celda calculada del ancla == la del nombre.

Exit code 0 si todas las comparables coinciden.
"""
import json, os, re, sys

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
WORLD = os.path.join(ROOT, "..", "LaMulana2Randomizer", "Data", "World.json")
EXITDB = os.path.join(ROOT, "..", "Assembly-CSharp", "ExitDB.cs")
SCENES = os.path.join(ROOT, "data", "scenes.json")


def load_exitdb():
    rx = re.compile(r'\{\s*ExitID\.(\w+),\s*new ExitInfo\("([^"]+)",\s*(-?\d+)')
    return {m[0]: (m[1], int(m[2])) for m in rx.findall(open(EXITDB, encoding="utf-8-sig").read())}


def cell_name(k, j):
    return f"{chr(65 + k)}-{j + 1}"


def main():
    world = json.load(open(WORLD, encoding="utf-8-sig"))
    exitdb = load_exitdb()
    scenes = json.load(open(SCENES, encoding="utf-8"))
    by_field = {}
    for s in scenes:
        by_field.setdefault(s["field"], s)  # primera escena con ese fieldId (las de field 0 de relleno van despues)
    ok = bad = skip = 0
    for area in world:
        for e in area["Exits"]:
            m = re.search(r"\(([A-Z])-(\d+)\)", e.get("Name", ""))
            if not m or "ID" not in e:
                continue
            want = f"{m[1]}-{m[2]}"
            info = exitdb.get(e["ID"])
            if not info:
                print(f"SKIP {e['ID']:<16} sin entrada en ExitDB"); skip += 1; continue
            anchor, field = info
            sc = by_field.get(field)
            if not sc:
                print(f"SKIP {e['ID']:<16} field {field} sin escena"); skip += 1; continue
            cands = [a for a in sc["anchors"] if a["name"] == anchor]
            if len(cands) != 1:
                print(f"SKIP {e['ID']:<16} ancla '{anchor}' x{len(cands)} en field {field}"); skip += 1; continue
            got = cell_name(cands[0]["k"], cands[0]["j"])
            if got == want:
                ok += 1
            else:
                bad += 1
                print(f"BAD  {e['ID']:<16} {e['Name']!r}: calculado {got}")
    print(f"\n{ok} ok, {bad} mal, {skip} no comparables")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
