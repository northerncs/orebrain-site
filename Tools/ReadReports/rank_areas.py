r"""Which areas of Ontario to download in full next (2026-12-20, FIRST DRAFT). Free: no AI, no downloads.
   python rank_areas.py <out.csv>   (run from Site\)
Per township: the grading table's showings (App_Data/grading.json.gz, Admin > Grading table weights), how much assessment work is on file,
how much of it is recent (interest now), and what share is already downloaded. Townships already downloaded in full (the KL-LL belt) are left out.
Top townships are then joined with neighbours within 15 km into areas. The points are ours and need a geologist's eye, like the grading table."""
import csv, gzip, json, math, os, sqlite3, sys
from collections import defaultdict
import pyodbc
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
out = sys.argv[1]
KB = os.path.join('..', 'Knowledge Base', 'data')

# 1. grading table: score every spot with the current weights (a criterion at -1 = not measured, left out of that spot's total)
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
    if s.get('Stop') or not s.get('Township'): continue   # parks, reserves, withdrawn: off the normal list
    spots[(s['Township'], s['District'])].append((score(s), s))

# 2. assessment work on file per township, and where it is
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
cur = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
twp = defaultdict(lambda: {'files': 0, 'recent': 0, 'drill': 0, 'lat': [], 'lon': [], 'ids': set()})
for tid, t, d, y, g, a, b, c, e in cur.execute('select TechId, Township, District, YearTo, WorkGroup, MinLat, MinLon, MaxLat, MaxLon from AssessmentFiles where Township is not null'):
    x = twp[(t, d)]; x['files'] += 1; x['ids'].add(tid)
    if y and y >= 2010: x['recent'] += 1
    if g and 'Drill' in g: x['drill'] += 1
    if a is not None: x['lat'].append((a + c) / 2); x['lon'].append((b + e) / 2)

# 3. what is on disk already: the KL-LL belt (all of it) and the Ontario-wide sample
belt = {r['tech_id'] for r in csv.DictReader(open(os.path.join(KB, 'belt-manifest.csv'), encoding='utf-8'))}
have = {r['tech_id'] for r in csv.DictReader(open(os.path.join(KB, 'ontario-manifest.csv'), encoding='utf-8')) if r['result'] == 'downloaded'}
mb = [float(r['mb']) for r in csv.DictReader(open(os.path.join(KB, 'ontario-manifest.csv'), encoding='utf-8')) if r['mb']]
MB = sum(mb) / len(mb)

rows = []
for k, x in twp.items():
    if not x['lat'] or len(x['ids'] & belt) > .5 * x['files']: continue   # no location, or the belt (already downloaded in full)
    sc = sorted((s for s, _ in spots.get(k, [])), reverse=True)
    best = sc[0] if sc else 0
    good = sum(1 for s in sc if s >= 60)                                   # B or better
    # points: best showing 30, number of B+ showings 25, recent work 25, all work on file 20 (logs, so big camps don't swamp everything)
    pts = (30 * best / 100 + 25 * min(1, math.log1p(good) / math.log1p(8))
           + 25 * min(1, math.log1p(x['recent']) / math.log1p(40)) + 20 * min(1, math.log1p(x['files']) / math.log1p(150)))
    top = sorted(spots.get(k, []), key=lambda p: -p[0])[:3]
    rows.append(dict(township=k[0], district=k[1], points=round(pts, 1), best=round(best), b_or_better=good, files=x['files'], recent=x['recent'],
                     drilling=x['drill'], downloaded=len(x['ids'] & have), lat=sum(x['lat']) / len(x['lat']), lon=sum(x['lon']) / len(x['lon']),
                     top=' | '.join(f"{s['Name']} ({s['Metals']}, {s['Status']}, {round(p)})" for p, s in top)))
rows.sort(key=lambda r: -r['points'])

# 4. join top townships with neighbours within 15 km into areas (best township first)
def km(a, b): return 6371 * math.hypot(math.radians(a['lat'] - b['lat']), math.radians(a['lon'] - b['lon']) * math.cos(math.radians(a['lat'])))
pool = rows[:120]; areas = []; used = set()
for r in pool:
    if r['township'] + r['district'] in used: continue
    grp = [q for q in pool if q['township'] + q['district'] not in used and km(r, q) <= 15]
    for q in grp: used.add(q['township'] + q['district'])
    areas.append(grp)
    if len(areas) == 15: break
with open(out, 'w', newline='', encoding='utf-8') as f:
    cw = csv.writer(f); cw.writerow(['area', 'lead_township', 'district', 'townships', 'points_lead', 'files', 'downloaded', 'to_download', 'est_gb', 'recent_files', 'b_or_better', 'best_showings'])
    for i, g in enumerate(areas, 1):
        files = sum(q['files'] for q in g); dl = sum(q['downloaded'] for q in g)
        cw.writerow([i, g[0]['township'], g[0]['district'], ', '.join(q['township'] for q in g), g[0]['points'], files, dl, files - dl,
                     round((files - dl) * MB / 1000, 1), sum(q['recent'] for q in g), sum(q['b_or_better'] for q in g), g[0]['top']])
        print(f"{i:2}. {g[0]['township']} ({g[0]['district']}) +{len(g)-1}: pts {g[0]['points']}, {files} files ({files-dl} to get, ~{(files-dl)*MB/1000:.1f} GB), "
              f"{sum(q['recent'] for q in g)} since 2010, {sum(q['b_or_better'] for q in g)} B+ showings | {', '.join(q['township'] for q in g[1:])}\n      {g[0]['top']}")
print(f'\n{len(rows)} townships scored; average report {MB:.1f} MB')
