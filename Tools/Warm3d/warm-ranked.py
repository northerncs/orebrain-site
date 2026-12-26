# Opens the 3D ground of the best properties on "Every property, ranked" once, so their "On the 3D map" links open in seconds
# (2026-12-25, Graham picked "pre-load the top properties' 3D ground"). warm-3d.ps1 does the highlight sets; this one does the ranked list.
# Picks: the top N by Combined + the best N "Under-explored" matches (the preset's rule; companies and private blocks only, best geology first: 280 pieces
# match counting the far-north parts, 5-16 h), never a whole huge ground. ~6 MB of cache an area.
# The box is worked out exactly as url3d() in wwwroot/assets/ob-ranks.js (keep alike), so the cache holds what the links ask for.
# Read-only apart from filling App_Data/terrain-cache; costs nothing (Ontario's public services). An area already cached answers in seconds.
#
#   python Tools\Warm3d\warm-ranked.py                    (localhost:5300, DevAutoLogin signs in; top 50 + under-explored)
#   python Tools\Warm3d\warm-ranked.py --top 100 --list   (only print what it would open)
import argparse, gzip, http.cookiejar, json, math, os, sys, time, urllib.parse, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
SITE = os.path.normpath(os.path.join(HERE, '..', '..'))
ALL = os.path.join(SITE, 'App_Data', 'all-reports')
LET = 'ABCDE'


def under(r):   # PRESETS.under in ob-ranks.js: 100 ha+, geology A-B, nothing found above D, < 1 hole and < 0.5 reports per km2
    km2 = max(0.01, r['ha'] / 100)
    return (r['ha'] >= 100 and r.get('geo') in ('A', 'B') and (r.get('found') or 'N') in ('D', 'E', 'N')
            and r.get('holes', 0) / km2 < 1 and r.get('files', 0) / km2 < 0.5)


def comb(r):    # comb() in ob-ranks.js, best-of-five geology
    g, t = r.get('geoPct'), r.get('top')
    if g is None and t is None: return None
    return round(((100 - t if t is not None else 0) + (g or 0)) / 2)


def box3d(d):   # url3d() in ob-ranks.js
    b = d.get('bbox')
    if not b: return None
    cx, cy, k = (b[0] + b[2]) / 2, (b[1] + b[3]) / 2, 111.2
    cl = math.cos(cy * math.pi / 180)
    w, h = (b[2] - b[0]) * k * cl, (b[3] - b[1]) * k
    hw, hh = min(4.95, w / 2 + 0.5) / (k * cl), min(4.95, h / 2 + 0.5) / k
    if w + 1 > 9.9 or h + 1 > 9.9:
        rec = (d.get('rating') or {}).get('record') or {}
        s = [rec['lat'], rec['lon']] if rec.get('lat') is not None else None
        if not s:
            sq = sorted(((d.get('heat') or {}).get('squares') or []), key=lambda q: -q[2])
            s = [sq[0][0], sq[0][1]] if sq else None
        if s:
            cx = max(b[0] + hw - 0.5 / (k * cl), min(b[2] - hw + 0.5 / (k * cl), s[1]))
            cy = max(b[1] + hh - 0.5 / k, min(b[3] - hh + 0.5 / k, s[0]))
    return ','.join('%.4f' % v for v in (cx - hw, cy - hh, cx + hw, cy + hh))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--base', default='http://localhost:5300')
    ap.add_argument('--top', type=int, default=50)
    ap.add_argument('--under', type=int, default=50)
    ap.add_argument('--list', action='store_true')
    ap.add_argument('--rest', type=float, default=5, help='seconds between areas, so the site stays usable')
    a = ap.parse_args()

    rows = [r for r in json.load(gzip.open(os.path.join(ALL, 'index.json.gz')))['rows'] if r.get('made') and r.get('kind') != 'whole']
    pick, seen = [], set()
    for r in sorted([r for r in rows if under(r) and r['kind'] in ('company', 'private')], key=lambda r: (-(r.get('geoPct') or 0), -r['ha']))[:a.under] + sorted([r for r in rows if comb(r) is not None], key=lambda r: -comb(r))[:a.top]:
        if r['key'] not in seen: seen.add(r['key']); pick.append(r)
    jobs = []
    for r in pick:
        p = os.path.join(ALL, 'r', r['key'] + '.json.gz')
        if not os.path.exists(p): continue
        bx = box3d(json.load(gzip.open(p)))
        if bx: jobs.append((r, bx))
    print('%d areas (best %d under-explored, top %d by Combined)' % (len(jobs), a.under, a.top), flush=True)
    if a.list:
        for r, bx in jobs: print(bx, '|', r['name'].encode('ascii', 'replace').decode())
        return

    cj = http.cookiejar.CookieJar()
    op = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(cj))
    def get(path, timeout=600):
        try:
            with op.open(a.base + path, timeout=timeout) as x: return x.status, x.read()
        except urllib.error.HTTPError as e: return e.code, b''
        except Exception as e: return 'error', str(e).encode()
    get('/map')   # DevAutoLogin signs localhost in here
    failed = 0
    for i, (r, bx) in enumerate(jobs, 1):
        t, q = time.time(), 'box=' + urllib.parse.quote(bx, safe=',')
        st, body = get('/api/3d/scene?' + q, 180)
        if st != 200:
            failed += 1; print('%3d/%d FAIL scene %s | %s' % (i, len(jobs), st, r['name'].encode('ascii', 'replace').decode()), flush=True); continue
        n = json.loads(body).get('photos', 0)
        gs, _ = get('/api/3d/ground?' + q)
        ps = [get('/api/3d/photo/%d?%s' % (j, q))[0] for j in range(n)]
        if gs != 200: failed += 1
        print('%3d/%d %4ds | ground %s | photos %s | %s' % (i, len(jobs), time.time() - t, gs, ' '.join(map(str, ps)), r['name'].encode('ascii', 'replace').decode()), flush=True)
        time.sleep(a.rest)
    print('done, %d failed' % failed, flush=True)


if __name__ == '__main__':
    main()
