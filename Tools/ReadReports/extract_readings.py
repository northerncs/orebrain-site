"""Step 2 of the Ontario surveys layer (Graham 2026-12-25: "Start step 2"): magnetic readings printed with UTM points in filed reports -> one CSV per report.
Free, no AI: reads text.db pages of every report find_surveys.py found a magnetic survey in (surveys1.jsonl).
   python extract_readings.py <text.db> <surveys.jsonl> <out folder> [--workers 8] [--only id,id]
How a table is read (pymupdf text may keep rows on one line or put each cell on its own line, so rows are found by sequence, not by line):
  every number on the page in order; a row starts at an easting (6 digits, 200000-799999) next to a northing (7 digits, 4000000-5999999), either order;
  the row's magnetic value = its first other number between 40,000 and 70,000 nT. A page counts when it has 20+ such rows whose values have a median of
  50,000-62,000 nT (Ontario's field) and a spread under 6,000 nT. Sample, collar and claim tables have no such column, so they drop out.
Kept per report: readings (duplicates at the same spot averaged), pages, datum (NAD27 if the report says NAD 27 / NAD27 and never NAD 83, else NAD83; NAD27 points are
shifted to NAD83 with pyproj), zone (from the report's work area), and the share of points inside the work area box + 3 km (a wrong zone or column fails it).
Out: <out>/<id>.csv (e,n,value_nt,file,page; UTM NAD83 in the zone given), <out>/index.jsonl (one line per report). Values are as printed (no levelling)."""
import argparse, collections, json, math, multiprocessing as mp, os, re, sqlite3, statistics, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from readings_place import Placer, page_meta
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
NUM = re.compile(r'(?<![\w.])-?\d+(?:\.\d+)?(?![\w.])')
NAD27 = re.compile(r'\bNAD\s?-?\s?27\b|\bNAD\s?1927\b', re.I); NAD83 = re.compile(r'\bNAD\s?-?\s?83\b|\bNAD\s?1983\b|\bWGS\s?-?\s?84\b', re.I)

def isE(t): return 200000 <= t < 800000
def isN(t): return 4000000 <= t < 6000000

def page_rows(body):
    toks = []
    for m in NUM.finditer(body):
        try: toks.append(float(m.group(0)))
        except ValueError: pass
    starts = []
    for i in range(len(toks) - 1):
        a, b = toks[i], toks[i + 1]
        if isE(a) and isN(b): starts.append((i, a, b))
        elif isN(a) and isE(b): starts.append((i, b, a))
    rows = []
    for k, (i, e, n) in enumerate(starts):
        end = starts[k + 1][0] if k + 1 < len(starts) else min(len(toks), i + 12)
        if end - i > 14: end = i + 14
        v = next((t for t in toks[i + 2:end] if 40000 <= t <= 70000 and not isN(t)), None)
        if v is not None: rows.append((e, n, v))
    if len(rows) < 20: return None
    # a fiducial or sample number column only climbs (airborne anomaly lists): magnetics go up and down
    d = [b[2] - a[2] for a, b in zip(rows, rows[1:]) if b[2] != a[2]]
    if d and max(sum(x > 0 for x in d), sum(x < 0 for x in d)) / len(d) > 0.85: return None
    vals = [r[2] for r in rows]; med = statistics.median(vals)
    q = sorted(vals); spread = q[int(len(q) * .95)] - q[int(len(q) * .05)]
    if not (50000 <= med <= 62000 and spread < 6000): return None
    return rows

def work(job):
    db, tech, files = job
    con = sqlite3.connect(f'file:{db}?mode=ro', uri=True); out = []; meta = {}
    for f in files:
        for page, body in con.execute('select i.page, body from pageinfo i join pages on pages.rowid=i.id where i.file=? order by i.page', (f,)):
            meta[(f, page)] = page_meta(body)
            r = page_rows(body)
            if r: out.extend((e, n, v, f, page) for e, n, v in r)
    return tech, out, meta

if __name__ == '__main__':
    ap = argparse.ArgumentParser(); ap.add_argument('db'); ap.add_argument('surveys'); ap.add_argument('out'); ap.add_argument('--workers', type=int, default=8); ap.add_argument('--only')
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
    held = set()
    hp = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'App_Data', 'held-reports.txt')
    if not os.path.exists(hp): sys.exit('no App_Data/held-reports.txt')
    held = {l.strip() for l in open(hp, encoding='utf-8') if l.strip() and not l.startswith('#')}
    con = sqlite3.connect(f'file:{a.db}?mode=ro', uri=True); files = collections.defaultdict(list)
    for f, t in con.execute('select file, tech_id from files'):
        if t in kinds and t in box and t not in held: files[t].append(f)
    jobs = [(a.db, t, sorted(fs)) for t, fs in files.items()]
    print(len(jobs), 'reports with a magnetic survey to look through', flush=True)
    placer = Placer(); idx = open(os.path.join(a.out, 'index.jsonl'), 'w', encoding='utf-8'); n = kept = 0
    with mp.Pool(a.workers) as pool:
        for tech, rows, meta in pool.imap_unordered(work, jobs, chunksize=4):
            n += 1
            if n % 500 == 0: print(f'{n}/{len(jobs)}, {kept} with readings, {time.time()-t0:.0f} s', flush=True)
            if len(rows) < 100: continue
            pts, share, zone, used_d, used_z = placer.place(rows, meta, box[tech])
            datum = used_d.most_common(1)[0][0] if used_d else 'NAD83'
            if not pts: continue
            es = [p[0] for p in pts]; ns = [p[1] for p in pts]
            span = max(max(es) - min(es), max(ns) - min(ns))
            pages = sorted({(f, p) for *_, f, p in rows})
            ok = share >= 0.8 and len(pts) >= 300
            rec = dict(id=tech, kinds=sorted(kinds[tech]), readings=len(pts), printed_rows=len(rows), pages=[list(x) for x in pages[:300]], pages_n=len(pages),
                       datum=datum, datums=dict(used_d), zone=zone, zones=dict(used_z), inside_share=round(share, 3), span_m=round(span), ok=ok,
                       median_nt=round(statistics.median(p[2] for p in pts), 1), why=None if ok else ('outside the work area' if share < 0.8 else 'under 300 spots'))
            idx.write(json.dumps(rec) + '\n'); idx.flush()
            with open(os.path.join(a.out, tech + '.csv'), 'w', encoding='utf-8') as fo:
                fo.write('e,n,value_nt,file,page\n')
                for p in pts: fo.write(f'{p[0]},{p[1]},{p[2]},{p[3]},{p[4]}\n')
            kept += ok
    print(f'done: {n} reports looked at, {kept} with placed magnetic readings, {time.time()-t0:.0f} s')
