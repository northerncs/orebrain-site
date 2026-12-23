r"""The best of the remaining (non-drilling) Ontario reports, area by area (Graham 2026-12-22: "Queue the 15,000, can you do now").
   python Tools\ReadReports\make_rest_areas.py [N=15000]   (run from Site\)  Free: no AI, no downloads.
Every AFRI record not on disk yet (ontario-manifest.csv, ontario-manifest-06.csv), not in the KL-LL belt (belt-manifest.csv, downloaded
in full), not held (App_Data/held-reports.txt) and not on the drilling list (list 04, its own download). Townships ranked by the same
points as rank_areas.py, joined with neighbours within 15 km into areas; whole areas are taken in order until N reports; newest first
within an area. Writes Knowledge Base\data\ontario-list-06-rest-areas.csv (+ -summary.csv, one row per area)."""
import csv, gzip, json, math, os, sys
from collections import defaultdict
import pyodbc
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
N = int(sys.argv[1]) if len(sys.argv) > 1 else 15000
KB = os.path.join('..', 'Knowledge Base', 'data')
rd = lambda f: list(csv.DictReader(open(os.path.join(KB, f), encoding='utf-8'))) if os.path.exists(os.path.join(KB, f)) else []

done = defaultdict(list)
for f in ('ontario-manifest.csv', 'ontario-manifest-06.csv'):
    for r in rd(f): done[r['tech_id']].append(r['result'])
settled = {t for t, rs in done.items() if rs[-1] not in ('failed', 'record error')}
drill = {r['tech_id'] for r in rd('ontario-list-04-drill.csv')}
skip = settled | {r['tech_id'] for r in rd('belt-manifest.csv')} | drill
if os.path.exists('App_Data/held-reports.txt'): skip |= {l.strip() for l in open('App_Data/held-reports.txt', encoding='utf-8') if l.strip()}
mb = [float(r['mb']) for r in rd('ontario-manifest.csv') if r['mb'] and r['tech_id'] not in drill]
MB = sum(mb) / max(1, len(mb))   # average MB per PDF of the non-drilling downloads so far (a report can have several)

drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
cur = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
twp = defaultdict(lambda: {'files': 0, 'recent': 0, 'lat': [], 'lon': []})
by = defaultdict(list)
for tid, t, d, y, g, a, b, c, e in cur.execute('select TechId, Township, District, YearTo, WorkGroup, MinLat, MinLon, MaxLat, MaxLon from AssessmentFiles'):
    tid = str(tid)
    if t:
        x = twp[(t, d)]; x['files'] += 1
        if y and y >= 2010: x['recent'] += 1
        if a is not None: x['lat'].append((a + c) / 2); x['lon'].append((b + e) / 2)
    if tid not in skip: by[(t, d) if t else ('(no township)', d)].append((y or 0, tid, g or ''))

book = json.load(gzip.open('App_Data/grading.json.gz'))
table = json.load(open('Data/Seed/grading-table.json', encoding='utf-8'))
w = {c['key']: c['weight'] for c in table['criteria']}
if os.path.exists('App_Data/grading-weights.json'): w.update(json.load(open('App_Data/grading-weights.json', encoding='utf-8'))['Weights'])
W = [w.get(k, 0) for k in book['Keys']]
def score(s):
    num = den = 0
    for wi, v in zip(W, s['V']):
        if v >= 0: num += wi * v; den += wi
    return 100 * num / den if den else 0
spots = defaultdict(list)
for s in book['Spots']:
    if s.get('Stop') or not s.get('Township'): continue
    spots[(s['Township'], s['District'])].append(score(s))
def points(k):   # same as rank_areas.py
    x = twp[k]; sc = sorted(spots.get(k, []), reverse=True)
    best = sc[0] if sc else 0; good = sum(1 for v in sc if v >= 60)
    return (30 * best / 100 + 25 * min(1, math.log1p(good) / math.log1p(8))
            + 25 * min(1, math.log1p(x['recent']) / math.log1p(40)) + 20 * min(1, math.log1p(x['files']) / math.log1p(150)))
LOC = {k: (sum(x['lat']) / len(x['lat']), sum(x['lon']) / len(x['lon'])) for k, x in twp.items() if x['lat']}
def loc(k): return LOC.get(k)
def km(p, q): return 6371 * math.hypot(math.radians(p[0] - q[0]), math.radians(p[1] - q[1]) * math.cos(math.radians(p[0])))

pool = sorted((k for k in by if loc(k)), key=lambda k: -points(k))
used, order = set(), []
for k in pool:
    if k in used: continue
    grp = [q for q in pool if q not in used and km(loc(k), loc(q)) <= 15]
    used.update(grp); order.append((f'R{len(order)+1}', k[0], grp))

out = open(os.path.join(KB, 'ontario-list-06-rest-areas.csv'), 'w', newline='', encoding='utf-8'); cw = csv.writer(out)
cw.writerow(['tech_id', 'township', 'district', 'year', 'work', 'area'])
sm = open(os.path.join(KB, 'ontario-list-06-rest-areas-summary.csv'), 'w', newline='', encoding='utf-8'); sw = csv.writer(sm)
sw.writerow(['rank', 'area', 'lead_township', 'district', 'townships', 'reports', 'est_gb', 'cum_reports', 'cum_gb'])
cum = 0
for i, (tag, lead, keys) in enumerate(order, 1):
    if cum >= N: break
    rows = sorted(((y, tid, g, k) for k in keys for y, tid, g in by[k]), key=lambda z: -z[0])
    for y, tid, g, k in rows: cw.writerow([tid, k[0], k[1], y, g, tag])
    cum += len(rows)
    sw.writerow([i, tag, lead, keys[0][1], ', '.join(k[0] for k in keys), len(rows), round(len(rows) * MB / 1000, 1), cum, round(cum * MB / 1000, 1)])
    if i <= 15 or cum >= N: print(f'{i:3}. {tag:5} {lead} ({keys[0][1]}) +{len(keys)-1}: {len(rows)} reports, total {cum}, ~{cum*MB/1000:.0f} GB')
left = sum(len(v) for v in by.values())
print(f'{cum} reports in {i} areas listed, of {left} not on disk (non-drilling); avg {MB:.1f} MB a PDF so far')
