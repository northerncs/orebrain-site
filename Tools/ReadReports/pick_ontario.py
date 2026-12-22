"""Ordered list of Ontario reports to fetch: one per township per round, each round taking the decade least covered so far, so any cut-off point is still
a province-wide spread. Leaves out the belt (belt-manifest.csv) and held reports.   python pick_ontario.py <list.csv> [how many, default 8000]"""
import collections, csv, os, random, re, sys, pyodbc
here = os.path.dirname(os.path.abspath(__file__)); kb = os.path.join(here, '..', '..', '..', 'Knowledge Base', 'data')
out = sys.argv[1]; want = int(sys.argv[2]) if len(sys.argv) > 2 else 8000
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
def db(n): return pyodbc.connect(f'Driver={{{drv}}};Server=.;Database={n};Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
skip = {r['tech_id'] for r in csv.DictReader(open(os.path.join(kb, 'belt-manifest.csv'), encoding='utf-8'))}
skip |= {l.strip() for l in open(os.path.join(here, '..', '..', 'App_Data', 'held-reports.txt'), encoding='utf-8') if l.strip() and l[0] != '#'}
k = db('kirklandgold_com')
skip |= {r[0] for r in k.execute('select file_id from eby.assessment_files where class_code<>0 or public_ok=0 or local_only=1')}
skip |= {r[0] for r in k.execute('select file_id from dbo.geo_assessment_files where class_code<>0 or public_ok=0')}
def dec(y): return 'none' if not y else 'pre1960' if y < 1960 else f'{y // 10 * 10}s'
tw = collections.defaultdict(lambda: collections.defaultdict(list)); avail = collections.Counter(); random.seed(2026)
for t, name, dist, y, wg in db('orebrain_dev').execute('select TechId, Township, District, YearTo, WorkGroup from AssessmentFiles order by TechId').fetchall():
    if t in skip or not re.fullmatch(r'[A-Za-z0-9]+', t): continue
    d = dec(y); tw[(dist, name)][d].append((t, name, dist, y or '', wg or '')); avail[d] += 1
for g in tw.values():
    for l in g.values(): random.shuffle(l)
got = collections.Counter(); used = collections.defaultdict(collections.Counter); rows = []
while len(rows) < want and tw:
    keys = sorted(tw); random.shuffle(keys)
    for key in keys:
        g = tw[key]; d = min(g, key=lambda x: (used[key][x], got[x] / avail[x], x))
        rows.append(g[d].pop()); got[d] += 1; used[key][d] += 1
        if not g[d]: del g[d]
        if not g: del tw[key]
        if len(rows) >= want: break
with open(out, 'w', newline='', encoding='utf-8') as f:
    w = csv.writer(f); w.writerow('tech_id,township,district,year,work'.split(',')); w.writerows(rows)
for n in (5000, len(rows)):
    s = rows[:n]; print(n, 'townships', len({(r[2], r[1]) for r in s}), 'decades', sorted(collections.Counter(dec(r[3]) for r in s).items()), 'districts', collections.Counter(r[2] for r in s).most_common(), 'drilling', sum('Drilling' in r[4] for r in s))
