"""Picks <n> downloaded reports for short AI summaries and writes the pages to read, one text file a report.
   python pick_cards.py <text.db> <pdf folder> <out folder> <n> [--same <old _list.json>] [--skip <old _list.json>]
   --same: the reports and pages of an earlier run; --skip: new reports only, none from that run
Spread: round-robin over district, then decade, then work type. Pages: the first 4 with text, plus up to 5 that best match summary / conclusion / recommendation /
result words; a report with almost no text gets its first 6 pages. Assay tables, drill logs and garbled pages (page_kind.py) go to the reader as a page IMAGE, turned
upright first (Tesseract). Oil and gas wells and pipeline soil studies are left out (_skipped.json)."""
import collections, json, os, random, re, sqlite3, sys, tempfile, pymupdf
from concurrent.futures import ThreadPoolExecutor
from page_kind import kind, off_topic, vocab
from upright4 import draw, score
pymupdf.TOOLS.mupdf_display_errors(False)
db, pdfs, out, n = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]); os.makedirs(out + '/img', exist_ok=True); random.seed(7)
same = json.load(open(sys.argv[sys.argv.index('--same') + 1], encoding='utf-8')) if '--same' in sys.argv else None
done = {m['report'] for m in json.load(open(sys.argv[sys.argv.index('--skip') + 1], encoding='utf-8'))} if '--skip' in sys.argv else set()
con = sqlite3.connect(f'file:{db}?mode=ro', uri=True); voc = vocab(con); man = []; skipped = []; texts = {}
PAGES = 'select i.file,i.page,body from pages join pageinfo i on i.id=pages.rowid join files f on f.file=i.file where f.tech_id=? order by length(i.file),i.file,i.page'
W = re.compile(r'\b(summary|conclusions?|recommend\w*|results?|best|assay\w*|anomal\w*|no further|discussion|introduction)\b', re.I)
H = re.compile(r'^\W{0,12}(?:\d[\d.]{0,8})?\W{0,6}(summary|abstract|conclusions?|recommendations?)\b', re.I | re.M)  # bounded: \W*..\W* hung on long dotted lines
def upright_png(job):
    f, p, png = job; d = pymupdf.open(f'{pdfs}/{f}'); g = d[p - 1]
    with tempfile.TemporaryDirectory() as tmp:
        s = [score(draw(g, 0, f'{tmp}/0.png'))]
        if s[0] < 12: s += [score(draw(g, r * 90, f'{tmp}/{r}.png')) for r in (1, 2, 3)]
    b = max(range(len(s)), key=lambda q: s[q]); b = b if b and s[b] >= 6 and s[b] >= 2 * max(s[0], 1) else 0
    g.set_rotation((g.rotation + b * 90) % 360); z = min(1560 / max(g.rect.width, g.rect.height), 4)
    g.get_pixmap(matrix=pymupdf.Matrix(z, z)).save(png); return bool(b)
def take(r, sel=None):
    """One report: choose its pages (or use sel), write its text file, return the images to draw."""
    t, tw, di, y, co, wk, np, tp = r; pp = con.execute(PAGES, (t,)).fetchall(); off = off_topic(' '.join(p[2] for p in pp))
    if off[0]: skipped.append(dict(report=t, township=tw, oil_words=off[1], mineral_words=off[2])); return None
    T = {(p[0], p[1]): p[2] for p in pp}; good = [p for p in pp if len(p[2]) > 250]
    if sel: sel = [tuple(x) for x in sel]
    elif sum(len(p[2]) for p in good[:9]) < 1200: sel = [(f'{t}.pdf', i + 1) for i in range(min(6, len(pymupdf.open(f'{pdfs}/{t}.pdf'))))]
    else:
        first = good[:4]; rest = sorted(good[4:], key=lambda p: -(len(W.findall(p[2])) + 15 * len(H.findall(p[2]))))[:5]
        sel = [(p[0], p[1]) for p in sorted(first + rest, key=good.index)]
    jobs = []; img = []
    with open(f'{out}/{t}.txt', 'w', encoding='utf-8') as f:
        f.write(f'REPORT {t}: {np} pages in all; {len(sel)} of them below\n')
        for a, p in sel:
            s = T.get((a, p), ''); k, ok = kind(s, voc); texts[f'{a}|{p}'] = s; f.write(f'\n===== {a} page {p} =====\n')
            if k: png = f'{out}/img/{a[:-4]}_p{p:03}.png'; jobs.append((a, p, png)); img.append((a, p, k)); f.write(f'[IMAGE: open {png}]\n')
            if k != 'garbled': f.write(s[:5000] + '\n')
    man.append(dict(report=t, township=tw, district=di, year=y, company=co, work=wk, pages=np, text_pages=tp, read=sel, img=img)); return jobs
key = lambda r: (r[2], (r[3] or 0) // 10, (r[5] or '').split(',')[0]); jobs = []
if same:
    for m in same: jobs += take([m[k] for k in ('report', 'township', 'district', 'year', 'company', 'work', 'pages', 'text_pages')], m['read']) or []
else:
    reps = con.execute('select r.tech_id,township,district,year,company,work,sum(n_pages),sum(text_pages) from files f join reports r using(tech_id) group by r.tech_id having sum(n_pages)>0').fetchall()
    reps = [r for r in reps if r[0] not in done]; random.shuffle(reps); used = [collections.Counter() for _ in range(3)]
    while reps and len(man) < n:
        r = min(reps, key=lambda r: sum(u[k] * w for u, k, w in zip(used, key(r), (1, 1, 1)))); reps.remove(r); j = take(r)
        if j is None: continue
        jobs += j
        for u, k in zip(used, key(r)): u[k] += 1
with ThreadPoolExecutor(8) as ex: turned = sum(ex.map(upright_png, jobs))
for name, x in (('_list', man), ('_skipped', skipped), ('_text', texts)): json.dump(x, open(f'{out}/{name}.json', 'w', encoding='utf-8'), indent=1, ensure_ascii=False)
for i in range(0, len(man), 10): open(f'{out}/../batch{i // 10:02}.txt', 'w').write('\n'.join(f"{out}/{m['report']}.txt" for m in man[i:i + 10]))
print('images', len(jobs), 'turned', turned, dict(collections.Counter(k for m in man for *_, k in m['img'])), 'left out', skipped)
C = lambda f: dict(collections.Counter(map(f, man)))
print(len(man), C(lambda m: m['district']), C(lambda m: (m['year'] or 0) // 10 * 10), C(lambda m: (m['work'] or 'none').split(',')[0]), 'pages to read', sum(len(m['read']) for m in man), 'chars', sum(os.path.getsize(f'{out}/{f}') for f in os.listdir(out) if f.endswith('.txt')))
