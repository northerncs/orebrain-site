"""Pick the pages worth AI-reading in drilling reports, using the free word search (text.db) only. No AI, no cost.
   python -I pick_drill_pages.py <text.db> <out pages.csv> [--list <tech_id list.csv>] [--skip <manifest or list.csv> ...]
Kinds:  log    = drill log / hole record page (core + hole words, or From/To footage table words)
        assay  = assay / lab page (Au or a base / precious metal with a unit, lab certificate words)
        survey = down-hole survey page (Reflex, dip tests, acid tests, gyro): gives the hole path
        scan   = page with no text layer: the word search can't see it, so it must be judged from the image (AI or OCR)
Everything else (claims maps, letters, geophysics text) is left out. A page can be several kinds ("log+assay").
Writes one row per picked page plus <out>-reports.csv (per report: pages, picked, scan). Word rules are a first draft:
check a sample of picked and unpicked pages by eye before trusting the counts."""
import argparse, collections, csv, os, re, sqlite3, sys

ap = argparse.ArgumentParser()
ap.add_argument('db'); ap.add_argument('out')
ap.add_argument('--list'); ap.add_argument('--skip', nargs='*', default=[])
a = ap.parse_args()
c = sqlite3.connect(f'file:{a.db}?mode=ro', uri=True)

LOG = ('(core AND (hole OR ddh) AND (log OR logged OR record OR description OR footage OR depth OR dip OR azimuth)) '
       'OR "drill log" OR "diamond drill record" OR "drill hole record" OR "drill record" OR "hole record" '
       'OR "log of hole" OR "logged by" OR "core size" '
       'OR ((("hole no" OR "hole number" OR "hole #") AND (depth OR feet OR footage OR metres OR meters))) '
       'OR (("hole id" OR "detailed log" OR "detailed lithology" OR lithology OR "drill hole") AND from AND to AND (sample OR description OR lithology))')
SURVEY = ('reflex OR "down hole survey" OR "downhole survey" OR "dip test" OR "dip tests" OR "acid test" OR maxibor OR gyro '
          'OR ("hole survey" AND (azimuth OR dip))')
ASSAY = ('(au AND (ppm OR ppb OR "g t" OR gpt OR "oz t" OR "oz ton" OR "oz st" OR opt OR assay OR assays)) '
         'OR "certificate of analysis" OR "certificate of assay" OR "assay certificate" OR "fire assay" OR "assay results" '
         'OR "certificat d analyse" OR "analyte symbol" OR '
         '((cu OR zn OR ni OR pb OR ag OR co OR mo OR pt OR pd) AND (ppm OR ppb OR pct OR percent OR assay OR assays) AND (sample OR samples OR hole))')

def ids(q):
    return {r[0] for r in c.execute('select rowid from pages where pages match ?', (q,))}
log, assay, survey = ids(LOG), ids(ASSAY), ids(SURVEY)
print('log pages', len(log), 'assay pages', len(assay), 'survey pages', len(survey), flush=True)

work = {t: w or '' for t, w in c.execute('select tech_id, work from reports')}
meta = {t: (tw, d, y) for t, tw, d, y in c.execute('select tech_id, township, district, year from reports')}
want = None
if a.list:
    want = {r['tech_id'] for r in csv.DictReader(open(a.list, encoding='utf-8'))}
skip = set()
for f in a.skip:
    skip |= {r['tech_id'] for r in csv.DictReader(open(f, encoding='utf-8'))}

files = {f: (t, n, tp) for f, t, n, tp in c.execute('select file, tech_id, n_pages, text_pages from files')}
keep = {f for f, (t, n, tp) in files.items()
        if 'drill' in work.get(t, '').lower() and (want is None or t in want) and t not in skip}

rep = collections.defaultdict(lambda: [0, 0, 0, 0, 0])   # pages, text pages, log, assay, picked
textpages = collections.defaultdict(set)
with open(a.out, 'w', newline='', encoding='utf-8') as fo:
    w = csv.writer(fo); w.writerow(['tech_id', 'file', 'page', 'kind'])
    for pid, f, p in c.execute('select id, file, page from pageinfo'):
        if f not in keep: continue
        textpages[f].add(p)
        k = '+'.join(n for n, S in (('log', log), ('assay', assay), ('survey', survey)) if pid in S)
        if not k: continue
        t = files[f][0]; r = rep[t]
        r[2] += pid in log; r[3] += pid in assay; r[4] += 1
        w.writerow([t, f, p, k])
    for f in sorted(keep):
        t, n, tp = files[f]
        rep[t][0] += n or 0; rep[t][1] += tp or 0
        for p in range(1, (n or 0) + 1):
            if p not in textpages[f]: w.writerow([t, f, p, 'scan'])

with open(os.path.splitext(a.out)[0] + '-reports.csv', 'w', newline='', encoding='utf-8') as fo:
    w = csv.writer(fo); w.writerow(['tech_id', 'township', 'district', 'year', 'pages', 'text_pages', 'scan_pages', 'log', 'assay', 'picked'])
    for t, (n, tp, lg, asy, pk) in sorted(rep.items()):
        tw, d, y = meta.get(t, ('', '', ''))
        w.writerow([t, tw, d, y, n, tp, n - tp, lg, asy, pk])

tot = [sum(r[i] for r in rep.values()) for i in range(5)]
print(f'drilling reports {len(rep)}, PDFs {len(keep)}, pages {tot[0]:,}, text {tot[1]:,}, scan {tot[0]-tot[1]:,}, '
      f'picked text pages {tot[4]:,} (log {tot[2]:,}, assay {tot[3]:,})')
