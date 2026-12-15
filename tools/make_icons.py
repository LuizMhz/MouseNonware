"""
Gera os ícones do MouseNonware (.ico com vários tamanhos), sem bibliotecas externas.

Uso:  python tools/make_icons.py
Saída: src/MouseNonware.App/Resources/{app,tray-active,tray-paused,tray-off}.ico

Como funciona: cada pixel é amostrado 4x4 vezes (supersampling) para a borda ficar suave;
o desenho é descrito por formas simples em coordenadas de 0 a 1 (elipse do corpo, frestas
entre os botões, roda e um "selo" no canto para os estados pausado e desligado).
"""
import os, struct, zlib

ACCENT = (0x5B, 0x8C, 0xFF)
GRAY = (0x8A, 0x8D, 0x94)
WHITE = (0xF2, 0xF3, 0xF5)
ORANGE = (0xF0, 0x88, 0x3E)
DARK = (0x2B, 0x2D, 0x31)
RED = (0xE5, 0x48, 0x4D)

def inside_body(x, y):
    return ((x - 0.5) / 0.30) ** 2 + ((y - 0.5) / 0.44) ** 2 <= 1.0

def in_gap(x, y):
    # frestas: vertical entre os botões e horizontal embaixo deles
    return (abs(x - 0.5) < 0.028 and y < 0.42) or (abs(y - 0.42) < 0.028)

def in_wheel(x, y):
    return abs(x - 0.5) < 0.055 and 0.17 < y < 0.33

def badge(x, y, kind):
    """Selo redondo no canto inferior direito. Devolve uma cor ou None."""
    if kind == "active":
        return None  # ativo: sem selo
    cx, cy, r = 0.74, 0.76, 0.22
    d2 = (x - cx) ** 2 + (y - cy) ** 2
    if d2 > r * r:
        return None
    if d2 > (r - 0.04) ** 2:
        return DARK  # contorno, separa o selo do corpo
    if kind == "paused":
        bar = (abs(x - (cx - 0.055)) < 0.03 or abs(x - (cx + 0.055)) < 0.03) and abs(y - cy) < 0.09
        return WHITE if bar else ORANGE
    if kind == "off":
        line = abs((x - cx) + (y - cy)) < 0.04 and abs(x - cx) < 0.12
        return WHITE if line else RED
    return None

def color_at(x, y, kind):
    b = badge(x, y, kind)
    if b is not None:
        return b + (255,)
    if inside_body(x, y):
        if in_wheel(x, y):
            return WHITE + (255,)
        if in_gap(x, y):
            return (0, 0, 0, 0)
        body = ACCENT if kind == "active" else GRAY
        return body + (255,)
    return (0, 0, 0, 0)

def render(size, kind, ss=4):
    pixels = []
    for py in range(size):
        row = []
        for px in range(size):
            acc = [0, 0, 0, 0]
            for sy in range(ss):
                for sx in range(ss):
                    c = color_at((px + (sx + 0.5) / ss) / size, (py + (sy + 0.5) / ss) / size, kind)
                    a = c[3]
                    acc[0] += c[0] * a; acc[1] += c[1] * a; acc[2] += c[2] * a; acc[3] += a
            n = ss * ss
            alpha = acc[3] / n
            if acc[3] > 0:
                rgb = [int(round(acc[i] / acc[3])) for i in range(3)]
            else:
                rgb = [0, 0, 0]
            row.append((rgb[0], rgb[1], rgb[2], int(round(alpha))))
        pixels.append(row)
    return pixels

def bmp_entry(pixels):
    size = len(pixels)
    header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    data = bytearray()
    for row in reversed(pixels):  # BMP guarda de baixo para cima
        for r, g, b, a in row:
            data += bytes((b, g, r, a))
    mask_row = ((size + 31) // 32) * 4
    data += bytes(mask_row * size)  # máscara AND vazia (a transparência vem do alfa)
    return header + bytes(data)

def png_entry(pixels):
    size = len(pixels)
    raw = b"".join(b"\x00" + bytes(c for px in row for c in px) for row in pixels)
    def chunk(tag, body):
        return struct.pack(">I", len(body)) + tag + body + struct.pack(">I", zlib.crc32(tag + body) & 0xFFFFFFFF)
    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")

def write_ico(path, kind, sizes):
    images = [(s, png_entry(render(s, kind)) if s >= 256 else bmp_entry(render(s, kind))) for s in sizes]
    out = bytearray(struct.pack("<HHH", 0, 1, len(images)))
    offset = 6 + 16 * len(images)
    for s, data in images:
        out += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    for _, data in images:
        out += data
    with open(path, "wb") as f:
        f.write(out)

if __name__ == "__main__":
    root = os.path.join(os.path.dirname(__file__), "..", "src", "MouseNonware.App", "Resources")
    tray = [16, 20, 24, 32, 40, 48, 64]
    write_ico(os.path.join(root, "app.ico"), "active", tray + [256])
    write_ico(os.path.join(root, "tray-active.ico"), "active", tray)
    write_ico(os.path.join(root, "tray-paused.ico"), "paused", tray)
    write_ico(os.path.join(root, "tray-off.ico"), "off", tray)
    print("ícones gerados em", os.path.abspath(root))
