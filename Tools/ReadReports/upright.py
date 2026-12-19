"""Makes copies of PDFs with sideways or upside-down scanned pages turned upright (free, local: Tesseract's orientation check). Originals are untouched.
   python upright.py <pdf folder> <new folder> [files at once=6]      Only sets each page's rotation flag, so nothing is re-compressed.
Safe to stop and re-run: a copy appears only when it is complete, and a PDF that fails or crashes is listed in <new folder>/_failed.txt and passed over."""
import glob, os, re, subprocess, sys, tempfile, warnings
from concurrent.futures import ThreadPoolExecutor
TESS = r'C:\Program Files\Tesseract-OCR\tesseract.exe'
def osd(png):
    try: r = subprocess.run([TESS, png, 'stdout', '--psm', '0'], capture_output=True, text=True, errors='replace', timeout=40, env={**os.environ, 'OMP_THREAD_LIMIT': '1'}).stdout
    except subprocess.TimeoutExpired: r = ''
    os.remove(png); m = re.search(r'Rotate: (\d+)', r); c = re.search(r'Orientation confidence: ([\d.]+)', r)
    return (int(m[1]), float(c[1])) if m and c else (0, 0)
def one(f, out):
    warnings.filterwarnings('ignore'); import pymupdf
    pymupdf.TOOLS.mupdf_display_errors(False); o = os.path.join(out, os.path.basename(f)); d = pymupdf.open(f); turned = []; skipped = []
    with tempfile.TemporaryDirectory() as tmp, ThreadPoolExecutor(4) as ex:
        for a in range(0, len(d), 40):   # 40 pages at a time, so a 3,000-page report doesn't fill the disk
            jobs = []
            for i in range(a, min(a + 40, len(d))):
                try:
                    g = d[i]; z = min(1700 / max(g.rect.width, g.rect.height), 2.4); p = f'{tmp}/{i}.png'
                    g.get_pixmap(matrix=pymupdf.Matrix(z, z), colorspace=pymupdf.csGRAY).save(p); jobs.append((i, ex.submit(osd, p)))
                except Exception: skipped.append(i + 1)
            for i, j in jobs:
                r, c = j.result()
                if r and c >= 2: d[i].set_rotation((d[i].rotation + r) % 360); turned.append(i + 1)
    d.save(o + '.part'); n = len(d); d.close(); os.replace(o + '.part', o)
    print(os.path.basename(f), n, 'pages, turned', len(turned), turned[:60], f'could not draw {skipped[:20]}' if skipped else '')
def run(f, out):
    try: r = subprocess.run([sys.executable, __file__, '--one', f, out], capture_output=True, text=True, errors='replace', timeout=7200, creationflags=0x4000)   # below-normal priority
    except subprocess.TimeoutExpired: return f, False, 'took over 2 hours'
    return f, r.returncode == 0, (r.stdout if r.returncode == 0 else (r.stderr.strip().splitlines() or [f'crashed, code {r.returncode}'])[-1]).strip()
if __name__ == '__main__':
    if sys.argv[1] == '--one': one(*sys.argv[2:4]); sys.exit()
    src, out = sys.argv[1:3]; k = int(sys.argv[3]) if len(sys.argv) > 3 else 6; os.makedirs(out, exist_ok=True)
    log = os.path.join(out, '_failed.txt'); bad = {l.split('\t')[0] for l in open(log, encoding='utf-8')} if os.path.exists(log) else set()
    todo = [f for f in sorted(glob.glob(src + '/*.pdf')) if os.path.basename(f) not in bad and not os.path.exists(os.path.join(out, os.path.basename(f)))]
    n = ok = 0
    with ThreadPoolExecutor(k) as ex:
        for f, good, msg in ex.map(lambda f: run(f, out), todo):
            n += 1; ok += good
            if not good: open(log, 'a', encoding='utf-8').write(f'{os.path.basename(f)}\t{msg}\n')
            print(msg if good else f'FAILED {os.path.basename(f)}: {msg}', flush=True)
    print('done', ok, 'of', len(todo), flush=True)
