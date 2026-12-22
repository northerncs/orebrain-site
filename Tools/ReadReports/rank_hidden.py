r"""Second short list (2026-12-21, FIRST DRAFT, free): townships with strong geology around their showings but little recorded work, so ground
where a find is more likely to have been missed. Companion to rank_areas.py (which favours rich, well-known camps).
   python Tools/ReadReports/rank_hidden.py <out.csv>   (run from Site\)
Only townships with little on the public record (at most 80 assessment files and 200 drill holes), then per township, out of 100:
geology 50 (best three metal showings on host rock, faults, contacts, nearby showings and deposits only: the grading table's own measures, current
weights), number of such showings 20, ground that can be got 30 (the grading table's "who holds it" measure). Townships with fewer than 2 metal showings, and showings in parks,
reserves or withdrawn ground, are left out; so are Southern Ontario (mostly private land, little filed work) and "discretionary"
occurrences (single holes, till samples). "Little recorded work" means little on the PUBLIC record; never call it unexplored."""
import csv, gzip, json, math, os, sys
from collections import defaultdict
import pyodbc
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
out = sys.argv[1]
KB = os.path.join('..', 'Knowledge Base', 'data')
book = json.load(gzip.open('App_Data/grading.json.gz'))
table = json.load(open('Data/Seed/grading-table.json', encoding='utf-8'))
w = {c['key']: c['weight'] for c in table['criteria']}
if os.path.exists('App_Data/grading-weights.json'): w.update(json.load(open('App_Data/grading-weights.json', encoding='utf-8'))['Weights'])
K = book['Keys']; GEO = ['rock', 'fault', 'contact', 'cluster', 'camp']
def part(s, keys):
    num = den = 0
    for k in keys:
        v = s['V'][K.index(k)]
        if v >= 0: num += w[k] * v; den += w[k]
    return num / den if den else 0
spots = defaultdict(list)
for s in book['Spots']:
    if s.get('Stop') or not s.get('Township') or s['District'] == 'Southern Ontario' or s['Status'].startswith('Discretionary'): continue
    spots[(s['Township'], s['District'])].append((part(s, GEO), s['V'][K.index('gettable')], s))

drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
cur = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
files = defaultdict(int); pos = defaultdict(lambda: [[], []])
for t, d, a, b, c, e in cur.execute('select Township, District, MinLat, MinLon, MaxLat, MaxLon from AssessmentFiles where Township is not null'):
    files[(t, d)] += 1
    if a is not None: pos[(t, d)][0].append((a + c) / 2); pos[(t, d)][1].append((b + e) / 2)
holes = defaultdict(int)
for t, d, n in cur.execute('select Township, District, count(*) from DrillHoles where Township is not null group by Township, District'): holes[(t, d)] = n

rows = []
for k, sp in spots.items():
    if len(sp) < 2: continue
    sp.sort(key=lambda x: -x[0]); top = sp[:3]
    geo = sum(x[0] for x in top) / len(top); good = sum(1 for x in sp if x[0] >= .6)
    # little recorded work is a gate, not a weight (as a weight the big camps came back on geology alone): at most 80 assessment files and 200 holes
    if files[k] > 80 or holes[k] > 200: continue
    get = sum(max(0, x[1]) for x in top) / len(top)
    pts = 50 * geo + 20 * min(1, math.log1p(good) / math.log1p(6)) + 30 * get
    la = [x[2]['Lat'] for x in sp]; lo = [x[2]['Lon'] for x in sp]
    rows.append(dict(township=k[0], district=k[1], points=round(pts, 1), geo=round(100 * geo), strong=good, showings=len(sp), files=files[k], holes=holes[k],
                     gettable=round(100 * get), lat=sum(la) / len(la), lon=sum(lo) / len(lo),
                     top=' | '.join(f"{x[2]['Name']} ({x[2]['Metals']}, {x[2]['Status']}, geology {round(100 * x[0])}, {x[2]['Holder']})" for x in top)))
rows.sort(key=lambda r: -r['points'])

def km(a, b): return 6371 * math.hypot(math.radians(a['lat'] - b['lat']), math.radians(a['lon'] - b['lon']) * math.cos(math.radians(a['lat'])))
pool = rows[:120]; areas = []; used = set()
for r in pool:
    if r['township'] + r['district'] in used: continue
    grp = [q for q in pool if q['township'] + q['district'] not in used and km(r, q) <= 15]
    for q in grp: used.add(q['township'] + q['district'])
    areas.append(grp)
    if len(areas) == 15: break
have = {r['tech_id'] for r in csv.DictReader(open(os.path.join(KB, 'ontario-manifest.csv'), encoding='utf-8')) if r['result'] == 'downloaded'}
with open(out, 'w', newline='', encoding='utf-8') as f:
    cw = csv.writer(f); cw.writerow(['area', 'lead_township', 'district', 'townships', 'points_lead', 'geology_lead', 'strong_showings', 'showings', 'files', 'drill_holes', 'gettable_lead', 'best_showings'])
    for i, g in enumerate(areas, 1):
        r = g[0]
        cw.writerow([i, r['township'], r['district'], ', '.join(q['township'] for q in g), r['points'], r['geo'], sum(q['strong'] for q in g), sum(q['showings'] for q in g),
                     sum(q['files'] for q in g), sum(q['holes'] for q in g), r['gettable'], r['top']])
        print(f"{i:2}. {r['township']} ({r['district']}) +{len(g)-1}: pts {r['points']}, geology {r['geo']}, {sum(q['strong'] for q in g)} strong of {sum(q['showings'] for q in g)} showings, "
              f"{sum(q['files'] for q in g)} files, {sum(q['holes'] for q in g)} holes, gettable {r['gettable']} | {', '.join(q['township'] for q in g[1:])}\n      {r['top']}")
print(f'\n{len(rows)} townships scored')
