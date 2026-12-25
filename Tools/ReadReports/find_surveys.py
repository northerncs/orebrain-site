"""Step 1 of the Ontario surveys layer (Graham 2026-12-24: "If the information is in the assessment credits it's public, so put it in the Ontario layers").
Free, no AI: reads the PDF text already in text.db and lists every geophysical / geochemical survey each filed report holds, with the pages that show it.
   python find_surveys.py <text.db> <out.jsonl> [--workers 8] [--only 42A01SE2006,20000020817]
One row per report and survey kind. What a row carries (all optional except kind):
  kind, airborne, source (listed = the province's work-type list names it; text = only the PDF text does; both),
  instruments, contractors, line spacing / station spacing (metres, as printed in brackets), line-km, line azimuth,
  grid tie (page + the words around a UTM point near "baseline / grid / tie"), reading-table pages (with UTM or only grid stations),
  map pages, digital data mentioned, evidence pages (the pages that name the survey most).
Found only in the text = kept only with signs of the work (spacing, line-km, reading pages, map pages + instrument, or 25+ mentions), so history sections naming old surveys drop out.
Every value carries a file + page so it can be checked. A regex reading of OCR text: a miss is not proof, and values must be checked on the page."""
import argparse, collections, json, multiprocessing as mp, os, re, sqlite3, sys, time
sys.stdout.reconfigure(encoding='utf-8', errors='replace')

# Province work-type codes -> our survey kinds (AssessmentFiles.WorkType)
CODES = {'MAG': 'magnetics', 'GRAD': 'magnetics', 'VLF': 'vlf', 'EM': 'em', 'BEEP': 'em', 'IP': 'ip', 'GR': 'resistivity', 'SP': 'self-potential',
         'GRAV': 'gravity', 'RAD': 'radiometric', 'SEIS': 'seismic', 'MAGTEL': 'magnetotelluric', 'DHGEO': 'downhole-geophysics', 'UWGEO': 'em',
         'AMAG': 'air-magnetics', 'AGRAD': 'air-magnetics', 'AEM': 'air-em', 'AGR': 'air-em', 'AVLF': 'air-vlf', 'ARAD': 'air-radiometric', 'AGVT': 'air-gravity',
         'LIDAR': 'lidar', 'SOIL': 'soil-till', 'MMI': 'mmi', 'SEDMT': 'sediment', 'GCBIO': 'biogeochem', 'LC': 'grid', 'PCUT': 'grid'}
AIRBORNE = {'air-magnetics', 'air-em', 'air-vlf', 'air-radiometric', 'air-gravity', 'lidar'}
GROUND_OF = {'air-magnetics': 'magnetics', 'air-em': 'em', 'air-vlf': 'vlf', 'air-radiometric': 'radiometric', 'air-gravity': 'gravity'}

# Words that name each (ground) kind on a page. Airborne kinds are the same words on an airborne report.
K = {
    'magnetics': r'magnetometers?|magnetic surveys?|ground magnetics?|mag(?:netic)? survey|total (?:magnetic )?field|proton precession|overhauser|gradiometer|vertical (?:magnetic )?gradient|gamma(?:s)?\b(?=.{0,40}(?:nT|contour))|\d\s?nT\b',
    'vlf': r'v\.?l\.?f\.?(?:[- ]?em)?|very low frequency|em[- ]?16r?|fraser filter(?:ed)?|dip angles?|nlk|naa|nss\b|cutler|seattle|annapolis',
    'em': r'max[- ]?min(?: ?i+)?|h\.?l\.?e\.?m\.?|horizontal loop|time[- ]domain|tdem|pulse em|borehole em|\bpem\b|utem|fixed[- ]loop|moving[- ]loop|crone|apex parametrics|in[- ]phase|quadrature|beep ?mat|genie|turam|em[- ]?3[147]|em[- ]?47|em[- ]?57|electromagnetic surveys?|em surveys?',
    'ip': r'induced polari[sz]ation|i\.p\. survey|ip survey|chargeability|chargeabilit(?:y|ies)|millivolts? per volt|mv/v|msec\b|pole[- ]dipole|dipole[- ]dipole|gradient array|elrec|ipr-?1[0-2]|iris instruments|syscal|walcer|dcip',
    'resistivity': r'resistivit(?:y|ies)|ohm[- ]?m(?:etres?|eters?)?\b|apparent resistivity',
    'self-potential': r'self[- ]potential|s\.p\. survey|spontaneous potential',
    'gravity': r'gravity surveys?|gravimeters?|bouguer|milligals?|mgals?\b|cg-?[35]\b|lacoste|worden',
    'radiometric': r'radiometric|scintillometers?|spectrometers?|gamma[- ]ray|counts per second|\bcps\b|equivalent uranium|grs-?10|rs-?(?:125|230|330)',
    'seismic': r'seismic (?:survey|refraction|reflection|lines?)|geophones?|refraction survey',
    'magnetotelluric': r'magnetotelluric|\bamt\b|audio[- ]magnetotelluric|ztem',
    'downhole-geophysics': r'borehole (?:geophysics|logging|em|survey)|down[- ]?hole (?:geophysics|logging|em|pulse em|probe)|bhem|dhem',
    'lidar': r'lidar',
    'soil-till': r'soil (?:samples?|sampling|survey|geochem\w*)|b[- ]horizon|humus samples?|till (?:samples?|sampling|survey)|overburden samples?|basal till',
    'mmi': r'mobile metal ions?|\bmmi\b|enzyme leach|soil gas hydrocarbons?|\bsgh\b|ionic leach',
    'sediment': r'lake (?:bottom )?sediments?|stream sediments?|sediment samples?',
    'biogeochem': r'biogeochem\w*|bark samples?|twig samples?|spruce (?:bark|twigs|tops)|vegetation samples?|geobotanical',
    'grid': r'line[- ]?cutting|lines? (?:were|was) cut|cut lines?|grid lines?|base ?line|tie[- ]lines?|picketed|chained|flagged grid|gps grid',
}
KR = {k: re.compile(r'\b(?:' + v + r')', re.I) for k, v in K.items()}
AIRW = re.compile(r'\b(?:airborne|helicopter|heli-?borne|fixed[- ]wing|aircraft|flown|flight lines?|terrain clearance|bird height|sensor height|drone|uav|towed bird|traverse lines?)\b', re.I)
ANY = re.compile('|'.join('(?:' + r.pattern + ')' for r in KR.values()) + r'|\b(?:airborne|helicopter|flown)\b', re.I)

# Instruments -> kind (case as matched, cleaned)
INSTR = [(r'gsm[- ]?19\w*', 'magnetics'), (r'gsm[- ]?8', 'magnetics'), (r'mp[- ]?[234]\b', 'magnetics'), (r'envi[- ]?mag', 'magnetics'), (r'g[- ]?8(?:56|58|59|22)\w*', 'magnetics'),
         (r'omni[- ]?(?:plus|iv|iii|4)', 'magnetics'), (r'mf[- ]?[12]\b', 'magnetics'), (r'cs-?[23]\b|cesium vapou?r', 'magnetics'), (r'(?:geometrics|scintrex|gem systems|barringer|mcphar|sharpe)\b', None),
         (r'em[- ]?16r?\b', 'vlf'), (r'envi[- ]?vlf', 'vlf'), (r'vlf-?[34]\b', 'vlf'), (r'ronka', 'vlf'), (r'abem wadi|wadi\b', 'vlf'),
         (r'max[- ]?min(?: ?i+)?\b', 'em'), (r'apex parametrics', 'em'), (r'em[- ]?3[147]\b|em[- ]?47\b|em[- ]?57\b|em[- ]?61\b|protem', 'em'), (r'crone (?:pem|pulse em)|crone\b', 'em'),
         (r'utem\b', 'em'), (r'genie(?: se-?88)?', 'em'), (r'beep ?mat\b', 'em'), (r'squid\b', 'em'), (r'smartem|smart24|gdd nordic|emit\b', 'em'), (r'turam\b', 'em'),
         (r'elrec[- ]?(?:pro|6|10)?', 'ip'), (r'ipr-?1[0-2]\w*', 'ip'), (r'ipc-?[78]', 'ip'), (r'syscal\w*', 'ip'), (r'iris (?:instruments|vip|elrec)\w*', 'ip'), (r'huntec\b', 'ip'),
         (r'phoenix (?:ipv|v8|ipt)\w*', 'ip'), (r'gdd (?:ip|tx|rx)\w*|gdd\b', 'ip'), (r'walcer\b', 'ip'), (r'volterra\b', 'ip'), (r'titan[- ]?24', 'ip'),
         (r'cg-?[35]\b', 'gravity'), (r'lacoste(?: (?:&|and) romberg)?', 'gravity'), (r'worden\b', 'gravity'),
         (r'grs-?10\d?|gr-?(?:110|130|135|320|410|460)|rs-?(?:120|125|230|330|700)|dgrs|spp-?2\w*|gis-?[25]\b', 'radiometric'),
         (r'vtem\w*', 'air-em'), (r'aerotem\w*', 'air-em'), (r'helitem\w*', 'air-em'), (r'megatem\w*|geotem\w*', 'air-em'), (r'dighem\w*', 'air-em'), (r'(?-i:RESOLVE)\b', 'air-em'), (r'ztem\b', 'magnetotelluric'),
         (r'hummingbird\b', 'air-em'), (r'tdem\b', 'em')]
INR = [(re.compile(r'\b(?:' + p + r')', re.I), k) for p, k in INSTR]
CONTRACTORS = (r'abitibi geophysics|geotech(?: ltd)?|fugro(?: airborne)?|aeroquest|prospectors airborne|terraquest|cgg|clearview geophysics|larder geophysics|jvx|crone geophysics|'
               r'remote exploration services|exsics|lamontagne geophysics|quantec|simcoe geoscience|initial exploration services|bayside geoscience|vision 4k|'
               r'kd surveys|dan patrie exploration|canadian exploration services|cxs|geophysics gpr|matrix gis|sander geophysics|eon geosciences|novatem|'
               r'newmont exploration|questor surveys|kenting|lockwood survey|spartan air services|aerodat|geoterrex|dighem|'
               r'pioneer exploration|rdf consulting|nordic geoscience|dynamic discovery geoscience|insight geophysics|discovery international geophysics|'
               r'peter e\.? walcott|walcott (?:&|and) associates|clarke geophysical|geofor|j\.? ?l\.? ?geophysics|interpretex|ddg|mpx geophysics|'
               r'gerald sevigny|sevigny|terry hunter|paulsen geophysics|sjv consultants|frontline geophysics|eastern geophysics|sagax|rockland|watts, griffis')
CR = re.compile(r'\b(' + CONTRACTORS + r')\b', re.I)
BY = re.compile(r'\b(?:carried out|conducted|performed|completed|undertaken|flown|done|executed)\s+(?:on behalf of [^.]{3,60}?\s+)?by\s+'
                r'((?:[A-Z][\w&\'.-]*\s?){1,5}(?:Ltd\.?|Limited|Inc\.?|Corp\.?|Corporation|Geophysics|Geophysical\w*|Exploration\w*|Surveys?|Consult\w*|Geoscience\w*|Services))')

M = r'(\d{1,4}(?:\.\d+)?)\s*(m\b|metres?|meters?|ft\b|feet|foot|\')'
LS = [re.compile(p, re.I) for p in (r'line[- ]spacing\s*(?:of|was|is|being|at|:|=)?\s*(?:approximately |about )?' + M,
                                    M + r'\s*(?:line[- ]spacing|line intervals?|spaced lines|apart lines)',
                                    r'lines?\s+(?:were |are |was )?(?:spaced|cut|established|placed|run|located)\s+(?:at\s+|every\s+|on\s+)?(?:intervals of\s+)?' + M + r'\s*(?:apart|intervals?|centres|centers|spacing)?',
                                    r'(?:survey|grid|flight|traverse) lines?\s+(?:at|every|spaced(?: at)?)\s+' + M)]
SS = [re.compile(p, re.I) for p in (r'station[- ]?(?:spacing|intervals?|separation)\s*(?:of|was|is|at|:|=)?\s*' + M,
                                    r'readings?\s+(?:were |was )?(?:taken|recorded|made|collected|read)\s+(?:at\s+|every\s+)(?:intervals of\s+|an interval of\s+)?' + M,
                                    r'stations?\s+(?:were |are )?(?:spaced|located|established|picketed|marked)\s+(?:at\s+|every\s+)?' + M,
                                    M + r'\s*(?:station spacing|station intervals?|stations)')]
LKM = re.compile(r'(\d[\d,]*(?:\.\d+)?)\s*(?:line[- ]?(?:km|kilomet(?:re|er)s?)|l-?km|km of (?:line|grid|survey|cut line|flight line|traverse)s?|kilomet(?:re|er)s? of (?:line|grid|survey|cut line|flight line)s?)\b', re.I)
LMI = re.compile(r'(\d[\d,]*(?:\.\d+)?)\s*(?:line[- ]?miles?|miles of (?:line|grid|survey|cut line)s?)\b', re.I)
AZ = re.compile(r'(?:lines?|base ?line|grid|flight lines?|traverses?)\s+(?:were |are |was )?(?:oriented|orientated|run|cut|flown|bearing|at an azimuth of|azimuth)\s*(?:at |of |along )?(?:an azimuth of\s*)?(N\s?\d{1,2}\s?[EW]|\d{1,3}(?:\.\d)?\s?(?:°|deg\w*|degrees))', re.I)
UTM = re.compile(r'(?<![\d.])([2-7]\d{5}(?:\.\d+)?)\s*(?:m\s?E|E|mE|East(?:ing)?)?[\s,;/]{1,6}(?:and\s+)?([45]\d{6}(?:\.\d+)?)(?![\d.])')
TIEW = re.compile(r'\b(?:base ?line|tie[- ]?(?:line|point|in)|grid (?:origin|was tied|tied|is tied|coordinates?|was established|was located)|(?:l(?:ine)?\s?)?0\+00|pickets?|grid (?:north|south|east|west))', re.I)
STN = re.compile(r'\b(?:L\s?)?\d{1,3}\+\d{2}\s?[NSEW]\b|\bL\s?\d{1,4}[NSEW]\b|\b\d{1,4}[NSEW]\s+\d{1,4}[NSEW]\b')
NUM = re.compile(r'(?<![\w.])-?\d+(?:\.\d+)?(?![\w.])')
MAPW = re.compile(r'\b(?:contour interval|scale\s*1\s*:\s*\d|1\s*:\s*(?:2[05]00|5000|10[ ,]?000|20[ ,]?000|50[ ,]?000)|legend|plan map|profile|nT\b|gammas?|posted|stacked profiles|pseudo-?sections?)', re.I)
DIG = re.compile(r'\.(?:gdb|xyz|grd|dat|csv|geosoft)\b|geosoft (?:database|grid|format)|digital (?:data|files?|database)|data (?:cd|dvd|disk|disc)|(?:on|in) the (?:accompanying|enclosed|attached) (?:cd|dvd|disk|disc|usb)', re.I)

def to_m(v, u):
    v = float(v.replace(',', ''))
    return round(v * 0.3048, 1) if u.lower().startswith(('f', "'")) else v

NW = {'five': 5, 'ten': 10, 'twelve': 12, 'fifteen': 15, 'twenty': 20, 'twenty-five': 25, 'twenty five': 25, 'thirty': 30, 'forty': 40, 'fifty': 50, 'sixty': 60,
      'seventy-five': 75, 'seventy five': 75, 'one hundred': 100, 'a hundred': 100, 'hundred': 100, 'one hundred and fifty': 150, 'two hundred': 200, 'four hundred': 400}
NWR = re.compile(r'\b(' + '|'.join(sorted(map(re.escape, NW), key=len, reverse=True)) + r')(?=[\s-]*(?:m\b|metres?|meters?|ft\b|feet|foot))', re.I)

def page_feats(body):
    """Small dict of what one page holds; None if nothing."""
    words = body.count(' ') + 1
    stn = len(STN.findall(body)); utm = UTM.findall(body); nums = len(NUM.findall(body))
    hits = {}
    if ANY.search(body):
        for k, r in KR.items():
            n = len(r.findall(body))
            if n: hits[k] = n
    f = {}
    if hits: f['h'] = hits
    a = len(AIRW.findall(body))
    if a: f['air'] = a
    if (stn >= 15 or len(utm) >= 15) and nums >= 60: f['read'] = 'utm' if len(utm) >= 15 else 'grid'
    if words < 350 and (MAPW.search(body) or (len(utm) >= 2 and hits)): f['map'] = 1
    if hits or f.get('read'):
        ins = sorted({(m.group(0).strip(), k) for r, k in INR for m in r.finditer(body)})
        if ins: f['ins'] = ins
        cs = sorted({re.sub(r'\s+', ' ', m.group(1).strip()).title() for m in CR.finditer(body)} | {re.sub(r'\s+', ' ', m.group(1).strip()) for m in BY.finditer(body)})
        if cs: f['con'] = cs[:6]
        nb = NWR.sub(lambda m: str(NW[m.group(1).lower()]), body)
        for name, pats in (('ls', LS), ('ss', SS)):
            vals = []
            for r in pats:
                for m in r.finditer(nb):
                    v = to_m(m.group(1), m.group(2))
                    if 1 <= v <= 2000: vals.append((v, m.group(0).strip()[:60]))
            if vals: f[name] = vals[:4]
        km = [(float(m.group(1).replace(',', '')), m.group(0)[:50]) for m in LKM.finditer(body)] + [(round(float(m.group(1).replace(',', '')) * 1.609, 1), m.group(0)[:50]) for m in LMI.finditer(body)]
        km = [x for x in km if 0.1 <= x[0] <= 50000]
        if km: f['km'] = km[:4]
        az = [m.group(1) for m in AZ.finditer(body)]
        if az: f['az'] = az[:3]
        if DIG.search(body): f['dig'] = DIG.search(body).group(0)[:40]
        if utm and words >= 40 and len(utm) < 15:
            for m in TIEW.finditer(body):
                seg = body[max(0, m.start() - 220): m.end() + 220]
                u = UTM.search(seg)
                if u:   # quote centred on the UTM point, with the tie word in it where it fits
                    lo = max(0, min(u.start() - 120, 220 - 20)); hi = min(len(seg), u.end() + 120)
                    f['tie'] = re.sub(r'\s+', ' ', seg[lo:hi]).strip()[:300]; f['tie_utm'] = [float(u.group(1)), float(u.group(2))]; break
    return f or None

def work(rng):
    db, lo, hi = rng
    con = sqlite3.connect(f'file:{db}?mode=ro', uri=True); out = []
    for pid, file, page, body in con.execute('select i.id, i.file, i.page, body from pageinfo i join pages on pages.rowid=i.id where i.id between ? and ?', (lo, hi)):
        f = page_feats(body)
        if f: out.append((file, page, f))
    return out

def pick(vals):
    """Most common value (ties: first seen) with its cite."""
    if not vals: return None
    c = collections.Counter(v for v, *_ in vals); best = c.most_common(1)[0][0]
    return next(x for x in vals if x[0] == best)

def build(tech, listed_kinds, pages, nfiles):
    """pages: list of (file, page, feats) in file/page order -> survey rows."""
    tot = collections.Counter(); kpages = collections.defaultdict(list); air = 0
    for file, page, f in pages:
        for k, n in f.get('h', {}).items(): tot[k] += n; kpages[k].append((n, file, page))
        air += f.get('air', 0)
    listed_ground = {GROUND_OF.get(k, k) for k in listed_kinds}
    is_air_rep = any(k in AIRBORNE for k in listed_kinds) or (air >= 25 and not any(k not in AIRBORNE for k in listed_kinds))
    kinds = set()
    for k in K:
        strong = tot[k] >= 8 and len(kpages[k]) >= 2 and k != 'grid'
        if k in listed_ground or strong: kinds.add(k)
    ground_listed = any(k not in AIRBORNE for k in listed_kinds)
    if 'resistivity' in kinds and 'ip' in kinds and 'resistivity' not in listed_ground: kinds.discard('resistivity')   # part of the IP survey
    if 'lidar' in kinds and 'lidar' not in listed_kinds and tot['lidar'] < 4: kinds.discard('lidar')
    if 'grid' in listed_ground or (tot['grid'] >= 6 and (ground_listed or not is_air_rep) and kinds & {'magnetics', 'vlf', 'em', 'ip', 'resistivity', 'self-potential', 'gravity', 'radiometric', 'soil-till', 'mmi'}):
        kinds.add('grid')
    # assign reading / map pages to the kind last named (carry forward within a file)
    last = {}; rp = collections.defaultdict(list); mp_ = collections.defaultdict(list); extra = collections.defaultdict(lambda: collections.defaultdict(list)); ties = []; digs = []; cons = collections.Counter()
    geoph = [k for k in kinds if k not in ('grid', 'lidar')]
    for file, page, f in pages:
        h = {k: n for k, n in f.get('h', {}).items() if k in kinds and k != 'grid'}
        if h: last[file] = max(h, key=h.get)
        own = max(h, key=h.get) if h else last.get(file) or (geoph[0] if len(geoph) == 1 else None)
        if f.get('read') and own: rp[own].append((file, page, f['read']))
        if f.get('map') and own and (h or f.get('read')): mp_[own].append((file, page))
        for key in ('ls', 'ss', 'km', 'az'):
            for v in f.get(key, []):
                tgt = [k for k in h] or ([own] if own else [])
                for k in tgt: extra[k][key].append((v[0], v[1], file, page) if isinstance(v, (list, tuple)) else (v, v, file, page))
        for ins, ik in f.get('ins', []):
            for k in ([ik] if ik else list(h)):
                if k: extra[GROUND_OF.get(k, k)]['ins'].append((ins.upper().replace('  ', ' '), file, page))
        for c in f.get('con', []): cons[c] += 1
        if f.get('tie'): ties.append((file, page, f['tie'], f.get('tie_utm')))
        if f.get('dig'): digs.append((file, page, f['dig']))
    rows = []
    for k in sorted(kinds):
        kind = k
        if is_air_rep and k in GROUND_OF.values() and (('air-' + k) in listed_kinds or not (k in listed_ground and any(x not in AIRBORNE for x in listed_kinds if GROUND_OF.get(x, x) == k))):
            kind = 'air-' + k if ('air-' + k) in CODES.values() else k
        if k == 'lidar': kind = 'lidar'
        src = ('both' if tot[k] >= 3 else 'listed') if k in listed_ground else 'text'
        ev = sorted(kpages[k], reverse=True)[:5]
        e = extra[k]; r = dict(id=tech, kind=kind, airborne=kind in AIRBORNE, source=src, hits=tot[k],
                               evidence=[[f, p] for _, f, p in sorted(ev, key=lambda x: (x[1], x[2]))])
        nk = lambda i: re.sub(r'[\s-]', '', i)
        ins = collections.Counter(nk(i) for i, *_ in e['ins']); first = {}
        for i, f, p in e['ins']: first.setdefault(nk(i), (i, f, p))
        MAKERS = {'GEOMETRICS', 'SCINTREX', 'GEMSYSTEMS', 'BARRINGER', 'MCPHAR', 'SHARPE'}   # a maker's name only when no model is named
        if any(k not in MAKERS for k in ins): ins = collections.Counter({k: n for k, n in ins.items() if k not in MAKERS})
        if ins: r['instruments'] = [first[k][0] for k, _ in ins.most_common(4)]; r['instrument_cite'] = list(first[ins.most_common(1)[0][0]][1:])
        for key, name in (('ls', 'line_spacing_m'), ('ss', 'station_spacing_m'), ('km', 'line_km')):
            b = pick(e[key])
            if b: r[name] = b[0]; r[name + '_printed'] = b[1]; r[name + '_cite'] = [b[2], b[3]]
        b = pick(e['az'])
        if b: r['line_azimuth'] = b[0]; r['line_azimuth_cite'] = [b[2], b[3]]
        if rp[k]:
            r['reading_pages'] = [[f, p, t] for f, p, t in rp[k][:400]]; r['reading_pages_n'] = len(rp[k]); r['readings_with_utm'] = sum(t == 'utm' for *_, t in rp[k])
        if mp_[k]: r['map_pages'] = [[f, p] for f, p in mp_[k][:60]]; r['map_pages_n'] = len(mp_[k])
        if kind not in AIRBORNE and ties: r['grid_tie'] = ties[0][2]; r['grid_tie_utm'] = ties[0][3]; r['grid_tie_cite'] = [ties[0][0], ties[0][1]]; r['grid_ties_n'] = len(ties)
        if digs: r['digital_data'] = digs[0][2]; r['digital_data_cite'] = [digs[0][0], digs[0][1]]
        if cons: r['contractors'] = [c for c, _ in cons.most_common(3)]
        # found only in the text: keep it only with signs of the work itself (a history section naming old surveys is not a survey)
        # (an instrument name alone is not enough: newer reports name the old survey's MaxMin in their history section)
        if src == 'text' and not (any(x in r for x in ('line_spacing_m', 'station_spacing_m', 'line_km', 'reading_pages')) or ('map_pages' in r and 'instruments' in r) or tot[k] >= 25): continue
        rows.append(r)
    return rows

if __name__ == '__main__':
    ap = argparse.ArgumentParser(); ap.add_argument('db'); ap.add_argument('out'); ap.add_argument('--workers', type=int, default=max(2, os.cpu_count() - 2)); ap.add_argument('--only')
    a = ap.parse_args(); t0 = time.time()
    import pyodbc
    drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
    q = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
    listed = {}
    for t, wt in q.execute('select TechId, WorkType from AssessmentFiles'):
        listed[t] = {CODES[c] for c in re.findall(r'\b([A-Z0-9]+) \(', wt or '') if c in CODES}
    con = sqlite3.connect(f'file:{a.db}?mode=ro', uri=True)
    if a.only:
        ids = a.only.split(','); files = [r[0] for r in con.execute(f"select file from files where tech_id in ({','.join('?' * len(ids))})", ids)]
        rngs = []
        for fl in files:
            lo, hi = con.execute('select min(id), max(id) from pageinfo where file=?', (fl,)).fetchone()
            if lo: rngs.append((a.db, lo, hi))
    else:
        lo, hi = con.execute('select min(id), max(id) from pageinfo').fetchone(); step = 20000
        rngs = [(a.db, s, min(s + step - 1, hi)) for s in range(lo, hi + 1, step)]
    print(len(rngs), 'chunks', flush=True)
    byrep = collections.defaultdict(list); done = 0
    with mp.Pool(a.workers) as pool:
        for res in pool.imap_unordered(work, rngs):
            for file, page, f in res: byrep[file.split('-')[0].removesuffix('.pdf')].append((file, page, f))
            done += 1
            if done % 10 == 0: print(f'{done}/{len(rngs)} chunks, {time.time()-t0:.0f} s', flush=True)
    techs = {r[0] for r in con.execute('select distinct tech_id from files')} if not a.only else set(a.only.split(','))
    n = 0; kc = collections.Counter()
    with open(a.out, 'w', encoding='utf-8') as fo:
        for t in sorted(techs):
            pages = sorted(byrep.get(t, []), key=lambda x: (x[0], x[1]))
            for r in build(t, listed.get(t, set()), pages, 1):
                fo.write(json.dumps(r, ensure_ascii=False) + '\n'); n += 1; kc[r['kind']] += 1
    print(f'{n} surveys in {len(techs)} reports, {time.time()-t0:.0f} s'); print(dict(kc.most_common()))
