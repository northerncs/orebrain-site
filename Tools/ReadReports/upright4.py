"""Better upright test than upright.py (which misses many poor scans): reads a page as it stands and, only when little can be read, the other three ways too.
   python upright4.py <list.txt of pdf names> <source folder> <new folder> [at once=12]     Free and local (Tesseract). Safe to re-run: finished files are skipped.
Writes copies with only the page's rotation flag changed, and a log line per turned page in <new folder>/_turned.csv."""
import os, re, subprocess, sys, tempfile, pymupdf
from concurrent.futures import ThreadPoolExecutor
TESS = r'C:\Program Files\Tesseract-OCR\tesseract.exe'; pymupdf.TOOLS.mupdf_display_errors(False)
def score(png):
    try: o = subprocess.run([TESS, png, 'stdout', '--psm', '11', 'tsv'], capture_output=True, text=True, errors='replace', timeout=90, env={**os.environ, 'OMP_THREAD_LIMIT': '1'}, creationflags=0x4000).stdout
    except subprocess.TimeoutExpired: o = ''
    os.remove(png); s = 0
    for l in o.splitlines()[1:]:
        c = l.split('\t')
        if len(c) == 12 and re.fullmatch(r'[A-Za-z]{4,}|\d+\.\d+', c[11].strip()) and float(c[10]) > 70: s += 1
    return s
def draw(g, r, f):
    base = g.rotation; g.set_rotation((base + r) % 360); z = min(1800 / max(g.rect.width, g.rect.height), 3)
    g.get_pixmap(matrix=pymupdf.Matrix(z, z), colorspace=pymupdf.csGRAY).save(f); g.set_rotation(base); return f
if __name__ == '__main__':
    names = [l.strip() for l in open(sys.argv[1], encoding='utf-8') if l.strip()]; src, out = sys.argv[2:4]; k = int(sys.argv[4]) if len(sys.argv) > 4 else 12
    os.makedirs(out, exist_ok=True); log = open(f'{out}/_turned.csv', 'a', encoding='utf-8'); pages = turned = 0
    with tempfile.TemporaryDirectory() as tmp, ThreadPoolExecutor(k) as ex:
        for n in names:
            if os.path.exists(f'{out}/{n}'): continue
            d = pymupdf.open(f'{src}/{n}'); pages += len(d)
            for a in range(0, len(d), 24):
                S = {}; js = {}
                for i in range(a, min(a + 24, len(d))):
                    try: js[i] = ex.submit(score, draw(d[i], 0, f'{tmp}/{i}_0.png'))
                    except Exception: pass
                for i, j in js.items(): S[i] = [j.result(), 0, 0, 0]
                more = {(i, r): ex.submit(score, draw(d[i], r * 90, f'{tmp}/{i}_{r}.png')) for i in S if S[i][0] < 12 for r in (1, 2, 3)}
                for (i, r), j in more.items(): S[i][r] = j.result()
                for i, s in S.items():
                    b = max(range(4), key=lambda q: s[q])
                    if b and s[b] >= 6 and s[b] >= 2 * max(s[0], 1): d[i].set_rotation((d[i].rotation + b * 90) % 360); turned += 1; log.write(f'{n[:-4]},{i + 1},{b * 90},{" ".join(map(str, s))}\n'); log.flush()
            d.save(f'{out}/{n}.part'); d.close(); os.replace(f'{out}/{n}.part', f'{out}/{n}'); print(n, pages, 'pages so far,', turned, 'turned', flush=True)
    print('done', pages, 'pages,', turned, 'turned')
