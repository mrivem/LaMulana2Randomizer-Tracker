"""Chequeos de consistencia sobre data/locations.json + data/fields.json.

  1. todo check con item tiene celda
  2. la celda existe en la grilla de su campo (no cae en negro)
  3. el campo del check == el campo de su area logica en World.json (si el area tiene salidas)
  4. no hay dos checks distintos en exactamente la misma posicion (salvo slots de tienda)

Exit code 1 si falla 1 o 2. 3 y 4 son avisos (hay casos legitimos: areas sin salidas propias).
"""
import json, os, re, sys
from collections import Counter, defaultdict

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
locs = json.load(open(os.path.join(ROOT, "data", "locations.json"), encoding="utf-8"))
fields = {f["field"]: f for f in json.load(open(os.path.join(ROOT, "data", "fields.json"), encoding="utf-8"))}
world = json.load(open(os.path.join(ROOT, "..", "LaMulana2Randomizer", "Data", "World.json"), encoding="utf-8-sig"))
exitdb = {m[0]: int(m[1]) for m in re.findall(r'ExitID\.(\w+),\s*new ExitInfo\("[^"]*",\s*(-?\d+)',
                                               open(os.path.join(ROOT, "..", "Assembly-CSharp", "ExitDB.cs"), encoding="utf-8-sig").read())}
area_field = {}
for a in world:
    c = Counter(exitdb[e["ID"]] for e in a["Exits"] if e.get("ID") in exitdb)
    area_field[a["ID"]] = c.most_common(1)[0][0] if c else None

errors, warns = [], []
pos = defaultdict(list)
for l in locs:
    if not l["item"]:
        continue
    if "cell" not in l:
        errors.append(f"sin celda: {l['name']}")
        continue
    f = fields.get(l["field"])
    if not f or not any(c["k"] == l["k"] and c["j"] == l["j"] for c in f["cells"]):
        errors.append(f"celda inexistente: {l['name']} field {l['field']} {l['cell']}")
    af = area_field.get(l["area"])
    if af is not None and af != l["field"]:
        warns.append(f"campo distinto al del area: {l['name']} ({l['area']} -> field {af}) ubicado en field {l['field']} {l['cell']}")
    if l["type"] != "Shop":
        pos[(l["field"], l["k"], l["j"], l["fx"], l["fy"])].append(l["name"])
for p, names in pos.items():
    if len(names) > 1:
        warns.append(f"misma posicion: {names} en field {p[0]} {chr(65 + p[1])}-{p[2] + 1}")

for w in warns:
    print("AVISO", w)
for e in errors:
    print("ERROR", e)
print(f"{len(errors)} errores, {len(warns)} avisos")
sys.exit(1 if errors else 0)
