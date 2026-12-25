"""Downloads public assessment reports in list order until <target> reports are on disk (Graham OK'd the first 5,000 on 2026-12-19). Safe to stop and re-run.
   python fetch_ontario.py <list.csv> <pdf folder> <manifest.csv> <target> [--max-gb 40] [--min-free-gb 150]
One request at a time with a pause. Stops by itself after 10 failures in a row, at --max-gb for the folder, or when the drive has under --min-free-gb free (default 150).
Extra PDFs of one report are saved as <id>-2.pdf, -3 ... Same source and file names as fetch_belt.py."""
import collections, csv, html, os, re, shutil, subprocess, sys, time, urllib.parse
lst, out, man, target = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4])
maxgb = float(sys.argv[sys.argv.index('--max-gb') + 1]) if '--max-gb' in sys.argv else 40
minfree = float(sys.argv[sys.argv.index('--min-free-gb') + 1]) if '--min-free-gb' in sys.argv else 150  # Graham 2026-12-23: "go to within 50GB of free space"
os.makedirs(out, exist_ok=True)
REC = 'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/'
DOC = 'https://prd-0420-geoontario-0000-blob-cge0eud7azhvfsf7.z01.azurefd.net/lrc-geology-documents/assessment/'
def curl(u, to=None):
    r = subprocess.run([r'C:\Windows\System32\curl.exe', '-sf', '-m', '900', '-A', 'Mozilla/5.0 (research)'] + (['-o', to] if to else []) + [u], capture_output=True)
    return r.returncode, r.stdout
def isPdf(p):
    with open(p, 'rb') as f: return f.read(1024).lstrip()[:5] == b'%PDF-'
done = collections.defaultdict(list)
if os.path.exists(man):
    for r in csv.DictReader(open(man, encoding='utf-8')): done[r['tech_id']].append(r['result'])
good = {'downloaded', 'have'}
def settled(t): return t in done and done[t][-1] not in ('failed', 'record error')
have = {t for t, rs in done.items() if good & set(rs)}
size = sum(e.stat().st_size for e in os.scandir(out) if e.name.endswith('.pdf'))
new = not os.path.exists(man); mf = open(man, 'a', newline='', encoding='utf-8'); w = csv.writer(mf)
if new: w.writerow('tech_id,file,result,listed_kb,listed_pages,mb,source'.split(','))
clean = lambda s: html.unescape(re.sub(r'<[^>]+>', ' ', s)).strip()
bad = 0; t0 = time.time(); n0 = len(have)
def fail():
    global bad
    bad += 1
    if bad >= 10: sys.exit('STOPPED: 10 failures in a row')
    time.sleep(20)
print(len(have), 'on disk, target', target, flush=True)
for tid in [r['tech_id'] for r in csv.DictReader(open(lst, encoding='utf-8'))]:
    if len(have) >= target: break
    if settled(tid): continue
    if size > maxgb * 1e9: sys.exit(f'STOPPED: folder reached {maxgb} GB with {len(have)} reports')
    if shutil.disk_usage(out).free < minfree * 1e9: sys.exit(f'STOPPED: drive under {minfree:g} GB free')
    def log(f, res, kb='', pg='', src=''):
        w.writerow([tid, f, res, kb, pg, round(os.path.getsize(f'{out}/{f}') / 1e6, 2) if f else '', src]); mf.flush()
    code, h = curl(REC + tid + '.html'); time.sleep(.6)
    if code and code != 22: log('', 'record error'); fail(); continue
    got = []; seen = set()
    for row in ([] if code else re.split(r'<div class="rTableRow">|<tr', h.decode('utf-8', 'replace'))):
        m = re.search(r'/mndmfiles/afri/data/imaging/([^"]+?)\.pdf"', row, re.I)
        if not m or m[1] in seen: continue
        seen.add(m[1]); c = [clean(x).replace(',', '') for x in re.findall(r'<(?:div class="rTableCell"|td)[^>]*>(.*?)</(?:div|td)>', row, re.S)]
        num = [x for x in c if x.isdigit()][-2:]; got.append((html.unescape(m[1]), num[0] if len(num) == 2 else '', num[1] if len(num) == 2 else ''))
    if not got and '--new-address' not in sys.argv: log('', 'no record page' if code else 'no pdf link'); continue
    if not got: got = [(f'{tid}/{tid}_01', '', '')]   # recent filings: no old record page, file is <id>/<id>_01.pdf (as fetch_list.py, 2026-12-22)
    broke = False
    for i, (rel, kb, pg) in enumerate(got, 1):
        f = tid + (f'-{i}' if i > 1 else '') + '.pdf'; p = f'{out}/{f}'
        if os.path.exists(p): log(f, 'have', kb, pg); have.add(tid); continue
        ok = False; miss = True
        for ext in ('.Pdf', '.pdf', '.PDF', '.PdF'):
            code, _ = curl(DOC + urllib.parse.quote(rel) + ext, p + '.part')
            if code == 0: ok = os.path.exists(p + '.part') and isPdf(p + '.part'); miss = False; break
            if code != 22: miss = False; break
            time.sleep(.3)
        if ok: os.replace(p + '.part', p); size += os.path.getsize(p); log(f, 'downloaded', kb, pg, rel); have.add(tid); bad = 0
        else:
            if os.path.exists(p + '.part'): os.remove(p + '.part')
            if miss: log('', 'not on server', kb, pg, rel)
            else: broke = True; log('', 'failed', kb, pg, rel); fail()
        time.sleep(.6)
    if broke: w.writerow([tid, '', 'failed', '', '', '', 'retry: one or more parts missing']); mf.flush()
    if len(have) % 50 == 0: print(len(have), 'reports', round(size / 1e9, 1), 'GB', round((time.time() - t0) / 60), 'min', flush=True)
print('FINISHED', len(have), 'reports,', round(size / 1e9, 2), 'GB,', len(have) - n0, 'this run,', round((time.time() - t0) / 60), 'min', flush=True)
