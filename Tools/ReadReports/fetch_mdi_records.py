"""Download the province's public MDI record pages (free) for metal deposits, past mines and prospects.

Saves each page as D:\\OreBrain-reports\\mdi-records\\<MdiId>.html (skips ones already there).
Used by screen_assets.py (idle past producers / dead-on-price screen, 2026-12-26).

    python fetch_mdi_records.py            # all metal Deposit / Past Producing / Prospect records
    python fetch_mdi_records.py --ids a b  # just these
"""
import argparse, os, subprocess, sys, time, urllib.request
from concurrent.futures import ThreadPoolExecutor

OUT = r'D:\OreBrain-reports\mdi-records'
URL = 'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/mdi/data/records/{}.html'
METALS = ['Gold', 'Copper', 'Zinc', 'Nickel', 'Silver', 'Cobalt', 'Lead', 'Platinum', 'Palladium', 'Lithium',
          'Molybdenum', 'Uranium', 'Antimony', 'Tungsten', 'Tantalum', 'Graphite', 'Rare', 'Niobium', 'Chrom',
          'Vanadium', 'Titan', 'Iron', 'Tin', 'Bismuth', 'Cesium', 'Scandium']
STATUSES = ['Deposit', 'Past Producing Mine', 'Past Producing Mine (Low Tonnage)', 'Prospect']


def ids_from_db():
    like = ' OR '.join(f"[Primary] LIKE '%{m}%'" for m in METALS)
    st = ','.join(f"'{s}'" for s in STATUSES)
    q = f"SET NOCOUNT ON; SELECT MdiId FROM MdiOccurrences WHERE Status IN ({st}) AND ({like})"
    out = subprocess.run(['sqlcmd', '-S', '.', '-d', 'orebrain_dev', '-E', '-h', '-1', '-W', '-Q', q],
                         capture_output=True, text=True, check=True).stdout
    return [l.strip() for l in out.splitlines() if l.strip().startswith('MDI')]


def get(mid):
    path = os.path.join(OUT, mid + '.html')
    if os.path.exists(path) and os.path.getsize(path) > 2000:
        return 'have'
    for attempt in range(3):
        try:
            req = urllib.request.Request(URL.format(mid), headers={'User-Agent': 'Mozilla/5.0 (research tool)'})
            with urllib.request.urlopen(req, timeout=60) as r:
                data = r.read()
            if b'404 - File or directory not found' in data[:2000]:
                return 'missing'
            with open(path, 'wb') as f:
                f.write(data)
            time.sleep(0.3)
            return 'ok'
        except Exception as e:
            time.sleep(3 * (attempt + 1))
    return 'failed'


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--ids', nargs='*')
    a = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)
    ids = a.ids or ids_from_db()
    print(len(ids), 'records', flush=True)
    counts = {}
    with ThreadPoolExecutor(4) as ex:
        for i, r in enumerate(ex.map(get, ids), 1):
            counts[r] = counts.get(r, 0) + 1
            if i % 100 == 0:
                print(i, counts, flush=True)
    print('DONE', counts, flush=True)


if __name__ == '__main__':
    main()
