# Рисует значки программы: две одинаковые карточки, верхняя с галочкой остаётся (icon.ico); во время работы по ней ходит полоска (busy0-7.ico).
import sys
from pathlib import Path
from PIL import Image, ImageDraw

OUT, S = Path(sys.argv[1]), 1024
SIZES = [16, 20, 24, 32, 40, 48, 64, 256]
BACK, FRONT, INK, RED = (255, 176, 46), (255, 255, 255), (74, 52, 140), (229, 57, 53)


def draw(small, scan=None):
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle((0, 0, S - 1, S - 1), 220, fill=INK)
    d.rounded_rectangle((330, 130, 890, 690), 90, fill=BACK)                    # дубль
    d.rounded_rectangle((90, 290, 730, 930), 130, fill=INK)                     # зазор
    d.rounded_rectangle((140, 340, 690, 890), 90, fill=FRONT)                   # оригинал
    if scan is None:
        w = 100 if small else 80
        if small:
            d.line([(270, 620), (385, 735), (565, 500)], fill=INK, width=w + 10, joint="curve")
        else:
            d.line([(275, 625), (385, 735), (560, 505)], fill=INK, width=w, joint="curve")
        for x, y in ((275, 622), (562, 502)):
            d.ellipse((x - w // 2, y - w // 2, x + w // 2, y + w // 2), fill=INK)
    else:
        y = 390 + round(scan * 370)
        d.rounded_rectangle((200, y, 630, y + 90), 45, fill=RED)
    return im


def save(name, scan=None):
    pics = [draw(n <= 24, scan).resize((n, n), Image.LANCZOS) for n in SIZES if scan is None or n <= 48]
    pics[-1].save(OUT / name, append_images=pics[:-1], sizes=[p.size for p in pics])


save("icon.ico")
for i in range(8):
    save(f"busy{i}.ico", (i if i <= 4 else 8 - i) / 4)
