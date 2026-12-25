"""Every AFRI record never tried yet: not in ontario-manifest.csv (any result), not in the KL-LL belt, not held.
Newest first. Writes Knowledge Base\\data\\ontario-list-07-untried.csv (Graham 2026-12-24: "start the never tried now").
   python -I Tools/ReadReports/make_untried_list.py      (run from Site\\)"""
import csv, os, pyodbc
KB = os.path.join('..', 'Knowledge Base', 'data')
rd = lambda f: list(csv.DictReader(open(os.path.join(KB, f), encoding='utf-8'))) if os.path.exists(os.path.join(KB, f)) else []
skip = {r['tech_id'] for r in rd('ontario-manifest.csv')} | {r['tech_id'] for r in rd('belt-manifest.csv')}
if os.path.exists('App_Data/held-reports.txt'): skip |= {l.strip() for l in open('App_Data/held-reports.txt', encoding='utf-8') if l.strip()}
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
cur = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
rows = [(str(t), tw or '', d or '', y or 0, g or '') for t, tw, d, y, g in
        cur.execute('select TechId, Township, District, YearTo, WorkGroup from AssessmentFiles') if str(t) not in skip]
rows.sort(key=lambda r: (-r[3], r[0]))
with open(os.path.join(KB, 'ontario-list-07-untried.csv'), 'w', newline='', encoding='utf-8') as f:
    w = csv.writer(f); w.writerow(['tech_id', 'township', 'district', 'year', 'work'])
    w.writerows(rows)
print(len(rows), 'reports')
