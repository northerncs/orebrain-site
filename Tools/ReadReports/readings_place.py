"""Shared by extract_readings.py, map_readings.py and extract_vlf.py: put read rows (e, n, value, file, page) on the ground in UTM NAD83.
Datum and zone per page: what the page itself says (NAD 27 / NAD 83 / WGS 84, "zone 15-18"), else what an earlier page of the same file said
(a table states it once at its head), else the report as a whole (NAD 27 only if no page says NAD 83), else NAD 83 and the work area's zone.
Everything goes into the work area's zone (NAD 83). Points outside the work-area box (+ ~4 km) are left out as misreads; repeats at one spot are averaged."""
import collections, re
NAD27 = re.compile(r'\bNAD\s?-?\s?27\b|\bNAD\s?1927\b', re.I); NAD83 = re.compile(r'\bNAD\s?-?\s?83\b|\bNAD\s?1983\b|\bWGS\s?-?\s?84\b', re.I)
ZONE = re.compile(r'\bzone\s*(1[5-8])\s*[NUT]?\b|\b(1[5-8])\s?[NUT]\b(?=[^\n]{0,20}(?:NAD|UTM|WGS))|\bUTM\s*(?:zone\s*)?(1[5-8])\b', re.I)

def page_meta(body):
    d = 'NAD27' if NAD27.search(body) and not NAD83.search(body) else 'NAD83' if NAD83.search(body) and not NAD27.search(body) else None
    z = None
    for m in ZONE.finditer(body):
        z = int(next(g for g in m.groups() if g)); break
    return d, z

class Placer:
    def __init__(self):
        from pyproj import Transformer
        self.T = Transformer; self.tf = {}
    def _t(self, datum, zone, out_zone):
        k = (datum, zone, out_zone)
        if k not in self.tf:
            self.tf[k] = (self.T.from_crs((26700 if datum == 'NAD27' else 26900) + zone, 4326, always_xy=True), self.T.from_crs(4326, 26900 + out_zone, always_xy=True))
        return self.tf[k]
    def place(self, rows, meta, box, snap=0.1):
        """rows [(e, n, v, file, page)], meta {(file, page): (datum|None, zone|None)} for every page read (in page order), box (w, s, e, n) lon/lat.
        Returns (points [(E, N, v, file, page)], share of spots inside, out_zone, datums used Counter, zones used Counter)."""
        w, s, e, no = box; out_zone = int(((w + e) / 2 + 180) // 6) + 1
        # carry a stated datum / zone down the file; the report-wide fall-back
        all_d = collections.Counter(d for d, _ in meta.values() if d)
        rep_d = 'NAD27' if all_d['NAD27'] and not all_d['NAD83'] else 'NAD83'
        eff = {}; cur = {}
        for (f, p), (d, z) in sorted(meta.items(), key=lambda x: (x[0][0], x[0][1])):
            cd, cz = cur.get(f, (None, None)); cd = d or cd; cz = z or cz; cur[f] = (cd, cz); eff[(f, p)] = (cd or rep_d, cz or out_zone)
        spot = collections.defaultdict(list); cite = {}; used_d = collections.Counter(); used_z = collections.Counter()
        for e_, n_, v, f, p in rows:
            d, z = eff.get((f, p), (rep_d, out_zone))
            to_ll, to_out = self._t(d, z, out_zone)
            lon, lat = to_ll.transform(e_, n_)
            x, y = to_out.transform(lon, lat)
            k = (round(x / snap) * snap, round(y / snap) * snap); spot[k].append((v, lon, lat)); cite.setdefault(k, (f, p)); used_d[d] += 1; used_z[z] += 1
        pts = []; pad = 0.04
        for (x, y), vs in spot.items():
            lon, lat = vs[0][1], vs[0][2]
            if not (w - pad <= lon <= e + pad * 1.5 and s - pad <= lat <= no + pad): continue   # stray point (a misread number)
            pts.append((round(x, 1), round(y, 1), round(sum(t[0] for t in vs) / len(vs), 2), *cite[(x, y)]))
        return pts, (len(pts) / len(spot) if spot else 0), out_zone, used_d, used_z
