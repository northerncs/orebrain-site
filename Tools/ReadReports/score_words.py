r"""Score areas by signs of good mineralisation in the free word search (text.db). No AI, no cost. FIRST DRAFT.
   python -I score_words.py <text.db> <list.csv with tech_id,area> <out.csv>
For every page of every report in the list, looks for:
  gold   : a number >= 5 g/t (or gpt, grams per tonne), or >= 0.15 oz/ton (oz/t, opt), or the words "visible gold"
  base   : a number >= 1 % followed by Cu, Zn, Ni, Pb, Mo (or copper, zinc, nickel, lead)
  lithium: a number >= 1 % Li2O, or the word spodumene
  sulphide: "massive sulphide" / "massive sulfide"
Counts pages and reports per area that have a sign. OCR text drops digits and the rules can't tell a quoted result from a
new one (a report citing an old mine), so this only ranks areas for reading; it never finds a value to show."""
import csv, re, sqlite3, sys, collections, math

db, lst, out = sys.argv[1:4]
area = {r['tech_id']: r['area'] for r in csv.DictReader(open(lst, encoding='utf-8'))}
c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)

NUM = r'(\d{1,4}(?:[.,]\d+)?|[.,]\d+)'
GT = re.compile(NUM + r'\s*(?:g/t|gpt|g/tonne|g\s*/\s*t\b|grams? per tonne)', re.I)
OZ = re.compile(NUM + r'\s*(?:oz\.?\s*/\s*t(?:on)?\b|opt\b|oz\.? per ton|ounces? per ton)', re.I)
PCT = re.compile(NUM + r'\s*%\s*(cu|zn|ni|pb|mo|copper|zinc|nickel|lead)\b', re.I)
LI = re.compile(NUM + r'\s*%\s*li\s*2\s*o', re.I)
WORDS = {'gold': re.compile(r'visible gold', re.I), 'lithium': re.compile(r'spodumene', re.I),
         'sulphide': re.compile(r'massive sul(?:ph|f)ide', re.I)}

def val(s):
    try: return float(s.replace(',', '.'))
    except ValueError: return 0

def signs(t):
    k = set()
    if any(5 <= val(m) <= 3000 for m in GT.findall(t)) or any(0.15 <= val(m) <= 100 for m in OZ.findall(t)): k.add('gold')
    if any(1 <= val(m[0]) <= 40 for m in PCT.findall(t)): k.add('base')
    if any(1 <= val(m) <= 10 for m in LI.findall(t)): k.add('lithium')
    for n, rx in WORDS.items():
        if rx.search(t): k.add(n)
    return k

ids = list(area)
pages = collections.Counter(); hit = collections.defaultdict(collections.Counter); reps = collections.defaultdict(lambda: collections.defaultdict(set))
best = collections.defaultdict(collections.Counter)
for i in range(0, len(ids), 200):
    chunk = ids[i:i + 200]
    q = ('select f.tech_id, i.file, i.page, p.body from pages p join pageinfo i on i.id=p.rowid join files f on f.file=i.file '
         'where f.tech_id in (%s)' % ','.join('?' * len(chunk)))
    for tid, f, pg, body in c.execute(q, chunk):
        a = area[tid]; pages[a] += 1
        for k in signs(body):
            hit[a][k] += 1; reps[a][k].add(tid); best[a][tid] += 1
nrep = collections.Counter(area.values())
rows = []
for a in sorted(nrep, key=lambda x: int(x[1:])):
    any_rep = set().union(*reps[a].values()) if reps[a] else set()
    rows.append({'area': a, 'reports': nrep[a], 'text_pages': pages[a],
                 'reports_with_sign': len(any_rep), 'share': round(len(any_rep) / nrep[a], 2),
                 **{f'{k}_pages': hit[a][k] for k in ('gold', 'base', 'lithium', 'sulphide')},
                 **{f'{k}_reports': len(reps[a][k]) for k in ('gold', 'base', 'lithium', 'sulphide')},
                 'top_reports': ' '.join(f'{t}({n})' for t, n in best[a].most_common(5))})
# rank: reports with a sign (how much good news, log) and share of reports with one (how dense)
for r in rows: r['score'] = round(60 * math.log1p(r['reports_with_sign']) / math.log1p(max(x['reports_with_sign'] for x in rows)) + 40 * r['share'], 1)
rows.sort(key=lambda r: -r['score'])
with open(out, 'w', newline='', encoding='utf-8') as fh:
    w = csv.DictWriter(fh, fieldnames=list(rows[0])); w.writeheader(); w.writerows(rows)
for r in rows: print(r['area'], r['score'], r['reports'], r['reports_with_sign'], r['gold_reports'], r['base_reports'], r['lithium_reports'], r['sulphide_reports'], r['top_reports'][:60])
