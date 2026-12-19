"""Lists the belt's unread drilling reports on or nearest the clients' own properties (most of the work area on the property first), with pages and size from the province's public record pages. No PDF is downloaded.
   python list_nearest.py <out.csv> [how many=100]      Graham OKs the list before fetch_list.py runs on it."""
import csv, html, os, re, subprocess, sys, time, pyodbc
out = sys.argv[1]; want = int(sys.argv[2]) if len(sys.argv) > 2 else 100
T = "Teck,Lebel,Gauthier,Eby,Otto,Grenfell,Morrisette,Bernhardt,McVittie,McGarry,Hearst,Skead,Boston,Pacaud,Catharine,Marter,Arnold,Maisonville,Gross,Lee,Burt,Hincks,Raymond,Rattray,Cairo,Chamberlain,Bisley,Grey,Ossian,Holloway,Benoit,Michaud,Larder Lake".split(',')
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
c = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
rows = c.execute("""select a.TechId,a.Township,a.YearFrom,a.WorkGroup,p.Name,p.Km,p.Ov from AssessmentFiles a
  cross apply (select top 1 Name, Outline.STDistance(a.Shape)/1000 Km, case when Outline.STIntersects(a.Shape)=1 then Outline.STIntersection(a.Shape).STArea()/nullif(a.Shape.STArea(),0) else 0 end Ov
    from HighlightProperties where IsNeighbour=0 and Outline is not null order by 3 desc, 2) p
  where a.WorkGroup like '%Drilling%' and a.Shape is not null and not exists (select 1 from SourceDocs s where s.TechId=a.TechId) order by p.Ov desc, p.Km, a.TechId""").fetchall()
inbelt = lambda t: any(x.strip().lower() in {y.lower() for y in T} for x in re.split(r'[,;/]', t or ''))
HELD = {x.strip() for x in open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'App_Data', 'held-reports.txt')) if x.strip()[:1] not in ('', '#')}   # owner-only in the Kirkland Gold project
rows = [r for r in rows if inbelt(r[1]) and r[0] not in HELD]; print(len(rows), 'unread drilling reports in the belt')
# Windows' curl checks the certificate against the Windows store; Python can't, because the province's server leaves out a link in its chain (since 2026-12-16)
def get(u):
    r = subprocess.run([r'C:\Windows\System32\curl.exe', '-sf', '-m', '300', '-A', 'Mozilla/5.0 (research; small sample)', u], capture_output=True)
    if r.returncode: raise OSError(f'curl {r.returncode}')
    return r.stdout
REC = 'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/'
clean = lambda s: html.unescape(re.sub(r'<[^>]+>', ' ', s)).strip()
got = []; fails = 0; LONG = 600   # a few regional reports run to thousands of pages: kept out, named in the print-out
for t, tw, y, wg, prop, km, ov in rows:
    if len(got) >= want: break
    try: h = get(REC + t + '.html').decode('utf-8', 'replace')
    except Exception as e:
        print('no record page', t, str(e)[:60]); fails += 1
        if fails > 15: sys.exit('too many failures')
        time.sleep(1); continue
    pages = kb = n = 0
    for row in re.split(r'<div class="rTableRow">|<tr', h):      # a Reports row links a PDF and then gives its KB and pages
        if not re.search(r'afri/data/imaging/[^"]+\.pdf"', row, re.I): continue
        num = [x for x in (clean(y).replace(',', '') for y in re.findall(r'<(?:div class="rTableCell"|td)[^>]*>(.*?)</(?:div|td)>', row, re.S | re.I)) if x.isdigit()][-2:]
        if len(num) == 2: n += 1; kb += int(num[0]); pages += int(num[1])
    i = h.find('<h3>Commodit'); gold = i > 0 and 'Gold' in clean(h[i:i + 3000]); link = n > 0
    if pages > LONG: print('set aside, very long:', t, y, tw, pages, 'pages', round(kb / 1024), 'MB'); time.sleep(.7); continue
    if pages and link: got.append([t, y, tw, wg, prop, round(km, 1), round(100 * (ov or 0)), pages, round(kb / 1024, 1), n, gold])
    else: print('skipped, no pages or link', t)
    time.sleep(.7)
w = csv.writer(open(out, 'w', newline='', encoding='utf-8')); w.writerow('tech_id,year,township,work,nearest_property,km,pct_of_work_on_property,pages,mb,files,gold_listed'.split(',')); w.writerows(got)
P = sum(g[7] for g in got); print(len(got), 'reports', P, 'pages', round(sum(g[8] for g in got)), 'MB listed; farthest', got[-1][5], 'km; biggest', sorted((g[7] for g in got), reverse=True)[:6], '; gold', sum(g[10] for g in got))
from collections import Counter; print(Counter(g[4] for g in got), Counter((g[1] or 0) // 10 * 10 for g in got))
