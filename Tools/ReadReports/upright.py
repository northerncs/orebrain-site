"""Makes copies of PDFs with sideways or upside-down scanned pages turned upright (free, local: Tesseract's orientation check). Originals are untouched.
   python upright.py <pdf folder> <new folder>      Only sets each page's rotation flag, so nothing is re-compressed."""
import glob, os, re, subprocess, sys, tempfile, warnings
from concurrent.futures import ThreadPoolExecutor
warnings.filterwarnings('ignore'); import pymupdf
src, out = sys.argv[1:3]; os.makedirs(out, exist_ok=True); pymupdf.TOOLS.mupdf_display_errors(False)
TESS = r'C:\Program Files\Tesseract-OCR\tesseract.exe'
def osd(png):
    try: r = subprocess.run([TESS, png, 'stdout', '--psm', '0'], capture_output=True, text=True, timeout=40, env={**os.environ, 'OMP_THREAD_LIMIT': '1'}).stdout
    except subprocess.TimeoutExpired: r = ''
    os.remove(png); m = re.search(r'Rotate: (\d+)', r); c = re.search(r'Orientation confidence: ([\d.]+)', r)
    return (int(m[1]), float(c[1])) if m and c else (0, 0)
tot = 0
with tempfile.TemporaryDirectory() as tmp, ThreadPoolExecutor(8) as ex:
    for f in sorted(glob.glob(src + '/*.pdf')):
        o = os.path.join(out, os.path.basename(f))
        if os.path.exists(o): continue
        d = pymupdf.open(f); jobs = []
        for i, g in enumerate(d):
            z = min(1700 / max(g.rect.width, g.rect.height), 2.4); p = f'{tmp}/{i}.png'
            g.get_pixmap(matrix=pymupdf.Matrix(z, z), colorspace=pymupdf.csGRAY).save(p); jobs.append(ex.submit(osd, p))
        turned = []
        for i, j in enumerate(jobs):
            r, c = j.result()
            if r and c >= 2: d[i].set_rotation((d[i].rotation + r) % 360); turned.append(i + 1)
        d.save(o); tot += len(turned)
        print(os.path.basename(f), len(d), 'pages, turned', len(turned), turned[:60], flush=True)
print('total turned', tot)
