"""Ontario surveys, step 4 (2026-12-25, Graham: "Start placing maps"): the reports' own VECTOR survey maps put on the ground as pictures (free, no AI).
Modern plan maps (IP, EM, VLF, magnetics, resistivity, soil...) are vector PDFs with UTM tick labels on their frame. Where the ticks fit, the map area
inside them is rendered, warped to north-up lon/lat (NAD 83) and saved as a see-through picture (white paper left out) for the /map layer.

  python map_pictures.py pick <text.db> <picks.jsonl>                 pages whose text has survey words and 2+ eastings and 2+ northings
  python map_pictures.py make <text.db> <picks.jsonl> <out folder> [--workers 8] [--limit N] [--only id,id]
     -> <out>/<key>.webp + <out>/index.jsonl (one line per page tried: placed or why not)

Tick fit (per axis, robust): labels that are whole 50s, eastings written level; the line through two labels that most other labels agree with (within 3 pt),
at least 2 different values per axis and 5 labels in all, x grows with the easting, y falls with the northing, same scale both ways within 3%, 0.05-300 m a point.
The picture = the area between the outermost ticks (+0.3 of a grid step), so title blocks and legends stay out.
Datum / zone: the page's own words, else an earlier page of the same file, else the report (NAD 27 only if no page says NAD 83), else NAD 83 and the work area's zone
(readings_place.page_meta). The page must land on its report's work area (+ ~4 km). Held reports are skipped."""
import argparse, collections, json, math, multiprocessing as mp, os, re, sqlite3, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from readings_place import page_meta
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
SITE = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..')
DIRS = [r'D:\OreBrain-reports\ontario\pdf', r'C:\OreBrain-reports\ontario\pdf', os.path.join(SITE, 'App_Data', 'reports-belt')]   # C: since 2026-12-25 (D: under its 50 GB floor)
KINDS = [  # (kind, words in the page text); a page can have several
    ('ip', r'chargeabilit|induced\s+polari[sz]|\bI\.?P\.?\s+survey|pseudo'),
    ('resistivity', r'resistivit'),
    ('em', r'electromagnetic|\bmax-?min\b|\bhlem\b|\bvtem\b|\bdighem\b|\bem\s+survey|in-?phase|quadrature|conductor'),
    ('vlf', r'\bvlf\b|v\.l\.f|fraser\s+filter'),
    ('magnetics', r'magnetic|magnetometer|total\s+field|\bnT\b|gamma'),
    ('gravity', r'gravity|bouguer'),
    ('radiometric', r'radiometric|spectromet|\bthorium\b|\buranium\s+count'),
    ('soil', r'\bsoil\b|\btill\b|humus|b-?\s?horizon|\bmmi\b|geochem|lake\s+sediment|stream\s+sediment'),
    ('samples', r'sample\s+location|rock\s+sample|grab\s+sample|channel\s+sample|trench'),
]
KRE = [(k, re.compile(p, re.I)) for k, p in KINDS]
TE = re.compile(r'^([2-7]\d{5})(?:\.0+)?\s*(?:m\s?E|E)?$'); TN = re.compile(r'^([45]\d{6})(?:\.0+)?\s*(?:m\s?N|N)?$')
BE = re.compile(r'(?<![\d.])[2-7]\d{3}[05]0(?![\d.])'); BN = re.compile(r'(?<![\d.])[45]\d{4}[05]0(?![\d.])')   # whole 50s, for picking

def kinds_of(body): return [k for k, r in KRE if r.search(body)]

def pick(db, out):
    con = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    q = ' OR '.join(['chargeability', 'polarization', 'polarisation', 'resistivity', 'electromagnetic', 'maxmin', 'hlem', 'vlf', 'magnetic', 'magnetometer',
                     'gravity', 'bouguer', 'radiometric', 'spectrometer', 'soil', 'till', 'humus', 'mmi', 'geochemical', 'geochemistry', 'sediment', 'trench', 'sample'])
    fo = open(out, 'w', encoding='utf-8'); n = k = 0; t0 = time.time()
    for rid, f, p, body in con.execute(f"select i.id, i.file, i.page, p.body from pages p join pageinfo i on i.id = p.rowid where pages match ?", (q,)):
        n += 1
        if n % 200000 == 0: print(n, k, f'{time.time()-t0:.0f} s', flush=True)
        if len(body) > 400000: continue
        es = set(BE.findall(body)); ns = set(BN.findall(body))
        if len(es) < 2 or len(ns) < 2: continue
        ks = kinds_of(body)
        if not ks: continue
        fo.write(json.dumps({'file': f, 'page': p, 'kinds': ks}) + '\n'); k += 1
    print(f'done: {n} pages with survey words, {k} with 2+ whole-50 eastings and northings, {time.time()-t0:.0f} s')

def robust(lab, sign):
    """lab [(value, pos)] -> (a, b, inliers) for pos = a*value + b with the sign of a as asked, or None."""
    lab = lab[:80]; best = None
    for i in range(len(lab)):
        for j in range(i + 1, len(lab)):
            (v1, c1), (v2, c2) = lab[i], lab[j]
            if v1 == v2: continue
            a = (c2 - c1) / (v2 - v1)
            if a == 0 or (a > 0) != (sign > 0): continue
            b = c1 - a * v1
            inl = [(v, c) for v, c in lab if abs(a * v + b - c) < 3]
            if len({v for v, _ in inl}) < 2: continue
            if not best or len(inl) > len(best[2]): best = (a, b, inl)
    if not best: return None
    inl = best[2]; n = len(inl); mx = sum(v for v, _ in inl) / n; my = sum(c for _, c in inl) / n
    sxx = sum((v - mx) ** 2 for v, _ in inl); a = sum((v - mx) * (c - my) for v, c in inl) / sxx
    return a, my - a * mx, inl

def ticks(pg):
    import pymupdf
    M = pg.rotation_matrix; te = []; tn = []
    for blk in pg.get_text('dict')['blocks']:
        for l in blk.get('lines', []):
            dx, dy = l['dir']
            if pg.rotation: dx, dy = dx * M.a + dy * M.c, dx * M.b + dy * M.d
            t = ''.join(s['text'] for s in l['spans']).strip().replace(',', '').replace(' ', '')
            x0, y0, x1, y1 = (pymupdf.Rect(l['bbox']) * M) if pg.rotation else l['bbox']; cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
            m = TE.match(t)
            if m and abs(dy) < 0.2 and dx > 0 and float(m.group(1)) % 50 == 0: te.append((float(m.group(1)), cx)); continue
            m = TN.match(t)
            if m and float(m.group(1)) % 50 == 0: tn.append((float(m.group(1)), cy))
    if len(te) < 2 or len(tn) < 2: return None, 'too few tick labels'
    fx, fy = robust(te, 1), robust(tn, -1)
    if not fx or not fy: return None, 'no tick fit'
    ax, bx, ix = fx; ay, by, iy = fy
    if len(ix) + len(iy) < 5: return None, 'under 5 tick labels agree'
    if abs(ax / -ay - 1) > 0.03: return None, 'east and north scales differ'
    mpp = 1 / ax
    if not 0.05 <= mpp <= 300: return None, 'scale out of range'
    return (ax, bx, ay, by, sorted({v for v, _ in ix}), sorted({v for v, _ in iy}), len(ix) + len(iy)), 'ok'

_tf = {}
def tf(src, dst):
    from pyproj import Transformer
    if (src, dst) not in _tf: _tf[(src, dst)] = Transformer.from_crs(src, dst, always_xy=True)
    return _tf[(src, dst)]

def make_one(doc, p, fit, datum, zone, out_png):
    """Render the ticked area, warp to lon/lat, save. Returns (bounds w,s,e,n, metres per output pixel, size)."""
    import numpy as np, pymupdf
    from PIL import Image
    ax, bx, ay, by, es, ns, _ = fit
    de = (es[-1] - es[0]) / max(1, len(es) - 1); dn = (ns[-1] - ns[0]) / max(1, len(ns) - 1); g = 0.3 * min(de, dn)
    e0, e1, n0, n1 = es[0] - g, es[-1] + g, ns[0] - g, ns[-1] + g
    pg = doc[p - 1]   # turned upright already (remove_rotation in work), so page space = picture space
    R = pymupdf.Rect(ax * e0 + bx, ay * n1 + by, ax * e1 + bx, ay * n0 + by) & pg.rect
    if R.is_empty or R.width < 50 or R.height < 50: raise ValueError('ticked area too small on the page')
    e0, e1 = (R.x0 - bx) / ax, (R.x1 - bx) / ax; n1, n0 = (R.y0 - by) / ay, (R.y1 - by) / ay
    z = min(2000 / max(R.width, R.height), 4.0)
    pix = pg.get_pixmap(matrix=pymupdf.Matrix(z, z), clip=R, alpha=False)
    src = np.frombuffer(pix.samples, dtype=np.uint8).reshape(pix.height, pix.width, pix.n)[:, :, :3]
    sh, sw = src.shape[:2]
    crs = f'EPSG:{(26700 if datum == "NAD27" else 26900) + zone}'
    to_ll = tf(crs, 'EPSG:4326'); to_utm = tf('EPSG:4326', crs)
    cx = [e0, e1, e1, e0]; cy = [n0, n0, n1, n1]; lo, la = to_ll.transform(cx, cy)
    w, e, s, n = min(lo), max(lo), min(la), max(la)
    ow = sw; oh = max(1, int(round(sw * (n - s) * 110540 / ((e - w) * 111320 * math.cos(math.radians((n + s) / 2))))))
    # lon/lat -> UTM on a coarse grid, bilinear in between (the map is smooth over a sheet)
    G = 24; gx = np.linspace(w, e, G); gy = np.linspace(n, s, G); GX, GY = np.meshgrid(gx, gy)
    UE, UN = to_utm.transform(GX.ravel(), GY.ravel()); UE = UE.reshape(G, G); UN = UN.reshape(G, G)
    fx = np.linspace(0, G - 1, ow); fy = np.linspace(0, G - 1, oh)
    def interp(A):
        x0 = np.clip(np.floor(fx).astype(int), 0, G - 2); y0 = np.clip(np.floor(fy).astype(int), 0, G - 2); tx = fx - x0; ty = fy - y0
        a = A[y0][:, x0]; b = A[y0][:, x0 + 1]; c = A[y0 + 1][:, x0]; d = A[y0 + 1][:, x0 + 1]
        tx = tx[None, :]; ty = ty[:, None]
        return a * (1 - tx) * (1 - ty) + b * tx * (1 - ty) + c * (1 - tx) * ty + d * tx * ty
    E = interp(UE); N = interp(UN)
    px = ((E - e0) / (e1 - e0) * sw).astype(np.int32); py = ((n1 - N) / (n1 - n0) * sh).astype(np.int32)
    ok = (px >= 0) & (px < sw) & (py >= 0) & (py < sh)
    out = np.zeros((oh, ow, 4), dtype=np.uint8)
    out[ok, :3] = src[py[ok], px[ok]]
    rgb = out[:, :, :3].astype(np.int16)
    paper = (rgb.min(axis=2) > 232)   # white paper -> see-through
    out[:, :, 3] = np.where(ok & ~paper, 255, 0)
    Image.fromarray(out, 'RGBA').save(out_png, 'WEBP', quality=78, method=4)
    mpp = (e1 - e0) / sw
    return [round(w, 6), round(s, 6), round(e, 6), round(n, 6)], round(mpp, 2), [ow, oh]

STARTED = None   # shared dict tech -> (pid, start time), so the main process can stop a report that hangs
def init(d):
    global STARTED; STARTED = d

def work(job):
    db, out, tech, box, pages = job
    if STARTED is not None: STARTED[tech] = (os.getpid(), time.time())
    import pymupdf
    pymupdf.TOOLS.mupdf_display_errors(False)
    con = sqlite3.connect(f'file:{db}?mode=ro', uri=True); res = []
    w, s, e, n = box; oz = int(((w + e) / 2 + 180) // 6) + 1
    # datum / zone: page, else carried down the file, else the report
    meta = {}; files = sorted({f for f, _, _ in pages})
    for f in files:
        for p, body in con.execute('select i.page, body from pageinfo i join pages on pages.rowid=i.id where i.file=? order by i.page', (f,)): meta[(f, p)] = page_meta(body)
    alld = collections.Counter(d for d, _ in meta.values() if d); rep_d = 'NAD27' if alld['NAD27'] and not alld['NAD83'] else 'NAD83'
    eff = {}; cur = {}
    for (f, p) in sorted(meta):
        cd, cz = cur.get(f, (None, None)); d, z = meta[(f, p)]; src = 'page' if d else ('file' if cd else 'report'); cd = d or cd; cz = z or cz; cur[f] = (cd, cz)
        eff[(f, p)] = (cd or rep_d, cz or oz, src if (cd or rep_d) else 'default')
    by_file = collections.defaultdict(list)
    for f, p, ks in pages: by_file[f].append((p, ks))
    for f, pl in by_file.items():
        path = next((os.path.join(d, f) for d in DIRS if os.path.exists(os.path.join(d, f))), None)
        if not path: res.extend({'tech': tech, 'file': f, 'page': p, 'why': 'PDF not on disk'} for p, _ in pl); continue
        try:
            with pymupdf.open(path) as doc:
                for p, ks in pl[:60]:
                    rec = {'tech': tech, 'file': f, 'page': p, 'kinds': ks}
                    if p > doc.page_count: rec['why'] = 'no such page'; res.append(rec); continue
                    try:
                        if doc[p - 1].rotation: doc[p - 1].remove_rotation()
                        fit, why = ticks(doc[p - 1])
                        if not fit: rec['why'] = why; res.append(rec); continue
                        d, z, dsrc = eff.get((f, p), (rep_d, oz, 'report'))
                        key = f'{f[:-4]}-p{p}'
                        b, mpp, size = make_one(doc, p, fit, d, z, os.path.join(out, key + '.webp'))
                        if b[2] < w - .06 or b[0] > e + .06 or b[3] < s - .04 or b[1] > n + .04:
                            os.remove(os.path.join(out, key + '.webp')); rec['why'] = 'lands off the work area'; rec['bounds'] = b; res.append(rec); continue
                        rec.update(key=key, bounds=b, datum=d, zone=z, datumFrom=dsrc, mpp=mpp, size=size, labels=fit[6], why=None); res.append(rec)
                    except Exception as ex: rec['why'] = f'error: {ex}'[:200]; res.append(rec)
        except Exception as ex: res.extend({'tech': tech, 'file': f, 'page': p, 'why': f'error: {ex}'[:200]} for p, _ in pl)
    return res

def make(a):
    import pyodbc
    os.makedirs(a.out, exist_ok=True); t0 = time.time()
    drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
    q = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
    box = {t: (w, s, e, n) for t, w, s, e, n in q.execute('select TechId, MinLon, MinLat, MaxLon, MaxLat from AssessmentFiles where MinLon is not null')}
    hp = os.path.join(SITE, 'App_Data', 'held-reports.txt')
    if not os.path.exists(hp): sys.exit('no App_Data/held-reports.txt')
    held = {l.strip() for l in open(hp, encoding='utf-8') if l.strip() and not l.startswith('#')}
    con = sqlite3.connect(f'file:{a.db}?mode=ro', uri=True); tech_of = dict(con.execute('select file, tech_id from files'))
    done = set(); idxp = os.path.join(a.out, 'index.jsonl')
    if os.path.exists(idxp):
        for l in open(idxp, encoding='utf-8'):
            r = json.loads(l)
            if r.get('why') != 'PDF not on disk': done.add((r['file'], r['page']))   # those are tried again (a later download or folder)
    by = collections.defaultdict(list); skip = collections.Counter()
    for l in open(a.picks, encoding='utf-8'):
        r = json.loads(l); t = tech_of.get(r['file'])
        if (r['file'], r['page']) in done: continue
        if not t or t not in box: skip['no work area'] += 1; continue
        if t in held: skip['held report'] += 1; continue
        if a.only and t not in a.only.split(','): continue
        by[t].append((r['file'], r['page'], r['kinds']))
    jobs = [(a.db, a.out, t, box[t], sorted(pl)) for t, pl in sorted(by.items())]
    if a.limit: jobs = jobs[:a.limit]
    print(len(jobs), 'reports,', sum(len(j[4]) for j in jobs), 'pages to try; skipped', dict(skip), flush=True)
    idx = open(idxp, 'a', encoding='utf-8'); n = placed = 0; why = collections.Counter(); left = {j[2] for j in jobs}
    # a report over SLOW seconds (one PDF hangs even on open, 2026-12-26) is stopped: its worker is killed, the pool makes a new one,
    # and its pages are written as 'report too slow' so a re-run skips them
    SLOW = 300; pages_of = {j[2]: j[4] for j in jobs}; mgr = mp.Manager(); started = mgr.dict(); last = time.time()
    with mp.Pool(a.workers, initializer=init, initargs=(started,), maxtasksperchild=10) as pool:   # 10: frees memory sooner (PC paging 2026-12-26)
        it = pool.imap_unordered(work, jobs, chunksize=1)
        while left:
            try: res = it.next(timeout=20); last = time.time()
            except StopIteration: break
            except mp.TimeoutError:
                for t, (pid, t1) in list(started.items()):
                    if t in left and time.time() - t1 > SLOW:
                        try: os.kill(pid, 9)
                        except OSError: pass
                        for f, pg, ks in pages_of[t]:
                            r = {'tech': t, 'file': f, 'page': pg, 'kinds': ks, 'why': f'report too slow (over {SLOW} s)'}
                            idx.write(json.dumps(r) + '\n'); why[r['why']] += 1
                        idx.flush(); left.discard(t); n += 1; last = time.time(); print('too slow, stopped:', t, flush=True)
                if time.time() - last > 1800: print('stopped waiting for', len(left), 'reports:', ','.join(sorted(left)), flush=True); pool.terminate(); break
                continue
            for r in res:
                idx.write(json.dumps(r) + '\n'); why[r['why'] or 'placed'] += 1; placed += r['why'] is None
            idx.flush(); n += 1
            if res: left.discard(res[0]['tech'])
            if n % 100 == 0: print(f'{n}/{len(jobs)} reports, {placed} maps placed, {time.time()-t0:.0f} s', flush=True)
    print(f'done: {n} reports, {placed} maps placed, {time.time()-t0:.0f} s'); print(dict(why.most_common(12)))

if __name__ == '__main__':
    ap = argparse.ArgumentParser(); ap.add_argument('cmd'); ap.add_argument('db'); ap.add_argument('picks'); ap.add_argument('out', nargs='?')
    ap.add_argument('--workers', type=int, default=8); ap.add_argument('--limit', type=int); ap.add_argument('--only')
    a = ap.parse_args()
    if a.cmd == 'pick': pick(a.db, a.picks)
    else: make(a)
