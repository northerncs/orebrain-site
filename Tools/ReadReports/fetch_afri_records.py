"""Reads the province's public record page of every assessment report in AssessmentFiles (62,599) and keeps what the index lacks:
report titles, authors (name + company), claim holders and the province's own UTM point (easting, northing, zone, datum).
No PDFs. One request at a time with a pause; safe to stop and re-run (it skips ids already in the output). Graham asked 2026-12-22
for a report search by title / author / company / property / township / year / activity, with UTM per report.
   python fetch_afri_records.py <ids.txt> <out.jsonl> [--pause 0.4]
Then load it: python load_afri_records.py <out.jsonl>"""
import html, json, os, re, subprocess, sys, time
ids_file, out = sys.argv[1], sys.argv[2]
pause = float(sys.argv[sys.argv.index('--pause') + 1]) if '--pause' in sys.argv else 0.4
REC = 'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/'
clean = lambda s: re.sub(r'\s+', ' ', html.unescape(re.sub(r'<[^>]+>', ' ', s))).strip()

def curl(u):
    r = subprocess.run([r'C:\Windows\System32\curl.exe', '-sf', '-m', '120', '-A', 'Mozilla/5.0 (research)', u], capture_output=True)
    return r.returncode, r.stdout.decode('utf-8', 'replace')

def rows(part):   # the data rows of one section (headings left out), each a list of cell texts
    out = []
    for r in re.findall(r'<div class="rTableRow">(.*?)</div>\s*(?=<div class="rTableRow">|</div>|$)', part, re.S):
        out.append([clean(c) for c in re.findall(r'<div class="rTableCell">(.*?)</div>', r + '</div>', re.S)])
    return out

def parse(h):
    sec = dict((clean(m[0]), m[1]) for m in re.findall(r'<h3>(.*?)</h3>(.*?)(?=<h3>|$)', h, re.S))
    rec = {}
    titles = [c[1] for c in rows(sec.get('Reports', '')) if len(c) >= 2 and c[1]]
    rec['titles'] = titles
    rec['authors'] = [[c[0], c[1] if len(c) > 1 else ''] for c in rows(sec.get('Authors', '')) if c and c[0]]
    rec['holders'] = [c[0] for c in rows(sec.get('Claim Holders', '')) if c and c[0]]
    loc = [c for c in rows(sec.get('Location', '')) if len(c) >= 3 and c[0].replace('.', '').isdigit()]
    if loc:
        c = loc[0]
        try: rec['utm'] = [int(float(c[0])), int(float(c[1])), int(float(c[2])), c[3] if len(c) > 3 else '']
        except ValueError: pass
    return rec

done = set()
if os.path.exists(out):
    for line in open(out, encoding='utf-8'):
        try: d = json.loads(line)
        except ValueError: continue
        if d.get('result') in ('ok', 'no record page'): done.add(d['id'])
ids = [s.strip() for s in open(ids_file, encoding='utf-8') if s.strip() and s.strip() not in done]
print(len(done), 'done,', len(ids), 'to read', flush=True)
f = open(out, 'a', encoding='utf-8'); bad = 0; t0 = time.time()
for i, tid in enumerate(ids, 1):
    code, h = curl(REC + tid + '.html')
    if code == 22: d = {'id': tid, 'result': 'no record page'}
    elif code: d = {'id': tid, 'result': 'error', 'code': code}
    else: d = {'id': tid, 'result': 'ok', **parse(h)}
    f.write(json.dumps(d, ensure_ascii=False) + '\n'); f.flush()
    bad = bad + 1 if d['result'] == 'error' else 0
    if bad >= 10: sys.exit('STOPPED: 10 errors in a row')
    if bad: time.sleep(20)
    if i % 500 == 0: print(f'{i}/{len(ids)}  {(time.time() - t0) / i:.2f}s each', flush=True)
    time.sleep(pause)
print('finished', flush=True)
