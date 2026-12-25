"""Step 2 of the Ontario surveys layer, VLF-EM: readings printed with UTM points in filed reports -> one CSV per report (free, no AI).
   python extract_vlf.py <text.db> <surveys.jsonl> <out folder> [--workers 8] [--only id,id]
Same row finding as extract_readings.py (a row starts at an easting next to a northing). The cells after the northing are numbered; a page counts when
  - it (or the page before it in the same file, with rows of the same length) names VLF columns: in-phase / inphase / IP, quadrature / out-phase / OP, Fraser, tilt, dip angle, VLF;
  - 20+ rows have the most common number of cells (other rows are left out: a missing cell would shift the columns);
  - one cell column is a signed reading: every value within -150..150, 10%+ of the values below 0 and 10%+ above, not climbing, not constant.
The first such column is taken (in-phase, or dip angle in older tables; quadrature and Fraser come after it in every table seen). Its heading is kept when the
page's heading lines line up one-to-one with the cells. Datum / zone / work-area check as extract_readings.py.
Out: <out>/<id>-vlf.csv (e,n,value,file,page) and <out>/index-vlf.jsonl."""
import argparse, collections, json, multiprocessing as mp, os, re, sqlite3, statistics, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from readings_place import Placer, page_meta
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
NUM = re.compile(r'(?<![\w.])-?\d+(?:\.\d+)?(?![\w.])')
VLFW = re.compile(r'in[- ]?phase|\binph\b|out[- ]?phase|quadrature|\bquad\b|fraser|\btilt\b|dip[- ]angle|\bvlf\b|\bip\b.{0,40}\bop\b', re.I | re.S)
NAD27 = re.compile(r'\bNAD\s?-?\s?27\b|\bNAD\s?1927\b', re.I); NAD83 = re.compile(r'\bNAD\s?-?\s?83\b|\bNAD\s?1983\b|\bWGS\s?-?\s?84\b', re.I)

def isE(t): return 200000 <= t < 800000
def isN(t): return 4000000 <= t < 6000000

def page_rows(body):
    toks = [float(m.group(0)) for m in NUM.finditer(body)]
    starts = []
    for i in range(len(toks) - 1):
        a, b = toks[i], toks[i + 1]
        if isE(a) and isN(b): starts.append((i, a, b))
        elif isN(a) and isE(b): starts.append((i, b, a))
    rows = []
    for k, (i, e, n) in enumerate(starts):
        end = starts[k + 1][0] if k + 1 < len(starts) else len(toks)
        cells = toks[i + 2:end]
        if k + 1 == len(starts) and rows: cells = cells[:len(rows[-1][2])]   # last row: as long as the others
        rows.append((e, n, cells))
    return rows

def pick(rows):
    if len(rows) < 20: return None
    mode, cnt = collections.Counter(len(c) for *_, c in rows).most_common(1)[0]
    if mode == 0 or cnt < 20 or cnt < 0.6 * len(rows): return None
    use = [r for r in rows if len(r[2]) == mode]
    for j in range(mode):
        v = [c[j] for *_, c in use]
        if not all(-150 <= x <= 150 for x in v): continue
        neg = sum(x < 0 for x in v) / len(v); pos = sum(x > 0 for x in v) / len(v)
        if neg < 0.1 or pos < 0.1: continue
        d = [b - a for a, b in zip(v, v[1:]) if b != a]
        if not d or max(sum(x > 0 for x in d), sum(x < 0 for x in d)) / len(d) > 0.85: continue
        if len(set(v)) < 5: continue
        return mode, j, [(e, n, c[j]) for e, n, c in use]
    return None

def heading(body, mode, j):
    """the column's heading: the heading lines between the northing heading and the first row, when there are just as many as cells
    (cells = everything up to the next row's easting, so headings before the easting count too)."""
    lines = [l.strip() for l in body.split('\n') if l.strip()]
    first = next((i for i, l in enumerate(lines) if any(isE(float(x)) or isN(float(x)) for x in NUM.findall(l))), None)
    if first is None: return None
    head = [l for l in lines[max(0, first - 40):first] if not NUM.search(l)]
    ie = next((k for k, l in enumerate(head) if re.search(r'east|^x$|utm.?e|^e$', l, re.I)), None)
    if ie is None or ie + 1 >= len(head) or not re.search(r'north|^y$|utm.?n|^n$', head[ie + 1], re.I): return None
    after = head[ie + 2:]   # headings after the northing come first in the cells; ones before the easting (line, station) end them
    return after[j] if j < len(after) <= mode else None

def work(job):
    db, tech, files = job
    con = sqlite3.connect(f'file:{db}?mode=ro', uri=True); out = []; meta = {}; heads = collections.Counter()
    for f in files:
        prev = None   # (cells per row) of the last VLF page in this file
        for page, body in con.execute('select i.page, body from pageinfo i join pages on pages.rowid=i.id where i.file=? order by i.page', (f,)):
            meta[(f, page)] = page_meta(body)
            rows = page_rows(body)
            if len(rows) < 20: prev = None if not rows else prev; continue
            p = pick(rows)
            if not p: prev = None; continue
            mode, j, r = p
            named = bool(VLFW.search(body))
            if not named and prev != (mode, j): continue
            prev = (mode, j)
            h = heading(body, mode, j)
            if h: heads[h] += 1
            out.extend((e, n, v, f, page) for e, n, v in r)
    return tech, out, meta, heads.most_common(3)

if __name__ == '__main__':
    ap = argparse.ArgumentParser(); ap.add_argument('db'); ap.add_argument('surveys'); ap.add_argument('out'); ap.add_argument('--workers', type=int, default=8); ap.add_argument('--only')
    a = ap.parse_args(); os.makedirs(a.out, exist_ok=True); t0 = time.time()
    import pyodbc
    from pyproj import Transformer
    kinds = collections.defaultdict(set)
    for l in open(a.surveys, encoding='utf-8'):
        r = json.loads(l)
        if r['kind'] in ('vlf', 'air-vlf'): kinds[r['id']].add(r['kind'])
    if a.only: kinds = {t: kinds.get(t, {'vlf'}) for t in a.only.split(',')}
    drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
    q = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
    box = {t: (w, s, e, n) for t, w, s, e, n in q.execute('select TechId, MinLon, MinLat, MaxLon, MaxLat from AssessmentFiles where MinLon is not null')}
    hp = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'App_Data', 'held-reports.txt')
    if not os.path.exists(hp): sys.exit('no App_Data/held-reports.txt')
    held = {l.strip() for l in open(hp, encoding='utf-8') if l.strip() and not l.startswith('#')}
    con = sqlite3.connect(f'file:{a.db}?mode=ro', uri=True); files = collections.defaultdict(list)
    for f, t in con.execute('select file, tech_id from files'):
        if t in kinds and t in box and t not in held: files[t].append(f)
    jobs = [(a.db, t, sorted(fs)) for t, fs in files.items()]
    print(len(jobs), 'reports with a VLF survey to look through', flush=True)
    placer = Placer(); idx = open(os.path.join(a.out, 'index-vlf.jsonl'), 'w', encoding='utf-8'); n = kept = 0
    with mp.Pool(a.workers) as pool:
        for tech, rows, meta, heads in pool.imap_unordered(work, jobs, chunksize=4):
            n += 1
            if n % 500 == 0: print(f'{n}/{len(jobs)}, {kept} with readings, {time.time()-t0:.0f} s', flush=True)
            if len(rows) < 100: continue
            pts, share, zone, used_d, used_z = placer.place(rows, meta, box[tech])
            datum = used_d.most_common(1)[0][0] if used_d else 'NAD83'
            pages = sorted({(f, p) for *_, f, p in rows})
            ok = share >= 0.8 and len(pts) >= 300
            rec = dict(id=tech, kinds=sorted(kinds[tech]), readings=len(pts), printed_rows=len(rows), pages=[list(x) for x in pages[:300]], pages_n=len(pages),
                       datum=datum, datums=dict(used_d), zone=zone, zones=dict(used_z), inside_share=round(share, 3), ok=ok, column=heads[0][0] if heads else None, headings=heads,
                       why=None if ok else ('outside the work area' if share < 0.8 else 'under 300 spots'))
            idx.write(json.dumps(rec) + '\n'); idx.flush()
            with open(os.path.join(a.out, tech + '-vlf.csv'), 'w', encoding='utf-8') as fo:
                fo.write('e,n,value,file,page\n')
                for p in pts: fo.write(f'{p[0]},{p[1]},{p[2]},{p[3]},{p[4]}\n')
            kept += ok
    print(f'done: {n} reports looked at, {kept} with placed VLF readings, {time.time()-t0:.0f} s')
