r"""Build Data/Seed/short-list-areas.json for the admin-only /map layer "Short-listed areas" (Services/ShortList.cs, wwwroot/assets/ob-shortlist.js).
   python make_shortlist_layer.py          (run in Site\)
Reads the two short lists in ..\Knowledge Base\data: next-areas-01.csv (rank_areas.py, rich camps) and hidden-areas-01.csv (rank_hidden.py, strong geology,
little recorded work), plus hidden-areas-words-01.csv (score_words.py) when it is there. Each area's outline = the hull round the middles of the assessment
work areas in its townships (files more than 30 km from the area's middle left out), padded 1.5 km. That is where the work on file is, not a township line.
Our ranking method: Admins only, never for clients."""
import csv, json, math, os, statistics, sys
from collections import defaultdict
import pyodbc
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
KB = os.path.join('..', 'Knowledge Base', 'data')
def rd(n): p = os.path.join(KB, n); return list(csv.DictReader(open(p, encoding='utf-8'))) if os.path.exists(p) else []

drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
cur = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
pts = defaultdict(list)
for t, d, a, b, c, e in cur.execute('select Township, District, MinLat, MinLon, MaxLat, MaxLon from AssessmentFiles where Township is not null and MinLat is not null'):
    pts[(t, d)].append(((a + c) / 2, (b + e) / 2))

def hull(p):
    p = sorted(set(p))
    if len(p) < 3: return p
    def x(o, a, b): return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lo, up = [], []
    for q in p:
        while len(lo) >= 2 and x(lo[-2], lo[-1], q) <= 0: lo.pop()
        lo.append(q)
    for q in reversed(p):
        while len(up) >= 2 and x(up[-2], up[-1], q) <= 0: up.pop()
        up.append(q)
    return lo[:-1] + up[:-1]

def outline(towns, district):
    p = [q for t in towns for q in pts.get((t, district), [])]
    if not p:  # a township listed under another district name
        p = [q for t in towns for (tt, _), v in pts.items() if tt == t for q in v]
    if not p: return None, None
    mlat, mlon = statistics.median(q[0] for q in p), statistics.median(q[1] for q in p)
    k = math.cos(math.radians(mlat))
    p = [q for q in p if math.hypot(q[0] - mlat, (q[1] - mlon) * k) * 111 <= 30]
    pad = 1.5 / 111
    ring = [(la + pad * math.sin(a), lo + pad * math.cos(a) / k) for la, lo in p for a in [i * math.pi / 6 for i in range(12)]]
    h = hull(ring)
    return [[round(la, 5), round(lo, 5)] for la, lo in h], [round(mlat, 5), round(mlon, 5)]

words = {r['area']: r for r in rd('hidden-areas-words-01.csv')}
wrank = {r['area']: i + 1 for i, r in enumerate(sorted(words.values(), key=lambda r: -float(r['score'])))}
areas = []
for r in rd('next-areas-01.csv'):
    towns = [t.strip() for t in r['townships'].split(',')]
    ring, mid = outline(towns, r['district'])
    areas.append(dict(id=f"C{r['area']}", list='camps', rank=int(r['area']), name=', '.join(towns), district=r['district'], points=float(r['points_lead']),
                      files=int(r['files']), recent=int(r['recent_files']), strong=int(r['b_or_better']), best=r['best_showings'].split(' | '), mid=mid, ring=ring))
for r in rd('hidden-areas-01.csv'):
    towns = [t.strip() for t in r['townships'].split(',')]
    ring, mid = outline(towns, r['district'])
    h = 'H' + r['area']; w = words.get(h)
    areas.append(dict(id=h, list='hidden', rank=int(r['area']), name=', '.join(towns), district=r['district'], points=float(r['points_lead']),
                      files=int(r['files']), holes=int(r['drill_holes']), strong=int(r['strong_showings']), gettable=int(r['gettable_lead']),
                      best=r['best_showings'].split(' | '), mid=mid, ring=ring,
                      words=None if not w else dict(rank=wrank[h], score=float(w['score']), reports=int(w['reports']), withSign=int(w['reports_with_sign']),
                                                    gold=int(w['gold_reports']), base=int(w['base_reports']), lithium=int(w['lithium_reports']), sulphide=int(w['sulphide_reports']))))
miss = [a['id'] for a in areas if not a['ring']]
out = dict(made=__import__('datetime').date.today().isoformat(),
           note='FIRST DRAFT. Our points, not a geologist\'s. Outline = where the assessment work on file is (padded 1.5 km), not a township line.', areas=areas)
json.dump(out, open('Data/Seed/short-list-areas.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
print(len(areas), 'areas;', 'no outline:', miss or 'none')
