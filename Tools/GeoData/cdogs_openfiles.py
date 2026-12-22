"""Download the original Open File zips for the GSC Ontario surveys that have no standardised data page.

Reads D:\\OreBrain-reports\\geochem\\cdogs\\fetch-log.csv (rows marked "no data page"), opens each survey page and
its publication pages on geochem.nrcan.gc.ca, and saves every linked zip under
D:\\OreBrain-reports\\geochem\\openfiles\\<survey>\\. Log: openfiles\\log.csv. Re-running skips files already there.
Federal data, Open Government Licence - Canada. Zips are untrusted data: never run anything from them.

  python -I cdogs_openfiles.py            # list only (sizes), writes openfiles\\plan.csv
  python -I cdogs_openfiles.py --fetch    # download
"""
import csv, os, re, sys, time, urllib.request, urllib.parse

ROOT = r'D:\OreBrain-reports\geochem'
OUT = os.path.join(ROOT, 'openfiles')
BASE = 'https://geochem.nrcan.gc.ca/cdogs/content/svy/'
UA = {'User-Agent': 'Mozilla/5.0 (research download)'}


def get(url):
    for i in range(3):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=60) as r:
                return r.read().decode('utf-8', 'replace')
        except Exception as e:
            err = e
            time.sleep(3)
    raise err


def size(url):
    try:
        req = urllib.request.Request(url, headers=UA, method='HEAD')
        with urllib.request.urlopen(req, timeout=60) as r:
            return int(r.headers.get('Content-Length') or 0)
    except Exception:
        return -1


def zips_on(page_url, html):
    out = []
    for h in re.findall(r'href="([^"]+)"', html, re.I):
        h = h.replace('&amp;', '&')
        if h.lower().endswith('.zip'):
            out.append(urllib.parse.urljoin(page_url, h))
    return out


def main():
    fetch = '--fetch' in sys.argv
    os.makedirs(OUT, exist_ok=True)
    keys = [r[0] for r in csv.reader(open(os.path.join(ROOT, 'cdogs', 'fetch-log.csv'), encoding='utf-8'))
            if len(r) > 2 and r[2] == 'no data page']
    titles = {r['key']: r['title'] for r in csv.DictReader(open(os.path.join(ROOT, 'cdogs-ontario.csv'), encoding='utf-8'))}
    plan = []
    for k in keys:
        url = BASE + k + '_e.htm'
        try:
            html = get(url)
        except Exception as e:
            plan.append((k, '', -1, 'survey page error ' + str(e)))
            continue
        found = zips_on(url, html)
        for p in sorted(set(re.findall(r'href="(\.\./pub/pub\d+_e\.htm)"', html, re.I))):
            purl = urllib.parse.urljoin(url, p)
            try:
                found += zips_on(purl, get(purl))
            except Exception:
                pass
        found = list(dict.fromkeys(u for u in found if 'geochem.nrcan.gc.ca' in u))
        if not found:
            plan.append((k, '', 0, 'no zip linked'))
        for u in found:
            plan.append((k, u, size(u), ''))
        print(k, len(found), 'zips', flush=True)
    with open(os.path.join(OUT, 'plan.csv'), 'w', newline='', encoding='utf-8') as f:
        w = csv.writer(f)
        w.writerow(['survey', 'url', 'bytes', 'note', 'title'])
        for k, u, b, n in plan:
            w.writerow([k, u, b, n, titles.get(k, '')])
    total = sum(b for _, u, b, _ in plan if b > 0)
    print('surveys', len(keys), 'zips', sum(1 for p in plan if p[1]), 'total MB', round(total / 1e6, 1))
    if not fetch:
        return
    log = open(os.path.join(OUT, 'log.csv'), 'a', newline='', encoding='utf-8')
    lw = csv.writer(log)
    for k, u, b, n in plan:
        if not u:
            continue
        d = os.path.join(OUT, k)
        os.makedirs(d, exist_ok=True)
        dest = os.path.join(d, os.path.basename(urllib.parse.urlparse(u).path))
        if os.path.exists(dest) and (b <= 0 or os.path.getsize(dest) == b):
            continue
        try:
            urllib.request.urlretrieve(u, dest + '.part')
            os.replace(dest + '.part', dest)
            lw.writerow([k, u, os.path.getsize(dest), 'ok'])
        except Exception as e:
            lw.writerow([k, u, 0, 'error ' + str(e)])
        log.flush()
        print('got', dest, flush=True)


if __name__ == '__main__':
    main()
