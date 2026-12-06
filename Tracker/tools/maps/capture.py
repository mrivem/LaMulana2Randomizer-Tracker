"""Arma mapas reales de los campos sin imagen, capturando la ventana del juego mientras se juega.

  .venv/Scripts/python tools/maps/capture.py            # escucha el bridge y captura (Ctrl+C para cortar)
  .venv/Scripts/python tools/maps/capture.py --compose  # solo rearma las imagenes desde las capturas guardadas

Cuando el jugador entra a una celda (field, vx, vy) de un campo que solo tiene placeholder y esa celda
no tiene captura, espera a que el juego este corriendo de verdad y captura la ventana con PrintWindow
(funciona aunque la ventana este tapada). "Corriendo de verdad" = paso >= SETTLE s desde que entro a la
celda (la transicion de pantalla termino) y el jugador se movio hace < MOVING s. En menus, tiendas y
dialogos el jugador no se mueve, asi que esos frames no se capturan.

Salidas:
  maps/captures/field<NN>/<k>_<j>.jpg  frame completo, sin recortar (se puede rearmar con otro recorte)
  maps/captured/field<NN>.jpg          placeholder + capturas pegadas en su celda (misma grilla)
  data/maps.json                       entrada "captured/field<NN>.jpg" con la geometria del placeholder;
                                       la UI la prefiere sobre el placeholder y la recarga sola
"""
import ctypes, ctypes.wintypes as W, json, os, socket, sys, time
from PIL import Image

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
MAPS = os.path.join(ROOT, "maps")
RAW = os.path.join(MAPS, "captures")
OUT = os.path.join(MAPS, "captured")
MAPS_JSON = os.path.join(ROOT, "data", "maps.json")
BRIDGE = ("127.0.0.1", 56790)
SETTLE, MOVING = 1.0, 0.4
SETTLE_FIELD = 4.5  # al entrar a otro campo el juego muestra el nombre de la zona ~3 s sobre la sala
# La sala (416x224 unidades) se dibuja centrada a escala entera; el resto es marco decorativo a los
# costados y bandas arriba/abajo. Medido en 1920x1080 (pixeles estaticos entre capturas): sala =
# x 128..1792, y 92..988 = 1664x896 = 4x. Como fraccion de la ventana, para otras resoluciones 16:9.
CROP = (128 / 1920, 92 / 1080, 1792 / 1920, 988 / 1080)

u32, g32 = ctypes.windll.user32, ctypes.windll.gdi32
u32.SetProcessDPIAware()


class BIH(ctypes.Structure):
    _fields_ = [("biSize", W.DWORD), ("biWidth", W.LONG), ("biHeight", W.LONG), ("biPlanes", W.WORD),
                ("biBitCount", W.WORD), ("biCompression", W.DWORD), ("biSizeImage", W.DWORD),
                ("x", W.LONG), ("y", W.LONG), ("c", W.DWORD), ("i", W.DWORD)]


def grab():
    """frame de la ventana del juego (area cliente) o None"""
    hwnd = u32.FindWindowW(None, "LaMulana2")
    if not hwnd or u32.IsIconic(hwnd):
        return None
    r = W.RECT()
    u32.GetClientRect(hwnd, ctypes.byref(r))
    w, h = r.right, r.bottom
    if w < 64 or h < 64:
        return None
    hdc = u32.GetDC(hwnd)
    mdc = g32.CreateCompatibleDC(hdc)
    bmp = g32.CreateCompatibleBitmap(hdc, w, h)
    g32.SelectObject(mdc, bmp)
    try:
        if not u32.PrintWindow(hwnd, mdc, 3):  # PW_CLIENTONLY | PW_RENDERFULLCONTENT
            return None
        bi = BIH(ctypes.sizeof(BIH), w, -h, 1, 32, 0, 0, 0, 0, 0, 0)
        buf = ctypes.create_string_buffer(w * h * 4)
        g32.GetDIBits(mdc, bmp, 0, h, buf, ctypes.byref(bi), 0)
        return Image.frombuffer("RGB", (w, h), buf, "raw", "BGRX", 0, 1).copy()
    finally:
        g32.DeleteObject(bmp)
        g32.DeleteDC(mdc)
        u32.ReleaseDC(hwnd, hdc)


def mean_luma(img):
    small = img.convert("L").resize((64, 36))
    return sum(small.tobytes()) / (64 * 36)


def load_maps():
    with open(MAPS_JSON, encoding="utf-8") as f:
        return json.load(f)


def targets(maps):
    """field -> entrada del placeholder, para los campos sin imagen real"""
    real = {m["field"] for k, m in maps.items() if not k.startswith(("generated/", "captured/"))}
    return {m["field"]: (k, m) for k, m in maps.items() if k.startswith("generated/") and m["field"] not in real}


def raw_path(field, k, j):
    return os.path.join(RAW, f"field{field:02d}", f"{k}_{j}.jpg")


def compose(field, maps):
    key, geo = targets(maps)[field]
    base = Image.open(os.path.join(MAPS, key)).convert("RGB")
    d = os.path.join(RAW, f"field{field:02d}")
    n = 0
    for fn in sorted(os.listdir(d)) if os.path.isdir(d) else []:
        k, j = map(int, os.path.splitext(fn)[0].split("_"))
        if k + 1 >= len(geo["x"]) or j + 1 >= len(geo["y"]):
            continue
        shot = Image.open(os.path.join(d, fn)).convert("RGB")
        if CROP:
            W_, H_ = shot.size
            shot = shot.crop((int(CROP[0] * W_), int(CROP[1] * H_), int(CROP[2] * W_), int(CROP[3] * H_)))
        x0, x1 = int(geo["x"][k]) + 2, int(geo["x"][k + 1])
        y0, y1 = int(geo["y"][j]) + 2, int(geo["y"][j + 1])
        base.paste(shot.resize((x1 - x0, y1 - y0), Image.LANCZOS), (x0, y0))
        n += 1
    os.makedirs(OUT, exist_ok=True)
    name = f"captured/field{field:02d}.jpg"
    base.save(os.path.join(MAPS, name), quality=90)
    maps = load_maps()  # releer: otro proceso (calibrate) pudo escribirlo
    maps[name] = {**geo, "cells": n, "v": int(time.time())}
    tmp = MAPS_JSON + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(maps, f, indent=1)
    os.replace(tmp, MAPS_JSON)
    return n


def listen():
    maps = load_maps()
    tg = targets(maps)
    print("campos a capturar:", ", ".join(str(f) for f in sorted(tg)))
    cell, entered, last_fxy, moved_at, settle = None, 0.0, None, 0.0, SETTLE
    while True:
        try:
            s = socket.create_connection(BRIDGE, timeout=5)
        except OSError:
            print("esperando el juego...")
            time.sleep(3)
            continue
        print("conectado al bridge")
        s.settimeout(None)  # sin pos durante cargas: no es desconexion
        buf = b""
        try:
            while True:
                chunk = s.recv(65536)
                if not chunk:
                    break
                buf += chunk
                while b"\n" in buf:
                    line, buf = buf.split(b"\n", 1)
                    try:
                        msg = json.loads(line)
                    except ValueError:
                        continue
                    if msg.get("t") != "pos":
                        if msg.get("t") == "menu":
                            cell = None
                        continue
                    now = time.time()
                    c = (msg["field"], msg["vx"], msg["vy"])
                    fxy = (msg.get("fx"), msg.get("fy"))
                    if c != cell:
                        settle = SETTLE_FIELD if cell is None or cell[0] != c[0] else SETTLE
                        cell, entered, last_fxy, moved_at = c, now, fxy, 0.0
                        continue
                    if fxy != last_fxy:
                        last_fxy, moved_at = fxy, now
                    field, k, j = c
                    if field not in tg or os.path.exists(raw_path(field, k, j)):
                        continue
                    if now - entered < settle or now - moved_at > MOVING:
                        continue
                    img = grab()
                    if img is None or mean_luma(img) < 6:  # ventana minimizada o fundido a negro
                        continue
                    os.makedirs(os.path.dirname(raw_path(field, k, j)), exist_ok=True)
                    img.save(raw_path(field, k, j), quality=92)
                    n = compose(field, maps)
                    print(f"captura field {field} celda {chr(65 + k)}{j + 1} ({n} celdas en el mapa)", flush=True)
        except OSError:
            pass
        finally:
            s.close()
        print("bridge desconectado")
        cell = None
        time.sleep(2)


def main():
    if "--compose" in sys.argv:
        maps = load_maps()
        for field in sorted(targets(maps)):
            if os.path.isdir(os.path.join(RAW, f"field{field:02d}")):
                print(f"field {field}: {compose(field, maps)} celdas")
        return 0
    try:
        listen()
    except KeyboardInterrupt:
        return 0


if __name__ == "__main__":
    sys.exit(main())
