"""Genera mapas de prueba para los campos que no tienen imagen en maps/.

Mismo formato que las imagenes reales (para que calibrate.py los procese igual):
fondo negro, fila de encabezado con letras, columna con numeros, lineas blancas finas.
Cada celda que existe en el juego se pinta con un tono por sala (Room) y su nombre,
asi se distinguen las salas que ocupan varias celdas. Las celdas vacias quedan negras.

Salida: maps/generated/field<NN>.png. Son ASSETS DE PRUEBA: al conseguir la imagen real,
se agrega a calibrate.FILES y el placeholder deja de usarse.
"""
import colorsys, json, os, zlib
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
OUT = os.path.join(ROOT, "maps", "generated")
CW, CH = 358, 194        # celda, como las imagenes reales (~16:9 de pantalla 416x224)
HW, HH = 56, 56          # encabezados
PAD = 8


def font(size):
    for f in ("C:/Windows/Fonts/times.ttf", "C:/Windows/Fonts/arial.ttf"):
        if os.path.exists(f):
            return ImageFont.truetype(f, size)
    return ImageFont.load_default()


def room_color(name):
    h = (zlib.crc32((name or "").encode()) % 360) / 360
    r, g, b = colorsys.hsv_to_rgb(h, 0.45, 0.42)
    return int(r * 255), int(g * 255), int(b * 255)


def render(f):
    cols, rows = f["cols"], f["rows"]
    W, H = PAD + HW + cols * CW + PAD, PAD + HH + rows * CH + PAD
    img = Image.new("RGB", (W, H), (0, 0, 0))
    d = ImageDraw.Draw(img)
    x0, y0 = PAD + HW, PAD + HH
    big, small, tiny = font(44), font(22), font(16)
    for c in f["cells"]:
        cx, cy = x0 + c["k"] * CW, y0 + c["j"] * CH
        d.rectangle([cx + 1, cy + 1, cx + CW - 2, cy + CH - 2], fill=room_color(c["room"]))
        d.text((cx + 12, cy + 10), c["room"] or "?", fill=(235, 235, 235), font=small)
        if c["flags"]:
            d.text((cx + 12, cy + CH - 30), " ".join(c["flags"]), fill=(200, 200, 200), font=tiny)
    d.text((W - 330, H - PAD - 24), "PLACEHOLDER - generated from game data", fill=(160, 160, 160), font=tiny)
    white = (255, 255, 255)
    # bordes de encabezado y grilla: lineas de 2px, como las reales
    d.rectangle([PAD, PAD, W - PAD, PAD + 1], fill=white)
    d.rectangle([PAD, y0 - 1, W - PAD, y0], fill=white)
    d.rectangle([PAD, PAD, PAD + 1, H - PAD], fill=white)
    d.rectangle([x0 - 1, PAD, x0, H - PAD], fill=white)
    for k in range(cols + 1):
        x = x0 + k * CW
        d.rectangle([x - 1, PAD, x, y0], fill=white)
        if k < cols:
            d.text((x + CW / 2, PAD + HH / 2), chr(65 + k), fill=white, font=big, anchor="mm")
    for j in range(rows + 1):
        y = y0 + j * CH
        d.rectangle([PAD, y - 1, x0, y], fill=white)
        if j < rows:
            d.text((PAD + HW / 2, y + CH / 2), str(j + 1), fill=white, font=big, anchor="mm")
    # lineas internas de la grilla solo alrededor de celdas que existen (como las reales)
    for c in f["cells"]:
        cx, cy = x0 + c["k"] * CW, y0 + c["j"] * CH
        d.rectangle([cx, cy, cx + CW, cy + CH], outline=(230, 230, 230), width=1)
    return img


def main():
    fields = json.load(open(os.path.join(ROOT, "data", "fields.json"), encoding="utf-8"))
    real = json.load(open(os.path.join(ROOT, "data", "maps.json"), encoding="utf-8"))
    have = {v["field"] for k, v in real.items() if not k.startswith("generated/")}
    os.makedirs(OUT, exist_ok=True)
    made = []
    for f in fields:
        if f["field"] in have or f["field"] == 45:  # 45 = pantalla de timeout, no es un lugar
            continue
        p = os.path.join(OUT, f"field{f['field']:02d}.png")
        render(f).save(p, optimize=True)
        made.append((f["field"], f["name"], os.path.basename(p)))
    for m in made:
        print("generado", m)


if __name__ == "__main__":
    main()
