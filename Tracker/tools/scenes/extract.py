"""Extrae de las escenas de campo de La-Mulana 2 todo lo necesario para ubicar checks en el mapa.

Salida: data/scenes.json con, por escena:
  - field: fieldId del FieldRoomSetter (el mismo numero que usan las salidas fXX del rando)
  - grid: filas/columnas de la matriz de views, celdas que existen y su Room
  - objects: objetos candidatos a check, con clase, nombre, ruta, posicion de mundo y celda

La celda se calcula con la formula del juego (FieldRoomSetter.makeViewLocation, decompilado):
  h = BGScrollSystem.HorizontalPx / UnitPx      v = VirticalPx / UnitPx
  x0 = setter.x - h * ViewX                     y0 = setter.y + v * ViewY
  centro del view (k, j) = (x0 + h*k, y0 - v*j) ; rect de h x v centrado ahi
  fila j = indice en ViewLines (0 = arriba), columna k = indice en ViewProperties (con nulls)

Uso: python extract.py [niveles...]   (default: todas las escenas con FieldRoomSetter)
"""
import json, math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lm2scene import Scene

OUT = os.path.join(os.path.dirname(__file__), "..", "..", "data", "scenes.json")

CANDIDATES = {
    "TreasureBoxScript", "EventItemScript", "SnapShotTargetScript", "ShopGateScript",
    "HolyTabretScript", "ItemPotScript", "AnchorGateZ", "MantraTargetScript",
    "FlagDialogueScript", "UsingItemTargetScript", "HolyGrailCancellerScript",
}


_ext_cache = {}


def ext_name(sc, pptr):
    """Nombre del GameObject al que apunta un PPtr a otro archivo (ej. itemObj -> sharedassetsN)."""
    fid, pid = pptr.get("m_FileID", 0), pptr.get("m_PathID", 0)
    if not pid:
        return None
    if fid == 0:
        o = sc.objs.get(pid)
        return sc.tree(pid).get("m_Name") if o is not None and o.type.name == "GameObject" else None
    af = sc.env.objects[0].assets_file
    path = af.externals[fid - 1].path
    if path not in _ext_cache:
        import UnityPy
        from lm2scene import DATA
        env = UnityPy.load(os.path.join(DATA, os.path.basename(path)))
        _ext_cache[path] = {o.path_id: o for o in env.objects}
    o = _ext_cache[path].get(pid)
    return o.read_typetree().get("m_Name") if o is not None and o.type.name == "GameObject" else None


def item_flags(tree):
    """Todos los flags de la hoja 2 (items) que aparecen en cualquier campo del typetree, con el campo."""
    out = []
    def walk(v, field):
        if isinstance(v, dict):
            if v.get("seet_no1") == 2 and "flag_no1" in v:
                out.append([field, v["flag_no1"]])
            for kk, vv in v.items():
                walk(vv, field)
        elif isinstance(v, list):
            for vv in v:
                walk(vv, field)
    for kk, vv in tree.items():
        walk(vv, kk)
    return out


def ref(v):
    return v["m_PathID"] if isinstance(v, dict) and "m_PathID" in v else None


def extract(level):
    sc = Scene(level)
    bgs = sc.of("BGScrollSystem")
    setters = sc.of("FieldRoomSetter")
    if not bgs or not setters:
        return None
    bg = sc.mb(bgs[0])
    unit = float(bg["UnitPx"]) or 1.0
    h, v = bg["HorizontalPx"] / unit, bg["VirticalPx"] / unit
    rs_pid = ref(bg["roomSetter"]) or setters[0]
    rs = sc.mb(rs_pid)
    sx, sy = sc.world_pos(sc.go_of(rs_pid))
    x0, y0 = sx - h * rs["ViewX"], sy + v * rs["ViewY"]

    # matriz de views: fila j = ViewLines[j], columna k = indice en ViewProperties
    cells = []
    cols = 0
    for j, line in enumerate(rs["ViewLines"]):
        lp = ref(line)
        if not lp:
            continue
        vps = sc.mb(lp)["ViewProperties"]
        cols = max(cols, len(vps))
        for k, vp in enumerate(vps):
            vpid = ref(vp)
            if not vpid:
                continue
            vpd = sc.mb(vpid)
            room_pid = ref(vpd["Room"])
            room = sc.mb(room_pid)["RoomName"] if room_pid in sc.cls else None
            flags = [f for f in ("HolyTablet", "Gate", "SoulGate", "BloodGate", "Shop", "Talk", "Spa", "Lamp") if vpd.get(f)]
            cells.append({"k": k, "j": j, "room": room, "name": vpd.get("DebugViewName"), "flags": flags})
    rows = len(rs["ViewLines"])

    def cell_of(x, y):
        return round((x - x0) / h), round((y0 - y) / v)

    def frac_of(x, y):
        # posicion dentro de la celda, 0..1 desde arriba-izquierda (para dibujar el punto)
        k, j = cell_of(x, y)
        cx, cy = x0 + h * k, y0 - v * j
        return round((x - (cx - h / 2)) / h, 3), round(((cy + v / 2) - y) / v, 3)

    objs = []
    for pid, (_, cname) in sc.cls.items():
        if cname not in CANDIDATES:
            continue
        try:
            d = sc.mb(pid)
            go = sc.go_of(pid)
            x, y = sc.world_pos(go)
        except Exception as e:  # typetree que no decodifica: se reporta, no se esconde
            objs.append({"class": cname, "error": repr(e)[:120]})
            continue
        k, j = cell_of(x, y)
        fx, fy = frac_of(x, y)
        o = {"class": cname, "name": sc.name_of_go(go), "path": sc.path_of_go(go),
             "x": round(x, 1), "y": round(y, 1), "k": k, "j": j, "fx": fx, "fy": fy}
        o["item_flags"] = item_flags(d)
        if cname == "TreasureBoxScript":
            o["item"] = ext_name(sc, d.get("itemObj") or {})
            o["closet"] = bool(d.get("closetMode"))
        if cname in ("ShopGateScript",):
            o["fields"] = {kk: vv for kk, vv in d.items() if isinstance(vv, (str, int, float)) and kk not in ("m_Name", "m_Enabled")}
        if cname == "SnapShotTargetScript":
            o["mural"] = {kk: d.get(kk) for kk in ("itemName", "cellName", "sheetName") if kk in d}
        if cname == "EventItemScript":
            o["active_flags"] = [[b["seet_no1"], b["flag_no1"]] for p in d.get("itemActiveFlag", []) for b in p.get("BOX", [])]
        objs.append(o)

    anchors = []
    for o in sc.env.objects:
        if o.type.name != "GameObject":
            continue
        n = sc.tree(o.path_id)["m_Name"]
        if n.startswith("PlayerStart"):
            x, y = sc.world_pos(o.path_id)
            k, j = cell_of(x, y)
            anchors.append({"name": n, "x": round(x, 1), "y": round(y, 1), "k": k, "j": j})

    return {"level": level, "field": rs["fieldId"], "sheet": rs["viewNameSheet"],
            "h": h, "v": v, "x0": x0, "y0": y0, "rows": rows, "cols": cols,
            "cells": cells, "objects": objs, "anchors": anchors}


def main():
    levels = [int(a) for a in sys.argv[1:]] or list(range(2, 51))
    out = []
    if os.path.exists(OUT) and sys.argv[1:]:
        out = [s for s in json.load(open(OUT, encoding="utf-8")) if s["level"] not in levels]
    for lv in levels:
        try:
            r = extract(lv)
        except Exception as e:
            print(f"level{lv}: ERROR {e!r}", flush=True)
            continue
        if r:
            print(f"level{lv}: field {r['field']:>2} {r['sheet']:<10} {r['rows']}x{r['cols']} "
                  f"cells={len(r['cells'])} objs={len(r['objects'])} anchors={len(r['anchors'])}", flush=True)
            out.append(r)
    out.sort(key=lambda s: s["level"])
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    json.dump(out, open(OUT, "w", encoding="utf-8"), indent=1)


if __name__ == "__main__":
    main()
