"""Loads the JSON written by the report readers (PROMPT.md) into SourceDocs / SourcePages / Facts.
   python load_reads.py <reads folder>/<run>/<model> --run <run> --model <model> [--pages pages.csv] [--live]
Rows are flagged IsTest unless --live. Loading the same run + model + file again replaces its facts. A fact with no valid page is refused."""
import argparse, csv, glob, json, os, pyodbc, re
a = argparse.ArgumentParser(); a.add_argument('folder'); a.add_argument('--run', required=True); a.add_argument('--model', required=True)
a.add_argument('--pages'); a.add_argument('--server', default='.'); a.add_argument('--db', default='orebrain_dev'); a.add_argument('--live', action='store_true')
o = a.parse_args(); test = 0 if o.live else 1
kinds = {r['tech_id']: r for r in csv.DictReader(open(o.pages, encoding='utf-8'))} if o.pages else {}
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
cn = pyodbc.connect(f'Driver={{{drv}}};Server={o.server};Database={o.db};Trusted_Connection=yes;TrustServerCertificate=yes'); c = cn.cursor()
cut = lambda v, n: None if v is None else str(v)[:n]
def dots(s):
    """French-style logs print 2,47 for 2.47. Store the dot, keep what was printed in the note. 1,234 stays (a thousand)."""
    was = s.get('value')
    for k in ('value', 'from', 'to'):
        if isinstance(s.get(k), str) and re.fullmatch(r'\s*(0,\d+|\d+,\d{1,2})\s*', s[k]): s[k] = s[k].strip().replace(',', '.')
    if s.get('value') != was: s['note'] = f"printed {was}; {s.get('note') or ''}".rstrip('; ')
    return s
def unit(s):
    """Gold units are printed a hundred ways ("ozs. Au/ton", "Gr Au/mt"). The site knows a few, so store those; the printed form goes in the note.
    Only when the unit itself says per ton / tonne: a bare "oz" stays as it is."""
    was = s.get('unit') or ''; u = re.sub(r'[^a-z/]', '', re.sub(r'\(.*', '', was.lower()).replace(' per ', '/')); u = re.sub(r'au|gold|of|troy|short', '', u)
    new = ('oz/ton' if re.fullmatch(r'(oz|ozs|ounces?)/(t|ton|tons|st)', u) else 'g/t' if re.fullmatch(r'(g|gr|gm|gms|grams?)/(mt|tonne|tonnes)', u)
           else 'ppb' if u == 'parts/billion' else 'ppm' if u == 'ppm' else None)
    if s.get('element') == 'Au' and new and re.sub(r'[^a-z]', '', was.lower()) not in ('ozton', 'ozt', 'gt', 'gtonne', 'gmt', 'ppm'):
        s['unit'] = new; s['note'] = f"{s.get('note') or ''} [unit printed {was}]".strip()
    return s
tot = bad = 0; cleared = set()
for f in sorted(glob.glob(os.path.join(o.folder, '*.json'))):
    j = json.load(open(f, encoding='utf-8')); t = os.path.splitext(os.path.basename(f))[0].split('__')[0]; k = kinds.get(t, {})
    n = int(k.get('pdf_pages') or j.get('pages_total') or 0)
    row = c.execute('SELECT Id FROM SourceDocs WHERE TechId=?', t).fetchone()
    if row: doc = row[0]
    else:
        doc = c.execute('INSERT INTO SourceDocs(TechId,Kind,Pages,IsTest,CreatedUtc) OUTPUT INSERTED.Id VALUES(?,?,?,?,SYSUTCDATETIME())', t, k.get('kind'), n, test).fetchone()[0]
        for p in range(1, n + 1): c.execute('INSERT INTO SourcePages(SourceDocId,PageNo) VALUES(?,?)', doc, p)
    if doc not in cleared: c.execute('DELETE FROM Facts WHERE SourceDocId=? AND Run=? AND Model=?', doc, o.run, o.model); cleared.add(doc)   # parts of one report add up
    facts = [('summary', None, {'text': j.get('summary'), 'pages': j.get('summary_pages')}, (j.get('summary_pages') or [None])[0], None)]
    facts += [('hole', h.get('hole'), h, h.get('page'), h.get('confidence')) for h in j.get('holes') or []]
    facts += [('assay', s.get('hole_or_sample'), unit(dots(s)), s.get('page'), s.get('confidence')) for s in j.get('assays') or []]
    facts += [('rock', r.get('name'), r, r.get('page'), None) for r in j.get('rocks') or []]
    facts += [('coordinate', x.get('what'), x, x.get('page'), None) for x in j.get('coordinates') or []]
    for kind, name, data, page, conf in facts:
        if not isinstance(page, int) or not 1 <= page <= n: bad += 1; continue
        c.execute('INSERT INTO Facts(SourceDocId,PageNo,Kind,Name,Data,Confidence,Model,Run,IsTest,CreatedUtc) VALUES(?,?,?,?,?,?,?,?,?,SYSUTCDATETIME())',
                  doc, page, kind, cut(name, 200), json.dumps(data, ensure_ascii=False), cut(conf, 10), o.model, o.run, test); tot += 1
    cn.commit()
print(f'{o.model}: {tot} facts loaded, {bad} refused (no valid page)')
