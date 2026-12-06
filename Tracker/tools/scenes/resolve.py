"""Cruza data/scenes.json con World.json y las tablas del mod para ubicar cada check.

Salida:
  data/locations.json  una entrada por location de World.json: tipo, area logica, campo, celda
  data/fields.json     por campo: nombre, grilla, celdas existentes (para dibujar el mapa)

Las tablas de abajo son transcripcion del mod (Assembly-CSharp/L2Rando.cs) y de los sheetName de
L2Word.L2ShopDataBase / L2TalkDataBase (decompilados de Assembly-CSharp). Si se cambia
algo aca, correr validate_locations.py.

Exit code 1 si queda algun check con item sin ubicar.
"""
import json, os, re, sys
from collections import Counter, defaultdict

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
WORLD = os.path.join(ROOT, "..", "LaMulana2Randomizer", "Data", "World.json")
LOCID = os.path.join(ROOT, "..", "LM2RandomiserShared", "LocationID.cs")
EXITDB = os.path.join(ROOT, "..", "Assembly-CSharp", "ExitDB.cs")
SCENES = os.path.join(ROOT, "data", "scenes.json")
OUT_LOC = os.path.join(ROOT, "data", "locations.json")
OUT_FIELDS = os.path.join(ROOT, "data", "fields.json")

ITEM_TYPES = {"Chest", "FreeStanding", "Mural", "Dialogue", "Shop"}

# L2ShopDataBase.seetName[i]  ->  mod ChangeShopItems(): shopDataBase.cellData[i]
SHOP_SHEETS = ["f01-1", "f01-2", "f01-3", "fL00-1", "fL00-2", "f00", "f02", "f03-1", "f03-2", "f04-1",
               "f04-1e", "f04-2", "f05", "f06", "f07", "f08", "f09", "f10", "f11", "f12", "f13"]
SHOP_BY_INDEX = {0: "Sidro", 1: "Modro", 2: "Nebur", 3: "Hiner", 4: "Hiner", 5: "Korobock", 6: "Pym",
                 7: "Peibalusa", 8: "HiroRoderick", 9: "BTK", 10: "Starting", 11: "Mino", 12: "Shuhoka",
                 13: "Hydlit", 14: "Aytum", 15: "AshGeen", 16: "Megarock", 17: "BargainDuck", 18: "Kero",
                 19: "Venum", 20: "Fairylan"}
# mod: talkDataBase.cellData[i] -> location (indices de L2TalkDataBase.seetName)
TALK_SHEETS = {"xelpud": "XelpudItem", "neburu": "NeburItem", "alsedana": "AlsedanaItem",
               "giltoriyo": "GiltoriyoItem", "fobos": "FobosItem2", "fobos-out": "FobosItem",
               "freyja": "FreyasItem", "mulbruk2": "MulbrukItem", "f15-3": "OsirisItem"}
# mod GetLocationIDForMural (itemName 82 = Mantra, 86 = BeoEgLana)
MURALS = {"": "MantraMural", "mantra1": "HeavenMantraMural", "mantra2": "EarthMantraMural",
          "mantra3": "SunMantraMural", "mantra4": "MoonMantraMural", "mantra5": "SeaMantraMural",
          "mantra6": "FireMantraMural", "mantra7": "WindMantraMural", "mantra8": "MotherMantraMural",
          "mantra9": "ChildMantraMural", "mantra10": "NightMantraMural"}
# mod GetLocationIDForResearch: (sheet, flag) en itemActiveFlag
RESEARCH = {(6, 43): "ResearchAnnwfn", (8, 45): "ResearchIT", (7, 78): "ResearchIBTopLeft",
            (7, 79): "ResearchIBTopRight", (7, 80): "ResearchIBTent1", (7, 81): "ResearchIBPit",
            (7, 83): "ResearchIBLeft", (7, 85): "ResearchIBTent2", (7, 86): "ResearchIBTent3",
            (15, 44): "ResearchDSLM"}
# items de evento que comparten flag de hoja 2 con otro item: el mod los distingue por nombre
EVENT_BY_NAME = {"ItemSym Whip2": "ChainWhipPuzzleReward", "ItemSym Whip3": "FlailWhipPuzzleReward",
                 "ItemSym Shield2": "SilverShieldPuzzleReward", "ItemSym B Mirror2": None}


# Nombre visible por campo. 0-15 y los chicos con checks salen de World.json (verificado con
# resolve: cada uno contiene los checks de esa area). Los que no tienen areas en World.json
# quedan con nombre generico + sheet interno, en vez de inventarles uno.
FIELD_NAMES = {
    0: "Roots of Yggdrasil", 1: "Village of Departure", 2: "Annwfn", 3: "Immortal Battlefield",
    4: "Icefire Treetop", 5: "Divine Fortress", 6: "Shrine of the Frost Giants", 7: "Gate of the Dead",
    8: "Takamagahara Shrine", 9: "Heaven's Labyrinth", 10: "Valhalla", 11: "Dark Star Lord's Mausoleum",
    12: "Ancient Chaos", 13: "Hall of Malice", 14: "Eternal Prison Gloom", 15: "Eternal Prison Doom",
    16: "Frost Giants: Tezcatlipoca", 17: "Gate of Guidance", 18: "Mausoleum of Giants",
    20: "Inferno Cavern", 21: "Endless Corridor", 22: "Gate of Illusion", 23: "Cavern",
    24: "Altar", 25: "Cliff", 27: "Nibiru",
}
# orden de la lista por zona: el orden natural de una partida, no el numero de campo
FIELD_ORDER = [1, 17, 0, 18, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 20, 21, 22, 23, 24, 25, 27, 16]


def load_locid():
    src = open(LOCID, encoding="utf-8-sig").read()
    body = src[src.index("{", src.index("enum")) + 1: src.rindex("}", 0, src.rindex("}"))]
    ids, n = {}, -1
    for tok in body.split(","):
        tok = re.sub(r"//.*", "", tok).strip()
        if not tok:
            continue
        m = re.match(r"(\w+)\s*(?:=\s*(\d+))?$", tok)
        n = int(m[2]) if m[2] else n + 1
        ids[m[1]] = n
    return ids


def norm(name):
    return re.sub(r"[^A-Za-z0-9]", "", name)


def cell_name(k, j):
    return f"{chr(65 + k)}-{j + 1}"


def main():
    world = json.load(open(WORLD, encoding="utf-8-sig"))
    scenes = json.load(open(SCENES, encoding="utf-8"))
    locid = load_locid()
    by_value = {v: k for k, v in locid.items()}
    exitdb = {m[0]: int(m[1]) for m in re.findall(r'ExitID\.(\w+),\s*new ExitInfo\("[^"]*",\s*(-?\d+)',
                                                   open(EXITDB, encoding="utf-8-sig").read())}

    # escenas reales: la primera con cada fieldId (las de relleno con field 0 vienen despues)
    fields = {}
    for s in scenes:
        if s["field"] not in fields and s["cells"]:
            fields[s["field"]] = s

    # --- candidatos: enum de location -> lista de (field, objeto)
    found = defaultdict(list)
    for f, s in fields.items():
        for o in s["objects"]:
            c = o["class"]
            hits = []
            if c == "TreasureBoxScript":
                hits = [by_value.get(fl) for fld, fl in o["item_flags"] if fld == "openFlags"]
            elif c == "EventItemScript":
                if o["name"] in EVENT_BY_NAME:
                    hits = [EVENT_BY_NAME[o["name"]]]
                elif o["name"].startswith("ItemSym Research"):
                    hits = [RESEARCH.get(tuple(af)) for af in o.get("active_flags", [])]
                else:
                    hits = [by_value.get(fl) for fld, fl in o["item_flags"] if fld == "itemGetFlags"]
            elif c == "SnapShotTargetScript":
                m = o.get("mural") or {}
                if m.get("itemName") == 86:
                    hits = ["BeoEglanaMural"]
                elif m.get("itemName") == 82:
                    hits = [MURALS.get(m.get("cellName"))]
            elif c == "ShopGateScript":
                sheet = o.get("fields", {}).get("sheetName")
                if o.get("fields", {}).get("isKataribe") == 0 and sheet in SHOP_SHEETS:
                    shop = SHOP_BY_INDEX[SHOP_SHEETS.index(sheet)]
                    slots = ["1", "2", "4"] if SHOP_SHEETS.index(sheet) == 4 else ["1", "2", "3"]
                    hits = [f"{shop}Shop{n}" for n in slots]
                elif sheet in TALK_SHEETS:
                    hits = [TALK_SHEETS[sheet]]
            for h in hits:
                if h:
                    found[h].append((f, o))

    # --- area logica de World.json -> campo (mayoria de sus salidas con ID en ExitDB)
    area_field = {}
    for a in world:
        c = Counter(exitdb[e["ID"]] for e in a["Exits"] if e.get("ID") in exitdb)
        area_field[a["ID"]] = c.most_common(1)[0][0] if c else None

    # nombre visible del campo = nombre de su area con mas locations, sin sufijos de sub-area
    field_names = {}
    for f in fields:
        areas = [a for a in world if area_field[a["ID"]] == f]
        if areas:
            best = max(areas, key=lambda a: len(a["Locations"]))
            field_names[f] = best["Name"]

    out, missing, ambiguous = [], [], []
    for a in world:
        for l in a["Locations"]:
            key = norm(l["Name"])
            enum = key if key in locid else None
            entry = {"name": l["Name"], "id": enum, "value": locid.get(enum), "type": l["LocationType"],
                     "area": a["ID"], "areaName": a["Name"], "logic": l["Logic"], "item": l["LocationType"] in ITEM_TYPES}
            cands = found.get(enum, [])
            if cands:
                # varias apariciones del mismo check (ej. dos ShopGate a la misma tienda): preferir el campo
                # del area logica y, dentro de eso, la primera
                pref = [c for c in cands if c[0] == area_field.get(a["ID"])] or cands
                f, o = pref[0]
                if len({(c[0], c[1]["k"], c[1]["j"]) for c in pref}) > 1:
                    ambiguous.append((l["Name"], [(c[0], cell_name(c[1]["k"], c[1]["j"])) for c in pref]))
                entry.update({"field": f, "k": o["k"], "j": o["j"], "fx": o["fx"], "fy": o["fy"],
                              "cell": cell_name(o["k"], o["j"]), "source": o["class"] + ":" + o["name"]})
            elif entry["item"]:
                missing.append((l["Name"], l["LocationType"], a["ID"]))
            out.append(entry)

    fields_out = []
    for f, s in sorted(fields.items()):
        fields_out.append({"field": f, "level": s["level"], "sheet": s["sheet"],
                           "name": FIELD_NAMES.get(f) or f"Area {f} ({s['sheet'] or 'level' + str(s['level'])})",
                           "order": FIELD_ORDER.index(f) if f in FIELD_ORDER else 100 + f,
                           "rows": s["rows"], "cols": s["cols"],
                           "cells": [{"k": c["k"], "j": c["j"], "room": c["room"], "flags": c["flags"]} for c in s["cells"]]})

    json.dump(out, open(OUT_LOC, "w", encoding="utf-8"), indent=1)
    json.dump(fields_out, open(OUT_FIELDS, "w", encoding="utf-8"), indent=1)

    items = [e for e in out if e["item"]]
    placed = [e for e in items if "cell" in e]
    print(f"checks con item: {len(items)}  ubicados: {len(placed)}  sin ubicar: {len(missing)}")
    for m in missing:
        print("  FALTA", m)
    for a_ in ambiguous:
        print("  AMBIGUO", a_)
    return 1 if missing else 0


if __name__ == "__main__":
    sys.exit(main())
