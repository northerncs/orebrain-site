"""Loads fetch_afri_records.py's JSONL into AssessmentRecords (orebrain_dev on .), for the /reports search.
Every AssessmentFiles report gets a row: read ones carry titles, authors, holders and the province's UTM point; where the record page
gave no point (or is not read yet) the UTM is worked out from the centre of the work area's box (UtmFromCentre = 1, NAD83, zone by longitude).
Safe to re-run at any time (it replaces the rows).   python load_afri_records.py <records.jsonl> [--server .] [--db orebrain_dev]"""
import datetime, json, os, sys
import pyodbc, subprocess
from shapely.geometry import Point, shape
from shapely.strtree import STRtree
from pyproj import Transformer
src = sys.argv[1]
arg = lambda k, d: sys.argv[sys.argv.index(k) + 1] if k in sys.argv else d
cn = pyodbc.connect(f'DRIVER={{ODBC Driver 17 for SQL Server}};SERVER={arg("--server", ".")};DATABASE={arg("--db", "orebrain_dev")};Trusted_Connection=yes')
cur = cn.cursor()
recs = {}
if os.path.exists(src):
    for line in open(src, encoding='utf-8'):
        try: d = json.loads(line)
        except ValueError: continue
        if d.get('result') == 'ok': recs[d['id']] = d
cut = lambda s, n: (s[:n - 1] + '…') if s and len(s) > n else (s or None)
tf = {}
def centre_utm(lon, lat):
    z = min(18, max(15, int((lon + 180) // 6) + 1))   # Ontario is zones 15-18
    if z not in tf: tf[z] = Transformer.from_crs('EPSG:4326', f'EPSG:{26900 + z}', always_xy=True)   # NAD83 / UTM zone z
    e, n = tf[z].transform(lon, lat)
    return round(e), round(n), z
# land districts (Nipissing, Timiskaming...) = MLAS layer 22, fetched once and kept beside the JSONL; the layer's own typos put right (as ClaimSearch.cs)
LAND = os.path.join(os.path.dirname(os.path.abspath(src)), 'land-districts.geojson')
if not os.path.exists(LAND):
    u = 'https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/MLAS/mlas_op/MapServer/22/query?where=1%3D1&outFields=NAME&outSR=4326&geometryPrecision=5&f=geojson'
    open(LAND, 'wb').write(subprocess.run([r'C:\Windows\System32\curl.exe', '-sf', '-m', '300', u], capture_output=True, check=True).stdout)
FIX = {'NIPPISING': 'Nipissing', 'PARRY SOUNND': 'Parry Sound', 'RUSSEL': 'Russell', 'NIAGARA N': 'Niagara', 'NIAGARA S': 'Niagara'}
lands = [(shape(f['geometry']), FIX.get(f['properties']['NAME'].strip().upper(), f['properties']['NAME'].strip().title()))
         for f in json.load(open(LAND, encoding='utf-8'))['features'] if f.get('geometry')]
ltree = STRtree([g for g, _ in lands])
def land_at(lon, lat):
    p = Point(lon, lat)
    for i in ltree.query(p):
        if lands[i][0].covers(p): return lands[i][1]
    return None
now = datetime.datetime.now(datetime.UTC).replace(tzinfo=None)
rows = []; read = 0
for tid, w, s, e, n in cur.execute('SELECT TechId, MinLon, MinLat, MaxLon, MaxLat FROM AssessmentFiles').fetchall():
    d = recs.get(tid)
    titles = authors = holders = None; utm = None
    if d:
        read += 1
        titles = cut(' | '.join(dict.fromkeys(d.get('titles') or [])), 2000)
        authors = cut('; '.join(a[0] + (f' ({a[1]})' if a[1] else '') for a in d.get('authors') or []), 1000)
        holders = cut('; '.join(dict.fromkeys(h for h in d.get('holders') or [] if h and h != 'Unknown')), 1000)
        u = d.get('utm')
        if u and 15 <= u[2] <= 18 and u[0] > 0 and u[1] > 0: utm = (u[0], u[1], u[2], (u[3] or '')[:10], 0)
    if not utm:
        ce, cn_, z = centre_utm((w + e) / 2, (s + n) / 2); utm = (ce, cn_, z, 'NAD83', 1)
    rows.append((tid, titles, authors, holders, *utm, land_at((w + e) / 2, (s + n) / 2), now))
cur.execute('DELETE FROM AssessmentRecords')
cur.fast_executemany = True
cur.executemany('INSERT INTO AssessmentRecords (TechId, Titles, Authors, Holders, UtmE, UtmN, UtmZone, UtmDatum, UtmFromCentre, LandDistrict, ReadUtc) VALUES (?,?,?,?,?,?,?,?,?,?,?)', rows)
cn.commit()
print(f'{len(rows)} rows, {read} with the record page read, {sum(r[8] for r in rows)} UTM from the work-area centre')
