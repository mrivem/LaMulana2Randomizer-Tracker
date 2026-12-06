"""Detecta la grilla de ajedrez de cada imagen de maps/ y la cruza con la grilla del juego.

Las imagenes tienen una fila de encabezado (letras) y una columna de encabezado (numeros),
fondo negro y lineas blancas finas. Dentro de las bandas de encabezado solo hay negro, letras
y lineas, asi que una columna/fila "casi toda blanca" en esa banda es una linea de grilla.

Salida: data/maps.json  {archivo: {field, cols, rows, x: [bordes], y: [bordes]}}
  x[i]..x[i+1] = columna i (A, B, ...)   y[j]..y[j+1] = fila j (1, 2, ...)

El field se asigna por FILES (nombre -> field). Se valida que cols/rows coincidan con el juego.
Exit code 1 si alguna imagen no coincide.
"""
import json, os, sys
import numpy as np
from PIL import Image

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
MAPS = os.path.join(ROOT, "maps")
FIELDS = {f["field"]: f for f in json.load(open(os.path.join(ROOT, "data", "fields.json"), encoding="utf-8"))}

FILES = {
    "1465467615_preview_roots.jpg": 0, "Annwfn.jpg": 2, "1465467615_preview_immo.jpg": 3,
    "1465467615_preview_icefire.jpg": 4, "Divine Fortress.jpg": 5, "1465467615_preview_frost.jpg": 6,
    "gate.jpg": 7, "1465467615_preview_taka.jpg": 8, "1465467615_preview_heaven.jpg": 9,
    "1465467615_preview_valhalla.jpg": 10, "1465467615_preview_darklord.jpg": 11,
    "1465467615_preview_chaos.jpg": 12, "1465467615_preview_malice.jpg": 13,
    "1465467615_preview_gloom.jpg": 14, "1465467615_preview_doom.jpg": 15,
}


# placeholders generados por placeholders.py para los campos sin imagen real (se descubren solos)
GEN = os.path.join(MAPS, "generated")
if os.path.isdir(GEN):
    for _fn in sorted(os.listdir(GEN)):
        _field = int(_fn[5:7])
        if _field not in FILES.values():
            FILES["generated/" + _fn] = _field
# mapas armados con capturas del juego (capture.py): misma grilla que el placeholder
CAP = os.path.join(MAPS, "captured")
if os.path.isdir(CAP):
    for _fn in sorted(os.listdir(CAP)):
        _field = int(_fn[5:7])
        if _field not in [v for k, v in FILES.items() if not k.startswith("generated/")]:
            FILES["captured/" + _fn] = _field


def runs(mask):
    """indices True consecutivos -> centro de cada racha"""
    out, start = [], None
    for i, v in enumerate(list(mask) + [False]):
        if v and start is None:
            start = i
        elif not v and start is not None:
            out.append((start + i - 1) / 2)
            start = None
    return out


def detect(path):
    a = np.asarray(Image.open(path).convert("L"), dtype=np.int16)
    H, W = a.shape
    bright = a > 140
    # lineas horizontales que cruzan todo el ancho: borde superior y base del encabezado
    full_rows = runs(bright.mean(axis=1) > 0.55)
    full_cols = runs(bright.mean(axis=0) > 0.55)
    top_rows = [r for r in full_rows if r < max(H * 0.15, 90)]
    left_cols = [c for c in full_cols if c < max(W * 0.1, 90)]
    if len(top_rows) < 2 or len(left_cols) < 2:
        raise RuntimeError(f"no encontre bordes del encabezado (filas {top_rows}, cols {left_cols})")
    hy0, hy1 = int(top_rows[0]) + 3, int(top_rows[1]) - 3   # banda del encabezado de letras
    hx0, hx1 = int(left_cols[0]) + 3, int(left_cols[1]) - 3  # banda del encabezado de numeros
    xs = runs(bright[hy0:hy1, :].mean(axis=0) > 0.9)
    ys = runs(bright[:, hx0:hx1].mean(axis=1) > 0.9)
    xs = [x for x in xs if x >= left_cols[1] - 2]
    ys = [y for y in ys if y >= top_rows[1] - 2]
    return {"x": [round(x, 1) for x in xs], "y": [round(y, 1) for y in ys], "w": W, "h": H}


def main():
    out, bad = {}, 0
    for fn, field in FILES.items():
        d = detect(os.path.join(MAPS, fn))
        cols, rows = len(d["x"]) - 1, len(d["y"]) - 1
        f = FIELDS[field]
        ok = (cols, rows) == (f["cols"], f["rows"])
        # celdas con contenido en la imagen vs celdas que existen en el juego
        img = np.asarray(Image.open(os.path.join(MAPS, fn)).convert("L"), dtype=np.int16)
        lit = set()
        for k in range(cols):
            for j in range(rows):
                x0, x1, y0, y1 = int(d["x"][k]) + 6, int(d["x"][k + 1]) - 6, int(d["y"][j]) + 6, int(d["y"][j + 1]) - 6
                if img[y0:y1, x0:x1].mean() > 8:  # celda vacia = negro puro; hay salas muy oscuras
                    lit.add((k, j))
        game = {(c["k"], c["j"]) for c in f["cells"]}
        only_img, only_game = sorted(lit - game), sorted(game - lit)
        if only_img or only_game:
            ok = False
            print("    celdas solo en imagen:", [f"{chr(65+k)}-{j+1}" for k, j in only_img],
                  " solo en juego:", [f"{chr(65+k)}-{j+1}" for k, j in only_game])
        bad += not ok
        print(f"{'ok ' if ok else 'MAL'} {fn:<36} field {field:>2} {f['name']:<32} imagen {cols}x{rows}  juego {f['cols']}x{f['rows']}")
        out[fn] = {"field": field, "cols": cols, "rows": rows, **d}
    json.dump(out, open(os.path.join(ROOT, "data", "maps.json"), "w", encoding="utf-8"), indent=1)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
