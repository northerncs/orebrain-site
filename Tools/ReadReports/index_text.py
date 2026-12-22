"""Free word search over downloaded reports: pulls the text already inside each PDF page (no AI, no OCR) into a SQLite full-text file.
   python index_text.py <pdf folder> <text.db>             adds only new PDFs; safe to stop and re-run
   python index_text.py --search <text.db> "gold NEAR pyrite" [--township x] [--district x] [--after 1980] [--before 1990] [--limit 20]
Township, year, company and work type come from AssessmentFiles in orebrain_dev. Old scans carry OCR mistakes: a miss is not proof a word isn't there,
and numbers must be checked on the page. Pages with under 40 characters count as having no text."""
import argparse, os, re, sqlite3, sys, time
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
ap = argparse.ArgumentParser(); ap.add_argument('--search', action='store_true'); ap.add_argument('a'); ap.add_argument('b')
for o in ('township', 'district'): ap.add_argument('--' + o)
for o in ('after', 'before'): ap.add_argument('--' + o, type=int)
ap.add_argument('--limit', type=int, default=20); a = ap.parse_args()
if a.search:
    if not os.path.exists(a.a): sys.exit('no such index: ' + a.a)
    con = sqlite3.connect(a.a); w, p = ['pages match ?'], [a.b]
    for col, op, v in (('r.township', 'like', a.township), ('r.district', 'like', a.district), ('r.year', '>=', a.after), ('r.year', '<', a.before)):
        if v is not None: w.append(f'{col} {op} ?'); p.append(v)
    q = ' from pages join pageinfo i on i.id=pages.rowid join files f on f.file=i.file left join reports r on r.tech_id=f.tech_id where ' + ' and '.join(w)
    print('%d pages in %d reports' % con.execute('select count(*), count(distinct f.tech_id)' + q, p).fetchone())
    for r in con.execute("select f.tech_id, i.file, i.page, r.township, r.year, r.company, snippet(pages,0,'[',']',' ... ',18)" + q + ' order by rank limit ?', p + [a.limit]):
        print(f"\n{r[1]} p.{r[2]}  {r[3]}, {r[4] or 'no year'}  {r[5] or ''}\n   " + re.sub(r'\s+', ' ', r[6]))
    sys.exit()
import pymupdf, pyodbc
pymupdf.TOOLS.mupdf_display_errors(False)
con = sqlite3.connect(a.b); con.executescript('''pragma journal_mode=wal;
create table if not exists files(file text primary key, tech_id text, n_pages int, text_pages int, error text);
create table if not exists pageinfo(id integer primary key, file text, page int);
create virtual table if not exists pages using fts5(body, tokenize='porter unicode61');
create table if not exists reports(tech_id text primary key, township text, district text, year int, company text, work text);''')
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
meta = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor().execute(
    'select TechId, Township, District, YearTo, PerformedFor, WorkGroup from AssessmentFiles').fetchall()
con.executemany('insert or replace into reports values(?,?,?,?,?,?)', [tuple(r) for r in meta]); con.commit()
have = {r[0] for r in con.execute('select file from files')}; t0 = time.time(); n = 0
for f in sorted(os.listdir(a.a)):
    if not f.endswith('.pdf') or f in have: continue
    pg = tx = 0; err = None
    try:
        with pymupdf.open(os.path.join(a.a, f)) as d:
            if d.needs_pass: err = 'password'
            else:
                for i, page in enumerate(d, 1):
                    pg += 1
                    try: s = page.get_text().replace('\0', ' ').strip()
                    except Exception as e: err = f'page {i}: {e}'; continue
                    if len(s) < 40: continue
                    tx += 1; cur = con.execute('insert into pageinfo(file,page) values(?,?)', (f, i))
                    con.execute('insert into pages(rowid,body) values(?,?)', (cur.lastrowid, s))
    except Exception as e: err = str(e)
    con.execute('insert into files values(?,?,?,?,?)', (f, f[:-4].split('-')[0], pg, tx, err)); con.commit(); n += 1
r = con.execute('select count(*), count(distinct tech_id), sum(n_pages), sum(text_pages), sum(error is not null), sum(text_pages=0) from files').fetchone()
print(f'added {n} files in {time.time()-t0:.0f} s. Index: {r[0]} files, {r[1]} reports, {r[2]} pages, {r[3]} with text; {r[4]} files with an error, {r[5]} with no text at all')
