"""Free, local text for reports whose PDFs carry no text at all (scans only): Tesseract reads each page, turned upright first, and the text goes into text.db
like any other page, so the word search and tag_metals.py see it.   python ocr_notext.py <pdf folder> <text.db> [at once=8]
Safe to stop and re-run: a file is marked in table `ocr` when done. OCR of old scans has mistakes: numbers must be checked on the page image."""
import os, sqlite3, subprocess, sys, tempfile, time, pymupdf
from concurrent.futures import ThreadPoolExecutor
from upright4 import draw, score, TESS
pymupdf.TOOLS.mupdf_display_errors(False)
pdfs, db = sys.argv[1], sys.argv[2]; k = int(sys.argv[3]) if len(sys.argv) > 3 else 8
con = sqlite3.connect(db, timeout=60); con.execute('create table if not exists ocr(file text primary key, pages int, text_pages int, secs real)')
todo = [r[0] for r in con.execute('select file from files where tech_id in (select tech_id from files group by tech_id having sum(text_pages)=0) and file not in (select file from ocr) order by file')]
print(len(todo), 'files to read', flush=True)
def page(job):
    f, i = job; d = pymupdf.open(f'{pdfs}/{f}'); g = d[i]
    with tempfile.TemporaryDirectory() as tmp:
        s = [score(draw(g, 0, f'{tmp}/0.png'))]
        if s[0] < 12: s += [score(draw(g, r * 90, f'{tmp}/{r}.png')) for r in (1, 2, 3)]
        b = max(range(len(s)), key=lambda q: s[q]); b = b if b and s[b] >= 6 and s[b] >= 2 * max(s[0], 1) else 0
        png = draw(g, b * 90, f'{tmp}/x.png')
        try: o = subprocess.run([TESS, png, 'stdout', '--psm', '3'], capture_output=True, text=True, errors='replace', timeout=180,
                                env={**os.environ, 'OMP_THREAD_LIMIT': '1'}, creationflags=0x4000).stdout
        except subprocess.TimeoutExpired: o = ''
    return i + 1, o.replace('\0', ' ').strip()
t0 = time.time()
with ThreadPoolExecutor(k) as ex:
    for n, f in enumerate(todo, 1):
        t = time.time(); np = len(pymupdf.open(f'{pdfs}/{f}')); tx = 0
        for p, s in ex.map(page, [(f, i) for i in range(np)]):
            if len(s) < 40: continue
            tx += 1; cur = con.execute('insert into pageinfo(file,page) values(?,?)', (f, p)); con.execute('insert into pages(rowid,body) values(?,?)', (cur.lastrowid, s))
        con.execute('update files set text_pages=? where file=?', (tx, f)); con.execute('insert into ocr values(?,?,?,?)', (f, np, tx, round(time.time() - t, 1))); con.commit()
        print(f'{n}/{len(todo)} {f}: {tx} of {np} pages read, {time.time() - t0:.0f} s so far', flush=True)
r = con.execute('select count(*), sum(pages), sum(text_pages) from ocr').fetchone(); print(f'done: {r[0]} files, {r[2]} of {r[1]} pages now have text')
