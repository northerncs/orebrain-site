"""Gets every public assessment report of the Kirkland Lake-Larder Lake belt (Graham OK'd the whole belt 2026-12-18). Safe to stop and re-run.
   python fetch_belt.py <pdf folder> <manifest.csv> [--limit n]
For each report: read the province's record page, then copy our own copy if its size matches the public file, else download it, gently.
Reports marked owner-only in the Kirkland Gold project are held back (result 'held'). Extra PDFs of one report are saved as <id>-2.pdf, -3 ...
Order: drilling first, nearest the clients' own ground first."""
import csv, html, math, os, re, shutil, subprocess, sys, time, urllib.parse, pyodbc
out, man = sys.argv[1:3]; limit = int(sys.argv[sys.argv.index('--limit') + 1]) if '--limit' in sys.argv else 10**9
os.makedirs(out, exist_ok=True)
KG = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..', '..', 'kirklandgold.com'))
APP = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', 'App_Data'))
T = "Teck,Lebel,Gauthier,Eby,Otto,Grenfell,Morrisette,Bernhardt,McVittie,McGarry,Hearst,Skead,Boston,Pacaud,Catharine,Marter,Arnold,Maisonville,Gross,Lee,Burt,Hincks,Raymond,Rattray,Cairo,Chamberlain,Bisley,Grey,Ossian,Holloway,Benoit,Michaud,Larder Lake".lower().split(',')
REC = 'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/'
DOC = 'https://prd-0420-geoontario-0000-blob-cge0eud7azhvfsf7.z01.azurefd.net/lrc-geology-documents/assessment/'
def db(name):
    drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
    return pyodbc.connect(f'Driver={{{drv}}};Server=.;Database={name};Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
def curl(u, to=None):
    r = subprocess.run([r'C:\Windows\System32\curl.exe', '-sf', '-m', '900', '-A', 'Mozilla/5.0 (research)'] + (['-o', to] if to else []) + [u], capture_output=True)
    return r.returncode, r.stdout
c = db('orebrain_dev')   # distance = centre of the work area to the centre of the nearest client property (exact shape distance takes SQL far too long)
props = c.execute('select Outline.EnvelopeCenter().Lat, Outline.EnvelopeCenter().Long from HighlightProperties where IsNeighbour=0 and Outline is not null').fetchall()
def dist(lo0, la0, lo1, la1):
    if None in (lo0, la0, lo1, la1) or not props: return None
    y, x = (la0 + la1) / 2, (lo0 + lo1) / 2
    return min((((y - a) * 111.2) ** 2 + ((x - b) * 111.2 * math.cos(math.radians(y))) ** 2) ** .5 for a, b in props)
rows = [(t, tw, wg, dist(*box)) for t, tw, wg, *box in c.execute('select TechId, Township, WorkGroup, MinLon, MinLat, MaxLon, MaxLat from AssessmentFiles').fetchall()]
rows = [r for r in rows if r[0] and re.fullmatch(r'[A-Za-z0-9]+', r[0]) and any(x.strip().lower() in T for x in re.split(r'[,;/]', r[1] or ''))]
rows.sort(key=lambda r: ('Drilling' not in (r[2] or ''), r[3] if r[3] is not None else 1e9, r[0]))
k = db('kirklandgold_com'); held = {r[0] for r in k.execute('select file_id from eby.assessment_files where class_code<>0 or public_ok=0 or local_only=1')}
held |= {r[0] for r in k.execute('select file_id from dbo.geo_assessment_files where class_code<>0 or public_ok=0')}
# our own copies, by file name and by report id in the path
ours = {}
for top in (KG + '/Cache/survey-import/afri-download/pdf', KG + '/Files/Eby-Otto/03-Assessment-Reports/Filed', APP + '/reports-1500', APP + '/test-reports'):
    for d, _, fs in os.walk(top):
        for f in fs:
            if f.lower().endswith('.pdf'):
                p = os.path.join(d, f); keys = {f.lower()} | set(re.findall(r'2000\d{7}|\d\d[A-P]\d\d[NS][EW]\d{4}', p))
                for x in keys: ours.setdefault(x, []).append(p)
done = {}
if os.path.exists(man):
    for r in csv.DictReader(open(man, encoding='utf-8')): done.setdefault(r['tech_id'], []).append(r)
retry = {'failed', 'record error'}
todo = [r for r in rows if r[0] not in done or any(x['result'] in retry for x in done[r[0]])]
new = not os.path.exists(man); mf = open(man, 'a', newline='', encoding='utf-8'); w = csv.writer(mf)
if new: w.writerow('tech_id,file,result,listed_kb,listed_pages,mb,drilling,km,source'.split(','))
print(len(rows), 'belt reports,', len(todo), 'to do,', len({r[0] for r in rows} & held), 'held back', flush=True)
clean = lambda s: html.unescape(re.sub(r'<[^>]+>', ' ', s)).strip()
bad = 0; n = 0; t0 = time.time()
for tid, tw, wg, km in todo[:limit]:
    n += 1; dr = int('Drilling' in (wg or '')); km = round(km, 1) if km is not None else ''
    def log(f, res, kb='', pg='', src=''):
        p = f'{out}/{f}' if f else ''; w.writerow([tid, f, res, kb, pg, round(os.path.getsize(p) / 1e6, 2) if p and os.path.exists(p) else '', dr, km, src]); mf.flush()
    if tid in held: log('', 'held'); continue
    code, h = curl(REC + tid + '.html'); time.sleep(.6)
    if code == 22: log('', 'no record page'); continue
    if code:
        log('', 'record error'); bad += 1
        if bad >= 10: sys.exit('10 failures in a row, stopping')
        time.sleep(20); continue
    h = h.decode('utf-8', 'replace'); got = []; seen = set()
    for row in re.split(r'<div class="rTableRow">|<tr', h):
        m = re.search(r'/mndmfiles/afri/data/imaging/([^"]+?)\.pdf"', row, re.I)
        if not m or m[1] in seen: continue
        seen.add(m[1]); c = [clean(x).replace(',', '') for x in re.findall(r'<(?:div class="rTableCell"|td)[^>]*>(.*?)</(?:div|td)>', row, re.S)]
        num = [x for x in c if x.isdigit()][-2:]; got.append((html.unescape(m[1]), int(num[0]) if len(num) == 2 else None, num[1] if len(num) == 2 else ''))
    if not got: log('', 'no pdf link'); continue
    for i, (rel, kb, pg) in enumerate(got, 1):
        f = tid + (f'-{i}' if i > 1 else '') + '.pdf'; p = f'{out}/{f}'
        if os.path.exists(p): log(f, 'have', kb, pg); continue
        mine = next((x for x in ours.get(rel.split('/')[-1].lower() + '.pdf', []) + ours.get(tid, []) if kb and kb > 20 and abs(os.path.getsize(x) / 1024 - kb) <= 1.5 and open(x, 'rb').read(5) == b'%PDF-'), None)
        if mine: shutil.copyfile(mine, p); log(f, 'copied', kb, pg, 'own copy, same size as the public file'); bad = 0; continue
        ok = False; miss = True
        for ext in ('.Pdf', '.pdf', '.PDF', '.PdF'):
            code, _ = curl(DOC + urllib.parse.quote(rel) + ext, p + '.part')
            if code == 0:
                ok = os.path.exists(p + '.part') and open(p + '.part', 'rb').read(5) == b'%PDF-'; miss = False; break
            if code != 22: miss = False; break
            time.sleep(.3)
        if ok: os.replace(p + '.part', p); log(f, 'downloaded', kb, pg, rel); bad = 0
        else:
            if os.path.exists(p + '.part'): os.remove(p + '.part')
            log('', 'not on server' if miss else 'failed', kb, pg, rel)
            if not miss:
                bad += 1
                if bad >= 10: sys.exit('10 failures in a row, stopping')
                time.sleep(20)
        time.sleep(.6)
    if n % 25 == 0: print(n, 'of', len(todo), round((time.time() - t0) / 60), 'min', flush=True)
print('finished', n, flush=True)
