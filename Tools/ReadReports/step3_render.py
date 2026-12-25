"""Step 3 trial: page images for the AI readers (free, no AI here).

python step3_render.py <picks.json> <out folder>
  gold pages -> <out>/gold/<file>-p<page>-full.png + -top.png + -bot.png (+ .txt text layer)
  map pages  -> <out>/maps/<file>-p<page>-full.png + four edge strips with a ruler in
                thousandths of the page width / height (0 = left / top, 1000 = right / bottom),
                so a reader can say where each grid label sits.
"""
import json, os, sys
import fitz
from PIL import Image, ImageDraw, ImageFont

picks, out = json.load(open(sys.argv[1])), sys.argv[2]
os.makedirs(f'{out}/gold', exist_ok=True); os.makedirs(f'{out}/maps', exist_ok=True)
try: FONT = ImageFont.truetype('arial.ttf', 22)
except Exception: FONT = ImageFont.load_default()


def page_img(pdf, pno, long_px):
    doc = fitz.open(pdf); pg = doc[pno - 1]
    r = pg.rect; s = long_px / max(r.width, r.height)
    pix = pg.get_pixmap(matrix=fitz.Matrix(s, s), colorspace=fitz.csRGB)
    im = Image.frombytes('RGB', (pix.width, pix.height), pix.samples)
    txt = pg.get_text()
    doc.close(); return im, txt


def fit(im, long_px):
    w, h = im.size; s = long_px / max(w, h)
    return im.resize((max(1, int(w * s)), max(1, int(h * s))), Image.LANCZOS) if s < 1 else im


for tid, f, p in picks['gold']:
    base = f'{out}/gold/{f[:-4]}-p{p}'
    if os.path.exists(base + '-full.png'): continue
    im, txt = page_img(picks['pdfs'][f], p, 3000)
    fit(im, 1500).save(base + '-full.png')
    w, h = im.size
    if h >= w:
        fit(im.crop((0, 0, w, int(h * .55))), 1568).save(base + '-top.png')
        fit(im.crop((0, int(h * .45), w, h)), 1568).save(base + '-bot.png')
    else:
        fit(im.crop((0, 0, int(w * .55), h)), 1568).save(base + '-top.png')
        fit(im.crop((int(w * .45), 0, w, h)), 1568).save(base + '-bot.png')
    open(base + '.txt', 'w', encoding='utf-8').write(txt)
    print('gold', base, flush=True)


def ruler(strip, horiz, x0, x1, full):
    """Draw a ruler in page thousandths across a strip cut from [x0, x1) of the full-page axis length `full`."""
    d = ImageDraw.Draw(strip); W, H = strip.size
    L = W if horiz else H
    for t in range(0, 1001, 10):
        pos = (t / 1000 * full - x0) / (x1 - x0) * L
        if pos < 0 or pos > L: continue
        big = t % 50 == 0
        col = (220, 0, 0) if big else (255, 120, 120)
        n = 26 if big else 12
        if horiz:
            d.line([(pos, 0), (pos, n)], fill=col, width=3 if big else 1)
            if big: d.line([(pos, n), (pos, H)], fill=(255, 150, 150), width=1); d.text((pos + 3, n - 4), str(t), fill=(200, 0, 0), font=FONT)
        else:
            d.line([(0, pos), (n, pos)], fill=col, width=3 if big else 1)
            if big: d.line([(n, pos), (W, pos)], fill=(255, 150, 150), width=1); d.text((n + 2, pos + 2), str(t), fill=(200, 0, 0), font=FONT)


for tid, f, p, kind in picks['maps']:
    base = f'{out}/maps/{f[:-4]}-p{p}'
    if os.path.exists(base + '-full.png'): continue
    im, _ = page_img(picks['pdfs'][f], p, 6000)
    W, H = im.size
    fit(im, 1500).save(base + '-full.png')
    sw, sh = int(W * .16), int(H * .16)
    # top / bottom strips: two halves each (overlapping), ruler along x
    for name, (y0, y1) in (('top', (0, sh)), ('bottom', (H - sh, H))):
        for k, (a, b) in enumerate(((0, int(W * .55)), (int(W * .45), W))):
            s = im.crop((a, y0, b, y1)).copy(); s = fit(s, 1568)
            ruler(s, True, a, b, W); s.save(f'{base}-{name}{k + 1}.png')
    for name, (x0, x1) in (('left', (0, sw)), ('right', (W - sw, W))):
        for k, (a, b) in enumerate(((0, int(H * .55)), (int(H * .45), H))):
            s = im.crop((x0, a, x1, b)).copy(); s = fit(s, 1568)
            ruler(s, False, a, b, H); s.save(f'{base}-{name}{k + 1}.png')
    print('map', base, W, H, flush=True)
