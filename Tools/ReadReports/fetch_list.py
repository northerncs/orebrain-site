"""Downloads the public PDFs named in a list (column tech_id), one at a time, and writes a scan-vs-text count per file. Safe to re-run.
   python fetch_list.py <list.csv> <pdf folder> <pages.csv>      Only run a list Graham has approved."""
import csv, html, os, re, subprocess, sys, time, urllib.parse, warnings
warnings.filterwarnings('ignore'); import pymupdf
src, out, rep = sys.argv[1:4]; os.makedirs(out, exist_ok=True); pymupdf.TOOLS.mupdf_display_errors(False)
REC = 'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/'
DOC = 'https://prd-0420-geoontario-0000-blob-cge0eud7azhvfsf7.z01.azurefd.net/lrc-geology-documents/assessment/'
# Windows' curl checks the certificate against the Windows store; Python can't, because the province's server leaves out a link in its chain (since 2026-12-16)
def get(u):
    r = subprocess.run([r'C:\Windows\System32\curl.exe', '-sf', '-m', '300', '-A', 'Mozilla/5.0 (research; small sample)', u], capture_output=True)
    if r.returncode: raise OSError(f'curl {r.returncode}')
    return r.stdout
fails = 0; rows = []
for r in csv.DictReader(open(src, encoding='utf-8')):
    t = r['tech_id']; p = f'{out}/{t}.pdf'
    if not re.fullmatch(r'[A-Za-z0-9]+', t): continue
    if not os.path.exists(p):
        b = None; why = 'no pdf link'
        try:
            m = re.search(r'/mndmfiles/afri/data/imaging/([^"/]+/[^"/]+)\.pdf"', get(REC + t + '.html').decode('utf-8', 'replace'), re.I)
            for ext in ('.Pdf', '.pdf', '.PDF') if m else ():
                try: b = get(DOC + urllib.parse.quote(html.unescape(m[1])) + ext); break
                except OSError as x: why = x; time.sleep(.5)
        except Exception as x: why = x
        if b is None:   # recent filings (2022+) have no old record page; their file is {t}/{t}_01.pdf (2026-12-22)
            try: b = get(DOC + t + '/' + t + '_01.pdf')
            except OSError: pass
        time.sleep(1)
        if b is None or b[:5] != b'%PDF-':
            print('skip', t, why); fails += 1
            if fails >= 8: sys.exit('too many failures, stopping')
            continue
        open(p, 'wb').write(b)
    d = pymupdf.open(p); sc = oc = tx = 0
    for g in d:
        n = len(g.get_text().strip()); A = abs(g.rect) or 1
        if max([abs(pymupdf.Rect(i['bbox']) & g.rect) / A for i in g.get_image_info()] or [0]) > .6: oc += n > 50; sc += n <= 50
        else: tx += 1
    k = 'scan' if sc + oc > .8 * len(d) else 'text' if tx > .8 * len(d) else 'mixed'
    big = sum(max(g.rect.width, g.rect.height) > 1300 for g in d)
    rows.append([t, r.get('year'), len(d), round(os.path.getsize(p) / 1e6, 1), sc, oc, tx, big, k, r.get('why')])
w = csv.writer(open(rep, 'w', newline='', encoding='utf-8')); w.writerow('tech_id,year,pdf_pages,mb,scanned_pages,scan_with_ocr_text,text_pages,oversize_pages,kind,why'.split(',')); w.writerows(rows)
print(len(rows), 'files', sum(x[2] for x in rows), 'pages', round(sum(x[3] for x in rows)), 'MB')
