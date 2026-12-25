"""Step 3 trial: check what the AI readers wrote (free, no AI).

python step3_check.py <trial folder> [reader output subfolder, default out_gold]
Gold pages: every row's easting/northing and gold value looked for in the page's own text layer (the reader worked from the image), and all
rows placed on the ground (readings_place.Placer) against the report's work-area box.
Maps: the UTM labels fitted to the ruler positions (E across, N down), worst miss in metres, same scale both ways, north up, and whether the
placed page overlaps the report's work area.
Writes <trial>/check.json and prints a summary.
"""
import collections, glob, json, os, re, sys
import fitz, pyodbc
from readings_place import Placer, page_meta

T = sys.argv[1]
OUT = sys.argv[2] if len(sys.argv) > 2 else 'out_gold'
picks = json.load(open(f'{T}/picks.json'))
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
q = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
box = {t: (w, s, e, n) for t, w, s, e, n in q.execute('select TechId, MinLon, MinLat, MaxLon, MaxLat from AssessmentFiles where MinLon is not null')}
hp = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'App_Data', 'held-reports.txt')
held = {l.strip() for l in open(hp, encoding='utf-8') if l.strip() and not l.startswith('#')}
tech = {f: t for t, f, *_ in picks['gold'] + picks['maps']}
digits = lambda s: re.sub(r'[\s,]', '', s)
out = {'gold': {}, 'maps': {}}
placer = Placer()

# ---- gold
G = collections.Counter()
for t, f, p in picks['gold']:
    base = f'{f[:-4]}-p{p}'; fn = f'{T}/{OUT}/{base}.json'
    if not os.path.exists(fn): G['missing'] += 1; out['gold'][base] = {'missing': True}; continue
    try: r = json.load(open(fn, encoding='utf-8'))
    except Exception as ex: G['bad json'] += 1; out['gold'][base] = {'bad': str(ex)}; continue
    txt = open(f'{T}/gold/{base}.txt', encoding='utf-8').read(); flat = digits(txt)
    rows = [x for x in r.get('rows') or [] if isinstance(x, dict)]
    pair = au = 0; pts = []
    # gold values in row order as a subsequence of the text layer's numbers (text layers often list a table column by column)
    toks = [re.sub(r'\s', '', x) for x in re.findall(r'[<>]? ?-?\d[\d,.]*|\bnd\b|\bNA\b', txt)]
    i = ordered = 0
    for x in rows:
        v = re.sub(r'\s', '', str(x.get('au', '')))
        j = i
        while j < len(toks) and toks[j] != v: j += 1
        if j < len(toks): ordered += 1; i = j + 1
    for x in rows:
        e, n, v = x.get('e'), x.get('n'), str(x.get('au', '')).strip()
        try: e, n = int(float(e)), int(float(n))
        except Exception: continue
        hit = str(n) in flat and str(e) in flat
        pair += hit
        i = txt.find(str(n)) if str(n) in txt else -1
        if hit and i >= 0 and v:
            win = txt[max(0, i - 300): i + 300]
            au += bool(re.search(r'(?<![\d.])' + re.escape(v) + r'(?![\d.])', win))
        try: val = float(re.sub(r'[<>]', '', v))
        except Exception: val = 0
        pts.append((e, n, val, f, p))
    d, z = r.get('datum'), r.get('zone')
    pd, pz = page_meta(txt)
    meta = {(f, p): (d if d in ('NAD27', 'NAD83') else pd, z if isinstance(z, int) else pz)}
    share = None
    if pts and t in box:
        _, share, *_ = placer.place(pts, meta, box[t])
    res = {'tech': t, 'held': t in held, 'has_gold': r.get('has_gold_table'), 'unit': r.get('gold_unit'), 'unit_printed': r.get('unit_printed'), 'sample_type': r.get('sample_type'), 'heading': r.get('gold_heading'),
           'rows': len(rows), 'pair_in_text': pair, 'au_near_pair': au, 'au_in_order': ordered, 'inside_share': share, 'notes': r.get('notes')}
    out['gold'][base] = res
    G['pages'] += 1; G['rows'] += len(rows); G['pair'] += pair; G['au'] += au; G['au in order'] += ordered
    if r.get('has_gold_table'): G['with gold'] += 1
    if share is not None and share >= .8: G['placed ok'] += 1
    if t in held: G['held'] += 1
    if r.get('has_gold_table'): G['unit ' + str(r.get('gold_unit'))] += 1; G['type ' + str(r.get('sample_type'))] += 1

# ---- maps
M = collections.Counter()
for t, f, p, kind in picks['maps']:
    base = f'{f[:-4]}-p{p}'; fn = f'{T}/out_maps/{base}.json'
    if not os.path.exists(fn): M['missing'] += 1; out['maps'][base] = {'missing': True}; continue
    try: r = json.load(open(fn, encoding='utf-8'))
    except Exception as ex: M['bad json'] += 1; out['maps'][base] = {'bad': str(ex)}; continue
    M['pages'] += 1; M['coords ' + str(r.get('coords'))] += 1
    doc = fitz.open(picks['pdfs'][f]); rc = doc[p - 1].rect; doc.close()
    W, H = rc.width, rc.height
    res = {'tech': t, 'coords': r.get('coords'), 'title': r.get('title'), 'labels': len(r.get('labels') or [])}
    L = [x for x in r.get('labels') or [] if isinstance(x, dict) and isinstance(x.get('value'), (int, float)) and isinstance(x.get('pos'), (int, float))]
    E = [(x['pos'] / 1000 * W, x['value']) for x in L if x.get('axis') == 'E']
    N = [(x['pos'] / 1000 * H, x['value']) for x in L if x.get('axis') == 'N']
    def lsq(a):
        if len({v for _, v in a}) < 2: return None
        n = len(a); mx = sum(x for x, _ in a) / n; my = sum(y for _, y in a) / n
        sxx = sum((x - mx) ** 2 for x, _ in a)
        if not sxx: return None
        b = sum((x - mx) * (y - my) for x, y in a) / sxx; c = my - b * mx
        return b, c, max(abs(y - (b * x + c)) for x, y in a)
    fe, fnn = lsq(E), lsq(N)
    if fe and fnn:
        be, ce, me = fe; bn, cn, mn = fnn
        res.update(m_per_pt_E=round(be, 3), m_per_pt_N=round(bn, 3), worst_E=round(me), worst_N=round(mn))
        same = bn < 0 and be > 0 and abs(abs(bn) / be - 1) < .1
        res['same_scale_north_up'] = same
        ok = same and max(me, mn) <= max(25, 0.01 * be * W)
        # page footprint -> lon/lat, compare with the work area
        z = r.get('zone') if isinstance(r.get('zone'), int) else (int(((box[t][0] + box[t][2]) / 2 + 180) // 6) + 1 if t in box else 17)
        dat = 'NAD27' if r.get('datum') == 'NAD27' else 'NAD83'
        from pyproj import Transformer
        tf = Transformer.from_crs((26700 if dat == 'NAD27' else 26900) + z, 4326, always_xy=True)
        corners = [tf.transform(ce + be * x, cn + bn * y) for x, y in ((0, 0), (W, 0), (W, H), (0, H))]
        lo = [c[0] for c in corners]; la = [c[1] for c in corners]
        res['page_lonlat'] = [round(min(lo), 5), round(min(la), 5), round(max(lo), 5), round(max(la), 5)]
        if t in box:
            w, s, e, n = box[t]
            ov = not (max(lo) < w or min(lo) > e or max(la) < s or min(la) > n)
            res['overlaps_work_area'] = ov; ok = ok and ov
        res['placed'] = ok; M['fitted'] += 1; M['placed'] += ok
    out['maps'][base] = res

json.dump(out, open(f'{T}/check.json', 'w'), indent=1)
print('GOLD', dict(G)); print('MAPS', dict(M))
