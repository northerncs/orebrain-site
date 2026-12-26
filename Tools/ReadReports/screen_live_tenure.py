"""Live MLAS check for the asset screen's pass list (2026-12-26): what tenure is within ~400 m of each MDI point now,
who holds it (companies by name; people only as "Private holder"), and whether withdrawn land (alienation) covers it.

    python screen_live_tenure.py   (reads Knowledge Base\\data\\2026-12-26-asset-screen-pass.csv, writes ...-live.csv)
"""
import csv, json, math, os, re, time, urllib.parse, urllib.request

URL = 'https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/MLAS/mlas_op/MapServer/{}/query'
DATA = os.path.join(os.path.dirname(__file__), r'..\..\..\Knowledge Base\data')
LAYERS = {1: 'claim', 3: 'lease', 4: 'licence', 5: 'patent'}
CO = re.compile(r'\b(inc|ltd|limited|corp|corporation|company|co\.|mines|mining|resources|gold|metals|exploration|ulc|lp)\b', re.I)


def q(layer, params):
    params = dict(params, f='json')
    data = urllib.parse.urlencode(params)
    for a in range(3):
        try:
            with urllib.request.urlopen(urllib.request.Request(URL.format(layer) + '?' + data,
                                        headers={'User-Agent': 'Mozilla/5.0 (research tool)'}), timeout=90) as r:
                d = json.load(r)
            if 'error' in d:
                raise RuntimeError(d['error'])
            return d.get('features', [])
        except Exception as e:
            err = e
            time.sleep(3 * (a + 1))
    raise err


def box(lat, lon, m):
    dy = m / 111320
    dx = m / (111320 * math.cos(lat * math.pi / 180))
    return f'{lon - dx},{lat - dy},{lon + dx},{lat + dy}'


NAMES = {}


def who(text):
    """Layer 25 HOLDER = '(client) NAME' for a person, '(client)' with no name for a company."""
    if not NAMES:
        import subprocess
        o = subprocess.run(['sqlcmd', '-S', '.', '-d', 'orebrain_dev', '-E', '-h', '-1', '-W', '-s', '\t', '-Q',
                            'SET NOCOUNT ON; SELECT MlasClient, Name FROM Companies'], capture_output=True, text=True).stdout
        for l in o.splitlines():
            if '\t' in l:
                a, b = l.split('\t', 1)
                NAMES[a.strip()] = b.strip()
    out = []
    for c, name in re.findall(r'\((\d+)\)\s*([^,(]*)', text or ''):
        out.append('Private holder' if name.strip() else NAMES.get(c, f'Company no. {c}'))
    return out


def main():
    rows = list(csv.DictReader(open(os.path.join(DATA, '2026-12-26-asset-screen-pass.csv'), encoding='utf-8-sig')))
    out = []
    for r in rows:
        lat, lon = float(r['lat']), float(r['lon'])
        geo = {'geometry': box(lat, lon, 400), 'geometryType': 'esriGeometryEnvelope', 'inSR': 4326,
               'spatialRel': 'esriSpatialRelIntersects', 'returnGeometry': 'false', 'where': '1=1'}
        pieces = []
        for layer, kind in LAYERS.items():
            for f in q(layer, dict(geo, outFields='TENURE_NUMBER_ID')):
                pieces.append((kind, str(f['attributes'].get('TENURE_NUMBER_ID'))))
        holders = {}
        ids = [p[1] for p in pieces]
        for i in range(0, len(ids), 100):
            chunk = ids[i:i + 100]
            for f in q(25, {'where': 'TENURE_NUMBER_ID IN (' + ','.join("'" + x + "'" for x in chunk) + ')',
                            'outFields': 'TENURE_NUMBER_ID,HOLDER', 'returnGeometry': 'false'}):
                a = f['attributes']
                holders[str(a['TENURE_NUMBER_ID'])] = who(a.get('HOLDER'))
        count = {}
        for kind, tid in pieces:
            for h in holders.get(tid, ['(no holder row)']):
                count[(h, kind)] = count.get((h, kind), 0) + 1
        alien = q(11, dict(geo, geometry=box(lat, lon, 50), outFields='*'))
        al = '; '.join(sorted({str(f['attributes'].get('ALIENATION_TYPE_DESC') or f['attributes'].get('WITHDRAWAL_TYPE') or
                                   next((v for k, v in f['attributes'].items() if 'DESC' in k and v), 'withdrawn'))
                               for f in alien}))
        r2 = dict(r)
        r2['live_tenure'] = '; '.join(f'{h} {k} x{n}' for (h, k), n in sorted(count.items(), key=lambda kv: -kv[1]))
        r2['live_alienation_50m'] = al
        out.append(r2)
        print(f"{r['name'][:28]:28} | {r2['live_tenure'][:110]} | {al[:60]}", flush=True)
        time.sleep(0.5)
    with open(os.path.join(DATA, '2026-12-26-asset-screen-live.csv'), 'w', newline='', encoding='utf-8-sig') as fh:
        w = csv.DictWriter(fh, fieldnames=list(out[0].keys()))
        w.writeheader()
        w.writerows(out)


if __name__ == '__main__':
    main()
