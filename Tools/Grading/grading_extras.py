r"""Data for three grading-table lines (2026-12-24). Public data, no AI, no cost. Run with python -I.
   python -I grading_extras.py <text.db> <worms .shp, no extension> <cdogs folder> <Data/Seed folder>
Writes into Data/Seed:
  grading-alteration.json  {report: [kinds]} for every report with a text layer in the free word search (text.db); kinds are
                           carbonate (ankerite, iron carbonate, ferroan dolomite, carbonatization), sericite, silica (silicification,
                           silica flooding), albite (albitization), fuchsite (fuchsite, mariposite), pyrite (pyritization). A page counts only
                           if one mention is not qualified: "no", "not", "absent", "without", "lack of", "weak", "minor", "trace", "slight",
                           "rare", "little" in the 30 characters before, or "absent"/"none" just after, leave that mention out.
  grading-gravity.json     [[lon, lat], ...] shallow gravity "worms" (horizontal-gradient maxima) in Ontario, the steeper half
                           (USGS McCafferty and Geological Survey of Canada, 2017; public domain / OGL-Canada).
  grading-lake-gold.json   [[lon, lat, pct], ...] GSC CDoGS lake-sediment / stream / till gold, percentile within its analysis method and
                           sample type (labs and years differ). pXRF gold is left out. The workbooks are only read, never run.
"""
import sys, re, json, sqlite3, glob, os, collections
import numpy as np, pandas as pd, openpyxl, shapefile

textdb, worms, cdogs, seed = sys.argv[1:5]
ONT = lambda x, y: -96 < x < -73 and 41 < y < 57.5

# 1. alteration words per report
c = sqlite3.connect(f'file:{textdb}?mode=ro', uri=True)
tech = dict(c.execute('select p.id, f.tech_id from pageinfo p join files f on f.file=p.file'))
KINDS = {'carbonate': ('ankerit* OR "iron carbonate" OR "ferroan dolomite" OR "fe carbonate" OR carbonatiz* OR carbonatis* OR "carbonate alteration"', r'ankerit\w*|iron carbonate|ferroan dolomite|fe[- ]carbonate|carbonati[sz]\w*|carbonate alteration'),
         'sericite': ('sericit*', r'sericit\w*'),
         'silica': ('silicif* OR "silica flooding" OR "silica flooded"', r'silicif\w*|silica flood\w*'),
         'albite': ('albitiz* OR albitis* OR albitic OR "albite alteration"', r'albiti[sz]\w*|albitic|albite alteration'),
         'fuchsite': ('fuchsit* OR mariposit*', r'fuchsit\w*|mariposit\w*'),
         'pyrite': ('pyritiz* OR pyritis* OR "pyritic alteration"', r'pyriti[sz]\w*|pyritic alteration')}
NEG = re.compile(r'\b(no|not|non|absent|without|lack\w*|minor|weak\w*|trace|traces|slight\w*|rare|rarely|little|nor)\b[\w\s,-]{0,20}$', re.I)
alt = {t: set() for (t,) in c.execute('select distinct tech_id from files where text_pages>0') if t}
for k, (q, rx) in KINDS.items():
    R = re.compile(rx, re.I)
    for rid, body in c.execute('select rowid, body from pages where pages match ?', (q,)):
        for m in R.finditer(body):
            if not NEG.search(body[max(0, m.start() - 30):m.start()]) and not re.search(r'\b(absent|none)\b', body[m.end():m.end() + 15], re.I):
                t = tech.get(rid)
                if t in alt: alt[t].add(k)
                break
json.dump({t: sorted(v) for t, v in sorted(alt.items())}, open(os.path.join(seed, 'grading-alteration.json'), 'w'), separators=(',', ':'))
print(len(alt), 'reports;', sum(1 for v in alt.values() if v), 'with an alteration word')

# 2. gravity worms, steeper half, Ontario
r = shapefile.Reader(worms); P = []
for sh, rec in zip(r.iterShapes(), r.iterRecords()):
    x, y = sh.points[0]
    if ONT(x, y): P.append((round(x, 4), round(y, 4), rec[0]))
med = float(np.median([p[2] for p in P]))
json.dump([[x, y] for x, y, s in P if s >= med], open(os.path.join(seed, 'grading-gravity.json'), 'w'), separators=(',', ':'))
print(len(P), 'worm points,', sum(1 for p in P if p[2] >= med), 'kept')

# 3. lake sediment / till gold
rows = []
for f in sorted(glob.glob(os.path.join(cdogs, 'svy*', '*.xlsx'))):
    wb = openpyxl.load_workbook(f, read_only=True)
    for ws in wb.worksheets:
        it = ws.iter_rows(values_only=True); h = next(it, None)
        if not h or 'Latitude_NAD83' not in h: continue
        au = [i for i, n in enumerate(h) if n and str(n).startswith('Au_') and 'pXRF' not in str(n)]
        if not au: continue
        la, lo = h.index('Latitude_NAD83'), h.index('Longitude_NAD83'); ty = h.index('Sample_Type_Name_en') if 'Sample_Type_Name_en' in h else None
        for v in it:
            if v[la] is None or not ONT(v[lo], v[la]): continue
            t = re.sub(r'.*"([^"]+)"\)$', r'\1', str(v[ty])) if ty is not None else ''
            if re.search(r'control|standard|blank', t, re.I): continue
            for i in au:
                if isinstance(v[i], (int, float)): rows.append((h[i], t, v[la], v[lo], v[i]))
d = pd.DataFrame(rows, columns=['col', 'type', 'lat', 'lon', 'au']).drop_duplicates()
d['pct'] = d.groupby(['col', 'type']).au.rank(pct=True)
json.dump([[round(a, 5), round(b, 5), round(p, 4)] for a, b, p in zip(d.lon, d.lat, d.pct)], open(os.path.join(seed, 'grading-lake-gold.json'), 'w'), separators=(',', ':'))
print(len(d), 'gold results')
