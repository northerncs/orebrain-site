"""Screen A1 + A4 (2026-12-26): idle past producers and deposits that could re-rate at today's metal prices.

Free, no AI. Reads the MDI record pages saved by fetch_mdi_records.py, plus our own tables
(MdiOccurrences, MlasClaims, Companies, AssessmentFiles, DrillHoles).

For every metal Deposit / Past Producing Mine / Prospect it works out:
  - the province's reserve/resource rows and production rows (as printed: HISTORICAL, not NI 43-101)
  - rough gross metal value of the biggest estimate at SCREENING prices (ranking only, never quote it)
  - distance to Ore Group ground (Stardust, Orecap, Cuprum/XXIX, McGarry holder, KLDC) and to Jubilee
  - who holds the claims/leases/patents within 300 m, and how big that holder is
  - last filed work (assessment work areas over the spot, drill holes within 1 km)
Output: CSV of all rows + the passing short list, in Knowledge Base\\data.

    python screen_assets.py
"""
import csv, glob, html, math, os, re, subprocess, sys
from collections import defaultdict

REC = r'D:\OreBrain-reports\mdi-records'
OUT = os.path.join(os.path.dirname(__file__), r'..\..\..\Knowledge Base\data')
OG = {'400249': 'Stardust Metal', '413247': 'Orecap', '408156': 'Cuprum (XXIX)', '10003921': 'McGarry holder',
      '10001108': 'KLDC'}
# Screening prices (US$), late-2026 round numbers, for RANKING only. Per gram for precious, per tonne for base.
PRICE_G = {'Gold': 4000 / 31.1035, 'Silver': 50 / 31.1035, 'Platinum': 1500 / 31.1035, 'Palladium': 1200 / 31.1035}
PRICE_T = {'Copper': 12000, 'Zinc': 3000, 'Lead': 2000, 'Nickel': 16000, 'Cobalt': 33000, 'Molybdenum': 45000,
           'Antimony': 40000, 'Tungsten': 40000, 'Tin': 35000, 'Bismuth': 10000}
YEAR_NOW = 2026


def sql(q):
    out = subprocess.run(['sqlcmd', '-S', '.', '-d', 'orebrain_dev', '-E', '-h', '-1', '-W', '-s', '\t', '-Q',
                          'SET NOCOUNT ON; ' + q], capture_output=True, text=True, check=True).stdout
    return [l.split('\t') for l in out.splitlines() if l.strip()]


def km(a, b, c, d):
    p = math.pi / 180
    x = (d - b) * p * math.cos((a + c) / 2 * p)
    y = (c - a) * p
    return 6371 * math.hypot(x, y)


def txt(s):
    return re.sub(r'\s+', ' ', html.unescape(re.sub(r'<[^>]+>', ' ', s))).strip()


def table(page, caption):
    i = page.find('<caption>' + caption)
    if i < 0:
        return []
    j = page.find('</table>', i)
    rows = []
    for tr in re.findall(r'<tr>(.*?)</tr>', page[i:j], re.S):
        cells = [txt(c) for c in re.findall(r'<td[^>]*>(.*?)</td>', tr, re.S)]
        if cells:
            rows.append(cells)
    return rows


def grades(s):
    """'Copper 1.45 %, Gold 127.5 ppb' -> {Copper: ('frac', 0.0145), Gold: ('gpt', 0.1275)}"""
    g = {}
    for part in s.split(','):
        m = re.match(r'\s*([A-Za-z][A-Za-z ]*?)\s+([\d.]+)\s*(.*)$', part)
        if not m:
            continue
        name, val, unit = m.group(1).strip(), m.group(2), m.group(3).strip().lower()
        try:
            v = float(val)
        except ValueError:
            continue
        if unit.startswith('%') or unit.startswith('percent'):
            g[name] = ('frac', v / 100)
        elif unit in ('ppm', 'g/t', 'g/tonne', 'gpt', 'grams per tonne', 'parts per million'):
            g[name] = ('gpt', v)
        elif unit in ('ppb', 'parts per billion'):
            g[name] = ('gpt', v / 1000)
        elif unit in ('oz/ton', 'oz/t', 'opt', 'ounce per ton', 'ounces per ton'):
            g[name] = ('gpt', v * 34.2857)
        elif unit in ('oz/tonne', 'ounce per tonne'):
            g[name] = ('gpt', v * 31.1035)
        elif unit in ('kg/t', 'kilograms per tonne'):
            g[name] = ('gpt', v * 1000)
        elif unit in ('pounds per ton', 'lb/ton', 'lbs/ton'):
            g[name] = ('frac', v / 2000)
    return g


def doubtful(tonnes, g):
    """MDI typos seen 2026-12-26: gold given as %, kg/t, the tonnage typed into the grade."""
    bad = []
    for m, (kind, x) in g.items():
        if m in PRICE_G:
            gpt = x if kind == 'gpt' else x * 1e6
            if kind == 'frac' or (m != 'Silver' and gpt > 40 and tonnes >= 100000) or (m == 'Silver' and gpt > 2000) \
                    or gpt > 2000:
                bad.append(m)
        elif m in PRICE_T and kind == 'frac' and x > 0.4:
            bad.append(m)
    return bad


def value(tonnes, g):
    v, parts = 0.0, []
    bad = doubtful(tonnes, g)
    for m, (kind, x) in g.items():
        if m in bad:
            continue
        if m in PRICE_G:
            gpt = x if kind == 'gpt' else x * 1e6
            v += tonnes * gpt * PRICE_G[m]
            parts.append(m)
        elif m in PRICE_T:
            frac = x if kind == 'frac' else x / 1e6
            v += tonnes * frac * PRICE_T[m]
            parts.append(m)
    return v, parts


def parse(path):
    p = open(path, 'rb').read().decode('utf8', 'ignore')
    m = re.search(r'Record Status</th>\s*<td[^>]*>(.*?)</td>', p, re.S)
    status = txt(m.group(1)) if m else ''
    m = re.search(r'Date Last Modified</th>\s*<td[^>]*>(.*?)</td>', p, re.S)
    modified = txt(m.group(1)) if m else ''
    res = []
    for c in table(p, 'Reserves or Resources Data'):
        if len(c) >= 7:
            try:
                t = float(c[3].replace(',', ''))
            except ValueError:
                continue
            yr = int(c[1]) if c[1].isdigit() else None
            res.append({'zone': c[0], 'year': yr, 'cat': c[2], 't': t, 'ref': c[4], 'note': c[5], 'g': grades(c[6]),
                        'raw': c[6]})
    prod = []
    for c in table(p, 'Production Data'):
        if len(c) >= 2 and c[0][:4].isdigit():
            try:
                prod.append((int(c[0][:4]), float(c[1].replace(',', '') or 0)))
            except ValueError:
                pass
    i = p.find('<h3>Exploration History</h3>')
    hist = txt(p[i:p.find('<h3>', i + 10)]) if i >= 0 else ''
    yrs = [int(y) for y in re.findall(r'\b(19[0-9]{2}|20[0-2][0-9])\b', hist) if int(y) <= YEAR_NOW]
    afri = re.findall(r'\b(\d{2}[A-P]\d{2}[NS][EW]\d{4}|2000000\d{4})\b', p)
    return dict(status=status, modified=modified, res=res, prod=prod, hist_last=max(yrs) if yrs else None,
                hist=hist[-400:], afri=sorted(set(afri)))


def main():
    mdi = {r[0]: r for r in sql("SELECT MdiId, ISNULL(Name,''), Status, ISNULL([Primary],''), ISNULL(Secondary,''), "
                                 "ISNULL(Township,''), Lat, Lon FROM MdiOccurrences WHERE Lat IS NOT NULL")}
    print('MDI rows', len(mdi), flush=True)
    # claims in a 0.05-degree grid
    grid = defaultdict(list)
    og_pts, jub_pts = [], []
    jub = {r[0] for r in sql("SELECT MlasClient FROM Companies WHERE Name LIKE 'Jubilee%'")}
    for tid, kind, holders, clients, lat, lon, ha in sql(
            "SELECT TenureId, Kind, ISNULL(Holders,''), ISNULL(Clients,''), Lat, Lon, ISNULL(Ha,0) FROM MlasClaims WHERE Lat IS NOT NULL"):
        lat, lon = float(lat), float(lon)
        cl = clients.split()
        grid[(int(lat * 20), int(lon * 20))].append((lat, lon, tid, kind, holders, cl))
        if any(c in OG for c in cl):
            og_pts.append((lat, lon, next(OG[c] for c in cl if c in OG)))
        if any(c in jub for c in cl):
            jub_pts.append((lat, lon))
    print('claims loaded; Ore Group pieces', len(og_pts), flush=True)
    pieces = {r[0]: (r[1], int(r[2] or 0)) for r in sql("SELECT MlasClient, ISNULL(Name,''), ISNULL(Pieces,0) FROM Companies")}
    holes = defaultdict(list)
    for lat, lon, yr in sql("SELECT Lat, Lon, ISNULL(Year,0) FROM DrillHoles WHERE Lat IS NOT NULL"):
        holes[(int(float(lat) * 20), int(float(lon) * 20))].append((float(lat), float(lon), int(yr)))
    work = sql("SELECT TechId, ISNULL(YearTo, ISNULL(YearFrom,0)), MinLat, MinLon, MaxLat, MaxLon FROM AssessmentFiles WHERE MinLat IS NOT NULL")
    work = [(w[0], int(w[1] or 0), float(w[2]), float(w[3]), float(w[4]), float(w[5])) for w in work]
    wgrid = defaultdict(list)
    for w in work:
        for a in range(int(w[2] * 10), int(w[4] * 10) + 1):
            for b in range(int(w[3] * 10) - 1, int(w[5] * 10) + 1):
                wgrid[(a, b)].append(w)

    def near(g, lat, lon, r):
        a, b = int(lat * 20), int(lon * 20)
        for i in (-1, 0, 1):
            for j in (-1, 0, 1):
                for x in g.get((a + i, b + j), ()):
                    if km(lat, lon, x[0], x[1]) <= r:
                        yield x

    rows = []
    files = glob.glob(os.path.join(REC, '*.html'))
    for f in files:
        mid = os.path.basename(f)[:-5]
        if mid not in mdi:
            continue
        _, name, st, pri, sec, town, lat, lon = mdi[mid]
        lat, lon = float(lat), float(lon)
        d = parse(f)
        best, bv, bparts = None, 0, []
        for r in d['res']:
            v, parts = value(r['t'], r['g'])
            if v > bv or best is None:
                best, bv, bparts = r, v, parts
        og = min(((km(lat, lon, a, b), n) for a, b, n in og_pts), default=(999, ''))
        jb = min((km(lat, lon, a, b) for a, b in jub_pts), default=999)
        hold = defaultdict(int)
        kinds = defaultdict(int)
        for x in near(grid, lat, lon, 0.3):
            kinds[x[3]] += 1
            for c in x[5]:
                hold[c] += 1
            if not x[5]:
                hold['?' + x[4]] += 1
        top = sorted(hold.items(), key=lambda kv: -kv[1])[:3]
        hnames = []
        maxpieces = 0
        for c, n in top:
            nm, pc = pieces.get(c, (c if not c.startswith('?') else c[1:], 0))
            if not nm or nm == c:
                nm = 'Private / no. ' + c if c.isdigit() else nm
            hnames.append(f'{nm} ({pc} in Ontario)')
            maxpieces = max(maxpieces, pc)
        hy = [x[2] for x in near(holes, lat, lon, 1.0) if x[2]]
        wy = [w[1] for w in wgrid.get((int(lat * 10), int(lon * 10)), ())
              if w[2] - .009 <= lat <= w[4] + .009 and w[3] - .013 <= lon <= w[5] + .013 and w[1]]
        last_prod = max((y for y, _ in d['prod']), default=None)
        milled = sum(t for _, t in d['prod'])
        last_work = max([y for y in [max(hy, default=0), max(wy, default=0), d['hist_last'] or 0] if y] or [0])
        rows.append(dict(
            mdi=mid, name=name, status=st, status_full=d['status'], primary=pri, secondary=sec, township=town,
            lat=round(lat, 5), lon=round(lon, 5),
            est_year=best['year'] if best else '', est_cat=best['cat'] if best else '', est_t=int(best['t']) if best else '',
            est_grades=best['raw'] if best else '', est_ref=best['ref'] if best else '', n_estimates=len(d['res']),
            value_musd=round(bv / 1e6, 1), valued=' '.join(bparts), doubt=' '.join(doubtful(best['t'], best['g'])) if best else '',
            last_prod=last_prod or '', milled_t=int(milled) or '',
            last_work=last_work or '', holes_1km=len(hy), holes_since_2010=sum(1 for y in hy if y >= 2010),
            work_since_2015=sum(1 for y in wy if y >= 2015),
            og_km=round(og[0], 1), og_who=og[1], jubilee_km=round(jb, 1),
            pieces_300m=sum(kinds.values()), kinds=' '.join(f'{k}:{v}' for k, v in kinds.items()),
            holders=' | '.join(hnames), holder_max_pieces=maxpieces, afri=' '.join(d['afri'][:12]),
        ))
    os.makedirs(OUT, exist_ok=True)
    allp = os.path.join(OUT, '2026-12-26-asset-screen-all.csv')
    with open(allp, 'w', newline='', encoding='utf-8-sig') as fh:
        w = csv.DictWriter(fh, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(sorted(rows, key=lambda r: -r['value_musd']))
    # pass rules: estimate valued >= $50M gross, > 11 km from Ore Group ground, no drilling since 2015 near,
    # holder not a big company (< 300 pieces) or no holder in 300 m
    # hard rules: priced estimate >= US$100M gross at screening prices, > 11 km from Ore Group ground,
    # no holder within 300 m with 300+ pieces (majors and big juniors won't sell cheaply), quiet:
    # <= 5 recorded holes since 2010 within 1 km and <= 2 assessment work areas since 2015 over the spot
    keep = [r for r in rows if r['value_musd'] >= 100 and r['og_km'] > 11 and r['holder_max_pieces'] < 300
            and r['holes_since_2010'] <= 5 and r['work_since_2015'] <= 2 and r['status'] != 'Producing Mine']
    keep.sort(key=lambda r: -r['value_musd'])
    sp = os.path.join(OUT, '2026-12-26-asset-screen-pass.csv')
    with open(sp, 'w', newline='', encoding='utf-8-sig') as fh:
        w = csv.DictWriter(fh, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(keep)
    print('rows', len(rows), 'with estimate', sum(1 for r in rows if r['est_t'] != ''), 'pass', len(keep))
    for r in keep[:40]:
        print(f"{r['value_musd']:>8} {r['name'][:28]:28} {r['primary'][:18]:18} {r['township'][:12]:12} est {r['est_year']} "
              f"{r['est_t']} t | {r['est_grades'][:50]} | OG {r['og_km']} | work {r['last_work']} | {r['holders'][:70]}")


if __name__ == '__main__':
    main()
