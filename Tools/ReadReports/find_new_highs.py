"""Free scan (no AI) of the newest assessment reports for strong results on little-worked ground (Graham 2026-12-26: "keep going with what you recommend").
   python -I find_new_highs.py <text.db> <out.csv> [--since 2020] [--km 5]
For each report filed since <since>: best gold (g/t), copper / nickel / lithium (%) found in its own page text, with the page; an "over N m" right after a value
makes it an interval (drill core or channel), else it is a sample (grab, chip, soil...). Then how many older reports (YearTo < since - 5) have their centre
within <km> km, from AssessmentFiles. Numbers come from page text, OCR included: every value must be checked on the page before anyone relies on it.
Values above the caps (gold 1,000 g/t, Cu/Ni 40 %, Li2O 8 %) are dropped as detection limits, units or OCR noise."""
import collections, csv, math, re, sqlite3, sys, pyodbc
db, out = sys.argv[1], sys.argv[2]
since = int(sys.argv[sys.argv.index('--since') + 1]) if '--since' in sys.argv else 2020
km = float(sys.argv[sys.argv.index('--km') + 1]) if '--km' in sys.argv else 5
N = r'(\d{1,4}(?:[.,]\d{1,3})?)'
OVER = r'(?:\s*(?:over|across|/)\s*(\d{1,3}(?:\.\d{1,2})?)\s*(?:m\b|metres|meters))?'
PAT = {'Au g/t': (re.compile(N + r'\s*(?:g/t|gpt|g/tonne|grams per tonne)\s*(?:Au|gold)' + OVER, re.I), 1000),
       'Cu %': (re.compile(N + r'\s*%\s*(?:Cu|copper)\b' + OVER, re.I), 40),
       'Ni %': (re.compile(N + r'\s*%\s*(?:Ni|nickel)\b' + OVER, re.I), 40),
       'Li2O %': (re.compile(N + r'\s*%\s*Li2O\b' + OVER, re.I), 8)}
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
q = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
meta = {str(r[0]): r for r in q.execute('select TechId, YearTo, Township, PerformedFor, Property, (MinLat+MaxLat)/2, (MinLon+MaxLon)/2 from AssessmentFiles where MinLat is not null')}
# older reports on a 0.1-degree grid for the "earlier work nearby" count
grid = collections.defaultdict(list)
for t, m in meta.items():
    if (m[1] or 0) < since - 5: grid[(int(m[5] * 10), int(m[6] * 10))].append((m[5], m[6]))
def older_near(lat, lon):
    n = 0
    for i in range(int(lat * 10) - 1, int(lat * 10) + 2):
        for j in range(int(lon * 10) - 2, int(lon * 10) + 3):
            for a, b in grid[(i, j)]:
                if math.hypot((a - lat) * 111, (b - lon) * 111 * math.cos(math.radians(lat))) <= km: n += 1
    return n
recent = {t for t, m in meta.items() if (m[1] or 0) >= since}
con = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
best = {}   # (tech_id, metal, kind) -> (value, metres, file, page, snippet)
files = [(f, t) for f, t in con.execute('select file, tech_id from files') if t in recent]
print(len(recent), 'reports since', since, '|', len(files), 'PDFs in the word search', flush=True)
for i, (f, t) in enumerate(files):
    if i % 500 == 0: print(i, 'files', flush=True)
    for page, body in con.execute('select i.page, c.c0 from pageinfo i join pages_content c on c.id = i.id where i.file = ?', (f,)):
        for metal, (rx, cap) in PAT.items():
            for m in rx.finditer(body or ''):
                try: v = float(m[1].replace(',', '.'))
                except ValueError: continue
                if v <= 0 or v > cap: continue
                metres = float(m[2]) if m[2] else None
                kind = 'interval' if metres else 'sample'
                key = (t, metal, kind); score = v * (metres or 1)
                if key not in best or score > best[key][0] * (best[key][1] or 1):
                    s = re.sub(r'\s+', ' ', body[max(0, m.start() - 70): m.end() + 40])
                    best[key] = (v, metres, f, page, s)
rows = []
for (t, metal, kind), (v, metres, f, page, s) in best.items():
    m = meta[t]
    rows.append(dict(tech_id=t, year=m[1], township=m[2] or '', performed_for=m[3] or '', property=m[4] or '', lat=round(m[5], 4), lon=round(m[6], 4),
                     metal=metal, kind=kind, value=v, metres=metres or '', file=f, page=page, older_reports_within_km=older_near(m[5], m[6]), text=s))
rows.sort(key=lambda r: (r['metal'], -r['value'] * (r['metres'] or 1)))
with open(out, 'w', newline='', encoding='utf-8') as fh:
    w = csv.DictWriter(fh, fieldnames=list(rows[0])); w.writeheader(); w.writerows(rows)
print('FINISHED', len(rows), 'rows from', len({r['tech_id'] for r in rows}), 'reports ->', out)
