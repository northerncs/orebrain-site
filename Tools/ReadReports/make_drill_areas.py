r"""Drilling download, area by area (Graham 2026-12-22: "Yes, area by area"). Free: no AI, no downloads.
   python Tools\ReadReports\make_drill_areas.py   (run from Site\)
Takes list 04 (Ontario-wide drilling reports), drops what the manifest already has, and puts the rest in area order:
first the remaining areas of next-areas-01.csv (6, 7, ... in their order), then every other township by the same points as
rank_areas.py, joined with neighbours within 15 km into areas. Within an area: newest first.
Writes Knowledge Base\data\ontario-list-05-drill-areas.csv (same columns as the other lists, area = 'N6', 'A16', ...)
and ontario-list-05-drill-areas-summary.csv (one row per area: reports, est. GB)."""
import csv, gzip, json, math, os, sys
from collections import defaultdict
import pyodbc
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
KB = os.path.join('..', 'Knowledge Base', 'data')
rd = lambda f: list(csv.DictReader(open(os.path.join(KB, f), encoding='utf-8')))

l4 = rd('ontario-list-04-drill.csv')
done = defaultdict(list)
for r in rd('ontario-manifest.csv'): done[r['tech_id']].append(r['result'])
left = [r for r in l4 if not (r['tech_id'] in done and done[r['tech_id']][-1] not in ('failed', 'record error'))]
ids = {r['tech_id'] for r in l4}
mbs = defaultdict(float)
for r in rd('ontario-manifest.csv'):
    if r['tech_id'] in ids and r['mb']: mbs[r['tech_id']] += float(r['mb'])
MB = sum(mbs.values()) / max(1, len(mbs))          # average MB per drilling report so far (all its PDFs)

# township, location and year of each report
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
cur = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
info = {}
twp = defaultdict(lambda: {'files': 0, 'recent': 0, 'lat': [], 'lon': []})
for tid, t, d, y, a, b, c, e in cur.execute('select TechId, Township, District, YearTo, MinLat, MinLon, MaxLat, MaxLon from AssessmentFiles'):
    info[str(tid)] = (t, d, y or 0)
    if not t: continue
    x = twp[(t, d)]; x['files'] += 1
    if y and y >= 2010: x['recent'] += 1
    if a is not None: x['lat'].append((a + c) / 2); x['lon'].append((b + e) / 2)

# grading-table points per township, as rank_areas.py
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
def points(k):
    x = twp[k]; sc = sorted(spots.get(k, []), reverse=True)
    best = sc[0] if sc else 0; good = sum(1 for v in sc if v >= 60)
    return (30 * best / 100 + 25 * min(1, math.log1p(good) / math.log1p(8))
            + 25 * min(1, math.log1p(x['recent']) / math.log1p(40)) + 20 * min(1, math.log1p(x['files']) / math.log1p(150)))

# group the leftover reports by township
by = defaultdict(list)
for r in left:
    t, d, y = info.get(r['tech_id'], (None, None, 0))
    by[(t, d) if t else ('(no township)', r['district'])].append((y, r))

# 1. remaining named areas from next-areas-01.csv, in their order
order, used = [], set()
nxt = rd('next-areas-01.csv')
names = defaultdict(set)
for k in by: names[k[0]].add(k)
for a in nxt:
    keys = []
    for t in a['townships'].split(', '):
        ks = names.get(t, set())
        if len(ks) > 1: ks = {k for k in ks if k[1] == a['district']}   # same name in two districts: the area's own
        keys += [k for k in ks if k not in used]
    if keys: order.append((f"N{a['area']}", a['lead_township'], keys)); used.update(keys)
# 2. everything else: best township first, joined with neighbours within 15 km
def loc(k):
    x = twp.get(k)
    return (sum(x['lat']) / len(x['lat']), sum(x['lon']) / len(x['lon'])) if x and x['lat'] else None
def km(p, q): return 6371 * math.hypot(math.radians(p[0] - q[0]), math.radians(p[1] - q[1]) * math.cos(math.radians(p[0])))
pool = sorted((k for k in by if k not in used and loc(k)), key=lambda k: -points(k))
n = len(order)
for k in pool:
    if k in used: continue
    grp = [q for q in pool if q not in used and km(loc(k), loc(q)) <= 15]
    used.update(grp); n += 1; order.append((f'A{n}', k[0], grp))
rest = [k for k in by if k not in used]                  # no location: last
if rest: order.append(('Z', '(no location)', rest))

out = open(os.path.join(KB, 'ontario-list-05-drill-areas.csv'), 'w', newline='', encoding='utf-8'); cw = csv.writer(out)
cw.writerow(['tech_id', 'township', 'district', 'year', 'work', 'area'])
sm = open(os.path.join(KB, 'ontario-list-05-drill-areas-summary.csv'), 'w', newline='', encoding='utf-8'); sw = csv.writer(sm)
sw.writerow(['rank', 'area', 'lead_township', 'district', 'townships', 'reports', 'est_gb', 'cum_reports', 'cum_gb'])
cum = 0
for i, (tag, lead, keys) in enumerate(order, 1):
    rows = sorted((yr for k in keys for yr in [(y, r, k) for y, r in by[k]]), key=lambda z: -z[0])
    for y, r, k in rows: cw.writerow([r['tech_id'], k[0], k[1], y or r['year'], r['work'], tag])
    cum += len(rows)
    sw.writerow([i, tag, lead, keys[0][1], ', '.join(k[0] for k in keys), len(rows), round(len(rows) * MB / 1000, 1), cum, round(cum * MB / 1000, 1)])
    if i <= 25: print(f'{i:3}. {tag:5} {lead} ({keys[0][1]}) +{len(keys)-1}: {len(rows)} reports, ~{len(rows)*MB/1000:.1f} GB, total ~{cum*MB/1000:.0f} GB')
print(f'{len(left)} left of {len(l4)}; {len(order)} areas; average drilling report so far {MB:.1f} MB')
