"""Bridge falso: simula al mod en 127.0.0.1:56790 recorriendo el seed real en orden de playthrough.

  python tools/fake_bridge.py [--dt 0.8] [--steps N] [--loop]

Por cada check de cada esfera del spoiler: manda la posicion del jugador en la celda del check,
espera dt, y despues el snapshot de items (o el aviso "shop" si es una tienda). Usa los mismos
datos que el tracker (seed.lm2r, data/locations.json, ItemDB del mod), asi que ejercita el camino
completo sin abrir el juego. No usar con el juego abierto (mismo puerto).
"""
import argparse, json, os, re, socket, struct, sys, time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
GAME = os.environ.get("LM2_GAME", r"D:\Steam\steamapps\common\La-Mulana 2")
RANDO = os.path.join(GAME, "LaMulana2Randomizer")


def enum(path):
    src = open(path, encoding="utf-8-sig").read()
    body = src[src.index("{", src.index("enum")) + 1:]
    body = body[:body.index("}")]
    out, n = {}, -1
    for tok in body.split(","):
        tok = re.sub(r"//.*", "", tok).strip()
        m = re.match(r"(\w+)\s*(?:=\s*(\d+))?$", tok)
        if not m:
            continue
        n = int(m[2]) if m[2] else n + 1
        out[m[1]] = n
    return out


def flag_tracked(item_ids):
    src = open(os.path.join(ROOT, "..", "Assembly-CSharp", "ItemDB.cs"), encoding="utf-8-sig").read()
    tracked = set()
    for name, sheet, flag in re.findall(r"\{ItemID\.(\w+),\s*new ItemInfo\(\"[^\"]*\",\s*\"[^\"]*\",\s*\"[^\"]*\",\s*(-?\d+),\s*(-?\d+)", src):
        if int(sheet) >= 0 and int(flag) >= 0 and name in item_ids:
            tracked.add(item_ids[name])
    return tracked


def read_seed():
    b = open(os.path.join(RANDO, "Seed", "seed.lm2r"), "rb").read()
    o = 0
    def i32():
        nonlocal o; v = struct.unpack_from("<i", b, o)[0]; o += 4; return v
    def bl():
        nonlocal o; v = b[o]; o += 1; return v
    weapon = i32(); i32(); bl(); i32(); i32(); bl(); i32(); bl(); bl(); i32(); i32(); i32(); i32()
    for _ in range(i32()): i32()
    items = {}
    for _ in range(i32()):
        loc = i32(); items[loc] = i32()
    shops = {}
    for _ in range(i32()):
        loc = i32(); shops[loc] = i32(); i32()
    return weapon, items, shops


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dt", type=float, default=0.8)
    ap.add_argument("--steps", type=int, default=0)
    ap.add_argument("--loop", action="store_true")
    a = ap.parse_args()

    item_ids = enum(os.path.join(ROOT, "..", "LM2RandomiserShared", "ItemID.cs"))
    loc_ids = enum(os.path.join(ROOT, "..", "LM2RandomiserShared", "LocationID.cs"))
    tracked = flag_tracked(item_ids)
    weapon, items, shops = read_seed()
    pos = {l["name"]: l for l in json.load(open(os.path.join(ROOT, "data", "locations.json"), encoding="utf-8")) if l.get("cell")}
    spoiler = json.load(open(os.path.join(RANDO, "Seed", "Spoilers.json"), encoding="utf-8-sig"))
    route = [n for k in sorted(spoiler["Playthrough"], key=int) for n in spoiler["Playthrough"][k] if n in pos]
    # despues del playthrough (solo items requeridos), el resto de los checks
    route += [n for n in pos if n not in route and pos[n]["item"]]

    srv = socket.socket()
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("127.0.0.1", 56790))
    srv.listen(1)
    print("fake bridge escuchando en 56790; ruta de", len(route), "checks")
    while True:
        c, _ = srv.accept()
        print("tracker conectado")
        obtained = {weapon} if weapon in tracked else set()
        def send(obj):
            c.sendall((json.dumps(obj, separators=(",", ":")) + "\n").encode())
        try:
            send({"t": "hello", "v": 1, "mod": "fake"})
            send({"t": "menu"})
            time.sleep(a.dt)
            send({"t": "items", "ids": sorted(obtained)})
            for i, name in enumerate(route):
                if a.steps and i >= a.steps:
                    break
                p = pos[name]
                lid = loc_ids.get(p["id"])
                here = {"field": p["field"], "vx": p["k"], "vy": p["j"]}
                send({"t": "pos", "scene": p["field"], **here, "fx": p["fx"], "fy": p["fy"]})
                time.sleep(a.dt)
                if lid in shops:
                    send({"t": "shop", "scene": p["field"], **here})
                    if shops[lid] in tracked:
                        obtained.add(shops[lid])
                elif lid in items and items[lid] in tracked:
                    obtained.add(items[lid])
                send({"t": "items", "ids": sorted(obtained)})
                print(f"{i + 1:>3}/{len(route)} {p['cell']:>4} {name}")
                time.sleep(a.dt / 2)
            print("ruta terminada; manteniendo la conexion")
            while True:
                time.sleep(5)
                send({"t": "pos", "scene": p["field"], **here, "fx": p["fx"], "fy": p["fy"]})
        except (ConnectionError, OSError):
            print("tracker desconectado")
        if not a.loop:
            break


if __name__ == "__main__":
    main()
