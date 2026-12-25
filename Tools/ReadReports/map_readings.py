"""Step 2 of the Ontario surveys layer: magnetic readings POSTED ON VECTOR PLAN MAPS in filed reports -> one CSV per report (free, no AI).
Modern reports rarely print reading tables, but their plan maps are vector PDFs with every station's value written as text beside it, and UTM tick labels on the frame.
   python map_readings.py <text.db> <surveys.jsonl> <out folder> [--workers 8] [--only id,id]
Per page (only pages whose text has 80+ numbers between 40,000 and 70,000):
  ticks = words that are a whole easting (6 digits 200000-799999, optional E/mE) or northing (7 digits 4000000-5999999, optional N/mN); page x is fitted to the
  eastings and page y to the northings (least squares on the label centres, at least 2 different values each, worst miss under 4 px, same scale both ways within 5%, north up).
  readings = numbers 40,000-70,000 at any angle a group of 15+ of them shares (3-degree steps: readings are written along their survey line, level, sideways
  or slanted; contour labels follow the contours at every angle and are whole 50s, both left out); placed at the start of the number's baseline, mid-height
  (the station mark is beside it: within ~5 m at 1:2,500). Dropped: legend columns (10+ numbers in one column, in order), anything outside the ticked frame.
  A page counts with 80+ readings, median 50,000-62,000 nT, spread under 6,000 nT, and values that don't only climb (fiducials).
Datum / zone: readings_place.py (per page, then the file, then the report; NAD 27 shifted to NAD 83 with pyproj).
Same CSV / index format as extract_readings.py (index file index-maps.jsonl). Values as printed (no levelling)."""
import argparse, collections, json, math, multiprocessing as mp, os, re, sqlite3, statistics, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from readings_place import Placer, page_meta
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
NUMV = re.compile(r'(?<![\d.])[4-6]\d{4}(?:\.\d+)?(?![\d.])')
TE = re.compile(r'^([2-7]\d{5})(?:\.0+)?\s*(?:m?E)?$'); TN = re.compile(r'^([45]\d{6})(?:\.0+)?\s*(?:m?N)?$'); V = re.compile(r'^([4-6]\d{4}(?:\.\d+)?)$')
NAD27 = re.compile(r'\bNAD\s?-?\s?27\b|\bNAD\s?1927\b', re.I); NAD83 = re.compile(r'\bNAD\s?-?\s?83\b|\bNAD\s?1983\b|\bWGS\s?-?\s?84\b', re.I)
ZONE = re.compile(r'\bzone\s*(1[5-8])\s*[NU]?\b', re.I)
SITE = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..')
DIRS = [r'D:\OreBrain-reports\ontario\pdf', os.path.join(SITE, 'App_Data', 'reports-belt')]

def fit(pairs):
    """pairs [(value, coord)] -> (a, b, worst miss) for coord = a*value + b, or None."""
    vals = {v for v, _ in pairs}
    if len(vals) < 2: return None
    n = len(pairs); mx = sum(v for v, _ in pairs) / n; my = sum(c for _, c in pairs) / n
    sxx = sum((v - mx) ** 2 for v, _ in pairs)
    if sxx == 0: return None
    a = sum((v - mx) * (c - my) for v, c in pairs) / sxx; b = my - a * mx
    return a, b, max(abs(a * v + b - c) for v, c in pairs)

def read_page(pg):
    import pymupdf
    D = pg.get_text('rawdict'); te = []; tn = []; vals = []
    M = pg.rotation_matrix   # text comes in unrotated page space; a map printed sideways is turned upright here
    for blk in D['blocks']:
        for l in blk.get('lines', []):
            dx, dy = l['dir']
            if pg.rotation: dx, dy = dx * M.a + dy * M.c, dx * M.b + dy * M.d
            for s in l['spans']:
                t = ''.join(ch['c'] for ch in s['chars']).strip()
                if not t: continue
                x0, y0, x1, y1 = (pymupdf.Rect(s['bbox']) * M) if pg.rotation else s['bbox']; cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
                upright = abs(dy) < 0.2 and dx > 0
                m = TE.match(t)
                if m and upright: te.append((float(m.group(1)), cx)); continue
                m = TN.match(t)
                if m: tn.append((float(m.group(1)), cy)); continue
                m = V.match(t)
                if m:
                    v = float(m.group(1))
                    if 40000 <= v <= 70000:
                        # anchor = start of the printed number's baseline, moved to mid-height (the station mark is beside the number's start)
                        ox, oy = s['chars'][0]['origin']
                        if pg.rotation: q = pymupdf.Point(ox, oy) * M; ox, oy = q.x, q.y
                        h = s['size'] * 0.35; ang = math.degrees(math.atan2(dy, dx))
                        vals.append((v, ox + dy * h, oy - dx * h, round(ang / 3)))
    fx, fy = fit(te), fit(tn)
    if not fx or not fy or fx[2] > 4 or fy[2] > 4: return None, 'no tick fit'
    ax, bx, _ = fx; ay, by, _ = fy
    if ax <= 0 or ay >= 0 or abs(abs(ax) / abs(ay) - 1) > 0.05: return None, 'scale or north'
    e_lo, e_hi = min(v for v, _ in te), max(v for v, _ in te); n_lo, n_hi = min(v for v, _ in tn), max(v for v, _ in tn)
    de = (e_hi - e_lo) / max(1, len({v for v, _ in te}) - 1); dn = (n_hi - n_lo) / max(1, len({v for v, _ in tn}) - 1)
    # readings written along a survey line share its angle (level, sideways or slanted); contour labels follow the contours at every angle:
    # keep angle groups (3 degree steps) holding 15+ numbers that are not whole 50s (contour levels are)
    vals = [t for t in vals if t[0] % 50 != 0]
    groups = collections.Counter(t[3] for t in vals)
    vals = [(v, x, y) for v, x, y, g in vals if groups[g] >= 15]
    # legend columns: 10+ numbers at one x, in order down the page
    cols = collections.defaultdict(list)
    for v, x, y in vals: cols[round(x / 2)].append((y, v))
    legend = set()
    for k, l in cols.items():
        if len(l) >= 10:
            l.sort(); vs = [v for _, v in l]
            if all(vs[i] < vs[i + 1] for i in range(len(vs) - 1)) or all(vs[i] > vs[i + 1] for i in range(len(vs) - 1)): legend.add(k)
    out = []
    for v, x, y in vals:
        if round(x / 2) in legend: continue
        e = (x - bx) / ax; n = (y - by) / ay
        if e_lo - de <= e <= e_hi + de and n_lo - dn <= n <= n_hi + dn: out.append((round(e, 1), round(n, 1), v))
    if len(out) < 80: return None, f'{len(out)} readings'
    sv = [v for *_, v in out]; d = [b - a for a, b in zip(sv, sv[1:]) if b != a]
    if d and max(sum(x > 0 for x in d), sum(x < 0 for x in d)) / len(d) > 0.85: return None, 'climbing numbers (fiducials)'
    vs = sorted(v for *_, v in out); med = vs[len(vs) // 2]; spread = vs[int(len(vs) * .95)] - vs[int(len(vs) * .05)]
    if not (50000 <= med <= 62000 and spread < 6000): return None, 'not magnetics'
    return out, f'{len(out)} readings, {1 / ax:.2f} m a point'

def work(job):
    db, tech, files = job
    import pymupdf
    pymupdf.TOOLS.mupdf_display_errors(False)
    con = sqlite3.connect(f'file:{db}?mode=ro', uri=True); rows = []; meta = {}; notes = []
    for f in files:
        cand = []
        for page, body in con.execute('select i.page, body from pageinfo i join pages on pages.rowid=i.id where i.file=? order by i.page', (f,)):
            meta[(f, page)] = page_meta(body)
            if len(NUMV.findall(body)) >= 80 and len(body) < 400000: cand.append(page)
        if not cand: continue
        path = next((os.path.join(d, f) for d in DIRS if os.path.exists(os.path.join(d, f))), None)
        if not path: notes.append(f'{f}: PDF not on disk'); continue
        try:
            with pymupdf.open(path) as doc:
                for p in cand[:80]:   # a report of 500 map pages is a data dump; the first 80 are plenty for a picture
                    if p > doc.page_count: continue
                    r, why = read_page(doc[p - 1])
                    notes.append(f'{f} p.{p}: {why}')
                    if r: rows.extend((e, n, v, f, p) for e, n, v in r)
        except Exception as ex: notes.append(f'{f}: {ex}')
    return tech, rows, meta, notes

if __name__ == '__main__':
    ap = argparse.ArgumentParser(); ap.add_argument('db'); ap.add_argument('surveys'); ap.add_argument('out'); ap.add_argument('--workers', type=int, default=8); ap.add_argument('--only'); ap.add_argument('--diag', help='write every report\'s page notes to this jsonl')
    a = ap.parse_args(); os.makedirs(a.out, exist_ok=True); t0 = time.time()
    import pyodbc
    from pyproj import Transformer
    kinds = collections.defaultdict(set)
    for l in open(a.surveys, encoding='utf-8'):
        r = json.loads(l)
        if r['kind'] in ('magnetics', 'air-magnetics'): kinds[r['id']].add(r['kind'])
    if a.only: kinds = {t: kinds.get(t, {'magnetics'}) for t in a.only.split(',')}
    drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
    q = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
    box = {t: (w, s, e, n) for t, w, s, e, n in q.execute('select TechId, MinLon, MinLat, MaxLon, MaxLat from AssessmentFiles where MinLon is not null')}
    hp = os.path.join(SITE, 'App_Data', 'held-reports.txt')
    if not os.path.exists(hp): sys.exit('no App_Data/held-reports.txt')
    held = {l.strip() for l in open(hp, encoding='utf-8') if l.strip() and not l.startswith('#')}
    con = sqlite3.connect(f'file:{a.db}?mode=ro', uri=True); files = collections.defaultdict(list)
    for f, t in con.execute('select file, tech_id from files'):
        if t in kinds and t in box and t not in held: files[t].append(f)
    jobs = [(a.db, t, sorted(fs)) for t, fs in files.items()]
    print(len(jobs), 'reports with a magnetic survey to look through', flush=True)
    placer = Placer(); idx = open(os.path.join(a.out, 'index-maps.jsonl'), 'w', encoding='utf-8'); n = kept = 0
    diag = open(a.diag, 'w', encoding='utf-8') if a.diag else None
    left = {j[1] for j in jobs}
    with mp.Pool(a.workers) as pool:
        it = pool.imap_unordered(work, jobs, chunksize=1)
        while True:
            # a few PDFs hold map pages with millions of vector strokes that pymupdf takes hours over: once nothing has finished for 5 minutes, stop and list them
            try: tech, rows, meta, notes = it.next(timeout=300)
            except StopIteration: break
            except mp.TimeoutError:
                print('stopped waiting for', len(left), 'reports:', ','.join(sorted(left)), flush=True); pool.terminate(); break
            left.discard(tech)
            n += 1
            if n % 500 == 0: print(f'{n}/{len(jobs)}, {kept} with readings, {time.time()-t0:.0f} s', flush=True)
            if a.diag and notes: diag.write(json.dumps({'id': tech, 'notes': notes}) + '\n')
            if len(rows) < 80: continue
            pts, share, zone, used_d, used_z = placer.place(rows, meta, box[tech], snap=2)
            datum = used_d.most_common(1)[0][0] if used_d else 'NAD83'
            if not pts: continue
            es = [p[0] for p in pts]; ns = [p[1] for p in pts]; span = max(max(es) - min(es), max(ns) - min(ns))
            pages = sorted({(f, p) for *_, f, p in rows})
            ok = share >= 0.8 and len(pts) >= 300
            rec = dict(id=tech, source='map', kinds=sorted(kinds[tech]), readings=len(pts), printed_rows=len(rows), pages=[list(x) for x in pages[:300]], pages_n=len(pages),
                       datum=datum, datums=dict(used_d), zone=zone, zones=dict(used_z), inside_share=round(share, 3), span_m=round(span), ok=ok, median_nt=round(statistics.median(p[2] for p in pts), 1),
                       why=None if ok else ('outside the work area' if share < 0.8 else 'under 300 spots'), notes=notes[:40])
            idx.write(json.dumps(rec) + '\n'); idx.flush()
            with open(os.path.join(a.out, tech + '-map.csv'), 'w', encoding='utf-8') as fo:
                fo.write('e,n,value_nt,file,page\n')
                for p in pts: fo.write(f'{p[0]},{p[1]},{p[2]},{p[3]},{p[4]}\n')
            kept += ok
    print(f'done: {n} reports looked at, {kept} with placed magnetic readings from maps, {time.time()-t0:.0f} s')
