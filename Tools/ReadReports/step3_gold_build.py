"""Step 3: gold samples read by the AI readers -> one points file for the /map layer (free, no AI here).

python step3_gold_build.py <out json> <run folder>[:<reader output subfolder>] ...
  e.g. python step3_gold_build.py ../../App_Data/ontario-surveys/gold-samples.json D:/.../trial3:out_gold D:/.../gold1:out
Each run folder holds picks.json (gold = [tech, file, page]) and the readers' <base>.json files.
- Every row is placed on the ground in NAD 83 (datum / zone: as the page says, else as an earlier page of the same file said, else the report as a whole,
  else NAD 83 and the work area's zone: same rules as readings_place.Placer, but each sample kept apart, never averaged).
  Rows outside the report's work-area box (+ ~4 km) are left out as misreads (a typo in a coordinate).
- Unit: as printed on the page. Where the page prints only "Au", the report's own text is searched for "Au ppb" / "ppb Au" / "Au (g/t)"... (lab certificates);
  a single unit found there is used and said so (unitFrom = that page), several or none = "not printed".
- Drill core / RC chips are kept in the file with their type but the layer leaves them out (they are not surface samples).
- Held reports (App_Data/held-reports.txt) are never written.
"""
import collections, json, os, re, sqlite3, sys
import pyodbc
from readings_place import page_meta
from pyproj import Transformer

OUT = sys.argv[1]
RUNS = [(a.rsplit(':', 1) if re.search(r':[^/\\]+$', a[2:]) else (a, 'out_gold')) for a in sys.argv[2:]]
HERE = os.path.dirname(os.path.abspath(__file__))
held = {l.strip() for l in open(os.path.join(HERE, '..', '..', 'App_Data', 'held-reports.txt'), encoding='utf-8') if l.strip() and not l.startswith('#')}
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
q = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
box = {t: (w, s, e, n) for t, w, s, e, n in q.execute('select TechId, MinLon, MinLat, MaxLon, MaxLat from AssessmentFiles where MinLon is not null')}
tdb = sqlite3.connect('file:D:/OreBrain-reports/ontario/text.db?mode=ro', uri=True)

UNITS = {'ppt': 0.001, 'ppb': 1, 'ppm': 1000, 'g/t': 1000, 'oz/t': 34285.7, '%': 1e7}   # ppt = parts per trillion (MMI labs)
UW = r'(ppb|ppm|g/t|g/mt|gpt|oz/t|opt|oz/ton)'
U1 = re.compile(r'\bAu\b[\s\-_(\[]{0,3}' + UW + r'(?![a-z])', re.I)
U2 = re.compile(r'(?<![a-z])' + UW + r'[\s\-_)\]]{0,3}Au\b', re.I)
def norm_unit(u):
    u = (u or '').strip().lower()
    return {'g/mt': 'g/t', 'gpt': 'g/t', 'opt': 'oz/t', 'oz/ton': 'oz/t'}.get(u, u)

ucache = {}
def report_unit(f):
    """The gold unit the report's own text gives (lab certificates), with the page; None if none or several."""
    if f in ucache: return ucache[f]
    c = collections.Counter(); first = {}
    for p, b in tdb.execute('select i.page, body from pages join pageinfo i on i.id=pages.rowid where i.file=?', (f,)):
        for m in list(U1.finditer(b)) + list(U2.finditer(b)):
            u = norm_unit(m.group(1)); c[u] += 1; first.setdefault(u, p)
    if not c: r = None
    else:
        (u, n), *rest = c.most_common()
        r = (u, first[u]) if not rest or n >= 4 * rest[0][1] else None   # one unit clearly ahead, else leave it
    ucache[f] = r; return r

tf = {}
def T(d, z, oz):
    k = (d, z, oz)
    if k not in tf: tf[k] = (Transformer.from_crs((26700 if d == 'NAD27' else 26900) + z, 4326, always_xy=True), Transformer.from_crs(4326, 26900 + oz, always_xy=True))
    return tf[k]

def num(v):
    v = str(v or '').strip()
    v = v.replace(',', '.') if re.match(r'^[<>]?\s*\d+,\d{1,2}$', v) else v.replace(',', '')   # '1,5' = a decimal comma; '1,250' = thousands
    if re.match(r'^(<|less|bdl|nd|n\.d\.|nil|tr|-+$)', v, re.I): return 0.0, True
    m = re.match(r'^>?\s*(\d+(?:\.\d+)?)$', v)
    return (float(m.group(1)), False) if m else (None, False)

C = collections.Counter(); pts = []; pages_out = []; seen = {}
# pages a reader flagged as not gold assays (gold-grain counts, MMI ratios): read, but never mapped
SKIP = {'20000023796-p246', '42D16SW2007-p116', '20000017995-p15'}
FIRE = re.compile(r'final|fire|\bfa\b|grav', re.I)   # a fire-assay / final column beats a quick ICP one for the same sample
for run, sub in RUNS:
    picks = json.load(open(f'{run}/picks.json'))
    by_rep = collections.defaultdict(list)
    for t, f, p in picks['gold']: by_rep[t].append((f, p))
    for t, fps in by_rep.items():
        if t in held: C['held skipped'] += len(fps); continue
        if t not in box: C['no work area'] += len(fps); continue
        w, s, e, n = box[t]; oz = int(((w + e) / 2 + 180) // 6) + 1
        reads = {}
        for f, p in sorted(fps):
            fn = f'{run}/{sub}/{f[:-4]}-p{p}.json'
            if not os.path.exists(fn): C['pages not read'] += 1; continue
            try: reads[(f, p)] = json.load(open(fn, encoding='utf-8'))
            except Exception: C['bad json'] += 1; continue
        meta = {}
        for (f, p), r in reads.items():
            tx = f'{run}/gold/{f[:-4]}-p{p}.txt'
            pd, pz = page_meta(open(tx, encoding='utf-8').read()) if os.path.exists(tx) else (None, None)
            d = r.get('datum') if r.get('datum') in ('NAD27', 'NAD83') else pd
            z = r.get('zone') if isinstance(r.get('zone'), int) and 15 <= r.get('zone') <= 18 else pz
            meta[(f, p)] = (d, z)
        all_d = collections.Counter(d for d, _ in meta.values() if d)
        rep_d = 'NAD27' if all_d['NAD27'] and not all_d['NAD83'] else 'NAD83'
        cur = {}; eff = {}
        for (f, p) in sorted(meta):
            cd, cz = cur.get(f, (None, None)); d, z = meta[(f, p)]; cd = d or cd; cz = z or cz; cur[f] = (cd, cz); eff[(f, p)] = (cd or rep_d, cz or oz)
        for (f, p), r in reads.items():
            C['pages'] += 1
            if f'{f[:-4]}-p{p}' in SKIP: C['pages left out by hand'] += 1; continue
            if not r.get('has_gold_table'): C['pages without gold'] += 1; continue
            unit = norm_unit(r.get('gold_unit')); ufrom = None; pct = False
            if unit == '%': unit = None; pct = True; C['pages with gold in % (shown grey)'] += 1   # 0.097 % = 970 g/t over many rocks: a ppm column misheaded, not to be guessed
            if unit not in UNITS and not pct:
                ru = report_unit(f)
                if ru and ru[0] in UNITS:
                    vals = sorted(v for v in (num(x.get('au'))[0] for x in r.get('rows') or [] if isinstance(x, dict)) if v)
                    med = vals[len(vals) // 2] if vals else 0
                    rocky = (r.get('sample_type') or '').lower() in ('rock', 'channel', 'trench', 'unknown')
                    # the report's text names a unit for its lab certificates, which may not be this table's:
                    # soil 1, 5, 22 under a report that says g/t elsewhere are ppb. Use it only where it fits.
                    if ru[0] == 'ppb' or (rocky and med < 1): unit, ufrom = ru[0], ru[1]; C['unit from report text'] += 1
                    else: unit = None; C['unit not printed (report text unit does not fit)'] += 1
                else: unit = None; C['unit not printed'] += 1
            if unit in ('g/t', 'ppm', '%', 'oz/t'):
                vals = [num(x.get('au'))[0] for x in r.get('rows') or [] if isinstance(x, dict)]
                vals = [v for v in vals if v is not None]
                # a heading that says g/t over values like 6500 or >30,000: the lab's ppb printed under the wrong heading
                med = sorted(vals)[len(vals) // 2] if vals else 0
                surface = (r.get('sample_type') or '').lower() in ('soil', 'till', 'humus', 'mmi', 'biogeochem', 'lake sediment', 'stream sediment')
                # ...and soil or till whose middle value is 1+ "ppm"/"g/t" (no soil survey runs like that): ppb too
                if vals and ((max(vals) > 1000 and med > 20) or (surface and unit in ('g/t', 'ppm') and med >= 1)): unit, ufrom = 'ppb', -1; C['pages read as ppb (values far too high for the printed unit)'] += 1
            typ = (r.get('sample_type') or 'unknown').lower()
            core = typ in ('drill core', 'rc chips')
            d, z = eff[(f, p)]; to_ll, _ = T(d, z, oz)
            kept = 0
            for x in r.get('rows') or []:
                if not isinstance(x, dict): continue
                try: E, N = float(x.get('e')), float(x.get('n'))
                except Exception: C['rows without coordinates'] += 1; continue
                if E >= 1e6 and N < 1e6: E, N = N, E; C['rows with E/N headings swapped'] += 1   # a table with its UTM headings the wrong way round
                lon, lat = to_ll.transform(E, N)
                if not (w - .04 <= lon <= e + .06 and s - .04 <= lat <= n + .04): C['rows off the work area'] += 1; continue
                v, below = num(x.get('au'))
                sm = str(x.get('sample') or '').strip().upper()
                key = (sm, round(E), round(N)) if sm else ('', round(E), round(N), str(x.get('au', '')).strip())
                ppb = None if v is None or unit is None else round(v * UNITS[unit], 3 if unit == 'ppt' else 1)
                fire = bool(FIRE.search(str(r.get('gold_heading') or '')))
                row = [round(lon, 6), round(lat, 6), ppb, str(x.get('au', ''))[:16], unit, ufrom, typ, str(x.get('sample') or '')[:30], f, p, t, 1 if below else 0]
                if key in seen:
                    C['repeat rows (same sample printed twice)'] += 1
                    i, ofire = seen[key]; old = pts[i]
                    # keep one point a sample: the fire-assay / final column, else the higher value
                    if (fire and not ofire) or (fire == ofire and (ppb or -1) > (old[2] or -1)): pts[i] = row; seen[key] = (i, fire)
                    continue
                seen[key] = (len(pts), fire); pts.append(row)
                kept += 1; C['rows placed'] += 1; C['core rows' if core else 'surface rows'] += 1
            pages_out.append({'file': f, 'page': p, 'tech': t, 'rows': kept, 'unit': unit, 'unitFrom': ufrom, 'type': typ, 'heading': r.get('gold_heading'), 'datum': d, 'zone': z})

# A sample printed twice in one report under two spellings (a highlights table "09MNS157" and the full sheet "9157",
# found in the top-20 check 2026-12-25): same report, same gold (within 0.5%), within ~15 m, and one name's digits end with
# the other's (4+ digits), or the names match once spaces, '*' and '(Assay)' are taken out. Keep the longer name.
def sname(s): return re.sub(r'\(ASSAY\)|[\s*]', '', s.upper())
def same_name(a, b):
    if sname(a) == sname(b) and sname(a): return True
    da, db = re.sub(r'\D', '', a), re.sub(r'\D', '', b)
    if len(da) < len(db): da, db = db, da
    return len(db) >= 4 and da.endswith(db)
drop = set(); by_t = collections.defaultdict(list)
for i, q in enumerate(pts):
    if q[2] is not None: by_t[q[10]].append(i)
for t, ix in by_t.items():
    ix.sort(key=lambda i: pts[i][1])
    for a in range(len(ix)):
        if ix[a] in drop: continue
        pa = pts[ix[a]]
        for b in range(a + 1, len(ix)):
            pb = pts[ix[b]]
            if pb[1] - pa[1] > 0.00015: break
            if ix[b] in drop or abs(pa[0] - pb[0]) > 0.0002 or abs(pa[2] - pb[2]) > 0.005 * max(pa[2], pb[2]) + 1e-9: continue
            if same_name(pa[7], pb[7]):
                lose = ix[b] if len(pa[7]) >= len(pb[7]) else ix[a]
                drop.add(lose); C['repeat rows (same sample, two spellings)'] += 1
                if lose == ix[a]: break
if drop:
    pts = [q for i, q in enumerate(pts) if i not in drop]; C['rows placed'] -= len(drop)

# Rows whose value, unit, sample and spot were compared with the page picture (not the text layer). Column 12 = the day.
# 2026-12-25: the 20 highest values (all matched; 20000004325-2 p44/45 print no datum: placed NAD 27 as the report's other tables say).
CHECKED = {('20000013690.pdf', 18, '09MNS157'), ('20000014476.pdf', 12, '1401'), ('20000014476.pdf', 12, '1403'), ('20000014476.pdf', 12, '1404'),
           ('20000004325-2.pdf', 44, '15623'), ('20000004325-2.pdf', 45, '30109'), ('20000014476.pdf', 12, '1427'), ('20000022511.pdf', 14, '864964'),
           ('20000014476.pdf', 12, '1426'), ('20000004510.pdf', 60, '176077'), ('20000001076.pdf', 19, '1309'), ('20000001076.pdf', 19, '1310'),
           ('20000004325-2.pdf', 45, '30110'), ('20000004325-2.pdf', 45, '30113'), ('20000004325-2.pdf', 45, '30111'), ('20000005588.pdf', 24, 'H807452'),
           ('20000013690.pdf', 13, '09LHS403'), ('20000014476.pdf', 13, '1436'), ('20000004325-2.pdf', 62, '914337'), ('20000020224.pdf', 26, 'X926030')}
for q in pts:
    q.append('2026-12-25' if (q[8], q[9], q[7]) in CHECKED else None)
C['rows checked against the page picture'] = sum(1 for q in pts if q[12])

os.makedirs(os.path.dirname(os.path.abspath(OUT)), exist_ok=True)
json.dump({'made': __import__('datetime').date.today().isoformat(), 'cols': ['lon', 'lat', 'ppb', 'au', 'unit', 'unitFrom', 'type', 'sample', 'file', 'page', 'tech', 'below', 'checked'],
           'pts': pts, 'pages': pages_out, 'counts': dict(C)}, open(OUT, 'w', encoding='utf-8'), separators=(',', ':'))
print(dict(C))
